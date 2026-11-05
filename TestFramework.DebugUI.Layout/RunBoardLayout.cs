using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using TestFramework.Core.Debugger;
using TestFramework.DebugUI.State.Board;
using TestFramework.DebugUI.State.Runs;

namespace TestFramework.DebugUI.Layout;

/// <summary>
/// Turns a run into board geometry.
/// </summary>
/// <remarks>
/// <para>
/// A pure function of the run and the measurements: the same graph always lays out the same way, and
/// nothing here knows what a board is drawn with. That is what lets the whole layout be tested
/// against its polylines rather than against a screenshot, and it is why no geometry is kept in
/// application state — it is derived, so storing it would mean maintaining it.
/// </para>
/// <para>
/// The shape is a vertical flow. Stages are bands down the board; within a stage each execution
/// layer is a row of steps, the values those steps produce hang directly beneath them, and pipes run
/// connector to connector.
/// </para>
/// <para>
/// <b>Pipes never cross a box, and never run along one another.</b> That is the property the whole
/// arrangement exists to guarantee, and it is bought in three parts: values sit directly under the
/// connector that produced them, so a production pipe is a straight vertical drop; every horizontal
/// run happens inside a channel between two rows, where no box ever sits; and within a channel each
/// pipe gets a track of its own, so two horizontals can never share a line. A pipe travelling more
/// than one row leaves for a lane to the right of everything, which is the only way to pass a row
/// without going through it.
/// </para>
/// <para>
/// Two pipes can still <em>cross</em> — one going down where another goes across. That is
/// unavoidable for an arbitrary graph, and a crossing reads cleanly where an overlap does not: a
/// crossing is visibly two pipes, while two pipes sharing a line look like one.
/// </para>
/// </remarks>
public static partial class RunBoardLayout
{
    /// <summary>
    /// Lays out a run.
    /// </summary>
    public static LayoutResult Compute(RunGraph graph, LayoutOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(graph);

        return new Arrangement(graph, options ?? LayoutOptions.Default).Build();
    }

    /// <summary>
    /// One run being laid out.
    /// </summary>
    /// <remarks>
    /// Built in three passes, because the passes genuinely depend on each other in that order:
    /// horizontal positions are needed to work out which pipes can share a track, the number of
    /// tracks decides how tall each channel has to be, and only then are the vertical positions
    /// known. Trying to do it in one pass is what produces channels too thin for the pipes in them.
    /// </remarks>
    private sealed partial class Arrangement(RunGraph graph, LayoutOptions measurements)
    {
        private readonly List<Row> rows = [];
        private readonly Dictionary<StepKey, StepBox> steps = [];
        private readonly List<Wire> wires = [];
        private readonly List<Trunk> trunks = [];
        private readonly List<Column> columns = [];
        private readonly Dictionary<string, LayoutPort> ports = new(StringComparer.Ordinal);

        /// <summary>How many horizontal tracks each channel has to hold.</summary>
        private readonly Dictionary<int, int> channelTracks = [];

        private double leftLaneBase;
        private double rightLaneBase;
        private int leftLaneCount;
        private int rightLaneCount;

        internal LayoutResult Build()
        {
            BuildRows();
            if (rows.Count == 0)
                return LayoutResult.Empty;

            PlaceHorizontally();
            PlanWires();
            PlaceVertically();

            return Materialise();
        }

        private void BuildRows()
        {
            int index = 0;
            HashSet<int> placed = [];

            foreach (StageNode stage in graph.Stages)
            {
                if (stage.Steps.Count == 0)
                    continue;

                foreach (IGrouping<int, StepNode> layer in stage.Steps
                             .GroupBy(step => step.LayerIndex)
                             .OrderBy(group => group.Key))
                {
                    ImmutableList<StepNode> steps = [.. layer.OrderBy(step => step.StepId)];

                    rows.Add(new Row(index++, stage.Name, steps));
                    index = AddCheckRows(index, stage.Name, ChecksAfter(steps, placed));
                }
            }

            // Everything not placed under a step: the checks on the finished run, in the assertions stage below it.
            List<int> remaining = [.. Enumerable.Range(0, checks.Count).Where(at => !placed.Contains(at))];

            AddCheckRows(index, RunChecks.StageName, remaining);
        }

