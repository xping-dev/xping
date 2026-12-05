// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Json;

namespace Xping.Reporters.Sarif;

/// <summary>
/// Writes a <see cref="CheckResult"/> as one SARIF 2.1.0 log for code-scanning UIs (Spec 037
/// §4–§9). Built from the result and the rule catalog only: the same result gives the same bytes.
/// </summary>
public static class SarifLog
{
    /// <summary>The log's <c>$schema</c>.</summary>
    public const string SchemaUri = "https://json.schemastore.org/sarif-2.1.0.json";

    /// <summary>The driver's <c>informationUri</c>: the repository.</summary>
    public const string InformationUri = "https://github.com/xping-dev/xping";

    private const string BaseId = "SRCROOT";

    /// <summary>
    /// Writes the log of <paramref name="result"/>: UTF-8 without BOM, two-space indent, <c>\n</c>
    /// line ends and a final <c>\n</c>. An error result gets no <c>results</c> (§8).
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="stream">Where to write it. Left open.</param>
    public static void Write(CheckResult result, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(stream);

        // A finding without a location is left out: GitHub doesn't show it and GitLab drops it (§6.4).
        ReportedFinding[] located =
            [.. result.Findings.Concat(result.Suppressed).Where(finding => finding.Locations.Count > 0)];
        bool error = result.Outcome == CheckOutcome.Error;
        Rules rules = Rules.For(located);

        WriteLog(stream, result.Producer, rules, writer =>
        {
            writer.WriteStartArray("invocations");
            writer.WriteStartObject();
            writer.WriteBoolean("executionSuccessful", !error);
            WriteNotifications(writer, result.Diagnostics);
            writer.WriteEndObject();
            writer.WriteEndArray();
        }, error ? null : writer =>
        {
            foreach (ReportedFinding finding in located)
                WriteResult(writer, finding, rules);
        });
    }

    /// <summary>
    /// Writes the default branch's baseline (§10): the same log with <c>results: []</c> and no
    /// notifications, so a PR's analysis has an empty one to compare with.
    /// </summary>
    /// <param name="producer">The tool, as <c>check</c> would name it.</param>
    /// <param name="stream">Where to write it. Left open.</param>
    public static void WriteEmpty(ProducerInfo producer, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(producer);
        ArgumentNullException.ThrowIfNull(stream);

        WriteLog(stream, producer, Rules.For([]), writer =>
        {
            writer.WriteStartArray("invocations");
            writer.WriteStartObject();
            writer.WriteBoolean("executionSuccessful", true);
            writer.WriteEndObject();
            writer.WriteEndArray();
        }, _ => { });
    }

