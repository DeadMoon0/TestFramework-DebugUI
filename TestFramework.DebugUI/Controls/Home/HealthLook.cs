using TestFramework.DebugUI.State.Runs;
using TestFramework.DebugUI.Theme;

namespace TestFramework.DebugUI.Controls.Home;

/// <summary>
/// What each verdict looks like and is called.
/// </summary>
/// <remarks>
/// One table, because several surfaces show the same verdicts: the rail's health edge, a card's badge, a
/// row's edge and the tray's notice. Written out separately they had already begun to differ — the rail called
/// an aborted run red without saying so while the card spelled it "ABORTED" — and a colour that means one thing
/// in the rail and another in the list is worse than no colour at all.
///
/// Amber for a run the test never judged: it did not fail an assertion, but nothing was ever asked of it either,
/// and green for it would be a comfortable lie. A run being judged keeps the running colour - it is still in
/// progress, only its verdict is outstanding.
/// </remarks>
internal static class HealthLook
{
    /// <summary>The resource key of the brush a verdict is drawn in.</summary>
    internal static string BrushKey(RunHealth health) => health switch
    {
        RunHealth.Running => ThemeKeys.StateRunning,
        RunHealth.Judging => ThemeKeys.StateRunning,
        RunHealth.Waiting => ThemeKeys.StatePaused,
        RunHealth.Passed => ThemeKeys.StateComplete,
        RunHealth.NotJudged => ThemeKeys.StateTimeout,
        RunHealth.Failed => ThemeKeys.StateError,
        RunHealth.Aborted => ThemeKeys.StateError,
        _ => ThemeKeys.StateNotRun
    };

    /// <summary>The word a verdict is badged with.</summary>
    internal static string Label(RunHealth health) => health switch
    {
        RunHealth.Running => "RUNNING",
        RunHealth.Judging => "JUDGING",
        RunHealth.Waiting => "PAUSED",
        RunHealth.Passed => "PASSED",
        RunHealth.NotJudged => "NOT JUDGED",
        RunHealth.Failed => "FAILED",
        RunHealth.Aborted => "ABORTED",
        _ => "NOT OPENED"
    };
}
