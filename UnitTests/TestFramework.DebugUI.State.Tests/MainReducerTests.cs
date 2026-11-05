using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using Axiom.State;
using TestFramework.Core.Artifacts;
using TestFramework.Core.Debugger;
using TestFramework.Core.Steps.Options;
using TestFramework.Core.Variables;
using TestFramework.DebugUI.State.Board;
using TestFramework.DebugUI.State.Runs;
using TestFramework.DebugUI.State.Shell.Feed;

namespace TestFramework.DebugUI.State.Tests;

/// <summary>
/// Covers applying debug events to the UI state through the store.
/// </summary>
public class MainReducerTests : IDisposable
{
    private readonly List<IDisposable> stores = [];

    public void Dispose()
    {
        foreach (IDisposable store in stores) store.Dispose();
        GC.SuppressFinalize(this);
    }

    private StateStore<MainState> CreateStore()
    {
        StateStore<MainState> store = MainStore.Create().Build();
        stores.Add(store);
        return store;
    }

    [Fact]
    public void TheFirstRunSeenIsSelectedAutomatically()
    {
        // Showing the only run beats showing an empty board and asking the user to pick.
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First")));

        Assert.Equal("s1", store.GetValue(state => state.Runs.SelectedSessionId));
        Assert.Single(store.GetValue(state => state.Runs.All));
    }

