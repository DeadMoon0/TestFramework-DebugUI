using TestFramework.Core.Debugger;

namespace TestFramework.DebugUI.State.Board;

/// <summary>
/// What the test made of a run, as far as it is known yet.
/// </summary>
/// <remarks>
/// The verdict is the test's, not the run's. A run's own lifecycle says what happened; the judgement Core sends with
/// the finish signal says whether that was what the test wanted - so a run that failed on purpose is a passing test,
/// and a run whose steps all completed can still be a failing one.
/// </remarks>
public enum RunVerdict
{
    /// <summary>The run is still executing.</summary>
    Running,

    /// <summary>The run itself is over, and the test's assertions on it are still being made.</summary>
    Judging,

    /// <summary>The test's assertions held.</summary>
    Held,

    /// <summary>The test's assertions did not hold, or threw.</summary>
    Failed,

    /// <summary>The assertions never ran: the run threw before it could be handed to them.</summary>
    NotJudged
}

/// <summary>
/// The one rule that turns a run's state into its verdict.
/// </summary>
/// <remarks>
/// Stated once because two surfaces ask it - the board's tally, from the projected graph, and the run list's summary,
/// from the events counted per session - and they must not be able to answer differently.
/// </remarks>
public static class RunVerdicts
{
    /// <summary>
    /// The verdict on a run, from its own lifecycle and the judgement it finished with.
    /// </summary>
    /// <param name="runLifecycle">The run's own lifecycle state.</param>
    /// <param name="judgement">The judgement the finish signal carried; null until it has arrived.</param>
    public static RunVerdict Of(DebugLifecycleState runLifecycle, DebugRunJudgement? judgement)
        => judgement?.Outcome switch
        {
            DebugJudgementOutcome.Held => RunVerdict.Held,
            DebugJudgementOutcome.Failed => RunVerdict.Failed,
            DebugJudgementOutcome.NotJudged => RunVerdict.NotJudged,

            // An outcome added to the protocol later is no verdict this build can name; it is not a pass.
            not null => RunVerdict.NotJudged,

            // No judgement yet. Once the run has reached its own end only the assertions are left, and saying
            // "judging" is the honest reading: an early verdict from the steps would call a run that failed on
            // purpose a failure for as long as its assertions took.
            null => HasEnded(runLifecycle) ? RunVerdict.Judging : RunVerdict.Running
        };

    /// <summary>Whether a run in this state has stopped executing.</summary>
    public static bool HasEnded(DebugLifecycleState runLifecycle)
        => runLifecycle is DebugLifecycleState.Complete
            or DebugLifecycleState.Error
            or DebugLifecycleState.Timeout
            or DebugLifecycleState.Skipped;
}
