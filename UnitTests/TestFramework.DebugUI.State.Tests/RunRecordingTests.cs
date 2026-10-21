using System;
using System.Linq;
using Axiom.State;
using TestFramework.DebugUI.State.Runs;

namespace TestFramework.DebugUI.State.Tests;

/// <summary>
/// A run knows where its recording is, however it reached the picker - which is what sharing and reopening it need.
/// </summary>
public sealed class RunRecordingTests
{
    [Fact]
    public void ARunThatFinishedLiveLearnsWhereItsRecordingIs()
    {
        using StateStore<MainState> store = MainStore.Create().Build();
        store.Dispatch(RunsActions.AddRecorded, [Run("live", journal: null)]);

        store.Dispatch(RunsActions.Recorded, new RunRecording("live", @"C:\runs\live.ndjson"));

        Assert.Equal(@"C:\runs\live.ndjson", Only(store).JournalPath);
    }

    [Fact]
    public void ARecordingForARunThePickerDoesNotHoldChangesNothing()
    {
        using StateStore<MainState> store = MainStore.Create().Build();
        store.Dispatch(RunsActions.AddRecorded, [Run("known", journal: null)]);

        store.Dispatch(RunsActions.Recorded, new RunRecording("unknown", @"C:\runs\unknown.ndjson"));

        RunSummary run = Only(store);
        Assert.Equal("known", run.SessionId);
        Assert.Null(run.JournalPath);
    }

    [Fact]
    public void ListingTheRecordingsFillsInARunThePickerAlreadyHeldWithoutOne()
    {
        // The same run, seen live first: listing it again must not add it twice, and must not leave it unsharable.
        using StateStore<MainState> store = MainStore.Create().Build();
        store.Dispatch(RunsActions.AddRecorded, [Run("seen", journal: null)]);

        store.Dispatch(RunsActions.AddRecorded, [Run("seen", journal: @"C:\runs\seen.ndjson")]);

        Assert.Equal(@"C:\runs\seen.ndjson", Only(store).JournalPath);
    }

    [Fact]
    public void ListingTheRecordingsAgainLeavesAKnownRecordingWhereItWas()
    {
        using StateStore<MainState> store = MainStore.Create().Build();
        store.Dispatch(RunsActions.AddRecorded, [Run("kept", journal: @"C:\runs\kept.ndjson")]);

        store.Dispatch(RunsActions.AddRecorded, [Run("kept", journal: @"D:\elsewhere\kept.ndjson")]);

        Assert.Equal(@"C:\runs\kept.ndjson", Only(store).JournalPath);
    }

    private static RunSummary Only(StateStore<MainState> store) => store.GetValue(state => state.Runs.All).Single();

    private static RunSummary Run(string sessionId, string? journal) => new()
    {
        SessionId = sessionId,
        Name = sessionId,
        StartedAtUtc = DateTimeOffset.UnixEpoch,
        IsFinished = true,
        JournalPath = journal
    };
}