        /// <summary>
        /// The checks made after one of a layer's steps, which go in a row directly under that layer.
        /// </summary>
        /// <remarks>
        /// Under the layer rather than beside the step: the board reads top to bottom in the order things happened,
        /// and a check after a step happens after its layer. A label carried by steps in two stages is placed under
        /// the first, once.
        /// </remarks>
        private List<int> ChecksAfter(ImmutableList<StepNode> layer, HashSet<int> placed)
        {
            HashSet<string> labels = layer
                .Select(step => step.Label)
                .Where(label => !string.IsNullOrWhiteSpace(label))
                .Cast<string>()
                .ToHashSet(StringComparer.Ordinal);

            List<int> after = [];

            for (int at = 0; at < checks.Count; at++)
            {
                if (checks[at].AfterStep is { } label && labels.Contains(label) && placed.Add(at))
                    after.Add(at);
            }

            return after;
        }

        /// <summary>
        /// Adds rows of check cards, a few to a row, and hands back the next row index.
        /// </summary>
        /// <remarks>
        /// <para>
        /// Each check is laid out as a step whose one input is the value it checked, so it inherits the
        /// routing wholesale: its pipe gets tracks, lanes and corners from the same passes that draw
        /// every other pipe. Checks wired up by a parallel code path would be the one thing on the
        /// board free to cross something.
        /// </para>
        /// <para>
        /// Only values a step actually produced are wired in. A check against something the board never
        /// drew has nothing to run a pipe from, and inventing a source for it would draw a flow that did
        /// not happen - so that card simply has nothing plugged into it.
        /// </para>
        /// <para>
        /// A card's id is the check's index in <see cref="checks"/>, wherever it is drawn, so a card under a step and
        /// one in the assertions stage can never be taken for each other.
        /// </para>
        /// </remarks>
        private int AddCheckRows(int index, string stageName, IReadOnlyList<int> cardsToPlace)
        {
            for (int first = 0; first < cardsToPlace.Count; first += RunChecks.PerRow)
            {
                ImmutableList<StepNode> cards =
                [
                    .. cardsToPlace
                        .Skip(first)
                        .Take(RunChecks.PerRow)
                        .Select(at => new StepNode
                        {
                            StepId = at,
                            Name = checks[at].Name,
                            Inputs = checks[at].Value is { } value ? [produced[value]] : []
                        })
                ];

                rows.Add(new Row(index++, stageName, cards, isAssertions: true));
            }

            return index;
        }

        /// <summary>The run's checks, one per card, in the order they were first made.</summary>
        private readonly ImmutableList<RunCheck> checks = RunChecks.Of(graph);

        /// <summary>The declared output each produced value was first declared as, which a check card takes as its input.</summary>
        private readonly Dictionary<string, StepIO> produced = ProducedValues(graph);

        private static Dictionary<string, StepIO> ProducedValues(RunGraph graph)
        {
            Dictionary<string, StepIO> produced = new(StringComparer.Ordinal);

            foreach (StepIO output in graph.Stages.SelectMany(stage => stage.Steps).SelectMany(step => step.Outputs))
                produced.TryAdd(output.Key, output);

            return produced;
        }

        /// <summary>
        /// Where a box is kept: a step by its stage and index, a check card by its index among the checks.
        /// </summary>
        /// <remarks>
        /// A check card sits in a step's stage when it follows one of its steps, so the stage cannot tell the two
        /// kinds apart - and a card's id would collide with the step of the same index.
        /// </remarks>
        private static StepKey KeyOf(Row row, StepNode step)
            => new(row.IsAssertions ? RunChecks.StageName : row.StageName, step.StepId);

        /// <summary>
        /// Fixes every x coordinate: the steps, their connectors, and the values beneath them.
        /// </summary>
        /// <remarks>
        /// A value is placed directly under the connector that produces it, and the connectors are
        /// spread evenly along the step's bottom edge. That is what keeps a production pipe a
        /// straight drop instead of a dogleg — and a straight drop cannot cross anything.
        /// </remarks>
        private void PlaceHorizontally()
        {
            double widest = rows.Max(row => RowWidth(row.Steps.Count, measurements.StepWidth, measurements.StepGap));
            double centreX = measurements.Snap(measurements.LeftMargin + (widest / 2));

            foreach (Row row in rows)
            {
                double rowWidth = RowWidth(row.Steps.Count, measurements.StepWidth, measurements.StepGap);
                double x = measurements.Snap(centreX - (rowWidth / 2));

                foreach (StepNode step in row.Steps)
                {
                    StepBox box = new(row, step, x, HeightOf(row, step));
                    steps[KeyOf(row, step)] = box;

                    PlaceConnectors(box);

                    x = measurements.Snap(x + measurements.StepWidth + measurements.StepGap);
                }
            }
        }

