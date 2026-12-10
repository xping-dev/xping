// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Findings;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>
/// XP010 (Spec 086): an edit outside test code that makes failing tests stop failing the build. It
/// compares both versions of each changed pipeline file as trees, so reformatting fires nothing.
/// TODO(spec): test config, build files and <c>.xping.yml</c> (Spec 086 §6–§8, phase 2).
/// </summary>
public sealed class PipelineWeakenedRule : IRule
{
    // §5.5: a changed filter may run more tests or fewer.
    private const string UncertainKind = "testFilterChanged";

    /// <inheritdoc />
    public RuleDescriptor Descriptor { get; } = RuleCatalog.Find(RuleIds.PipelineWeakened)!;

    /// <inheritdoc />
    public IReadOnlyList<Finding> Evaluate(RuleContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        cancellationToken.ThrowIfCancellationRequested();

        // §9.1: one finding per kind and anchor line in a file; the line's number isn't part of it.
        return
        [
            .. PipelineSignals.Find(context.ChangedFiles ?? [])
                .GroupBy(s => (s.File, s.Kind, Anchor: TestCommands.Collapse(s.Text)))
                .Select(g => Report(g.Key.File, g.Key.Kind, g.Key.Anchor, g)),
        ];
    }

    private Finding Report(string file, string kind, string anchor, IEnumerable<WeakeningSignal> signals)
    {
        // A stable sort: signals on one line stay in the order they were found.
        WeakeningSignal[] items = [.. signals.OrderBy(s => s.Side == LocationSide.Head ? 0 : 1).ThenBy(s => s.Line)];
        string suffix = items.Length == 1 ? string.Empty : $" (and {(items.Length - 1).ToString(CultureInfo.InvariantCulture)} more)";
        bool uncertain = string.Equals(kind, UncertainKind, StringComparison.Ordinal);

        return new Finding(
            FindingIds.ForFile(Descriptor.Id, file, $"{kind}|{anchor}"),
            Descriptor.Id,
            new FileSubject(file),
            items.Select(Location).Distinct(),
            FindingText.Sentence($"{items[0].Message}{suffix}."),
            items.Select(Item),
            uncertain ? DetectionConfidence.Medium : DetectionConfidence.High,
            uncertain ? PolicyLevel.Info : null);
    }

    private static FindingLocation Location(WeakeningSignal signal) =>
        new(
            signal.Path,
            signal.Side,
            signal.Line is { } line ? new Span { Line = line, Column = 1, EndLine = line + 1, EndColumn = 1 } : null,
            signal.HeadPath);

    private static Evidence Item(WeakeningSignal signal)
    {
        Dictionary<string, EvidenceValue> data = new(StringComparer.Ordinal)
        {
            ["side"] = EvidenceValue.Of(signal.Side == LocationSide.Head ? "head" : "base"),
            ["text"] = EvidenceValue.Of(signal.Text),
        };
        if (signal.Line is { } line)
            data["line"] = EvidenceValue.Of(line);
        foreach ((string key, string value) in signal.Data)
            data[key] = EvidenceValue.Of(value);

        return new Evidence(signal.Kind, EvidenceSource.Diff, data, FindingText.Sentence(signal.Message + "."));
    }
}
