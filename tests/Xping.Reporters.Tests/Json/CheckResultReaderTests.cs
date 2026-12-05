// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Runs;
using Xping.Reporters.Json;

namespace Xping.Reporters.Tests.Json;

public sealed class CheckResultReaderTests
{
    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    // The per-node fuzz tests below are quadratic in a file's size: the bulk goldens repeat one shape
    // hundreds of times and add no shape the others don't have.
    public static TheoryData<string> AllSamples() =>
        [
            .. CheckResultSamples.All.Keys
                .Where(name => !CheckResultSamples.Bulk.Contains(name))
                .Append("future-minor")
                .Append("future-major")
                .Order(StringComparer.Ordinal),
        ];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void ARoundTripIsLossless(string name)
    {
        CheckResult original = CheckResultSamples.All[name];

        (CheckResult? read, IReadOnlyList<Diagnostic> diagnostics) = Read(CheckResultJsonTests.Write(original));

        Assert.Empty(diagnostics);
        Assert.Equal(original, read);
    }

    [Fact]
    public void EveryRunEventRoundTrips()
    {
        foreach (RunEvent runEvent in Enum.GetValues<RunEvent>())
        {
            CheckResult original = CheckResultJsonTests.Minimal() with { Inputs = new CheckInputs { Event = runEvent } };

            (CheckResult? read, _) = Read(CheckResultJsonTests.Write(original));

            Assert.Equal(runEvent, read!.Inputs.Event);
        }
    }

    [Fact]
    public void DoublesKeepTheirTypeAcrossARoundTrip()
    {
        EvidenceValue[] values =
        [
            EvidenceValue.Of(8.0),
            EvidenceValue.Of(0.061),
            EvidenceValue.Of(1E-07),
            EvidenceValue.Of(1.5E+300),
            EvidenceValue.Of(8L),
            EvidenceValue.List([8.0, 0.061, 1E-07]),
            EvidenceValue.List([8L, -1L, long.MaxValue]),
        ];

        foreach (EvidenceValue value in values)
        {
            ReportedFinding template = CheckResultSamples.All["no-history"].Findings[0];
            ReportedFinding finding = template with
            {
                Evidence = [new ReportedEvidence("sample", EvidenceSource.Diff, new Dictionary<string, EvidenceValue> { ["value"] = value }, "x")],
            };

            (CheckResult? read, _) = Read(CheckResultJsonTests.Write(CheckResultJsonTests.Minimal() with { Findings = [finding] }));

            EvidenceValue back = read!.Findings[0].Evidence[0].Data["value"];
            Assert.Equal(value, back);
            Assert.Equal(value.Kind, back.Kind);
            Assert.Equal(value.ItemKind, back.ItemKind);
        }
    }

