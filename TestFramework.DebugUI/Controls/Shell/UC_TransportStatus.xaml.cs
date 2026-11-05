using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reactive.Disposables;
using System.Reactive.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Axiom.State;
using Axiom.Wpf.Extensions;
using TestFramework.DebugUI.State;
using TestFramework.DebugUI.State.Runs;
using TestFramework.DebugUI.State.Shell;
using TestFramework.DebugUI.State.Transport;
using TestFramework.DebugUI.Theme;

namespace TestFramework.DebugUI.Controls.Shell;

/// <summary>
/// Whether the debugger is hearing anything, and on click, what from.
/// </summary>
/// <remarks>
/// Reports the transport only, never the run. A failing test leaves this green, because the test
/// failing is the tool working — showing an alarm there would teach the reader to ignore the one
/// indicator that means the tool itself is broken.
/// </remarks>
public partial class UC_TransportStatus : UserControl
{
    private static readonly Dictionary<TransportStatus, string> Labels = new()
    {
        [TransportStatus.Idle] = "Idle",
        [TransportStatus.Listening] = "Listening",
        [TransportStatus.Attached] = "Attached",
        [TransportStatus.Faulted] = "Transport failed"
    };

    /// <summary>The store whose transport this reports.</summary>
    private readonly StateStore<MainState> store;

    /// <summary>Kept only while the popup is open, so a closed popup costs nothing to keep current.</summary>
    private IDisposable? liveDetails;

    /// <summary>Creates the indicator and binds it.</summary>
    /// <param name="shell">The store whose transport this reports, and what it may ask the shell to do.</param>
    public UC_TransportStatus(ShellContext shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        store = shell.Store;

        InitializeComponent();

        this.SubscribeWhileLoaded(subscriptions =>
        {
            subscriptions.Add(store
                .Bind(ShellSelectors.SelectTransport)
                .Select(status => Labels[status])
                .BindToDependencyProperty(tbStatus, TextBlock.TextProperty));

            subscriptions.Add(store
                .Bind(ShellSelectors.SelectTransport)
                .Select(BrushFor)
                .BindToDependencyProperty(bIndicator, Border.BackgroundProperty));

            subscriptions.Add(store
                .Bind(ShellSelectors.SelectRecording)
                .Select(recording => recording.Summary)
                .BindToDependencyProperty(tbRecording, TextBlock.TextProperty));

            // An open popup's details go with the badge; it subscribes again the next time it is opened.
            subscriptions.Add(Disposable.Create(() =>
            {
                liveDetails?.Dispose();
                liveDetails = null;
            }));
        });
    }

    private void btBadge_Click(object sender, RoutedEventArgs e) => popDetails.IsOpen = !popDetails.IsOpen;

    /// <summary>
    /// Puts the details centred under the badge.
    /// </summary>
    /// <remarks>
    /// Both sizes are measured rather than assumed: the badge's width changes with its label — "Idle"
    /// and "Transport failed" are not the same size — and the popup's comes from its own content.
    /// Returning a single candidate means WPF will still slide it to keep it on screen, which is the
    /// one adjustment worth having.
    /// </remarks>
    public CustomPopupPlacement[] PlaceUnderBadge(Size popupSize, Size targetSize, Point offset)
        => [new CustomPopupPlacement(new Point((targetSize.Width - popupSize.Width) / 2, targetSize.Height + 6), PopupPrimaryAxis.Horizontal)];

    /// <summary>
    /// Keeps the popup current for as long as it is open.
    /// </summary>
    /// <remarks>
    /// A snapshot would be wrong here more often than right: the reason to open this is usually that
    /// something is connecting or finishing right now, and a list that froze the moment it appeared
    /// would be answering the question as it was a second ago.
    /// </remarks>
    private void popDetails_Opened(object sender, EventArgs e)
    {
        liveDetails = store
            .Bind(RunsSelectors.SelectAll)
            .Subscribe(Describe);
    }

    private void popDetails_Closed(object sender, EventArgs e)
    {
        liveDetails?.Dispose();
        liveDetails = null;
    }

    private void Describe(ImmutableList<RunSummary> runs)
    {
        TransportDetails details = store.GetValue(state => state.Shell.Details);

        // Never composed with the status word. Pairing them produced "Attached - nothing attached",
        // which was true of a sticky status and nonsense to read.
        tbGeneral.Text = details.AttachedRuns switch
        {
            0 => "Nothing attached",
            1 => "1 run attached",
            _ => $"{details.AttachedRuns} runs attached at once"
        };

        tbGeneralNote.Text = $"Up to {details.MaxConcurrentRuns} at once, one connection each.";
        tbPipeName.Text = details.PipeName;

        // A live run is an attached one, so the connections are read from the same place everything else
        // about a run is read from. Asking the transport for its session ids meant holding the transport
        // to draw a list, and gave rows for sessions the store could not name.
        ImmutableList<RunSummary> live = [.. runs.Where(run => run.IsLive)];

        spConnections.Children.Clear();

        foreach (RunSummary run in live)
            spConnections.Children.Add(Row(run.SessionId, run));

        tbNoConnections.Visibility = live.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>One connection, and what it is doing.</summary>
    private UIElement Row(string sessionId, RunSummary? run)
    {
        StackPanel lines = new() { Margin = new Thickness(0, 0, 0, 8) };

        lines.Children.Add(new TextBlock
        {
            Text = run?.ShortName ?? "Connected",
            Style = (Style)FindResource(ThemeKeys.BodyText),
            TextTrimming = TextTrimming.CharacterEllipsis
        });

        lines.Children.Add(new TextBlock
        {
            Text = Doing(run, sessionId),
            Style = (Style)FindResource(ThemeKeys.MutedText),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 1, 0, 0)
        });

        return lines;
    }

    /// <summary>
    /// What a connection is doing, in the terms someone watching would use.
    /// </summary>
    /// <remarks>
    /// A connection with no run in the store has connected but not yet sent its structure — that gap is
    /// real and worth naming, because it is what "attached but the board is empty" looks like.
    /// </remarks>
    private static string Doing(RunSummary? run, string sessionId)
    {
        if (run is null)
            return $"{Short(sessionId)} — waiting for structure";

        if (run.IsWaitingAtBreakpoint)
            return "Held at a breakpoint";

        if (run.Health == RunHealth.Judging)
            return "Judging — the test's assertions are being made";

        if (run.IsLive)
        {
            return run.Progress is { } progress && progress.Steps > 0
                ? $"Running — {progress.Complete} of {progress.Steps} steps"
                : "Running";
        }

        return $"Finished — {Home.HealthLook.Label(run.Health).ToLowerInvariant()}";
    }

    /// <summary>Enough of a session id to tell two apart without filling the row with it.</summary>
    private static string Short(string sessionId)
        => sessionId.Length <= 8 ? sessionId : sessionId[..8];

    private Brush BrushFor(TransportStatus status) => status switch
    {
        TransportStatus.Attached => (Brush)FindResource(ThemeKeys.StateRunning),
        TransportStatus.Listening => (Brush)FindResource(ThemeKeys.StateComplete),
        TransportStatus.Faulted => (Brush)FindResource(ThemeKeys.StateError),
        _ => (Brush)FindResource(ThemeKeys.StateNotRun)
    };
}