        /// <summary>
        /// Places a step's connectors, left to right from a fixed inset.
        /// </summary>
        /// <remarks>
        /// Inputs and outputs share one column pitch, so a connector on the top of a card lines up
        /// with the one below it and a pipe between two cards runs straight down instead of jogging
        /// for no reason. The pitch is the width of a value box, because each output has one hanging
        /// directly beneath it.
        /// </remarks>
        private void PlaceConnectors(StepBox box)
        {
            ImmutableList<StepIO> inputs = Distinct(box.Step.Inputs);
            ImmutableList<StepIO> outputs = Distinct(box.Step.Outputs);

            // Inputs and outputs share one pitch from a fixed inset, so an output connector lines up
            // with the input connector of the step below it and the pipe between them is a straight
            // drop rather than a jog.
            double first = measurements.Snap(box.X + measurements.ConnectorInset + (measurements.ConnectorPitch / 2));

            for (int index = 0; index < inputs.Count; index++)
                box.InputX[inputs[index].Key] = measurements.Snap(first + (index * measurements.ConnectorPitch));

            for (int index = 0; index < outputs.Count; index++)
                box.OutputX[outputs[index].Key] = measurements.Snap(first + (index * measurements.ConnectorPitch));
        }

        private IEnumerable<StepBox> BoxesIn(Row row)
            => row.Steps.Select(step => steps[KeyOf(row, step)]);

        /// <summary>
        /// How tall a step's card is.
        /// </summary>
        /// <remarks>
        /// Per step rather than per board: a step that drew something needs the room to show it, and
        /// one that drew nothing would only be paying for empty space — a board of mostly-blank tall
        /// cards is a board that fits smaller and reads worse. A check card is shorter still: it has
        /// nothing to show but what it checked and whether it held.
        /// </remarks>
        private double HeightOf(Row row, StepNode step)
        {
            if (row.IsAssertions)
                return measurements.AssertionHeight;

            return graph.Widgets.Any(widget => widget.BelongsTo(row.StageName, step.StepId))
                ? measurements.StepHeightWithWidget
                : measurements.StepHeight;
        }

        private void ShiftRight(double distance)
        {
            foreach (StepBox step in steps.Values)
                step.ShiftRight(distance);
        }

        private double RowWidth(int count, double itemWidth, double gap)
            => count <= 0 ? 0 : (count * itemWidth) + ((count - 1) * gap);

        /// <summary>The right edge of the content the pipes have to route around.</summary>
        private double ContentRight() => steps.Values.Max(step => step.Right(measurements));

        /// <summary>The left edge of the content the pipes have to route around.</summary>
        private double ContentLeft() => steps.Values.Min(step => step.X);

        private const double MinimumValueWidth = 60;

    }

    /// <summary>Keeps declaration order while dropping a key declared more than once.</summary>
    private static ImmutableList<StepIO> Distinct(ImmutableList<StepIO> declared)
    {
        HashSet<string> seen = new(StringComparer.Ordinal);
        ImmutableList<StepIO>.Builder distinct = ImmutableList.CreateBuilder<StepIO>();

        foreach (StepIO entry in declared)
        {
            if (!string.IsNullOrWhiteSpace(entry.Key) && seen.Add(entry.Key))
                distinct.Add(entry);
        }

        return distinct.ToImmutable();
    }

    /// <summary>Drops points that repeat the one before them, which would be a zero-length segment.</summary>
    private static ImmutableList<LayoutPoint> Simplify(IReadOnlyList<LayoutPoint> points)
    {
        ImmutableList<LayoutPoint>.Builder simplified = ImmutableList.CreateBuilder<LayoutPoint>();

        foreach (LayoutPoint point in points)
        {
            if (simplified.Count == 0 || simplified[^1] != point)
                simplified.Add(point);
        }

        return simplified.ToImmutable();
    }
}
