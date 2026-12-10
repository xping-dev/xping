// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Xping.Core.Config;
using Xping.Core.Results;
using Xping.Core.Stats;
using Xping.Evidence.Capture;
using Xping.History.Serialization;
using Xping.Session;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests;

/// <summary>
/// Every <c>schema/*.json</c> against its frozen baseline in <c>SchemaBaselines/</c> (Spec 007 §10):
/// additions only within a major, each with a minor bump.
/// </summary>
/// <remarks>
/// TODO(spec): nothing is released, so baselines are refreshed by hand (copy the schema) in the PR
/// that changes a schema. At the first release tag (migration plan Phase 4) they are frozen and only
/// a release updates them; no spec owns that release checklist step yet.
/// </remarks>
public sealed class SchemaCompatibilityTests
{
    private static readonly Dictionary<string, string> VersionsInCode = new(StringComparer.Ordinal)
    {
        ["session.schema.json"] = SessionSchema.Current,
        ["capture.schema.json"] = CaptureSummary.CurrentSchemaVersion,
        ["check-result.schema.json"] = CheckResultSchema.Current,
        ["config.schema.json"] = XpingConfig.CurrentSchemaVersion,
        ["history.schema.json"] = HistoryJson.CurrentVersion,
        ["stats.schema.json"] = StatsReport.CurrentSchemaVersion,
    };

    public static TheoryData<string> Schemas() => [.. SchemaFiles()];

    [Fact]
    public void EverySchemaHasABaseline()
    {
        string[] baselines =
        [
            .. Directory.GetFiles(BaselineDirectory(), "*.json").Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal),
        ];