    private static void WriteLog(
        Stream stream, ProducerInfo producer, Rules rules, Action<Utf8JsonWriter> invocations, Action<Utf8JsonWriter>? results)
    {
        using (var writer = new Utf8JsonWriter(stream, LogSafeJson.Options))
        {
            writer.WriteStartObject();
            String(writer, "$schema", SchemaUri);
            String(writer, "version", "2.1.0");
            writer.WriteStartArray("runs");
            writer.WriteStartObject();

            writer.WriteStartObject("tool");
            writer.WriteStartObject("driver");
            String(writer, "name", producer.Name);
            String(writer, "organization", "Xping");
            String(writer, "semanticVersion", producer.Version);
            String(writer, "informationUri", InformationUri);
            writer.WriteStartArray("rules");
            foreach (Rule rule in rules.All)
                WriteRule(writer, rule);
            writer.WriteEndArray();
            writer.WriteEndObject();
            writer.WriteEndObject();

            invocations(writer);

            // No uri: the runner's path must never be written (Spec 007 §2).
            writer.WriteStartObject("originalUriBaseIds");
            writer.WriteStartObject(BaseId);
            Message(writer, "description", "The repository root.");
            writer.WriteEndObject();
            writer.WriteEndObject();
            String(writer, "columnKind", "utf16CodeUnits");

            // Absent, not empty, when the check couldn't tell: an empty array would close every
            // open alert (§8).
            if (results is not null)
            {
                writer.WriteStartArray("results");
                results(writer);
                writer.WriteEndArray();
            }

            writer.WriteEndObject();
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        stream.WriteByte((byte)'\n');
    }

    private static void WriteRule(Utf8JsonWriter writer, Rule rule)
    {
        writer.WriteStartObject();
        String(writer, "id", rule.Id);
        String(writer, "name", rule.Name);
        Message(writer, "shortDescription", rule.ShortDescription);
        Message(writer, "fullDescription", rule.FullDescription);
        writer.WriteStartObject("help");
        String(writer, "text", rule.HelpText);
        if (rule.HelpMarkdown is { } markdown)
            String(writer, "markdown", markdown);
        writer.WriteEndObject();
        if (rule.HelpUri is { } helpUri)
            String(writer, "helpUri", helpUri);

        if (rule.Descriptor is { } descriptor)
        {
            writer.WriteStartObject("defaultConfiguration");
            String(writer, "level", Level(descriptor.DefaultLevel));
            writer.WriteEndObject();
            writer.WriteStartObject("properties");
            writer.WriteStartArray("tags");
            LogSafeJson.StringValue(writer, Camel(descriptor.Category), inArray: true);
            writer.WriteEndArray();
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WriteResult(Utf8JsonWriter writer, ReportedFinding finding, Rules rules)
    {
        writer.WriteStartObject();
        String(writer, "ruleId", finding.RuleId);
        writer.WriteNumber("ruleIndex", rules.IndexOf(finding.RuleId));

        // A suppressed finding must never fail a code-scanning check (Spec 007 §6).
        String(writer, "level", finding.Suppression is null ? Level(finding.Level) : "note");

        writer.WriteStartObject("message");
        String(writer, "text", SarifText.Plain(finding.Message));
        String(writer, "markdown", MessageMarkdown(finding));
        writer.WriteEndObject();

        writer.WriteStartArray("locations");
        WriteLocation(writer, finding.Locations[0], id: null);
        writer.WriteEndArray();

        if (finding.Locations.Count > 1)
        {
            writer.WriteStartArray("relatedLocations");
            for (int i = 1; i < finding.Locations.Count; i++)
                WriteLocation(writer, finding.Locations[i], id: i);
            writer.WriteEndArray();
        }

        // The finding ID survives line moves and keeps apart findings that share a line (§6.1).
        writer.WriteStartObject("partialFingerprints");
        String(writer, "primaryLocationLineHash", finding.Id);
        String(writer, "xpingFindingId/v1", finding.Id);
        writer.WriteEndObject();

        if (finding.Suppression is { } suppression)
            WriteSuppression(writer, suppression);
        writer.WriteEndObject();
    }

    private static string MessageMarkdown(ReportedFinding finding)
    {
        StringBuilder markdown = new(SarifText.Markdown(finding.Message));
        bool first = true;
        foreach (ReportedEvidence evidence in finding.Evidence)
        {
            if (evidence.Text.Length == 0)
                continue;
            markdown.Append(first ? "\n\n" : "\n").Append("- ").Append(SarifText.Markdown(evidence.Text));
            first = false;
        }

        return markdown.ToString();
    }

    // The primary location (id null) is one line, so a PR annotation can show (§6.3.1); a related
    // location keeps its span.
    private static void WriteLocation(Utf8JsonWriter writer, FindingLocation location, int? id)
    {
        writer.WriteStartObject();
        if (id is { } number)
            writer.WriteNumber("id", number);

        // A base line number means nothing in head's file: line 1 of the file as head names it (§6.3).
        bool onBase = location.Side == LocationSide.Base;
        writer.WriteStartObject("physicalLocation");
        ArtifactLocation(writer, onBase ? location.HeadPath ?? location.Path : location.Path);
        writer.WriteStartObject("region");
        if (onBase || location.Span is not { } span)
            writer.WriteNumber("startLine", 1);
        else if (id is null)
            PrimaryRegion(writer, span);
        else
            RelatedRegion(writer, span);
        writer.WriteEndObject();
        writer.WriteEndObject();

        if (onBase && location.Span is { } baseSpan)
            Message(writer, "message", "On base at line " + Number(baseSpan.Line) + ".");
        writer.WriteEndObject();
    }

    private static void PrimaryRegion(Utf8JsonWriter writer, Span span)
    {
        writer.WriteNumber("startLine", span.Line);
        writer.WriteNumber("startColumn", span.Column);
    }

    private static void RelatedRegion(Utf8JsonWriter writer, Span span)
    {
        writer.WriteNumber("startLine", span.Line);
        writer.WriteNumber("startColumn", span.Column);

        // An end at column 1 of a later line is a whole line (FindingLocation.FromSession): SARIF's
        // "to the end of the line before", so GitHub doesn't count the next line as part of it.
        if (span.EndColumn == 1 && span.EndLine > span.Line)
        {
            writer.WriteNumber("endLine", span.EndLine - 1);
            return;
        }

        writer.WriteNumber("endLine", span.EndLine);
        writer.WriteNumber("endColumn", span.EndColumn);
    }

    private static void WriteSuppression(Utf8JsonWriter writer, ReportedSuppression suppression)
    {
        writer.WriteStartArray("suppressions");
        writer.WriteStartObject();
        String(writer, "kind", suppression.Source == SuppressionSource.Inline ? "inSource" : "external");

        // A suppression the change adds is how an agent would silence Xping: not settled until it
        // is on the default branch, and GitLab keeps showing the result meanwhile (§6.5).
        String(writer, "status", suppression.AddedInChange == true ? "underReview" : "accepted");
        String(writer, "justification", SarifText.Clean(suppression.Reason));

        writer.WriteStartObject("location");
        writer.WriteStartObject("physicalLocation");
        ArtifactLocation(writer, suppression.File);
        if (suppression.Line >= 1)
        {
            writer.WriteStartObject("region");
            writer.WriteNumber("startLine", suppression.Line);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndObject();
        writer.WriteEndArray();
    }

    private static void WriteNotifications(Utf8JsonWriter writer, IReadOnlyList<Diagnostic> diagnostics)
    {
        if (diagnostics.Count == 0)
            return;

        // No descriptor and no location: a diagnostic's file isn't always a repo path (XPD012's
        // <sha>:.xping.yml), so file, line and column go in the text (§8).
        writer.WriteStartArray("toolExecutionNotifications");
        foreach (Diagnostic diagnostic in diagnostics.Order(DiagnosticOrder.Comparer))
        {
            writer.WriteStartObject();
            String(writer, "level", diagnostic.Severity switch
            {
                DiagnosticSeverity.Error => "error",
                DiagnosticSeverity.Warning => "warning",
                _ => "note",
            });
            Message(writer, "message", SarifText.Plain(diagnostic.Code + " " + NotificationText(diagnostic)));
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
    }

    // Spec 034 §6.5's file form, leaving out the parts a diagnostic doesn't have.
    private static string NotificationText(Diagnostic diagnostic)
    {
        if (diagnostic.File is null)
            return diagnostic.Message;

        string location = diagnostic.File;
        if (diagnostic.Line is { } line)
        {
            location += ":" + Number(line);
            if (diagnostic.Column is { } column)
                location += ":" + Number(column);
        }

        return location + ": " + diagnostic.Message;
    }

    private static void ArtifactLocation(Utf8JsonWriter writer, string path)
    {
        writer.WriteStartObject("artifactLocation");
        String(writer, "uri", SarifUris.Encode(path));
        String(writer, "uriBaseId", BaseId);
        writer.WriteEndObject();
    }

    private static void Message(Utf8JsonWriter writer, string name, string text)
    {
        writer.WriteStartObject(name);
        String(writer, "text", text);
        writer.WriteEndObject();
    }

    private static void String(Utf8JsonWriter writer, string name, string value) =>
        LogSafeJson.String(writer, name, value);

    private static string Level(PolicyLevel level) => level switch
    {
        PolicyLevel.Block => "error",
        PolicyLevel.Warn => "warning",
        _ => "note",
    };

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    // The value Spec 007 writes for a category: the member name with its first letter lowered.
    private static string Camel(RuleCategory category)
    {
        string name = category.ToString();
        return string.Concat(char.ToLowerInvariant(name[0]).ToString(), name.AsSpan(1));
    }

    /// <summary>A rule as the log describes it: a catalog descriptor or an unknown rule.</summary>
    private sealed record Rule(
        string Id,
        string Name,
        string ShortDescription,
        string FullDescription,
        string HelpText,
        string? HelpMarkdown,
        string? HelpUri,
        RuleDescriptor? Descriptor)
    {
        public static Rule From(RuleDescriptor descriptor)
        {
            string suppress = SuppressionSentence(descriptor.Id, descriptor.InlineSuppressible, descriptor.SuggestedSuppressionKey);
            string markdown =
                "## Why it matters\n\n" + RuleGuides.Section(descriptor.Id, RuleGuideSection.WhyItMatters)
                + "\n\n## How to fix\n\n" + RuleGuides.Section(descriptor.Id, RuleGuideSection.HowToFix)
                + "\n\n" + suppress;
            return new Rule(
                descriptor.Id,
                descriptor.Slug,
                descriptor.Title,
                descriptor.Summary,
                descriptor.Summary + " " + suppress,
                markdown,
                RuleCatalog.HelpUri(descriptor).AbsoluteUri,
                descriptor);
        }

        // Can't come from check (CheckResults.Build throws), but the writer never throws on one (§5.1).
        public static Rule Unknown(ReportedFinding finding)
        {
            string title = SarifText.Plain(finding.Title);
            return new Rule(
                finding.RuleId,
                SarifText.Clean(finding.Slug),
                title,
                title,
                SuppressionSentence(SarifText.Plain(finding.RuleId), inline: true, SuppressionTargetKind.Test),
                HelpMarkdown: null,
                HelpUri: null,
                Descriptor: null);
        }

        // The inline form names a test that exists and the path form a file, so it holds for a
        // deleted test and a snapshot file too (Spec 019 §6.1). Where no comment can reach the
        // rule, the inline form would only give XPD032.
        private static string SuppressionSentence(string ruleId, bool inline, SuppressionTargetKind key) => inline
            ? $"Suppress with an `xping:ignore {ruleId}: <reason>` comment on the test while it exists, or a `suppressions` entry in .xping.yml (`test` for a test, `path` for a file)."
            : $"Suppress with a `suppressions` entry in .xping.yml (`{(key == SuppressionTargetKind.Path ? "path" : "test")}`).";
    }

    /// <summary>The catalog in ID order, then unknown rules in first-seen order.</summary>
    private sealed class Rules
    {
        private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

        private Rules(List<Rule> all)
        {
            All = all;
            for (int i = 0; i < all.Count; i++)
                _index.TryAdd(all[i].Id, i);
        }

        public IReadOnlyList<Rule> All { get; }

        public static Rules For(IEnumerable<ReportedFinding> findings)
        {
            List<Rule> all = [.. RuleCatalog.All.Select(Rule.From)];
            HashSet<string> seen = new(all.Select(rule => rule.Id), StringComparer.Ordinal);
            foreach (ReportedFinding finding in findings)
            {
                if (seen.Add(finding.RuleId))
                    all.Add(Rule.Unknown(finding));
            }

            return new Rules(all);
        }

        public int IndexOf(string ruleId) => _index[ruleId];
    }
}
