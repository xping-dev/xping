// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Json;

/// <summary>
/// Writes a <see cref="CheckResult"/> as <c>schema/check-result.schema.json</c> describes it
/// (Spec 007 §8). Hand-written: fixed property order, no reflection, the same bytes on every OS.
/// </summary>
public static class CheckResultJson
{
    /// <summary>The <see cref="ProducerInfo.Version"/> <see cref="ForComparison"/> sets.</summary>
    public const string ComparisonVersion = "0.0.0";

    private static readonly JavaScriptEncoder Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    private static readonly JsonWriterOptions Options = new()
    {
        Indented = true,
        IndentCharacter = ' ',
        IndentSize = 2,

        // Not Environment.NewLine: the same result must give the same bytes on every OS.
        NewLine = "\n",
        Encoder = Encoder,
    };

    /// <summary>
    /// Writes <paramref name="result"/> to <paramref name="stream"/>: UTF-8 without BOM, two-space
    /// indent, <c>\n</c> line ends and a final <c>\n</c>.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <param name="stream">Where to write it. Left open.</param>
    /// <exception cref="ArgumentException">A value the schema can't hold, such as a finding at <c>off</c>.</exception>
    public static void Write(CheckResult result, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(stream);

        using (var writer = new Utf8JsonWriter(stream, Options))
            WriteResult(writer, result);

        stream.WriteByte((byte)'\n');
    }

    /// <summary>
    /// <paramref name="result"/> without what differs between two runs over the same inputs: no
    /// <c>timing</c>, and <c>producer.version</c> set to <see cref="ComparisonVersion"/>. End-to-end
    /// goldens (Spec 038) compare these, so they survive a new commit.
    /// </summary>
    /// <param name="result">The result.</param>
    /// <returns>The comparable result.</returns>
    public static CheckResult ForComparison(CheckResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result with
        {
            Producer = result.Producer with { Version = ComparisonVersion },
            Timing = null,
        };
    }

    private static void WriteResult(Utf8JsonWriter writer, CheckResult result)
    {
        writer.WriteStartObject();
        String(writer, "schemaVersion", result.SchemaVersion);

        writer.WriteStartObject("producer");
        String(writer, "name", result.Producer.Name);
        String(writer, "version", result.Producer.Version);
        writer.WriteEndObject();

        if (result.Mode is { } mode)
            String(writer, "mode", Name(mode));
        String(writer, "outcome", Name(result.Outcome));
        writer.WriteNumber("exitCode", result.ExitCode);
        WriteInputs(writer, result.Inputs);
        if (result.Policy is { } policy)
            WritePolicy(writer, policy);

        writer.WriteStartArray("findings");
        foreach (ReportedFinding finding in result.Findings)
            WriteFinding(writer, finding, suppressed: false);
        writer.WriteEndArray();

        writer.WriteStartArray("suppressed");
        foreach (ReportedFinding finding in result.Suppressed)
            WriteFinding(writer, finding, suppressed: true);
        writer.WriteEndArray();

        writer.WriteStartArray("diagnostics");
        foreach (Diagnostic diagnostic in result.Diagnostics.Order(DiagnosticOrder.Comparer))
            WriteDiagnostic(writer, diagnostic);
        writer.WriteEndArray();

        if (result.Timing is { } timing)
            WriteTiming(writer, timing);
        writer.WriteEndObject();
    }