        Assert.NotEmpty(SchemaFiles());
        Assert.Equal(SchemaFiles(), baselines);
    }

    [Theory]
    [MemberData(nameof(Schemas))]
    public void EverySchemaHasAVersion(string name) =>
        Assert.NotNull(SchemaCompatibility.Version(Load(RepositoryPaths.Combine("schema", name))));

    [Fact]
    public void TheSchemaVersionsMatchTheCode()
    {
        Assert.Equal(SchemaFiles(), VersionsInCode.Keys.Order(StringComparer.Ordinal));
        Assert.All(VersionsInCode, entry => Assert.Equal(
            entry.Value,
            (string?)Load(RepositoryPaths.Combine("schema", entry.Key))[SchemaCompatibility.VersionKeyword]));
    }

    [Theory]
    [MemberData(nameof(Schemas))]
    public void TheSchemasMatchTheirBaselines(string name)
    {
        JsonNode baseline = Load(Path.Combine(BaselineDirectory(), name));
        JsonNode current = Load(RepositoryPaths.Combine("schema", name));

        Assert.Empty(SchemaCompatibility.Problems(baseline, current));
    }

    [Fact]
    public void ANewOptionalPropertyIsAdditive()
    {
        JsonNode current = Sample();
        current["properties"]!["extra"] = new JsonObject { ["type"] = "string" };

        Assert.Equal([ChangeKind.Additive], Kinds(Sample(), current));
    }

    [Fact]
    public void ANewEnumValueIsAdditive()
    {
        JsonNode current = Sample();
        current["properties"]!["state"]!["enum"]!.AsArray().Add("partial");

        Assert.Equal([ChangeKind.Additive], Kinds(Sample(), current));
    }

    [Fact]
    public void ANewDefinitionAndANewBranchAreAdditive()
    {
        JsonNode current = Sample();
        current["$defs"]!["other"] = new JsonObject { ["type"] = "integer" };
        current["properties"]!["value"]!["oneOf"]!.AsArray().Add(new JsonObject { ["type"] = "boolean" });

        Assert.Equal([ChangeKind.Additive, ChangeKind.Additive], Kinds(Sample(), current));
    }

    [Fact]
    public void ALooserBoundIsAdditiveAndATighterOneBreaking()
    {
        JsonNode looser = Sample();
        looser["properties"]!["name"]!["maxLength"] = 200;
        looser["properties"]!["name"]!["minLength"] = 0;
        JsonNode tighter = Sample();
        tighter["properties"]!["name"]!["maxLength"] = 50;

        Assert.Equal([ChangeKind.Additive, ChangeKind.Additive], Kinds(Sample(), looser));
        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), tighter));
    }

    [Fact]
    public void ARemovedPropertyIsBreaking()
    {
        JsonNode current = Sample();
        current["properties"]!.AsObject().Remove("name");

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    [Fact]
    public void ARemovedEnumValueIsBreaking()
    {
        JsonNode current = Sample();
        current["properties"]!["state"]!["enum"]!.AsArray().RemoveAt(0);

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    [Fact]
    public void ANewlyRequiredPropertyIsBreaking()
    {
        JsonNode current = Sample();
        current["required"]!.AsArray().Add("name");

        Assert.Contains(ChangeKind.Breaking, Kinds(Sample(), current));
    }

    [Fact]
    public void ANewRequiredPropertyIsBreaking()
    {
        JsonNode current = Sample();
        current["properties"]!["extra"] = new JsonObject { ["type"] = "string" };
        current["required"]!.AsArray().Add("extra");

        Assert.All(Kinds(Sample(), current), kind => Assert.Equal(ChangeKind.Breaking, kind));
    }

    [Theory]
    [InlineData("type", "integer")]
    [InlineData("pattern", "^[a-z]+$")]
    [InlineData("format", "uri")]
    public void AChangedTypeIsBreaking(string keyword, string value)
    {
        JsonNode current = Sample();
        current["properties"]!["name"]![keyword] = value;

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    [Fact]
    public void TightenedAdditionalPropertiesIsBreaking()
    {
        JsonNode current = Sample();
        current["properties"]!["state"]!["additionalProperties"] = false;

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    [Fact]
    public void ARemovedSensitiveMarkIsBreaking()
    {
        JsonNode current = Sample();
        current["properties"]!["secret"]!.AsObject().Remove("x-xping-sensitive");

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    [Fact]
    public void ADescriptionChangeIsNeutral()
    {
        JsonNode current = Sample();
        current["description"] = "Reworded.";
        current["properties"]!["name"]!["description"] = "Reworded too.";
        current["properties"]!["name"]!["examples"] = new JsonArray("a");
        current["$comment"] = "A note.";

        Assert.Empty(SchemaCompatibility.Compare(Sample(), current));
        Assert.Empty(SchemaCompatibility.Problems(Sample(), current));
    }

    [Fact]
    public void AnAdditionWithoutAMinorBumpFails()
    {
        JsonNode current = Sample();
        current["properties"]!["extra"] = new JsonObject { ["type"] = "string" };

        Assert.Single(SchemaCompatibility.Problems(Sample(), current));

        current[SchemaCompatibility.VersionKeyword] = "1.1";
        current["properties"]!["schemaVersion"]!["const"] = "1.1";
        Assert.Empty(SchemaCompatibility.Problems(Sample(), current));
    }

    [Fact]
    public void AVersionConstThatDoesNotFollowTheVersionIsBreaking()
    {
        JsonNode current = Sample();
        current["properties"]!["schemaVersion"]!["const"] = "1.1";

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    [Fact]
    public void ANewMajorFails()
    {
        JsonNode current = Sample();
        current[SchemaCompatibility.VersionKeyword] = "2.0";
        current["properties"]!["schemaVersion"]!["const"] = "2.0";

        Assert.NotEmpty(SchemaCompatibility.Problems(Sample(), current));
    }

    [Fact]
    public void AChangedIdIsBreaking()
    {
        JsonNode current = Sample();
        current["$id"] = "urn:xping:schema:sample:v2";

        Assert.Equal([ChangeKind.Breaking], Kinds(Sample(), current));
    }

    private static ChangeKind[] Kinds(JsonNode baseline, JsonNode current) =>
        [.. SchemaCompatibility.Compare(baseline, current).Select(change => change.Kind)];

    private static JsonNode Sample() => JsonNode.Parse(
        """
        {
          "$schema": "https://json-schema.org/draft/2020-12/schema",
          "$id": "urn:xping:schema:sample:v1",
          "x-xping-version": "1.0",
          "description": "A sample.",
          "type": "object",
          "additionalProperties": false,
          "required": ["schemaVersion", "state"],
          "properties": {
            "schemaVersion": { "type": "string", "const": "1.0" },
            "name": { "type": "string", "minLength": 1, "maxLength": 100, "description": "A name." },
            "state": { "type": "object", "enum": ["done", "failed"] },
            "secret": { "type": "string", "x-xping-sensitive": true },
            "value": { "oneOf": [{ "type": "string" }, { "$ref": "#/$defs/number" }] }
          },
          "$defs": {
            "number": { "type": "number" }
          }
        }
        """)!;

    private static string BaselineDirectory() =>
        RepositoryPaths.Combine("tests", "Xping.Cli.IntegrationTests", "SchemaBaselines");

    private static string[] SchemaFiles() =>
    [
        .. Directory.GetFiles(RepositoryPaths.Combine("schema"), "*.json")
            .Select(Path.GetFileName).OfType<string>().Order(StringComparer.Ordinal),
    ];

    private static JsonNode Load(string path) => JsonNode.Parse(File.ReadAllText(path))!;
}
