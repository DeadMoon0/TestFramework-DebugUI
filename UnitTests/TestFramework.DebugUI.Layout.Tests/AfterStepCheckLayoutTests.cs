using System.Linq;
using TestFramework.Core.Debugger;
using TestFramework.DebugUI.State.Board;

namespace TestFramework.DebugUI.Layout.Tests;

/// <summary>
/// Covers where a check is drawn: under the step it followed, or in the assertions stage.
/// </summary>
/// <remarks>
/// A check made after a step ran while the run was still going, and it can end the run there - so it belongs with
/// the step, in the order things happened. A check made on the finished run is the verdict's evidence and belongs
/// below everything. Drawing both in one place would put a mid-run check after steps it ran before.
/// </remarks>
public sealed class AfterStepCheckLayoutTests
{
    [Fact]
    public void ACheckAfterAStepSitsUnderThatStepAndAboveTheNextLayer()
    {
        LayoutResult board = RunBoardLayout.Compute(Checking(Run(), AfterStep("greet", "greeting", "Be", true)));

        LayoutNode greet = StepNode(board, "Main", 1);
        LayoutNode next = StepNode(board, "Main", 2);
        LayoutNode card = Assert.Single(Cards(board));

        Assert.True(card.Y > greet.Bottom, "The check should sit below the step it followed.");
        Assert.True(card.Bottom < next.Y, "The check should sit above the layer that ran after it.");
    }

    [Fact]
    public void ACheckAfterAStepIsBandedWithItsStepsStage()
    {
        LayoutResult board = RunBoardLayout.Compute(Checking(Run(), AfterStep("greet", "greeting", "Be", true)));

        LayoutNode card = Assert.Single(Cards(board));
        LayoutNode band = board.Nodes.Single(node => node.Kind == LayoutNodeKind.Stage && node.StageName == "Main");

        Assert.Equal("Main", card.StageName);
        Assert.True(card.Y >= band.Y && card.Bottom <= band.Bottom, "The check should be inside its step's stage.");
        Assert.DoesNotContain(board.Nodes, node => node.StageName == RunChecks.StageName);
    }

    [Fact]
    public void ACheckOnTheFinishedRunStaysInTheAssertionsStage()
    {
        LayoutResult board = RunBoardLayout.Compute(Checking(
            Run(),
            AfterStep("greet", "greeting", "Be", true),
            AfterRun("the run", "RanToCompletion", true, DebugAssertionTargetKind.StepList)));

        LayoutNode afterRun = Assert.Single(Cards(board), card => card.StageName == RunChecks.StageName);

        Assert.Equal("RanToCompletion", afterRun.Title);
        Assert.All(
            board.Nodes.Where(node => node.Kind == LayoutNodeKind.Step),
            step => Assert.True(step.Bottom <= afterRun.Y, $"'{step.Id}' is not above the checks on the finished run."));
    }

    [Fact]
    public void TheAssertionsStageCountsOnlyTheChecksDrawnInIt()
    {
        // A failed check under a step is red where it is drawn; counting it again in the assertions stage would
        // turn that stage red over a check it does not show.
        LayoutResult board = RunBoardLayout.Compute(Checking(
            Run(),
            AfterStep("greet", "greeting", "Be", false),
            AfterRun("the run", "Incomplete", true, DebugAssertionTargetKind.StepList)));

        LayoutNode band = board.Nodes.Single(node => node.Kind == LayoutNodeKind.Stage && node.StageName == RunChecks.StageName);

        Assert.True(band.IsSatisfied);
        Assert.Equal("1 of 1 held", band.Detail);
    }

    [Fact]
    public void ACheckAfterAStepIsPipedFromTheValueItChecked()
    {
        LayoutResult board = RunBoardLayout.Compute(Checking(Run(), AfterStep("greet", "greeting", "Be", true)));

        LayoutNode card = Assert.Single(Cards(board));
        LayoutEdge pipe = Assert.Single(board.Edges, edge => edge.ToNodeId == card.Id);

        Assert.Equal("step:Main/1", pipe.FromNodeId);
        Assert.Equal(LayoutEdgeKind.Assertion, pipe.Kind);
    }

    [Fact]
    public void TheSameCheckAfterTwoStepsIsTwoCards()
    {
        LayoutResult board = RunBoardLayout.Compute(Checking(
            Run(),
            AfterStep("name", "name", "Exist", true),
            AfterStep("greet", "name", "Exist", true)));

        Assert.Equal(2, Cards(board).Length);
        Assert.Equal(2, Cards(board).Select(card => card.Y).Distinct().Count());
    }

    [Fact]
    public void ACheckAfterAStepTheBoardDoesNotHaveIsStillShown()
    {
        // A truncated journal, or a label the run no longer carries: the check happened, so it is drawn - in the
        // assertions stage, the one place that does not need its step.
        LayoutResult board = RunBoardLayout.Compute(Checking(Run(), AfterStep("vanished", "greeting", "Be", true)));

        Assert.Equal(RunChecks.StageName, Assert.Single(Cards(board)).StageName);
    }

    [Fact]
    public void ACardUnderAStepNeverTakesTheIdentityOfAStep()
    {
        // Card ids and step ids are both small integers; a card filed under its stage by index would collide with
        // the step of that index and one of the two would vanish from the board.
        LayoutResult board = RunBoardLayout.Compute(Checking(Run(), AfterStep("greet", "greeting", "Be", true)));

        Assert.Equal(3, board.Nodes.Count(node => node.Kind == LayoutNodeKind.Step));
        Assert.Equal(board.Nodes.Count, board.Nodes.Select(node => node.Id).Distinct().Count());
    }

    private static LayoutNode[] Cards(LayoutResult board)
        => [.. board.Nodes.Where(node => node.Kind == LayoutNodeKind.Assertion).OrderBy(node => node.StepId)];

    private static LayoutNode StepNode(LayoutResult board, string stage, int stepId)
        => board.Nodes.Single(node => node.Kind == LayoutNodeKind.Step && node.StageName == stage && node.StepId == stepId);

    private static RunGraph Checking(RunGraph run, params AssertionNode[] checks) => run with { Assertions = [.. checks] };

    private static AssertionNode AfterStep(string label, string target, string name, bool held) => new()
    {
        TargetKind = DebugAssertionTargetKind.Variable,
        Target = target,
        AssertionName = name,
        Succeeded = held,
        Phase = DebugAssertionPhase.AfterStep,
        AfterStep = label
    };

    private static AssertionNode AfterRun(string target, string name, bool held, DebugAssertionTargetKind kind) => new()
    {
        TargetKind = kind,
        Target = target,
        AssertionName = name,
        Succeeded = held,
        Phase = DebugAssertionPhase.AfterRun
    };

    /// <summary>Three steps one after another: one names, one greets, one reads the greeting.</summary>
    private static RunGraph Run() => GraphBuilder.Run(
        GraphBuilder.Stage(
            "Main",
            GraphBuilder.Step(0, layer: 0, label: "name", outputs: ["name"]),
            GraphBuilder.Step(1, layer: 1, label: "greet", inputs: ["name"], outputs: ["greeting"]),
            GraphBuilder.Step(2, layer: 2, label: "read", inputs: ["greeting"])));
}
