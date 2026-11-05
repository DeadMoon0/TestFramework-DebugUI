using System;
using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using TestFramework.DebugUI.State.Runs;

using TestFramework.DebugUI.State.Transport;
using TestFramework.DebugUI.Theme;

namespace TestFramework.DebugUI.Controls.Home;

/// <summary>
/// One run as a single line in the list.
/// </summary>
/// <remarks>
/// The counterpart to <see cref="UC_HomeCard"/>: a card for the handful of runs worth looking at, a row
/// for the rest. Both open a run and both read their verdict from the same table, but a row is a
/// twenty-sixth of the height, which is what lets fifty of them be a list rather than a wall.
/// <para>
/// A row is told what to show by the list rather than watching the store itself. A list holds every run in the
/// runs folder - thousands of rows - and the store posts each state change to each subscriber before it looks
/// at what changed, so a row per subscriber turned every event of a live run into thousands of posts.
/// </para>
/// </remarks>
public partial class UC_RunRow : UserControl
{
    /// <summary>What this row can ask the shell to do.</summary>
    private readonly IShellCommands commands;

    private bool hovered;

    /// <summary>What the row last drew, so an unchanged run costs nothing to show again.</summary>
    private RunSummary? shown;

    /// <summary>Creates a row for one run.</summary>
    /// <param name="run">The run this row shows.</param>
    /// <param name="commands">What this row may ask the shell to do.</param>
    public UC_RunRow(RunSummary run, IShellCommands commands)
    {
        ArgumentNullException.ThrowIfNull(run);
        ArgumentNullException.ThrowIfNull(commands);

        SessionId = run.SessionId;
        this.commands = commands;

        InitializeComponent();

        Show(run);
    }

    /// <summary>Gets the session this row shows.</summary>
    public string SessionId { get; }

    /// <summary>Raised when the reader opens this run.</summary>
    public event Action? Opened;

    private bool IsSelected { get; set; }

    /// <summary>Marks the row as the run being looked at, or not.</summary>
    public void ShowSelected(bool selected)
    {
        if (selected == IsSelected)
            return;

        IsSelected = selected;
        Paint();
    }

    /// <summary>Draws the run as it now stands.</summary>
    public void Show(RunSummary run)
    {
        ArgumentNullException.ThrowIfNull(run);

        if (ReferenceEquals(run, shown) || Equals(run, shown))
            return;

        shown = run;

        tbName.Text = run.ShortName;
        tbWhere.Text = RunTree.ClassOf(run.Test) is var type && type == RunTree.NoIdentity ? "no identity" : Leaf(type);
        tbWhen.Text = run.StartedAtUtc == default
            ? "—"
            : run.StartedAtUtc.ToLocalTime().ToString("HH:mm:ss", CultureInfo.CurrentCulture);
        tbTook.Text = run.Duration is { } took ? DurationText.Compact(took) : "—";
        tbSteps.Text = Steps(run.Progress);
        tbChecks.Text = Checks(run.Progress);

        ToolTip = run.Test;

        Brush ink = (Brush)FindResource(HealthLook.BrushKey(run.Health));

        bEdge.Background = ink;

        // A run nobody has replayed has nothing to report, so it is dimmed as a whole rather than filled
        // with dashes that look like measurements of zero.
        bool known = run.Progress?.IsKnown == true;

        tbName.Foreground = (Brush)FindResource(known ? ThemeKeys.TextPrimary : ThemeKeys.TextSecondary);
        tbSteps.Foreground = (Brush)FindResource(known ? ThemeKeys.TextSecondary : ThemeKeys.TextFaint);
        tbChecks.Foreground = run.Progress?.AssertionsFailed > 0
            ? ink
            : (Brush)FindResource(known ? ThemeKeys.TextSecondary : ThemeKeys.TextFaint);
    }

    private static string Leaf(string name)
    {
        int lastDot = name.LastIndexOf('.');

        return lastDot >= 0 && lastDot < name.Length - 1 ? name[(lastDot + 1)..] : name;
    }

    /// <summary>
    /// How far the run got, as a fraction rather than a sentence.
    /// </summary>
    /// <remarks>
    /// An em dash for a run that has never been opened. The card this replaces spent a whole line on
    /// "not opened yet — pick it to replay the recording", which was true of fifty rows at once and so
    /// told the reader nothing about any of them. The heading above the list says it once.
    /// </remarks>
    private static string Steps(RunProgress? progress)
    {
        if (progress is null || !progress.IsKnown)
            return "—";

        int done = progress.Complete + progress.Failed + progress.Skipped;

        return progress.Steps > 0 ? $"{done}/{progress.Steps} steps" : $"{progress.Complete} steps";
    }

    private static string Checks(RunProgress? progress)
    {
        if (progress is null || !progress.IsKnown)
            return "—";

        if (!progress.HasAssertions)
            return "no checks";

        return progress.AssertionsFailed > 0
            ? $"{progress.AssertionsFailed} broke"
            : $"{progress.AssertionsPassed} held";
    }


    private void Paint()
        => bRoot.Background = IsSelected || hovered
            ? (Brush)FindResource(ThemeKeys.SurfaceRaisedHover)
            : Brushes.Transparent;

    private void Root_MouseEnter(object sender, MouseEventArgs e)
    {
        hovered = true;
        Paint();
    }

    private void Root_MouseLeave(object sender, MouseEventArgs e)
    {
        hovered = false;
        Paint();
    }

    private void Root_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        commands.SelectRun(SessionId);
        Opened?.Invoke();
    }
}