    [Fact]
    public void EverySessionIsTrackedButOnlyTheSelectedOneIsProjected()
    {
        // The property that keeps twenty parallel runs affordable: each contributes a summary, but
        // only one drags a graph through the per-dispatch clone.
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), Init("s2", "Second")));
        store.Dispatch(MainActions.IngestBatch, Batch(StepRunning("s2")));

        Assert.Equal(2, store.GetValue(state => state.Runs.All.Count));
        Assert.Equal("s1", store.GetValue(state => state.Runs.SelectedSessionId));

        // The transition belonged to the unselected run, so the rendered board is untouched.
        Assert.All(
            store.GetValue(state => state.Board.ActiveRun).Stages.SelectMany(stage => stage.Steps),
            step => Assert.Equal(DebugLifecycleState.Initialized, step.Lifecycle));
    }

    [Fact]
    public void EventsForTheSelectedRunReachTheBoard()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), StepRunning("s1")));

        StepNode step = store.GetValue(state => state.Board.ActiveRun).Stages[0].Steps[0];
        Assert.Equal(DebugLifecycleState.Running, step.Lifecycle);
    }

    [Fact]
    public void RunsAreListedNewestFirst()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First")));
        store.Dispatch(MainActions.IngestBatch, Batch(Init("s2", "Second")));

        Assert.Equal(["s2", "s1"], store.GetValue(state => state.Runs.All).Select(run => run.SessionId));
    }

    [Fact]
    public void ABreakpointBadgesTheRunThatIsWaiting()
    {
        // Tracked on the summary so the picker can show which of several parallel runs wants
        // attention without projecting them all.
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), Init("s2", "Second")));
        store.Dispatch(MainActions.IngestBatch, Batch(Breakpoint("s2")));

        Assert.True(store.GetValue(state => state.Runs.All).Single(run => run.SessionId == "s2").IsWaitingAtBreakpoint);
        Assert.False(store.GetValue(state => state.Runs.All).Single(run => run.SessionId == "s1").IsWaitingAtBreakpoint);
    }

    [Fact]
    public void ResumingClearsTheWaitingBadge()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), Breakpoint("s1")));
        Assert.True(store.GetValue(state => state.Runs.All)[0].IsWaitingAtBreakpoint);

        store.Dispatch(MainActions.IngestBatch, Batch(StepRunning("s1")));

        Assert.False(store.GetValue(state => state.Runs.All)[0].IsWaitingAtBreakpoint);
    }

    [Fact]
    public void FinishingMarksTheRunAsNoLongerLive()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), Finished("s1")));

        RunSummary run = store.GetValue(state => state.Runs.All)[0];
        Assert.True(run.IsFinished);
        Assert.False(run.IsLive);
    }

    [Fact]
    public void TheVerdictReachesBothTheListAndTheBoard()
    {
        // Two surfaces answer "did this pass": the run list from its summary, the board from its graph. The verdict
        // has to arrive at both from the one signal that carries it.
        StateStore<MainState> store = CreateStore();
        DebugRunJudgement failed = new() { Outcome = DebugJudgementOutcome.Failed, Failure = "TimelineRunFailedException: 1 step(s) did not complete" };

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), RunEnded("s1", DebugLifecycleState.Error), Finished("s1", failed)));

        Assert.Equal(failed, store.GetValue(state => state.Runs.All)[0].Judgement);
        Assert.Equal(failed, store.GetValue(state => state.Board.ActiveRun).Judgement);
    }

    [Fact]
    public void ARunWhoseOwnEndHasArrivedButNotItsFinishIsBeingJudged()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), RunEnded("s1", DebugLifecycleState.Complete)));

        RunSummary run = store.GetValue(state => state.Runs.All)[0];
        Assert.Equal(RunHealth.Judging, run.Health);
        Assert.Equal(RunVerdict.Judging, RunTally.Of(store.GetValue(state => state.Board.ActiveRun)).Verdict);
    }

    [Fact]
    public void SelectingADifferentRunClearsTheBoard()
    {
        // The new run's graph is rebuilt by whoever owns its source. Leaving the old contents up
        // would show one run's steps under another run's name.
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), StepRunning("s1"), Init("s2", "Second")));
        Assert.NotEmpty(store.GetValue(state => state.Board.ActiveRun).Stages);

        store.Dispatch(MainActions.SelectRun, "s2");

        Assert.Equal("s2", store.GetValue(state => state.Runs.SelectedSessionId));
        Assert.Empty(store.GetValue(state => state.Board.ActiveRun).Stages);
    }

    [Fact]
    public void ARunSelectedWhileItIsStillRunningKeepsShowingWhatItSendsNext()
    {
        // Selecting clears the board and the run's history is replayed onto it; the run does not stop
        // for that, and what it sends afterwards has to land on the board it was just given.
        StateStore<MainState> store = CreateStore();

        DebugEnvelope init = Init("s2", "Second");
        DebugEnvelope running = StepRunning("s2");
        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), init, running));

        store.Dispatch(MainActions.SelectRun, "s2");
        store.Dispatch(MainActions.IngestBatch, Batch(init, running));
        store.Dispatch(MainActions.IngestBatch, Batch(StepComplete("s2")));

        Assert.Equal("s2", store.GetValue(state => state.Runs.SelectedSessionId));
        Assert.Equal(DebugLifecycleState.Complete, store.GetValue(state => state.Board.ActiveRun).Stages[0].Steps[0].Lifecycle);
    }

    [Fact]
    public void ARunThatStartsWhileAnotherIsBeingSelectedDoesNotTakeTheSelection()
    {
        // Only the very first run is selected on arrival. One starting in the middle of a switch would
        // otherwise pull the board away from the run that was just picked.
        StateStore<MainState> store = CreateStore();

        DebugEnvelope init = Init("s2", "Second", step: "second's step");
        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), init));

        store.Dispatch(MainActions.SelectRun, "s2");
        store.Dispatch(MainActions.IngestBatch, Batch(Init("s3", "Third", step: "third's step"), init));

        Assert.Equal("s2", store.GetValue(state => state.Runs.SelectedSessionId));
        Assert.Equal("second's step", store.GetValue(state => state.Board.ActiveRun).Stages[0].Steps[0].DisplayName);
        Assert.Equal(3, store.GetValue(state => state.Runs.All.Count));
    }

    [Fact]
    public void ThePreviouslySelectedRunStopsReachingTheBoardButIsStillCounted()
    {
        // Its events keep arriving after the switch. They belong in its summary, where the picker shows
        // its progress, and nowhere near the board now showing a different run.
        StateStore<MainState> store = CreateStore();

        DebugEnvelope init = Init("s2", "Second", step: "second's step");
        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), StepRunning("s1"), init));

        store.Dispatch(MainActions.SelectRun, "s2");
        store.Dispatch(MainActions.IngestBatch, Batch(init, StepComplete("s1")));

        Assert.Equal("second's step", store.GetValue(state => state.Board.ActiveRun).Stages[0].Steps[0].DisplayName);
        Assert.Equal(DebugLifecycleState.Initialized, store.GetValue(state => state.Board.ActiveRun).Stages[0].Steps[0].Lifecycle);
        Assert.Equal(1, store.GetValue(state => state.Runs.All).Single(run => run.SessionId == "s1").Progress!.Complete);
    }

    [Fact]
    public void AMalformedEnvelopeDoesNotLoseTheRunOnScreen()
    {
        StateStore<MainState> store = CreateStore();
        store.Dispatch(MainActions.IngestBatch, Batch(Init("s1", "First"), StepRunning("s1")));

        DebugEnvelope corrupt = new()
        {
            V = DebugProtocol.Version,
            SessionId = "s1",
            Seq = 99,
            AtUtc = DateTimeOffset.UnixEpoch,
            Kind = PipeSignalKind.EntityTransition,
            Payload = new Newtonsoft.Json.Linq.JObject { ["nonsense"] = true }
        };

        store.Dispatch(MainActions.IngestBatch, ImmutableList.Create(corrupt));

        Assert.NotEmpty(store.GetValue(state => state.Board.ActiveRun).Stages);
    }

    [Fact]
    public void TheFeedIsBounded()
    {
        // The previous UI appended to an ever-growing string for the life of the process.
        StateStore<MainState> store = CreateStore();

        for (int i = 0; i < 600; i++)
            store.Dispatch(FeedActions.AppendEntry, new FeedEntry { Title = $"entry {i}" });

        Assert.Equal(500, store.GetValue(state => state.Shell.Feed.Entries.Count));
        Assert.Equal("entry 599", store.GetValue(state => state.Shell.Feed.Entries[^1]).Title);
    }

    [Fact]
    public void UnreadCountTracksTheFeedUntilCleared()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(FeedActions.AppendEntry, new FeedEntry { Title = "one" });
        store.Dispatch(FeedActions.AppendEntry, new FeedEntry { Title = "two" });
        Assert.Equal(2, store.GetValue(state => state.Shell.Feed.UnreadCount));

        store.Dispatch(FeedActions.ClearUnread);
        Assert.Equal(0, store.GetValue(state => state.Shell.Feed.UnreadCount));
    }

    [Fact]
    public void AnEmptyBatchIsANoOp()
    {
        StateStore<MainState> store = CreateStore();

        store.Dispatch(MainActions.IngestBatch, ImmutableList<DebugEnvelope>.Empty);

        Assert.Empty(store.GetValue(state => state.Runs.All));
    }

    private static ImmutableList<DebugEnvelope> Batch(params DebugEnvelope[] envelopes) => [.. envelopes];

    private static long sequence;

    // Numbered upward, as every producer numbers them: the reducer treats a number it has already seen as a repeat.
    private static DebugEnvelope Wrap(IPipeSignal signal) => DebugEnvelopeCodec.Wrap(signal, System.Threading.Interlocked.Increment(ref sequence));

    private static DebugEnvelope Init(string sessionId, string name, string step = "A") => Wrap(new PipeInitTimelineRunSignal
    {
        SessionId = sessionId,
        Name = name,
        ProjectPath = "project.csproj",
        RunStructure = new TimelineRunStructure
        {
            Stages = [new DebugStageState { Name = "Main", Description = "main", Steps = [Step(step)] }],
            Variables = new Dictionary<VariableIdentifier, DebugValue>(),
            Artifacts = new Dictionary<ArtifactIdentifier, DebugValue>()
        }
    });

    private static DebugEnvelope StepRunning(string sessionId) => Wrap(new PipeEntityTransitionSignal
    {
        SessionId = sessionId,
        EntityKind = DebugEntityKind.Step,
        Stage = "Main",
        StepId = 0,
        State = DebugLifecycleState.Running,
        OccurredAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(1)
    });

    private static DebugEnvelope StepComplete(string sessionId) => Wrap(new PipeEntityTransitionSignal
    {
        SessionId = sessionId,
        EntityKind = DebugEntityKind.Step,
        Stage = "Main",
        StepId = 0,
        PreviousState = DebugLifecycleState.Running,
        State = DebugLifecycleState.Complete,
        OutcomeState = DebugLifecycleState.Complete,
        OccurredAtUtc = DateTimeOffset.UnixEpoch.AddSeconds(2)
    });

    private static DebugEnvelope Breakpoint(string sessionId) => Wrap(new PipeBreakpointHitRequestSignal
    {
        SessionId = sessionId,
        Stage = "Main",
        StepId = 0
    });

    private static DebugEnvelope Finished(string sessionId, DebugRunJudgement? judgement = null) => Wrap(new PipeTimelineRunFinishedSignal
    {
        SessionId = sessionId,
        Judgement = judgement ?? new DebugRunJudgement { Outcome = DebugJudgementOutcome.Held }
    });

    private static DebugEnvelope RunEnded(string sessionId, DebugLifecycleState state) => Wrap(new PipeEntityTransitionSignal
    {
        SessionId = sessionId,
        EntityKind = DebugEntityKind.Run,
        State = state,
        PreviousState = DebugLifecycleState.Running
    });

    private static DebugStepState Step(string name) => new()
    {
        Name = name,
        Description = name,
        DoesReturn = false,
        Phase = StepExecutionPhase.Act,
        Parallelization = StepParallelizationMode.Parallelizable
    };
}
