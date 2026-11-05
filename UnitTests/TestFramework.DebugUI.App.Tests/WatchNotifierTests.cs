using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using Axiom.State;
using TestFramework.Core.Artifacts;
using TestFramework.Core.Debugger;
using TestFramework.Core.Steps.Options;
using TestFramework.Core.Variables;
using TestFramework.DebugUI.State;
using TestFramework.DebugUI.State.Runs;
using TestFramework.DebugUI.State.Settings;

namespace TestFramework.DebugUI.App.Tests;

/// <summary>
/// A finished run is announced the moment it finishes, with the verdict its test gave it.
/// </summary>
/// <remarks>
/// The finish signal is the last thing a run sends and carries the verdict, so there is nothing to wait for after it -
/// and nothing to announce before it: a run whose assertions are still being made is not finished.
/// </remarks>
public sealed class WatchNotifierTests
{
    [Fact]
    public void ARunWhoseTestHeldIsAnnouncedAsPassedAtOnce()
    {
        List<RunFinishedNotice> notices = Watch(FinishedRun(Session(), DebugLifecycleState.Complete, Held));

        RunFinishedNotice notice = Assert.Single(notices);
        Assert.Equal(RunHealth.Passed, notice.Health);
    }

    [Fact]
    public void ARunThatFailedOnPurposeIsAnnouncedAsPassed()
    {
        // The step broke and the run ended in Error, as the test wanted: its assertions held.
        List<RunFinishedNotice> notices = Watch(FinishedRun(Session(), DebugLifecycleState.Error, Held));

        Assert.Equal(RunHealth.Passed, Assert.Single(notices).Health);
    }

    [Fact]
    public void ARunWhoseAssertionsFailedIsAnnouncedAsFailed()
    {
        DebugRunJudgement failed = new() { Outcome = DebugJudgementOutcome.Failed, Failure = "TimelineRunFailedException: 1 step(s) did not complete" };

        List<RunFinishedNotice> notices = Watch(FinishedRun(Session(), DebugLifecycleState.Error, failed), onlyFailures: true);

        Assert.Equal(RunHealth.Failed, Assert.Single(notices).Health);
    }

    [Fact]
    public void ARunNeverJudgedIsAnnouncedAsNotJudged()
    {
        List<RunFinishedNotice> notices = Watch(FinishedRun(Session(), DebugLifecycleState.Error, DebugRunJudgement.NotJudged), onlyFailures: true);

        Assert.Equal(RunHealth.NotJudged, Assert.Single(notices).Health);
    }

    [Fact]
    public void ARunBeingJudgedIsNotAnnouncedYet()
    {
        // The run's own end has arrived and its finish has not: its assertions are still being made.
        ImmutableList<DebugEnvelope> run = FinishedRun(Session(), DebugLifecycleState.Complete, Held);

        List<RunFinishedNotice> notices = Watch(run.RemoveAt(run.Count - 1));

        Assert.Empty(notices);
    }

    private static readonly DebugRunJudgement Held = new() { Outcome = DebugJudgementOutcome.Held };

    private static string Session() => "watch-" + Guid.NewGuid().ToString("N");

    private static List<RunFinishedNotice> Watch(ImmutableList<DebugEnvelope> envelopes, bool onlyFailures = false)
    {
        List<RunFinishedNotice> notices = [];

        Wpf.Run(() =>
        {
            using StateStore<MainState> store = MainStore.Create().Build();
            using WatchNotifier notifier = new(store)
            {
                IsHidden = true,
                Settings = new WatchSettings { NotifyOnFinish = true, NotifyOnlyOnFailure = onlyFailures }
            };
            notifier.Finished += notices.Add;

            store.Dispatch(MainActions.IngestBatch, envelopes);
        });

        return notices;
    }

    private static ImmutableList<DebugEnvelope> FinishedRun(string sessionId, DebugLifecycleState runEnd, DebugRunJudgement judgement) =>
    [
        DebugEnvelopeCodec.Wrap(new PipeInitTimelineRunSignal
        {
            SessionId = sessionId,
            Name = "watched",
            ProjectPath = "project.csproj",
            RunStructure = new TimelineRunStructure
            {
                Stages = [new DebugStageState { Name = "Main", Description = "main", Steps = [Step("check")] }],
                Variables = new Dictionary<VariableIdentifier, DebugValue>(),
                Artifacts = new Dictionary<ArtifactIdentifier, DebugValue>()
            }
        }, 1),
        Transition(sessionId, DebugEntityKind.Run, null, null, DebugLifecycleState.Running, 2),
        Transition(sessionId, DebugEntityKind.Step, "Main", 0, runEnd == DebugLifecycleState.Complete ? DebugLifecycleState.Complete : DebugLifecycleState.Error, 3),
        Transition(sessionId, DebugEntityKind.Run, null, null, runEnd, 4),
        DebugEnvelopeCodec.Wrap(new PipeTimelineRunFinishedSignal { SessionId = sessionId, Judgement = judgement }, 5),
    ];

    private static DebugEnvelope Transition(string sessionId, DebugEntityKind kind, string? stage, int? stepId, DebugLifecycleState state, long seq)
        => DebugEnvelopeCodec.Wrap(new PipeEntityTransitionSignal
        {
            SessionId = sessionId,
            EntityKind = kind,
            Stage = stage,
            StepId = stepId,
            State = state
        }, seq);

    private static DebugStepState Step(string name) => new()
    {
        Name = name,
        Description = name,
        DoesReturn = false,
        Phase = StepExecutionPhase.Act,
        Parallelization = StepParallelizationMode.Parallelizable
    };
}
