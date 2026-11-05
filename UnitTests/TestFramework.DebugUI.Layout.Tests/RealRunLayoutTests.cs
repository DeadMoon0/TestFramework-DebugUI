using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using TestFramework.Core.Artifacts;
using TestFramework.Core.Debugger;
using TestFramework.Core.Logging;
using TestFramework.Core.Steps;
using TestFramework.Core.Steps.Options;
using TestFramework.Core.Timelines;
using TestFramework.Core.Timelines.Assertions;
using TestFramework.Core.Variables;
using TestFramework.DebugUI.State.Board;

namespace TestFramework.DebugUI.Layout.Tests;

/// <summary>
/// Lays out a run an actual timeline produced.
/// </summary>
/// <remarks>
/// The other tests build their graphs by hand, which covers the shapes but agrees with itself about
/// what a real one looks like. This takes the structure straight out of a run, so a layer that never
/// arrives, or an IO contract that projects to nothing, shows up here as a board that says the wrong
/// thing rather than as a board nobody notices is wrong.
/// </remarks>
public sealed class RealRunLayoutTests
{
    [Fact]
    public async Task ARealRunLaysOutWithItsStepsAndTheValuesBetweenThem()
    {
        StructureRecordingDebugger debugger = new();

        Timeline timeline = Timeline.Create()
            .Trigger(new ProducingStep())
            .Label("produce")
            .Trigger(new ConsumingStep())
            .Label("consume")
            .Build();

        await timeline.SetupRun(new DebuggerServiceProvider(debugger)).RunAsync();

        RunGraph graph = RunProjection.ApplyInit(new PipeInitTimelineRunSignal
        {
            SessionId = "session",
            Name = "run",
            ProjectPath = "project.csproj",
            RunStructure = debugger.Structure ?? throw new InvalidOperationException("The run reported no structure.")
        });

        LayoutResult board = RunBoardLayout.Compute(graph);

        LayoutNode producer = board.Nodes.Single(node => node.Kind == LayoutNodeKind.Step && node.Id.EndsWith(ProducerStepSuffix(graph), StringComparison.Ordinal));

        LayoutEdge consumption = board.Edges.Single(edge => edge.Kind == LayoutEdgeKind.Consumption && edge.Key == "answer");
        LayoutNode consumer = board.Nodes.Single(node => node.Id == consumption.ToNodeId);

        // The consumer sits below the step it reads from. If the execution layer never made it
        // through, the two would share a row and the pipe would assert an ordering the run never had.
        Assert.Equal(producer.Id, consumption.FromNodeId);
        Assert.True(consumer.Y > producer.Bottom, "A consumer should sit below the step it reads from.");
    }

    [Fact]
    public async Task TheStagesTheFrameworkAddsAreEachTheirOwnBand()
    {
        // A run has more stages than the author wrote, and every one of them has to be drawn
        // somewhere sensible rather than merged into the stage beside it.
        StructureRecordingDebugger debugger = new();

        Timeline timeline = Timeline.Create()
            .Trigger(new ProducingStep())
            .Label("produce")
            .Build();

        await timeline.SetupRun(new DebuggerServiceProvider(debugger)).RunAsync();

        RunGraph graph = RunProjection.ApplyInit(new PipeInitTimelineRunSignal
        {
            SessionId = "session",
            Name = "run",
            ProjectPath = "project.csproj",
            RunStructure = debugger.Structure ?? throw new InvalidOperationException("The run reported no structure.")
        });

        LayoutResult board = RunBoardLayout.Compute(graph);

        LayoutNode[] bands = [.. board.Nodes.Where(node => node.Kind == LayoutNodeKind.Stage)];

        Assert.NotEmpty(bands);
        Assert.Equal(bands.Length, bands.Select(band => band.StageName).Distinct(StringComparer.Ordinal).Count());

        foreach ((LayoutNode above, LayoutNode below) in bands.OrderBy(band => band.Y).Zip(bands.OrderBy(band => band.Y).Skip(1)))
            Assert.True(above.Bottom <= below.Y, $"Stage bands '{above.StageName}' and '{below.StageName}' overlap.");
    }

