// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Session.Models.Runs;
using RunInput = Xping.Core.Results.RunInput;

namespace Xping.Reporters.Json;

/// <summary>
/// Reads a check result file (Spec 007 §9), as <c>xping comment --from</c> does. The file is
/// treated as hostile: it is not validated against the schema (a later minor would fail it) but
/// read value by value within fixed limits. Unknown properties are ignored; unknown values of
/// closed sets read the cautious way; a part that can't be used is dropped with <c>XPD016</c>.
/// Every value is checked before a constructor that would refuse it is called, so whatever the
/// input, <see cref="Read"/> returns a result or <c>XPD015</c>, never an exception.
/// </summary>
public static partial class CheckResultReader
{
    private const char Ellipsis = '…';

    private static readonly string[] FetchedAtFormats = ["yyyy-MM-dd'T'HH:mm:ss'Z'", "yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'"];

    private static readonly string[] StartedAtFormats = ["yyyy-MM-dd'T'HH:mm:ss.FFFFFFF'Z'", "yyyy-MM-dd'T'HH:mm:ss'Z'"];

    /// <summary>Reads a check result from <paramref name="stream"/>.</summary>
    /// <param name="stream">The file's bytes. Read to its end or one byte past the size limit; left open.</param>
    /// <param name="options">The limits; <see cref="CheckResultReadOptions.Default"/> when null.</param>
    /// <returns>
    /// The result, or null with an <c>XPD015</c> diagnostic when the file can't be read; and the
    /// diagnostics about the file itself (not those it holds, which are in the result).
    /// </returns>
    public static (CheckResult? Result, IReadOnlyList<Diagnostic> Diagnostics) Read(
        Stream stream, CheckResultReadOptions? options = null)
    {
        ArgumentNullException.ThrowIfNull(stream);
        options ??= CheckResultReadOptions.Default;

        byte[]? bytes = ReadCapped(stream, options.MaxBytes);
        if (bytes is null)
            return Unreadable($"The check result is larger than {options.MaxBytes.ToString(CultureInfo.InvariantCulture)} bytes.");

        ReadOnlyMemory<byte> json = bytes;
        if (json.Span.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            json = json[3..];

        // Checked up front: the JSON reader only checks the UTF-8 of a string when it is read.
        if (!System.Text.Unicode.Utf8.IsValid(json.Span))
            return Unreadable("The check result is not valid UTF-8.");

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, new JsonDocumentOptions { MaxDepth = CheckResultReadOptions.MaxDepth });
        }
        catch (JsonException exception)
        {
            return Unreadable($"The check result is not valid JSON or is nested deeper than {CheckResultReadOptions.MaxDepth.ToString(CultureInfo.InvariantCulture)} levels: {exception.Message}");
        }

