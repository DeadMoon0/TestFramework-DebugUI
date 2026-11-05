using TestFramework.Core.Debugger;
using TestFramework.DebugUI.Controls.Detail;
using TestFramework.DebugUI.State.Board;

namespace TestFramework.DebugUI.App.Tests;

/// <summary>
/// What the summary page says about a run's verdict, and why.
/// </summary>
/// <remarks>
/// The verdict is the test's, so the page leads with it and explains it with the counts - never the other way round.
/// </remarks>
public sealed class RunSummaryVerdictTests
{
    [Fact]
    public void ARunThatFailedOnPurposeIsValid_AndSaysTheFailureWasExpected()
    {
        RunTally tally = Judged(DebugLifecycleState.Error, DebugJudgementOutcome.Held, failedSteps: 1);

        Assert.Equal("Valid", UC_RunSummary.Headline(tally.Verdict));
        Assert.Contains("as the test expected", UC_RunSummary.Why(tally), System.StringComparison.Ordinal);
    }

    [Fact]
    public void AFailedRunIsNotValid_AndSaysWhatItsAssertionsThrew()
    {
        RunTally tally = Judged(DebugLifecycleState.Complete, DebugJudgementOutcome.Failed, failure: "XunitException: Assert.Equal() Failure");

        Assert.Equal("Not valid", UC_RunSummary.Headline(tally.Verdict));
        Assert.StartsWith("XunitException: Assert.Equal() Failure", UC_RunSummary.Why(tally), System.StringComparison.Ordinal);
    }

    [Fact]
    public void ARunNeverJudgedSaysSo()
    {
        RunTally tally = Judged(DebugLifecycleState.Error, DebugJudgementOutcome.NotJudged);

        Assert.Equal("Not judged", UC_RunSummary.Headline(tally.Verdict));
    }

    [Fact]
    public void ARunBeingJudgedGivesNoVerdictYet()
    {
        RunTally tally = RunTally.Empty with { Lifecycle = DebugLifecycleState.Error, Failed = 1, Steps = 1 };

        Assert.Equal("Judging…", UC_RunSummary.Headline(tally.Verdict));
    }

    private static RunTally Judged(DebugLifecycleState runEnd, DebugJudgementOutcome outcome, int failedSteps = 0, string? failure = null)
        => RunTally.Empty with
        {
            Lifecycle = runEnd,
            IsFinished = true,
            Steps = 1,
            Failed = failedSteps,
            Complete = 1 - failedSteps,
            Judgement = new DebugRunJudgement { Outcome = outcome, Failure = failure }
        };
}