    [Fact]
    public void AV1ReaderReadsALaterMinor()
    {
        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(File.ReadAllBytes(CheckResultSamples.PathOf("future-minor")));

        Assert.NotNull(result);
        Assert.Equal("1.7", result.SchemaVersion);

        ReportedFinding unknownRule = result.Findings[0];
        Assert.Equal("XP099", unknownRule.RuleId);
        Assert.Equal("Assertion moved to an unchecked helper", unknownRule.Title);
        Assert.Equal("The assertion on `order.Total` moved into a helper that is never called.", unknownRule.Message);
        Assert.Equal(PolicyLevel.Block, unknownRule.Level);
        Assert.Equal("tests/Acme.Orders.Tests/OrderTests.cs", Assert.Single(unknownRule.Locations).Path);
        ReportedEvidence evidence = Assert.Single(unknownRule.Evidence);
        Assert.Equal("helperNeverCalled", evidence.Kind);
        Assert.Null(evidence.Source);
        Assert.Equal(["callers", "helper", "reachable", "scores"], evidence.Data.Keys);

        // The second finding has an unknown level, an unknown subject kind and a location on an
        // unknown side: shown as warn, without a subject, with the location it can place.
        ReportedFinding unknownLevel = result.Findings[1];
        Assert.Equal(PolicyLevel.Warn, unknownLevel.Level);
        Assert.Null(unknownLevel.Subject);
        Assert.Equal(LocationSide.Head, Assert.Single(unknownLevel.Locations).Side);

        Assert.Equal(CheckOutcome.Block, result.Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.Single(result.Suppressed);
        Assert.Equal(DiagnosticSeverity.Warning, Assert.Single(result.Diagnostics).Severity);
        Assert.Equal(DiagnosticCodes.CheckResultPartSkipped, Assert.Single(diagnostics).Code);

        // What the reader read, the writer can write.
        Assert.NotEmpty(CheckResultJsonTests.Write(result));
    }

    [Fact]
    public void ANewerMajorIsRefused()
    {
        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(File.ReadAllBytes(CheckResultSamples.PathOf("future-major")));

        AssertUnreadable(result, diagnostics);
        Assert.Contains("'2.0'", diagnostics[0].Message, StringComparison.Ordinal);
        Assert.Contains(CheckResultSchema.Current, diagnostics[0].Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("1")]
    [InlineData("1.0.0")]
    [InlineData("v1.0")]
    [InlineData("0.9")]
    [InlineData("")]
    [InlineData("1.0\n")]
    public void AMalformedVersionIsRefused(string version)
    {
        JsonNode document = Golden("problem1-timeout");
        document["schemaVersion"] = version;

        AssertUnreadable(Read(document));
    }

    [Fact]
    public void AnOversizedFileIsRefused()
    {
        byte[] bytes = File.ReadAllBytes(CheckResultSamples.PathOf("full"));

        AssertUnreadable(Read(bytes, new CheckResultReadOptions { MaxBytes = bytes.Length - 1 }));
        Assert.NotNull(Read(bytes, new CheckResultReadOptions { MaxBytes = bytes.Length }).Result);
    }

    [Fact]
    public void DeepNestingIsRefused()
    {
        JsonNode document = Golden("problem1-timeout");
        JsonNode nested = new JsonArray();
        for (int i = 0; i < 40; i++)
            nested = new JsonArray(nested);
        document["extra"] = nested;

        AssertUnreadable(Read(document));
    }

    [Fact]
    public void ATruncatedFileIsRefused()
    {
        byte[] bytes = File.ReadAllBytes(CheckResultSamples.PathOf("problem1-timeout"));

        AssertUnreadable(Read(bytes[..(bytes.Length / 2)]));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("\"1.0\"")]
    [InlineData("null")]
    [InlineData("")]
    public void ANonObjectIsRefused(string json) => AssertUnreadable(Read(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void InvalidUtf8IsRefused()
    {
        byte[] bytes = [.. "{\"schemaVersion\":\"1.0\",\"x\":\""u8, 0xC3, 0x28, .. "\"}"u8];

        AssertUnreadable(Read(bytes));
    }

    [Fact]
    public void AByteOrderMarkIsAccepted()
    {
        byte[] bytes = [0xEF, 0xBB, 0xBF, .. File.ReadAllBytes(CheckResultSamples.PathOf("problem1-timeout"))];

        Assert.Equal(CheckResultSamples.All["problem1-timeout"], Read(bytes).Result);
    }

    public static TheoryData<string> UnknownEnumCases() =>
    [
        "outcome", "level", "category", "confidence", "evidenceSource", "suppressionSource", "mode",
        "authorship", "applied", "provider", "event", "subjectKind", "subjectOrigin", "side",
        "historyConfidenceLevel", "severity", "resultState", "historyState",
    ];

    [Theory]
    [MemberData(nameof(UnknownEnumCases))]
    public void UnknownEnumValuesReadCautiously(string field)
    {
        JsonNode document = Golden("full");
        JsonNode finding = document["findings"]![0]!;
        JsonNode suppressed = document["suppressed"]![0]!;
        const string unknown = "somethingNew";

        switch (field)
        {
            case "outcome": document["outcome"] = unknown; break;
            case "level": finding["level"] = unknown; break;
            case "category": finding["category"] = unknown; break;
            case "confidence": finding["confidence"] = unknown; break;
            case "evidenceSource": finding["evidence"]![0]!["source"] = unknown; break;
            case "suppressionSource": suppressed["suppression"]!["source"] = unknown; break;
            case "mode": document["mode"] = unknown; break;
            case "authorship": document["policy"]!["authorship"] = unknown; break;
            case "applied": document["policy"]!["applied"] = unknown; break;
            case "provider": document["inputs"]!["provider"] = unknown; break;
            case "event": document["inputs"]!["event"] = unknown; break;
            case "subjectKind": finding["subject"]!["kind"] = unknown; break;
            case "subjectOrigin": finding["subject"]!["origin"] = unknown; break;
            case "side": finding["locations"]![0]!["side"] = unknown; break;
            case "historyConfidenceLevel": document["findings"]![1]!["historyConfidence"]!["level"] = unknown; break;
            case "severity": document["diagnostics"]![0]!["severity"] = unknown; break;
            case "resultState": document["inputs"]!["results"]![0]!["state"] = unknown; break;
            case "historyState": document["inputs"]!["history"]!["state"] = unknown; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, "No such case.");
        }

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);
        Assert.NotNull(result);
        CheckResult full = CheckResultSamples.All["full"];

        switch (field)
        {
            case "outcome":
                Assert.Equal(full.Outcome, result.Outcome);
                break;
            case "level":
                Assert.Equal(PolicyLevel.Warn, result.Findings[0].Level);
                break;
            case "category":
                Assert.Null(result.Findings[0].Category);
                break;
            case "confidence":
                Assert.Null(result.Findings[0].Confidence);
                break;
            case "evidenceSource":
                Assert.Null(result.Findings[0].Evidence[0].Source);
                break;
            case "suppressionSource":
                Assert.Null(result.Suppressed[0].Suppression!.Source);
                break;
            case "mode":
                Assert.Null(result.Mode);
                break;
            case "authorship":
                Assert.Null(result.Policy!.Authorship);
                break;
            case "applied":
                Assert.Null(result.Policy!.Applied);
                break;
            case "provider":
                Assert.Null(result.Inputs.Provider);
                break;
            case "event":
                Assert.Null(result.Inputs.Event);
                break;
            case "subjectKind" or "subjectOrigin":
                Assert.Null(result.Findings[0].Subject);
                break;
            case "side":
                Assert.Equal(full.Findings[0].Locations.Count - 1, result.Findings[0].Locations.Count);
                Assert.Equal(DiagnosticCodes.CheckResultPartSkipped, Assert.Single(diagnostics).Code);
                return;
            case "historyConfidenceLevel":
                Assert.Null(result.Findings[1].HistoryConfidence);
                break;
            case "severity":
                Assert.Equal(DiagnosticSeverity.Warning, result.Diagnostics.Single(d => d.Message == full.Diagnostics[0].Message).Severity);
                break;
            case "resultState":
                Assert.Null(result.Inputs.Results[0].State);
                break;
            case "historyState":
                Assert.Null(result.Inputs.History!.State);
                break;
        }

        // Only an unknown side is worth a diagnostic: the rest are what a later minor may write.
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AFindingWithoutAnIdIsSkipped()
    {
        JsonNode document = Golden("full");
        document["findings"]![0]!.AsObject().Remove("id");

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        Assert.Equal(CheckResultSamples.All["full"].Findings.Skip(1), result!.Findings);
        AssertSkipped(diagnostics, "findings[0]");
    }

    [Theory]
    [InlineData("ruleId")]
    [InlineData("message")]
    [InlineData("locations")]
    [InlineData("evidence")]
    public void AFindingWithoutARequiredPartIsSkipped(string property)
    {
        JsonNode document = Golden("full");
        document["findings"]![0]![property] = 42;

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        Assert.Equal(CheckResultSamples.All["full"].Findings.Count - 1, result!.Findings.Count);
        AssertSkipped(diagnostics, "findings[0]");
    }

    [Theory]
    [InlineData("/home/runner/work/orders/orders/tests/A.cs")]
    [InlineData("C:/src/A.cs")]
    [InlineData("tests\\A.cs")]
    [InlineData("../A.cs")]
    public void AnAbsolutePathLocationIsDropped(string path)
    {
        JsonNode document = Golden("problem1-timeout");
        document["findings"]![0]!["locations"]![0]!["path"] = path;

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        Assert.Empty(result!.Findings[0].Locations);
        AssertSkipped(diagnostics, "findings[0].locations[0]");
    }

    [Theory]
    [InlineData("{\"a\":1}")]
    [InlineData("null")]
    [InlineData("[1, \"x\"]")]
    [InlineData("[1, 2.5]")]
    [InlineData("[[1]]")]
    [InlineData("1e400")]
    [InlineData("99999999999999999999")]
    public void NestedEvidenceDataIsDropped(string value)
    {
        JsonNode document = Golden("problem1-timeout");
        document["findings"]![0]!["evidence"]![0]!["data"]!["planted"] = JsonNode.Parse(value);

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        IReadOnlyDictionary<string, EvidenceValue> data = result!.Findings[0].Evidence[0].Data;
        Assert.False(data.ContainsKey("planted"));
        Assert.Equal(CheckResultSamples.All["problem1-timeout"].Findings[0].Evidence[0].Data.Count, data.Count);
        AssertSkipped(diagnostics, "findings[0].evidence[0].data.planted");
    }

    [Fact]
    public void LongStringsAreCut()
    {
        string emoji = "\U0001F600";
        JsonNode document = Golden("problem1-timeout");
        document["findings"]![0]!["message"] = new string('a', 998) + emoji + "tail";
        document["findings"]![0]!["title"] = new string('b', 2000);

        (CheckResult? result, _) = Read(document);

        string message = result!.Findings[0].Message;
        Assert.Equal(new string('a', 998) + "…", message);
        Assert.Equal(new string('b', 999) + "…", result.Findings[0].Title);
        Assert.All(message, c => Assert.False(char.IsSurrogate(c)));
    }

    [Fact]
    public void AStringOfTheLimitIsKept()
    {
        string text = new('a', CheckResultReadOptions.MaxStringLength);
        JsonNode document = Golden("problem1-timeout");
        document["findings"]![0]!["message"] = text;

        Assert.Equal(text, Read(document).Result!.Findings[0].Message);
    }

    [Theory]
    [InlineData("slug")]
    [InlineData("title")]
    public void AMissingSlugOrTitleReadsAsTheRuleId(string property)
    {
        JsonNode document = Golden("problem1-timeout");
        document["findings"]![0]!.AsObject().Remove(property);

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        ReportedFinding finding = result!.Findings[0];
        Assert.Equal("XP002", property == "slug" ? finding.Slug : finding.Title);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AMissingLevelReadsAsWarn()
    {
        JsonNode document = Golden("problem2-hollowed");
        foreach (JsonNode? finding in document["findings"]!.AsArray())
            finding!.AsObject().Remove("level");

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        Assert.All(result!.Findings, finding => Assert.Equal(PolicyLevel.Warn, finding.Level));
        Assert.Equal(CheckOutcome.Warn, result.Outcome);
        Assert.Empty(diagnostics);
    }

    [Fact]
    public void AnOffFindingIsSkipped()
    {
        JsonNode document = Golden("problem1-timeout");
        document["findings"]![0]!["level"] = "off";

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        Assert.Empty(result!.Findings);
        Assert.Equal(CheckOutcome.Pass, result.Outcome);
        AssertSkipped(diagnostics, "findings[0]");
    }

    [Theory]
    [InlineData("pass", 0)]
    [InlineData("somethingNew", 0)]
    [InlineData("warn", 1)]
    public void TheOutcomeIsRecomputedFromTheFindings(string outcome, int exitCode)
    {
        JsonNode document = Golden("problem2-hollowed");
        document["outcome"] = outcome;
        document["exitCode"] = exitCode;

        (CheckResult? result, _) = Read(document);

        Assert.Equal(CheckOutcome.Block, result!.Outcome);
        Assert.Equal(1, result.ExitCode);
    }

    [Theory]
    [InlineData(70, 70)]
    [InlineData(2, 2)]
    [InlineData(0, 2)]
    [InlineData(1, 2)]
    public void AnErrorKeepsSeventyAndOtherwiseExitsTwo(int written, int expected)
    {
        JsonNode document = Golden("error-config");
        document["exitCode"] = written;

        (CheckResult? result, _) = Read(document);

        Assert.Equal(CheckOutcome.Error, result!.Outcome);
        Assert.Equal(expected, result.ExitCode);
    }

    [Fact]
    public void ASuppressionInFindingsIsIgnored()
    {
        JsonNode document = Golden("problem2-hollowed");
        foreach (JsonNode? finding in document["findings"]!.AsArray())
            finding!["suppression"] = document["suppressed"]![0]!["suppression"]!.DeepClone();

        (CheckResult? result, _) = Read(document);

        Assert.All(result!.Findings, finding => Assert.Null(finding.Suppression));
        Assert.Equal(CheckOutcome.Block, result.Outcome);
    }

    [Fact]
    public void ASuppressedFindingWithoutASuppressionIsSkipped()
    {
        JsonNode document = Golden("problem2-hollowed");
        document["suppressed"]![0]!.AsObject().Remove("suppression");

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        Assert.Empty(result!.Suppressed);
        AssertSkipped(diagnostics, "suppressed[0]");
    }

    [Theory]
    [InlineData("test")]
    [InlineData("path")]
    [InlineData("addedInChange")]
    public void AWrongTypedOptionalSuppressionValueIsDropped(string field)
    {
        JsonNode document = Golden("full");
        document["suppressed"]![0]!["suppression"]![field] = field == "addedInChange" ? "yes" : 42;

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);

        ReportedSuppression suppression = result!.Suppressed[0].Suppression!;
        Assert.Null(field switch
        {
            "test" => (object?)suppression.Test,
            "path" => suppression.Path,
            _ => suppression.AddedInChange,
        });
        AssertSkipped(diagnostics, $"suppressed[0].suppression.{field}");
    }

    public static TheoryData<string> HostileCases() =>
        ["span", "spanZero", "headPathOnHead", "headPathAbsolute", "headPathSame", "fileSubject", "runs", "ceiling"];

    [Theory]
    [MemberData(nameof(HostileCases))]
    public void HostileValuesAreDroppedNotThrown(string field)
    {
        JsonNode document = Golden("full");
        JsonNode finding = document["findings"]![0]!;
        JsonNode location = finding["locations"]![0]!;
        (int baseFinding, int baseLocation) = BaseLocationWithHeadPath(document);
        JsonNode baseLocationNode = document["findings"]![baseFinding]!["locations"]![baseLocation]!;
        int fileFinding = Index(document["findings"]!.AsArray(), f => (string?)f["subject"]?["kind"] == "file");

        switch (field)
        {
            case "span": location["span"]!["endLine"] = 1; location["span"]!["line"] = 5; break;
            case "spanZero": location["span"]!["column"] = 0; break;
            case "headPathOnHead": location["headPath"] = "tests/Other.cs"; break;
            case "headPathAbsolute": baseLocationNode["headPath"] = "/abs/Other.cs"; break;
            case "headPathSame": baseLocationNode["headPath"] = baseLocationNode["path"]!.DeepClone(); break;
            case "fileSubject": document["findings"]![fileFinding]!["subject"]!["path"] = "/etc/passwd"; break;
            case "runs": document["findings"]![1]!["historyConfidence"]!["runs"] = -1; break;
            case "ceiling": document["findings"]![2]!["ceiling"] = "block"; break;
            default: throw new ArgumentOutOfRangeException(nameof(field), field, "No such case.");
        }

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(document);
        Assert.NotNull(result);

        switch (field)
        {
            case "span" or "spanZero":
                Assert.Null(result.Findings[0].Locations[0].Span);
                Assert.Equal(CheckResultSamples.All["full"].Findings[0].Locations[0].Path, result.Findings[0].Locations[0].Path);
                AssertSkipped(diagnostics, "findings[0].locations[0].span");
                break;
            case "headPathOnHead":
                Assert.Null(result.Findings[0].Locations[0].HeadPath);
                AssertSkipped(diagnostics, "findings[0].locations[0].headPath");
                break;
            case "headPathAbsolute" or "headPathSame":
                Assert.Null(result.Findings[baseFinding].Locations[baseLocation].HeadPath);
                AssertSkipped(diagnostics, $"findings[{baseFinding}].locations[{baseLocation}].headPath");
                break;
            case "fileSubject":
                Assert.Null(result.Findings[fileFinding].Subject);
                AssertSkipped(diagnostics, $"findings[{fileFinding}].subject");
                break;
            case "runs":
                Assert.Null(result.Findings[1].HistoryConfidence);
                AssertSkipped(diagnostics, "findings[1].historyConfidence");
                break;
            case "ceiling":
                Assert.Null(result.Findings[2].Ceiling);
                Assert.Empty(diagnostics);
                break;
        }
    }

    [Fact]
    public void AnEscapedLoneSurrogateIsNotAString()
    {
        byte[] bytes = File.ReadAllBytes(CheckResultSamples.PathOf("problem1-timeout"));
        string json = Encoding.UTF8.GetString(bytes).Replace("\"id\": \"xf_9cd2b155f643a792\"", "\"id\": \"\\ud800\"", StringComparison.Ordinal);

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(Encoding.UTF8.GetBytes(json));

        Assert.Empty(result!.Findings);
        AssertSkipped(diagnostics, "findings[0]");
    }

    [Fact]
    public void AnEvidenceKeyWithAnEscapedLoneSurrogateIsDropped()
    {
        JsonNode document = Golden("full");
        JsonArray findings = document["findings"]!.AsArray();
        int f = Index(findings, finding => finding["evidence"]!.AsArray().Count > 0);
        JsonObject evidence = findings[f]!["evidence"]![0]!.AsObject();
        evidence["data"]!.AsObject()[LoneSurrogateKey] = 1;
        string json = document.ToJsonString().Replace($"\"{LoneSurrogateKey}\"", "\"\\ud800\"", StringComparison.Ordinal);

        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(Encoding.UTF8.GetBytes(json));

        Assert.Equal(
            CheckResultSamples.All["full"].Findings[f].Evidence[0].Data.Keys.Order(StringComparer.Ordinal),
            result!.Findings[f].Evidence[0].Data.Keys.Order(StringComparer.Ordinal));
        AssertSkipped(diagnostics, $"findings[{f}].evidence[0].data");
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void NoKeyMakesTheReaderThrow(string name)
    {
        JsonNode original = JsonNode.Parse(File.ReadAllBytes(CheckResultSamples.PathOf(name)))!;
        int objects = Objects(original).Count;
        for (int index = 0; index < objects; index++)
        {
            JsonNode document = original.DeepClone();
            Objects(document)[index][LoneSurrogateKey] = 1;
            string json = document.ToJsonString().Replace($"\"{LoneSurrogateKey}\"", "\"\\ud800\"", StringComparison.Ordinal);
            AssertReadsOrRefuses(Encoding.UTF8.GetBytes(json));
        }
    }

    // Stands in for "\ud800" until the document is text: a JsonNode can't hold a lone surrogate.
    private const string LoneSurrogateKey = "__lone_surrogate__";

    private static List<JsonObject> Objects(JsonNode node)
    {
        var found = new List<JsonObject>();
        Collect(node, found);
        return found;

        static void Collect(JsonNode? node, List<JsonObject> found)
        {
            switch (node)
            {
                case JsonObject obj:
                    found.Add(obj);
                    foreach (KeyValuePair<string, JsonNode?> property in obj)
                        Collect(property.Value, found);
                    break;
                case JsonArray array:
                    foreach (JsonNode? item in array)
                        Collect(item, found);
                    break;
            }
        }
    }

    [Theory]
    [MemberData(nameof(AllSamples))]
    public void NoInputMakesTheReaderThrow(string name)
    {
        byte[] bytes = File.ReadAllBytes(CheckResultSamples.PathOf(name));

        for (int i = 0; i < 64; i++)
            AssertReadsOrRefuses(bytes[..(int)((long)bytes.Length * i / 64)]);

        JsonNode original = JsonNode.Parse(bytes)!;
        int scalars = Scalars(original).Count;
        JsonNode[] replacements = [JsonValue.Create(-1), JsonValue.Create(""), new JsonObject()];
        for (int index = 0; index < scalars; index++)
        {
            foreach (JsonNode? replacement in replacements.Append(null))
            {
                JsonNode document = original.DeepClone();
                (JsonNode parent, object key) = Scalars(document)[index];
                if (key is string property)
                    parent[property] = replacement?.DeepClone();
                else
                    parent[(int)key] = replacement?.DeepClone();
                AssertReadsOrRefuses(Encoding.UTF8.GetBytes(document.ToJsonString()));
            }
        }
    }

    private static void AssertReadsOrRefuses(byte[] bytes)
    {
        (CheckResult? result, IReadOnlyList<Diagnostic> diagnostics) = Read(bytes);
        if (result is null)
        {
            AssertUnreadable(result, diagnostics);
            return;
        }

        // Whatever was read, the writer can write.
        Assert.NotEmpty(CheckResultJsonTests.Write(result));
    }

    private static List<(JsonNode Parent, object Key)> Scalars(JsonNode node)
    {
        var found = new List<(JsonNode, object)>();
        Collect(node, found);
        return found;

        static void Collect(JsonNode node, List<(JsonNode, object)> found)
        {
            switch (node)
            {
                case JsonObject obj:
                    foreach (KeyValuePair<string, JsonNode?> property in obj.ToList())
                    {
                        if (property.Value is JsonValue or null)
                            found.Add((obj, property.Key));
                        else
                            Collect(property.Value, found);
                    }

                    break;
                case JsonArray array:
                    for (int i = 0; i < array.Count; i++)
                    {
                        if (array[i] is JsonValue or null)
                            found.Add((array, i));
                        else
                            Collect(array[i]!, found);
                    }

                    break;
            }
        }
    }

    private static (int Finding, int Location) BaseLocationWithHeadPath(JsonNode document)
    {
        JsonArray findings = document["findings"]!.AsArray();
        for (int f = 0; f < findings.Count; f++)
        {
            int l = Index(findings[f]!["locations"]!.AsArray(), location => location["headPath"] is not null);
            if (l >= 0)
                return (f, l);
        }

        throw new InvalidOperationException("full.json has a base location with a headPath.");
    }

    private static int Index(JsonArray array, Func<JsonNode, bool> predicate)
    {
        for (int i = 0; i < array.Count; i++)
        {
            if (predicate(array[i]!))
                return i;
        }

        return -1;
    }

    private static JsonNode Golden(string name) => JsonNode.Parse(File.ReadAllBytes(CheckResultSamples.PathOf(name)))!;

    private static (CheckResult? Result, IReadOnlyList<Diagnostic> Diagnostics) Read(JsonNode document) =>
        Read(Encoding.UTF8.GetBytes(document.ToJsonString()));

    private static (CheckResult? Result, IReadOnlyList<Diagnostic> Diagnostics) Read(byte[] bytes, CheckResultReadOptions? options = null)
    {
        using var stream = new MemoryStream(bytes);
        return CheckResultReader.Read(stream, options);
    }

    private static void AssertUnreadable((CheckResult? Result, IReadOnlyList<Diagnostic> Diagnostics) read) =>
        AssertUnreadable(read.Result, read.Diagnostics);

    private static void AssertUnreadable(CheckResult? result, IReadOnlyList<Diagnostic> diagnostics)
    {
        Assert.Null(result);
        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.CheckResultUnreadable, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Error, diagnostic.Severity);
    }

    private static void AssertSkipped(IReadOnlyList<Diagnostic> diagnostics, string where)
    {
        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.CheckResultPartSkipped, diagnostic.Code);
        Assert.StartsWith($"Skipped {where} in the check result", diagnostic.Message, StringComparison.Ordinal);
    }
}
