namespace TestFramework.DebugUI.State.Runs;

/// <summary>How a run stands, in the one word a list of runs needs.</summary>
/// <remarks>
/// A finished run's word is the test's verdict, carried by the finish signal - not a reading of its steps. There is
/// no "proved nothing" any more: whether the run completed is itself reported as an assertion on every judged run, so
/// a run with no assertions is one that was never judged.
/// </remarks>
public enum RunHealth
{
    /// <summary>The run is on disk but has not been read, so nothing is claimed about it.</summary>
    Unknown,

    /// <summary>The run is producing events.</summary>
    Running,

    /// <summary>A step is held at a breakpoint, waiting to be released.</summary>
    Waiting,

    /// <summary>The run itself is over, and the test's assertions on it are still being made.</summary>
    Judging,

    /// <summary>The run stopped without reaching its finish, which is how a killed host looks.</summary>
    Aborted,

    /// <summary>The test's assertions on the run did not hold, or threw.</summary>
    Failed,

    /// <summary>The run threw before its assertions could run, so the test never judged it.</summary>
    NotJudged,

    /// <summary>The test's assertions on the run held - whether or not the run failed on purpose.</summary>
    Passed
}
