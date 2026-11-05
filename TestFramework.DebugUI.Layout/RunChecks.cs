using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using TestFramework.Core.Debugger;
using TestFramework.DebugUI.State.Board;

namespace TestFramework.DebugUI.Layout;

/// <summary>
/// One check a run made, as the board draws it: a card of its own, under the step it followed or in the assertions
/// stage.
/// </summary>
/// <param name="Kind">What kind of thing was checked.</param>
/// <param name="Target">What was checked: a bare name, or the text of an expression or a set of steps.</param>
/// <param name="Name">The check, as the test wrote it.</param>
/// <param name="Held">Whether it held every time it was made.</param>
/// <param name="Value">The value a step produced that this check is about, which a pipe runs from; null when there is none.</param>
/// <param name="AfterStep">
/// The label of the step the check ran after, for a check registered with <c>AssertAfterStep</c>; null for one made
/// on the finished run.
/// </param>
public sealed record RunCheck(DebugAssertionTargetKind Kind, string Target, string Name, bool Held, string? Value, string? AfterStep = null)
{
    /// <summary>What was checked, as a card names it: a name in quotes, an expression as written.</summary>
    public string Subject => Kind is DebugAssertionTargetKind.Variable or DebugAssertionTargetKind.Artifact or DebugAssertionTargetKind.Step
        ? $"'{Target}'"
        : Target;
}

/// <summary>
/// The checks a run made, as the cards the board draws them on.
/// </summary>
/// <remarks>
/// <para>
/// Every check is a card of its own, so a check on a value a step produced takes that value as its input and a
/// pipe runs to it from the step that made it - the same as a step consuming it. A check on anything else - a
/// step that completed, a set of steps, an expression - is a card with nothing to plug in.
/// </para>
/// <para>
/// Where a card goes follows when the check was made. One made after a step, while the run was still going, sits
/// in a row of its own directly under that step's layer, inside the step's stage - it is part of how the run went.
/// One made on the finished run sits in the assertions stage below everything, as the verdict's evidence.
/// </para>
/// <para>
/// One function for the layout, which places the cards and their pipes, and for the view that draws them.
/// </para>
/// </remarks>
public static class RunChecks
{
    /// <summary>The name the assertions stage is laid out under.</summary>
    /// <remarks>One no stage of a run can have, so it can never be confused with one the run executed.</remarks>
    public const string StageName = "$assertions";

    /// <summary>How many check cards sit side by side before the next ones start a row of their own.</summary>
    public const int PerRow = 3;

    /// <summary>Whether a check is about a value some step produced, and so is piped from it.</summary>
    /// <remarks>
    /// Never a check on a step or on a set of steps: it carries the step's name, and a variable that happened to
    /// share it would be drawn as the thing checked.
    /// </remarks>
    public static bool IsWired(AssertionNode assertion, IReadOnlySet<string> produced)
    {
        ArgumentNullException.ThrowIfNull(assertion);
        ArgumentNullException.ThrowIfNull(produced);

        return assertion.TargetKind is not (DebugAssertionTargetKind.Step or DebugAssertionTargetKind.StepList)
               && produced.Contains(assertion.Target);
    }

    /// <summary>Every check the run made, once each, in the order each was first made.</summary>
    /// <remarks>
    /// A check made more than once - a poll, a loop - is one card, and it held only if it held every time. The
    /// same check after two different steps is two cards: each belongs beside its own step.
    /// </remarks>
    public static ImmutableList<RunCheck> Of(RunGraph graph)
    {
        ArgumentNullException.ThrowIfNull(graph);

        IReadOnlySet<string> produced = graph.Stages
            .SelectMany(stage => stage.Steps)
            .SelectMany(step => step.Outputs)
            .Select(output => output.Key)
            .ToHashSet(StringComparer.Ordinal);

        IReadOnlySet<string> labels = graph.Stages
            .SelectMany(stage => stage.Steps)
            .Select(step => step.Label)
            .Where(label => !string.IsNullOrWhiteSpace(label))
            .Cast<string>()
            .ToHashSet(StringComparer.Ordinal);

        List<RunCheck> checks = [];
        Dictionary<(string?, DebugAssertionTargetKind, string, string), int> seen = [];

        foreach (AssertionNode assertion in graph.Assertions)
        {
            // A check after a step the board does not have - a truncated journal, a step a newer run renamed - is
            // still a check, and the assertions stage is where it can be seen rather than nowhere.
            string? afterStep = assertion.AfterStep is { } label && labels.Contains(label) ? label : null;

            (string?, DebugAssertionTargetKind, string, string) key = (afterStep, assertion.TargetKind, assertion.Target, assertion.AssertionName);

            if (seen.TryGetValue(key, out int at))
            {
                checks[at] = checks[at] with { Held = checks[at].Held && assertion.Succeeded };
                continue;
            }

            seen[key] = checks.Count;
            checks.Add(new RunCheck(
                assertion.TargetKind,
                assertion.Target,
                assertion.AssertionName,
                assertion.Succeeded,
                IsWired(assertion, produced) ? assertion.Target : null,
                afterStep));
        }

        return [.. checks];
    }
}
