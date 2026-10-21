namespace TestFramework.DebugUI;

/// <summary>What is said about sharing a run that has no recording to send.</summary>
/// <remarks>
/// One sentence for every place that refuses, so the way out reads the same wherever the reader meets it.
/// </remarks>
internal static class RunSharing
{
    /// <summary>Why a finished run cannot be sent, and how to make the next ones sendable.</summary>
    public const string NotRecorded =
        "Only a recorded run can be sent, and this one was not recorded. Turn on \"Record test runs on this machine\" in Settings; runs started after that can be shared.";
}