        using (document)
        {
            JsonElement root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return Unreadable("The check result is not a JSON object.");

            string? version = String(root, "schemaVersion");
            if (version is null)
                return Unreadable($"The check result has no schemaVersion; this Xping reads {Major()}.");

            Match match = VersionPattern().Match(version);
            if (!match.Success || match.Groups["major"].Value.TrimStart('0') != CheckResultSchema.CurrentMajor.ToString(CultureInfo.InvariantCulture))
                return Unreadable($"The check result is version '{Cut(version, 32)}'; this Xping reads {Major()}.");

            var reader = new Reader();
            CheckResult result = reader.ReadResult(root, version);
            return (result, reader.Diagnostics);
        }
    }

    private static string Major() =>
        $"{CheckResultSchema.CurrentMajor.ToString(CultureInfo.InvariantCulture)}.x (writes {CheckResultSchema.Current})";

    private static (CheckResult?, IReadOnlyList<Diagnostic>) Unreadable(string message) =>
        (null, [DiagnosticCodes.Create(DiagnosticCodes.CheckResultUnreadable, message)]);

    // One byte past the limit is enough to know the file is too large; nothing more is read.
    private static byte[]? ReadCapped(Stream stream, long maxBytes)
    {
        using var buffer = new MemoryStream();
        byte[] chunk = new byte[81920];
        while (true)
        {
            int read = stream.Read(chunk, 0, chunk.Length);
            if (read == 0)
                return buffer.ToArray();
            buffer.Write(chunk, 0, read);
            if (buffer.Length > maxBytes)
                return null;
        }
    }

    // A string as read: null when absent or not a string, cut to the length limit otherwise.
    private static string? String(JsonElement obj, string name) =>
        TryGet(obj, name, out JsonElement value) ? String(value) : null;

    private static string? String(JsonElement value)
    {
        if (value.ValueKind != JsonValueKind.String)
            return null;
        try
        {
            return Cut(value.GetString()!, CheckResultReadOptions.MaxStringLength);
        }
        catch (InvalidOperationException)
        {
            // An escaped lone surrogate ("\ud800") is valid JSON but not a valid string.
            return null;
        }
    }

    // JsonElement.TryGetProperty unescapes every escaped key it passes, and throws on one with
    // a lone surrogate ("\ud800"). Such a key never names a property the reader knows, so the
    // fallback skips it and reads the object as if it weren't there. The last match wins, as in
    // TryGetProperty.
    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        try
        {
            return obj.TryGetProperty(name, out value);
        }
        catch (InvalidOperationException)
        {
            value = default;
            bool found = false;
            foreach (JsonProperty property in obj.EnumerateObject())
            {
                if (Name(property) == name)
                {
                    value = property.Value;
                    found = true;
                }
            }

            return found;
        }
    }

    // A property name goes through the same unescaping as a string value, so the same lone
    // surrogate that makes a value not a string makes a key not one.
    private static string? Name(JsonProperty property)
    {
        try
        {
            return Cut(property.Name, CheckResultReadOptions.MaxStringLength);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    private static string Cut(string text, int max)
    {
        if (text.Length <= max)
            return text;
        int keep = max - 1;
        if (char.IsHighSurrogate(text[keep - 1]))
            keep--;
        return string.Concat(text.AsSpan(0, keep), Ellipsis.ToString());
    }

    [GeneratedRegex("^(?<major>[0-9]+)\\.[0-9]+\\z", RegexOptions.CultureInvariant)]
    private static partial Regex VersionPattern();

    // The camelCase names the writer uses, mapped back to the enum value.
    private static class Names<TEnum>
        where TEnum : struct, Enum
    {
        private static readonly Dictionary<string, TEnum> ByName = Enum.GetValues<TEnum>().ToDictionary(
            value => string.Concat(char.ToLowerInvariant(value.ToString()[0]).ToString(), value.ToString().AsSpan(1)),
            StringComparer.Ordinal);

        public static TEnum? Of(string? name) => name is not null && ByName.TryGetValue(name, out TEnum value) ? value : null;
    }

    private sealed class Reader
    {
        private readonly List<Diagnostic> _diagnostics = [];

        public IReadOnlyList<Diagnostic> Diagnostics => _diagnostics;

        public CheckResult ReadResult(JsonElement root, string version)
        {
            ProducerInfo producer = ReadProducer(root);
            CheckMode? mode = Names<CheckMode>.Of(String(root, "mode"));
            CheckInputs inputs = Object(root, "inputs", "inputs") is { } inputsElement ? ReadInputs(inputsElement) : CheckInputs.Empty;
            PolicySummary? policy = Object(root, "policy", "policy") is { } policyElement ? ReadPolicy(policyElement) : null;
            List<ReportedFinding> findings = ReadFindings(root, "findings", suppressed: false);
            List<ReportedFinding> suppressed = ReadFindings(root, "suppressed", suppressed: true);
            List<Diagnostic> diagnostics = Items(root, "diagnostics", ReadDiagnostic);
            CheckTiming? timing = Object(root, "timing", "timing") is { } timingElement ? ReadTiming(timingElement) : null;

            // Neither is trusted: a hostile file could claim pass next to a block finding.
            CheckOutcome outcome;
            int exitCode;
            if (String(root, "outcome") == "error")
            {
                outcome = CheckOutcome.Error;
                exitCode = Int(root, "exitCode") == ExitCodes.InternalError ? ExitCodes.InternalError : ExitCodes.InputError;
            }
            else
            {
                outcome = CheckOutcomes.From(findings);
                exitCode = CheckOutcomes.ExitCode(outcome);
            }

            return new CheckResult(
                version, producer, mode, outcome, exitCode, inputs, policy, findings, suppressed, diagnostics, timing);
        }

        private ProducerInfo ReadProducer(JsonElement root)
        {
            if (Object(root, "producer", "producer") is { } producer
                && String(producer, "name") is { } name
                && String(producer, "version") is { } version)
            {
                return new ProducerInfo(name, version);
            }

            if (TryGet(root, "producer", out JsonElement value) && value.ValueKind == JsonValueKind.Object)
                Skip("producer", "no string name and version");
            return new ProducerInfo("unknown", "unknown");
        }

        private CheckInputs ReadInputs(JsonElement inputs) => new()
        {
            Provider = Names<CiProvider>.Of(String(inputs, "provider")),
            Repository = OptionalString(inputs, "repository", "inputs.repository"),
            Event = Names<RunEvent>.Of(String(inputs, "event")),
            Run = Object(inputs, "run", "inputs.run") is { } run ? ReadRun(run) : null,
            PullRequest = Object(inputs, "pullRequest", "inputs.pullRequest") is { } pr ? ReadPullRequest(pr) : null,
            Base = Object(inputs, "base", "inputs.base") is { } baseInput ? ReadBase(baseInput) : null,
            Head = Object(inputs, "head", "inputs.head") is { } head ? ReadHead(head) : null,
            Changes = Object(inputs, "changes", "inputs.changes") is { } changes ? ReadChanges(changes) : null,
            Results = Items(inputs, "results", ReadResultFile, "inputs.results"),
            History = Object(inputs, "history", "inputs.history") is { } history ? ReadHistory(history) : null,
        };

        private RunInput? ReadRun(JsonElement run)
        {
            if (String(run, "id") is not { } id)
                return Skipped<RunInput>("inputs.run", "no string id");
            return new RunInput(id, OptionalInt(run, "attempt", "inputs.run.attempt"));
        }

        private PullRequestInput? ReadPullRequest(JsonElement pr)
        {
            if (Int(pr, "number") is not { } number)
                return Skipped<PullRequestInput>("inputs.pullRequest", "no integer number");
            return new PullRequestInput(
                number,
                OptionalString(pr, "baseBranch", "inputs.pullRequest.baseBranch"),
                OptionalString(pr, "headBranch", "inputs.pullRequest.headBranch"));
        }

        private BaseInput? ReadBase(JsonElement baseInput)
        {
            if (String(baseInput, "sha") is not { } sha)
                return Skipped<BaseInput>("inputs.base", "no string sha");
            DateTimeOffset? fetchedAt = null;
            if (TryGet(baseInput, "fetchedAt", out JsonElement value))
            {
                fetchedAt = Timestamp(value, FetchedAtFormats);
                if (fetchedAt is null)
                    Skip("inputs.base.fetchedAt", "not a UTC timestamp");
            }

            return new BaseInput(sha, OptionalString(baseInput, "ref", "inputs.base.ref"), fetchedAt);
        }

        private HeadInput? ReadHead(JsonElement head)
        {
            if (String(head, "sha") is not { } sha)
                return Skipped<HeadInput>("inputs.head", "no string sha");
            return new HeadInput(
                sha,
                OptionalString(head, "ref", "inputs.head.ref"),
                OptionalBoolean(head, "workingTree", "inputs.head.workingTree") ?? false);
        }

        private ChangeCounts? ReadChanges(JsonElement changes)
        {
            if (Int(changes, "files") is not { } files || Int(changes, "testFiles") is not { } testFiles)
                return Skipped<ChangeCounts>("inputs.changes", "no integer files and testFiles");
            return new ChangeCounts(files, testFiles);
        }

        private ResultFileInput? ReadResultFile(JsonElement file, string where)
        {
            if (String(file, "path") is not { } path || String(file, "format") is not { } format)
                return Skipped<ResultFileInput>(where, "no string path and format");
            return new ResultFileInput(
                path,
                format,
                Names<ResultFileState>.Of(String(file, "state")),
                OptionalInt(file, "sessions", where + ".sessions"),
                OptionalInt(file, "executions", where + ".executions"));
        }

        private HistoryInput ReadHistory(JsonElement history) => new(
            Names<HistoryState>.Of(String(history, "state")),
            OptionalString(history, "ref", "inputs.history.ref"),
            OptionalInt(history, "runs", "inputs.history.runs"));

        private PolicySummary ReadPolicy(JsonElement policy) => new(
            Names<Authorship>.Of(String(policy, "authorship")),
            Names<AppliedPolicy>.Of(String(policy, "applied")),
            Items(policy, "signals", ReadSignal, "policy.signals"));

        private PolicySignal? ReadSignal(JsonElement signal, string where)
        {
            if (String(signal, "kind") is not { } kind || String(signal, "text") is not { } text)
                return Skipped<PolicySignal>(where, "no string kind and text");
            return new PolicySignal(kind, text);
        }

        private List<ReportedFinding> ReadFindings(JsonElement root, string name, bool suppressed) =>
            Items(root, name, (finding, where) => ReadFinding(finding, where, suppressed));

        private ReportedFinding? ReadFinding(JsonElement finding, string where, bool suppressed)
        {
            if (String(finding, "id") is not { } id
                || String(finding, "ruleId") is not { } ruleId
                || String(finding, "message") is not { } message)
            {
                return Skipped<ReportedFinding>(where, "no string id, ruleId or message");
            }

            if (!IsArray(finding, "locations") || !IsArray(finding, "evidence"))
                return Skipped<ReportedFinding>(where, "locations or evidence is not an array");

            string? levelName = String(finding, "level");
            if (levelName == "off")
                return Skipped<ReportedFinding>(where, "a finding at level off is never shown");

            // An unknown level reads as warn: shown, never blocking on the reader's word alone.
            PolicyLevel level = levelName switch
            {
                "info" => PolicyLevel.Info,
                "block" => PolicyLevel.Block,
                _ => PolicyLevel.Warn,
            };

            // Only an entry of suppressed[] has a suppression. One in findings[] is ignored, so a
            // hostile file can't hide a blocking finding from the outcome with it.
            ReportedSuppression? suppression = null;
            if (suppressed)
            {
                suppression = Object(finding, "suppression", where + ".suppression") is { } element
                    ? ReadSuppression(element, where + ".suppression")
                    : null;
                if (suppression is null)
                    return Skipped<ReportedFinding>(where, "a suppressed finding without a usable suppression");
            }

            HistoryConfidence? historyConfidence = Object(finding, "historyConfidence", where + ".historyConfidence") is { } history
                ? ReadHistoryConfidence(history, where + ".historyConfidence")
                : null;

            return new ReportedFinding(
                id,
                ruleId,
                String(finding, "slug") ?? ruleId,
                String(finding, "title") ?? ruleId,
                Names<RuleCategory>.Of(String(finding, "category")),
                level,
                message,
                Object(finding, "subject", where + ".subject") is { } subject ? ReadSubject(subject, where + ".subject") : null,
                Items(finding, "locations", ReadLocation, where + ".locations"),
                Items(finding, "evidence", ReadEvidence, where + ".evidence"),
                Names<DetectionConfidence>.Of(String(finding, "confidence")),
                String(finding, "ceiling") switch
                {
                    "info" => PolicyLevel.Info,
                    "warn" => PolicyLevel.Warn,
                    _ => null,
                },
                historyConfidence,
                OptionalString(finding, "discriminator", where + ".discriminator"),
                suppression);
        }

        private ReportedSubject? ReadSubject(JsonElement subject, string where)
        {
            switch (String(subject, "kind"))
            {
                case "test":
                    if (String(subject, "key") is not { } key || String(subject, "name") is not { } name)
                        return Skipped<ReportedSubject>(where, "a test subject without a string key and name");

                    // An unknown origin is read like an unknown kind: no subject, the message is shown.
                    if (Names<SubjectOrigin>.Of(String(subject, "origin")) is not { } origin)
                        return null;
                    return new ReportedTestSubject(
                        key,
                        origin,
                        name,
                        OptionalString(subject, "fingerprint", where + ".fingerprint"),
                        OptionalString(subject, "caseId", where + ".caseId"),
                        OptionalString(subject, "previousName", where + ".previousName"));
                case "file":
                    string? path = String(subject, "path");
                    if (!RepoPaths.IsRepoRelative(path))
                        return Skipped<ReportedSubject>(where, "a file subject without a repo-relative path");
                    return new ReportedFileSubject(path!);
                default:
                    return null;
            }
        }

        private FindingLocation? ReadLocation(JsonElement location, string where)
        {
            string? path = String(location, "path");
            if (!RepoPaths.IsRepoRelative(path))
                return Skipped<FindingLocation>(where, "no repo-relative path");
            if (Names<LocationSide>.Of(String(location, "side")) is not { } side)
                return Skipped<FindingLocation>(where, "no known side");

            Span? span = Object(location, "span", where + ".span") is { } spanElement ? ReadSpan(spanElement, where + ".span") : null;

            string? headPath = null;
            if (TryGet(location, "headPath", out JsonElement headPathElement))
            {
                headPath = String(headPathElement);
                if (!RepoPaths.IsRepoRelative(headPath)
                    || side != LocationSide.Base
                    || string.Equals(headPath, path, StringComparison.Ordinal))
                {
                    Skip(where + ".headPath", "only a base location in a renamed file has a repo-relative head path");
                    headPath = null;
                }
            }

            return new FindingLocation(path!, side, span, headPath);
        }

        private Span? ReadSpan(JsonElement span, string where)
        {
            if (Int(span, "line") is not { } line
                || Int(span, "column") is not { } column
                || Int(span, "endLine") is not { } endLine
                || Int(span, "endColumn") is not { } endColumn
                || line < 1
                || column < 1
                || endColumn < 1
                || endLine < line
                || (endLine == line && endColumn < column))
            {
                return Skipped<Span>(where, "not 1-based or ends before it starts");
            }

            return new Span { Line = line, Column = column, EndLine = endLine, EndColumn = endColumn };
        }

        private ReportedEvidence? ReadEvidence(JsonElement evidence, string where)
        {
            if (String(evidence, "kind") is not { } kind
                || String(evidence, "text") is not { } text
                || Object(evidence, "data", where + ".data") is not { } dataElement)
            {
                return Skipped<ReportedEvidence>(where, "no string kind and text and object data");
            }

            var data = new Dictionary<string, EvidenceValue>(StringComparer.Ordinal);
            foreach (JsonProperty property in dataElement.EnumerateObject())
            {
                if (Name(property) is not { } key)
                    Skip($"{where}.data", "a key that isn't a valid string");
                else if (ReadValue(property.Value) is { } value)
                    data.TryAdd(key, value);
                else
                    Skip($"{where}.data.{key}", "nested, null, a mixed list or out of range");
            }

            return new ReportedEvidence(kind, Names<EvidenceSource>.Of(String(evidence, "source")), data, text);
        }

        private HistoryConfidence? ReadHistoryConfidence(JsonElement history, string where)
        {
            if (Names<HistoryConfidenceLevel>.Of(String(history, "level")) is not { } level)
                return null;
            if (Int(history, "runs") is not { } runs || runs < 0)
                return Skipped<HistoryConfidence>(where, "runs is not a non-negative integer");
            return new HistoryConfidence(level, runs);
        }

        private ReportedSuppression? ReadSuppression(JsonElement suppression, string where)
        {
            if (String(suppression, "reason") is not { } reason
                || String(suppression, "file") is not { } file
                || Int(suppression, "line") is not { } line
                || !TryGet(suppression, "rules", out JsonElement rulesElement)
                || rulesElement.ValueKind != JsonValueKind.Array)
            {
                return null;
            }

            var rules = new List<string>();
            foreach (JsonElement rule in rulesElement.EnumerateArray())
            {
                if (String(rule) is not { } ruleId)
                    return null;
                rules.Add(ruleId);
            }

            return new ReportedSuppression(
                Names<SuppressionSource>.Of(String(suppression, "source")),
                rules,
                reason,
                file,
                line,
                OptionalString(suppression, "test", where + ".test"),
                OptionalString(suppression, "path", where + ".path"),
                OptionalBoolean(suppression, "addedInChange", where + ".addedInChange"));
        }

        private Diagnostic? ReadDiagnostic(JsonElement diagnostic, string where)
        {
            if (String(diagnostic, "code") is not { } code || String(diagnostic, "message") is not { } message)
                return Skipped<Diagnostic>(where, "no string code and message");
            return new Diagnostic(
                code,
                Names<DiagnosticSeverity>.Of(String(diagnostic, "severity")) ?? DiagnosticSeverity.Warning,
                message,
                OptionalString(diagnostic, "file", where + ".file"),
                OptionalInt(diagnostic, "line", where + ".line"),
                OptionalInt(diagnostic, "column", where + ".column"));
        }

        private CheckTiming? ReadTiming(JsonElement timing)
        {
            if (!TryGet(timing, "startedAt", out JsonElement startedAtElement)
                || Timestamp(startedAtElement, StartedAtFormats) is not { } startedAt
                || Long(timing, "durationMs") is not { } durationMs)
            {
                return Skipped<CheckTiming>("timing", "no UTC startedAt and integer durationMs");
            }

            return new CheckTiming(startedAt, durationMs, Items(timing, "stages", ReadStage, "timing.stages"));
        }

        private StageTiming? ReadStage(JsonElement stage, string where)
        {
            if (String(stage, "name") is not { } name || Long(stage, "durationMs") is not { } durationMs)
                return Skipped<StageTiming>(where, "no string name and integer durationMs");
            return new StageTiming(name, durationMs);
        }

        // A scalar, or a list of scalars of one kind; null for anything evidence data can't hold.
        private static EvidenceValue? ReadValue(JsonElement value)
        {
            if (value.ValueKind != JsonValueKind.Array)
                return ReadScalar(value);

            var items = new List<EvidenceValue>();
            foreach (JsonElement item in value.EnumerateArray())
            {
                if (ReadScalar(item) is not { } scalar || (items.Count > 0 && items[0].Kind != scalar.Kind))
                    return null;
                items.Add(scalar);
            }

            return EvidenceValue.List(items);
        }

        private static EvidenceValue? ReadScalar(JsonElement value)
        {
            switch (value.ValueKind)
            {
                case JsonValueKind.String:
                    return String(value) is { } text ? EvidenceValue.Of(text) : null;
                case JsonValueKind.True:
                    return EvidenceValue.Of(true);
                case JsonValueKind.False:
                    return EvidenceValue.Of(false);
                case JsonValueKind.Number:
                    // The writer always gives a double a fraction or an exponent (§4.2).
                    if (value.GetRawText().AsSpan().IndexOfAny('.', 'e', 'E') >= 0)
                        return value.TryGetDouble(out double number) && double.IsFinite(number) ? EvidenceValue.Of(number) : null;
                    return value.TryGetInt64(out long whole) ? EvidenceValue.Of(whole) : null;
                default:
                    return null;
            }
        }

        private static DateTimeOffset? Timestamp(JsonElement value, string[] formats) =>
            String(value) is { } text
            && DateTimeOffset.TryParseExact(
                text,
                formats,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out DateTimeOffset parsed)
                ? parsed
                : null;

        private static bool IsArray(JsonElement obj, string name) =>
            TryGet(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.Array;

        private static int? Int(JsonElement obj, string name) =>
            TryGet(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt32(out int number)
                ? number
                : null;

        private static long? Long(JsonElement obj, string name) =>
            TryGet(obj, name, out JsonElement value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out long number)
                ? number
                : null;

        // An object property: null when absent, and when present but not an object (with XPD016).
        private JsonElement? Object(JsonElement obj, string name, string where)
        {
            if (!TryGet(obj, name, out JsonElement value))
                return null;
            if (value.ValueKind == JsonValueKind.Object)
                return value;
            Skip(where, "not an object");
            return null;
        }

        private string? OptionalString(JsonElement obj, string name, string where)
        {
            if (!TryGet(obj, name, out JsonElement value))
                return null;
            string? text = String(value);
            if (text is null)
                Skip(where, "not a string");
            return text;
        }

        private int? OptionalInt(JsonElement obj, string name, string where)
        {
            if (!TryGet(obj, name, out _))
                return null;
            int? number = Int(obj, name);
            if (number is null)
                Skip(where, "not an integer");
            return number;
        }

        private bool? OptionalBoolean(JsonElement obj, string name, string where)
        {
            if (!TryGet(obj, name, out JsonElement value))
                return null;
            if (value.ValueKind is JsonValueKind.True or JsonValueKind.False)
                return value.GetBoolean();
            Skip(where, "not a boolean");
            return null;
        }

        // The items of an array property that read; an item that doesn't is skipped by its reader.
        private List<T> Items<T>(JsonElement obj, string name, Func<JsonElement, string, T?> read, string? where = null)
            where T : class
        {
            where ??= name;
            var items = new List<T>();
            if (!TryGet(obj, name, out JsonElement array))
                return items;
            if (array.ValueKind != JsonValueKind.Array)
            {
                Skip(where, "not an array");
                return items;
            }

            int index = 0;
            foreach (JsonElement item in array.EnumerateArray())
            {
                string itemWhere = $"{where}[{index.ToString(CultureInfo.InvariantCulture)}]";
                index++;
                if (item.ValueKind != JsonValueKind.Object)
                {
                    Skip(itemWhere, "not an object");
                    continue;
                }

                if (read(item, itemWhere) is { } value)
                    items.Add(value);
            }

            return items;
        }

        private T? Skipped<T>(string where, string why)
            where T : class
        {
            Skip(where, why);
            return null;
        }

        private void Skip(string where, string why) =>
            _diagnostics.Add(DiagnosticCodes.Create(DiagnosticCodes.CheckResultPartSkipped, $"Skipped {where} in the check result: {why}."));
    }
}