    [Fact]
    public async Task ARealRunsChecksAreDrawnWhereTheyWereMade()
    {
        // The check after a step is part of how the run went, and sits under that step in its stage; the checks on
        // the finished run - the test's own and the completion check Core always adds - are the assertions stage.
        StructureRecordingDebugger debugger = new();

        Timeline timeline = Timeline.Create()
            .Trigger(new ProducingStep())
            .Label("produce")
            .Trigger(new ConsumingStep())
            .Label("consume")
            .Build();

        await timeline.SetupRun(new DebuggerServiceProvider(debugger))
            .AssertAfterStep("produce", view => view.Variable<int>("answer").Should().Be(42))
            .RunAsync(run => run.Variable<int>("answer").Should().Be(42));

        RunGraph graph = RunProjection.ApplyInit(new PipeInitTimelineRunSignal
        {
            SessionId = "session",
            Name = "run",
            ProjectPath = "project.csproj",
            RunStructure = debugger.Structure ?? throw new InvalidOperationException("The run reported no structure.")
        });

        foreach (DebugAssertionEntry entry in debugger.Assertions)
            graph = RunProjection.ApplyAssertion(graph, new PipeAssertionSignal { SessionId = "session", Entry = entry });

        LayoutResult board = RunBoardLayout.Compute(graph);

        LayoutNode producer = board.Nodes.Single(node => node.Kind == LayoutNodeKind.Step && node.Id.EndsWith(ProducerStepSuffix(graph), StringComparison.Ordinal));
        LayoutNode consumer = board.Nodes.Single(node => node.Kind == LayoutNodeKind.Step && node.Id != producer.Id && node.StageName == producer.StageName);
        LayoutNode[] cards = [.. board.Nodes.Where(node => node.Kind == LayoutNodeKind.Assertion)];

        LayoutNode afterStep = Assert.Single(cards, card => card.StageName == producer.StageName);
        Assert.True(afterStep.Y > producer.Bottom && afterStep.Bottom < consumer.Y, "The check after a step should sit between that step and the next layer.");

        LayoutNode[] afterRun = [.. cards.Where(card => card.StageName == RunChecks.StageName)];
        Assert.Equal(2, afterRun.Length);
        Assert.Contains(afterRun, card => card.Title == "RanToCompletion");
        Assert.All(afterRun, card => Assert.True(card.Y > consumer.Bottom));

        Assert.Equal(DebugJudgementOutcome.Held, debugger.Judgement?.Outcome);
    }

    private static string ProducerStepSuffix(RunGraph graph)
    {
        StageNode stage = graph.Stages.Single(candidate => candidate.Steps.Any(step => step.DisplayName == "produce"));
        StepNode step = stage.Steps.Single(candidate => candidate.DisplayName == "produce");

        return $"{stage.Name}/{step.StepId}";
    }

    private sealed class DebuggerServiceProvider(IRunDebugger debugger) : IServiceProvider
    {
        public object? GetService(Type serviceType)
            => serviceType == typeof(IRunDebugger) ? debugger : null;
    }

    private sealed class StructureRecordingDebugger : IRunDebugger
    {
        public bool IsCapturing => true;

        public TimelineRunStructure? Structure { get; private set; }

        public Task SignalInitTimelineRunAsync(string sessionId, DebugRunStart start)
        {
            Structure = start.RunStructure;
            return Task.CompletedTask;
        }

        public Task SignalEntityTransitionAsync(string sessionId, DebugEntityTransition transition)
            => Task.CompletedTask;

        public Task SignalValueUpdateAsync(string sessionId, DebugValueUpdate update)
            => Task.CompletedTask;

        public Task SignalLogEntryAsync(string sessionId, DebugLogEntry entry) => Task.CompletedTask;

        /// <summary>Every assertion the run reported, in order. Written by the run's single queue consumer.</summary>
        public System.Collections.Concurrent.ConcurrentQueue<DebugAssertionEntry> Assertions { get; } = new();

        public DebugRunJudgement? Judgement { get; private set; }

        public Task SignalAssertionAsync(string sessionId, DebugAssertionEntry entry)
        {
            Assertions.Enqueue(entry);
            return Task.CompletedTask;
        }

        public Task SignalTimelineRunFinishedAsync(string sessionId, DebugRunJudgement judgement)
        {
            Judgement = judgement;
            return Task.CompletedTask;
        }

        public Task SignalAndWaitBreakpointHitAsync(string sessionId, string stage, int stepId) => Task.CompletedTask;
    }

    private sealed class ProducingStep : Step<EmptyStepResultContext>
    {
        public override string Name => "produce";
        public override string Description => "Declares an output.";
        public override bool DoesReturn => false;

        public override Task<EmptyStepResultContext?> Execute(RunContext context)
        {
            context.Variables.SetVariable(new VariableIdentifier("answer"), 42);
            return Task.FromResult<EmptyStepResultContext?>(EmptyStepResultContext.Instance);
        }

        public override Step<EmptyStepResultContext> Clone() => new ProducingStep().WithClonedOptions(this);

        public override void DeclareIO(StepIOContract contract)
            => contract.Output("answer");

        public override StepInstance<Step<EmptyStepResultContext>, EmptyStepResultContext> GetInstance() => new(this);
    }

    private sealed class ConsumingStep : Step<EmptyStepResultContext>
    {
        public override string Name => "consume";
        public override string Description => "Declares an input.";
        public override bool DoesReturn => false;

        public override Task<EmptyStepResultContext?> Execute(RunContext context)
            => Task.FromResult<EmptyStepResultContext?>(EmptyStepResultContext.Instance);

        public override Step<EmptyStepResultContext> Clone() => new ConsumingStep().WithClonedOptions(this);

        public override void DeclareIO(StepIOContract contract)
            => contract.Input("answer");

        public override StepInstance<Step<EmptyStepResultContext>, EmptyStepResultContext> GetInstance() => new(this);
    }
}