    private static void WriteInputs(Utf8JsonWriter writer, CheckInputs inputs)
    {
        writer.WriteStartObject("inputs");
        if (inputs.Provider is { } provider)
            String(writer, "provider", Name(provider));
        OptionalString(writer, "repository", inputs.Repository);
        if (inputs.Event is { } runEvent)
            String(writer, "event", Name(runEvent));

        if (inputs.Run is { } run)
        {
            writer.WriteStartObject("run");
            String(writer, "id", run.Id);
            OptionalNumber(writer, "attempt", run.Attempt);
            writer.WriteEndObject();
        }

        if (inputs.PullRequest is { } pullRequest)
        {
            writer.WriteStartObject("pullRequest");
            writer.WriteNumber("number", pullRequest.Number);
            OptionalString(writer, "baseBranch", pullRequest.BaseBranch);
            OptionalString(writer, "headBranch", pullRequest.HeadBranch);
            writer.WriteEndObject();
        }

        if (inputs.Base is { } baseInput)
        {
            writer.WriteStartObject("base");
            String(writer, "sha", baseInput.Sha);
            OptionalString(writer, "ref", baseInput.Ref);
            if (baseInput.FetchedAt is { } fetchedAt)
                String(writer, "fetchedAt", Timestamp(fetchedAt, "yyyy-MM-dd'T'HH:mm:ss'Z'"));
            writer.WriteEndObject();
        }

        if (inputs.Head is { } head)
        {
            writer.WriteStartObject("head");
            String(writer, "sha", head.Sha);
            OptionalString(writer, "ref", head.Ref);
            if (head.WorkingTree)
                writer.WriteBoolean("workingTree", true);
            writer.WriteEndObject();
        }

        if (inputs.Changes is { } changes)
        {
            writer.WriteStartObject("changes");
            writer.WriteNumber("files", changes.Files);
            writer.WriteNumber("testFiles", changes.TestFiles);
            writer.WriteEndObject();
        }

        writer.WriteStartArray("results");
        foreach (ResultFileInput file in inputs.Results.OrderBy(file => file.Path, StringComparer.Ordinal))
        {
            writer.WriteStartObject();
            String(writer, "path", file.Path);
            String(writer, "format", file.Format);
            if (file.State is { } state)
                String(writer, "state", Name(state));
            OptionalNumber(writer, "sessions", file.Sessions);
            OptionalNumber(writer, "executions", file.Executions);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();

        if (inputs.History is { } history)
        {
            writer.WriteStartObject("history");
            if (history.State is { } historyState)
                String(writer, "state", Name(historyState));
            OptionalString(writer, "ref", history.Ref);
            OptionalNumber(writer, "runs", history.Runs);
            writer.WriteEndObject();
        }

        writer.WriteEndObject();
    }

    private static void WritePolicy(Utf8JsonWriter writer, PolicySummary policy)
    {
        writer.WriteStartObject("policy");
        if (policy.Authorship is { } authorship)
            String(writer, "authorship", Name(authorship));
        if (policy.Applied is { } applied)
            String(writer, "applied", Name(applied));
        writer.WriteStartArray("signals");
        foreach (PolicySignal signal in policy.Signals)
        {
            writer.WriteStartObject();
            String(writer, "kind", signal.Kind);
            String(writer, "text", signal.Text);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void WriteFinding(Utf8JsonWriter writer, ReportedFinding finding, bool suppressed)
    {
        if (suppressed != finding.Suppression is not null)
        {
            throw new ArgumentException(suppressed
                ? $"Suppressed finding {finding.Id} has no suppression."
                : $"Finding {finding.Id} is suppressed but is in findings.");
        }

        writer.WriteStartObject();
        String(writer, "id", finding.Id);
        String(writer, "ruleId", finding.RuleId);
        String(writer, "slug", finding.Slug);
        String(writer, "title", finding.Title);
        if (finding.Category is { } category)
            String(writer, "category", Name(category));
        String(writer, "level", Level(finding.Level));
        String(writer, "message", finding.Message);
        if (finding.Subject is { } subject)
            WriteSubject(writer, subject);

        writer.WriteStartArray("locations");
        foreach (FindingLocation location in finding.Locations)
            WriteLocation(writer, location);
        writer.WriteEndArray();

        writer.WriteStartArray("evidence");
        foreach (ReportedEvidence evidence in finding.Evidence)
            WriteEvidence(writer, evidence);
        writer.WriteEndArray();

        if (finding.Confidence is { } confidence)
            String(writer, "confidence", Name(confidence));
        if (finding.Ceiling is { } ceiling)
            String(writer, "ceiling", Ceiling(ceiling));

        if (finding.HistoryConfidence is { } history)
        {
            writer.WriteStartObject("historyConfidence");
            String(writer, "level", Name(history.Level));
            writer.WriteNumber("runs", history.Runs);
            writer.WriteEndObject();
        }

        OptionalString(writer, "discriminator", finding.Discriminator);
        if (finding.Suppression is { } suppression)
            WriteSuppression(writer, suppression);
        writer.WriteEndObject();
    }

    private static void WriteSubject(Utf8JsonWriter writer, ReportedSubject subject)
    {
        writer.WriteStartObject("subject");
        switch (subject)
        {
            case ReportedTestSubject test:
                String(writer, "kind", "test");
                String(writer, "key", test.Key);
                String(writer, "origin", Name(test.Origin));
                String(writer, "name", test.Name);
                OptionalString(writer, "fingerprint", test.Fingerprint);
                OptionalString(writer, "caseId", test.CaseId);
                OptionalString(writer, "previousName", test.PreviousName);
                break;
            case ReportedFileSubject file:
                String(writer, "kind", "file");
                String(writer, "path", file.Path);
                break;
            default:
                throw new ArgumentException($"Unknown subject type {subject.GetType().Name}.", nameof(subject));
        }

        writer.WriteEndObject();
    }

    private static void WriteLocation(Utf8JsonWriter writer, FindingLocation location)
    {
        writer.WriteStartObject();
        String(writer, "path", location.Path);
        String(writer, "side", Name(location.Side));
        if (location.Span is { } span)
            WriteSpan(writer, span);
        OptionalString(writer, "headPath", location.HeadPath);
        writer.WriteEndObject();
    }

    private static void WriteSpan(Utf8JsonWriter writer, Span span)
    {
        writer.WriteStartObject("span");
        writer.WriteNumber("line", span.Line);
        writer.WriteNumber("column", span.Column);
        writer.WriteNumber("endLine", span.EndLine);
        writer.WriteNumber("endColumn", span.EndColumn);
        writer.WriteEndObject();
    }

    private static void WriteEvidence(Utf8JsonWriter writer, ReportedEvidence evidence)
    {
        writer.WriteStartObject();
        String(writer, "kind", evidence.Kind);
        if (evidence.Source is { } source)
            String(writer, "source", Name(source));

        writer.WriteStartObject("data");
        foreach (KeyValuePair<string, EvidenceValue> entry in evidence.Data.OrderBy(entry => entry.Key, StringComparer.Ordinal))
        {
            writer.WritePropertyName(entry.Key);
            WriteValue(writer, entry.Value);
        }

        writer.WriteEndObject();
        String(writer, "text", evidence.Text);
        writer.WriteEndObject();
    }

    private static void WriteValue(Utf8JsonWriter writer, EvidenceValue value, bool inArray = false)
    {
        switch (value.Kind)
        {
            case EvidenceValueKind.Text:
                StringValue(writer, value.TextValue, inArray);
                break;
            case EvidenceValueKind.WholeNumber:
                writer.WriteNumberValue(value.WholeNumberValue);
                break;
            case EvidenceValueKind.Number:
                Raw(writer, Double(value.NumberValue), inArray);
                break;
            case EvidenceValueKind.Boolean:
                writer.WriteBooleanValue(value.BooleanValue);
                break;
            default:
                writer.WriteStartArray();
                foreach (EvidenceValue item in value.Items)
                    WriteValue(writer, item, inArray: true);
                writer.WriteEndArray();
                break;
        }
    }

    private static void WriteSuppression(Utf8JsonWriter writer, ReportedSuppression suppression)
    {
        writer.WriteStartObject("suppression");
        if (suppression.Source is { } source)
            String(writer, "source", Name(source));
        writer.WriteStartArray("rules");
        foreach (string rule in suppression.Rules)
            StringValue(writer, rule, inArray: true);
        writer.WriteEndArray();
        String(writer, "reason", suppression.Reason);
        String(writer, "file", suppression.File);
        writer.WriteNumber("line", suppression.Line);
        OptionalString(writer, "test", suppression.Test);
        OptionalString(writer, "path", suppression.Path);
        if (suppression.AddedInChange is { } added)
            writer.WriteBoolean("addedInChange", added);
        writer.WriteEndObject();
    }

    private static void WriteDiagnostic(Utf8JsonWriter writer, Diagnostic diagnostic)
    {
        writer.WriteStartObject();
        String(writer, "code", diagnostic.Code);
        String(writer, "severity", Name(diagnostic.Severity));
        String(writer, "message", diagnostic.Message);
        OptionalString(writer, "file", diagnostic.File);
        OptionalNumber(writer, "line", diagnostic.Line);
        OptionalNumber(writer, "column", diagnostic.Column);
        writer.WriteEndObject();
    }

    private static void WriteTiming(Utf8JsonWriter writer, CheckTiming timing)
    {
        writer.WriteStartObject("timing");
        String(writer, "startedAt", Timestamp(timing.StartedAt, "yyyy-MM-dd'T'HH:mm:ss.fff'Z'"));
        writer.WriteNumber("durationMs", timing.DurationMs);
        writer.WriteStartArray("stages");
        foreach (StageTiming stage in timing.Stages)
        {
            writer.WriteStartObject();
            String(writer, "name", stage.Name);
            writer.WriteNumber("durationMs", stage.DurationMs);
            writer.WriteEndObject();
        }

        writer.WriteEndArray();
        writer.WriteEndObject();
    }

    private static void String(Utf8JsonWriter writer, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value, name);
        writer.WritePropertyName(name);
        StringValue(writer, value);
    }

    private static void OptionalString(Utf8JsonWriter writer, string name, string? value)
    {
        if (value is not null)
            String(writer, name, value);
    }

    private static void OptionalNumber(Utf8JsonWriter writer, string name, int? value)
    {
        if (value is { } number)
            writer.WriteNumber(name, number);
    }

    // An Azure DevOps agent runs any line holding "##vso[" or "##[" as a log command (Spec 036 §8),
    // so every '#' in a run of two or more is escaped. The encoder decides per character and can't
    // do that, so such a string is escaped here and written raw; the value reads back the same.
    private static void StringValue(Utf8JsonWriter writer, string value, bool inArray = false)
    {
        if (!value.Contains("##", StringComparison.Ordinal))
        {
            writer.WriteStringValue(value);
            return;
        }

        // The encoder never escapes '#' and no escape sequence contains one, so the runs of '#' in
        // the encoded text are exactly the runs in the value.
        string encoded = JsonEncodedText.Encode(value, Encoder).Value;
        var builder = new System.Text.StringBuilder(encoded.Length + 16).Append('"');
        for (int i = 0; i < encoded.Length; i++)
        {
            bool inRun = encoded[i] == '#'
                && ((i > 0 && encoded[i - 1] == '#') || (i + 1 < encoded.Length && encoded[i + 1] == '#'));
            if (inRun)
                builder.Append("\\u0023");
            else
                builder.Append(encoded[i]);
        }

        Raw(writer, builder.Append('"').ToString(), inArray);
    }

    // Utf8JsonWriter writes the comma before a raw array item but not the line break and indent
    // it writes before every other item, so they are added here (whitespace before a JSON value is
    // valid, and the writer's validation accepts it).
    private static void Raw(Utf8JsonWriter writer, string json, bool inArray)
    {
        if (inArray)
            json = "\n" + new string(' ', writer.CurrentDepth * Options.IndentSize) + json;
        writer.WriteRawValue(json);
    }

    // The shortest round-trip form, with ".0" added when it has neither a fraction nor an exponent,
    // so a reader can tell a double from an integer (§4.2).
    private static string Double(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return text.AsSpan().IndexOfAny('.', 'e', 'E') >= 0 ? text : text + ".0";
    }

    private static string Timestamp(DateTimeOffset value, string format) =>
        value.UtcDateTime.ToString(format, CultureInfo.InvariantCulture);

    private static string Level(PolicyLevel level) => level switch
    {
        PolicyLevel.Info or PolicyLevel.Warn or PolicyLevel.Block => Name(level),
        _ => throw new ArgumentException($"A reported finding is at info, warn or block, not {level}.", nameof(level)),
    };

    private static string Ceiling(PolicyLevel level) => level switch
    {
        PolicyLevel.Info or PolicyLevel.Warn => Name(level),
        _ => throw new ArgumentException($"A ceiling is info or warn, not {level}.", nameof(level)),
    };

    private static string Name(CheckMode value) => Camel(value);

    private static string Name(CheckOutcome value) => Camel(value);

    private static string Name(CiProvider value) => Camel(value);

    private static string Name(RunEvent value) => Camel(value);

    private static string Name(ResultFileState value) => Camel(value);

    private static string Name(HistoryState value) => Camel(value);

    private static string Name(Authorship value) => Camel(value);

    private static string Name(AppliedPolicy value) => Camel(value);

    private static string Name(RuleCategory value) => Camel(value);

    private static string Name(PolicyLevel value) => Camel(value);

    private static string Name(SubjectOrigin value) => Camel(value);

    private static string Name(LocationSide value) => Camel(value);

    private static string Name(EvidenceSource value) => Camel(value);

    private static string Name(DetectionConfidence value) => Camel(value);

    private static string Name(HistoryConfidenceLevel value) => Camel(value);

    private static string Name(SuppressionSource value) => Camel(value);

    private static string Name(DiagnosticSeverity value) => Camel(value);

    // The member name with its first letter lowered: every value written is a single camelCase
    // word or a PascalCase compound (GitHub → gitHub, PullRequest → pullRequest).
    private static string Camel<TEnum>(TEnum value)
        where TEnum : struct, Enum
    {
        if (!Enum.IsDefined(value))
            throw new ArgumentException($"{value} is not a {typeof(TEnum).Name}.", nameof(value));
        string name = value.ToString();
        return string.Concat(char.ToLowerInvariant(name[0]).ToString(), name.AsSpan(1));
    }
}
