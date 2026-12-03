// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Xping.Testing;

namespace Xping.Reporters.Tests.Json;

public sealed class CheckResultSchemaTests
{
    // Enums no golden needs to cover. inputs.event: the goldens use pullRequest and mergeQueue,
    // and EveryRunEventIsWrittenCamelCase covers the rest. exitCode 70: only an internal error
    // writes it, which the CLI tests cover (Spec 007 phase 3).
    private static readonly string[] Exempt =
    [
        "#/$defs/inputs/properties/event",
        "#/properties/exitCode",
    ];

    // Parsed once: the validator registers a schema by its $id and refuses to register it twice.
    private static readonly Lazy<JsonSchema> Schema = new(() => JsonSchema.FromText(SchemaText()));

    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EveryGoldenMatchesTheSchema(string name)
    {
        EvaluationResults results = Validate(File.ReadAllText(CheckResultSamples.PathOf(name)));

        Assert.True(results.IsValid, Describe(results));
    }

    [Fact]
    public void WhatTheWriterWritesMatchesTheSchema()
    {
        byte[] written = CheckResultJsonTests.Write(CheckResultSamples.All["full"]);

        EvaluationResults results = Validate(System.Text.Encoding.UTF8.GetString(written));

        Assert.True(results.IsValid, Describe(results));
    }

    [Fact]
    public void AMinimalResultMatchesTheSchema()
    {
        byte[] written = CheckResultJsonTests.Write(CheckResultJsonTests.Minimal());

        EvaluationResults results = Validate(System.Text.Encoding.UTF8.GetString(written));

        Assert.True(results.IsValid, Describe(results));
    }

    // Hand-written reader fixtures (§15): a later minor and a later major. The v1.0 schema pins its
    // version and closes its enums, so neither passes; the reader reads the minor anyway (§9).
    [Theory]
    [InlineData("future-minor")]
    [InlineData("future-major")]
    public void TheFutureFixturesAreNotSchemaValid(string name)
    {
        EvaluationResults results = Validate(File.ReadAllText(CheckResultSamples.PathOf(name)));

        Assert.False(results.IsValid);
    }

    [Fact]
    public void ASuppressionInFindingsIsNotSchemaValid()
    {
        JsonNode document = JsonNode.Parse(File.ReadAllText(CheckResultSamples.PathOf("problem2-hollowed")))!;
        document["findings"]!.AsArray().Add(document["suppressed"]![0]!.DeepClone());

        Assert.False(Validate(document.ToJsonString()).IsValid);
    }

    [Fact]
    public void AnAbsolutePathIsNotSchemaValid()
    {
        JsonNode document = JsonNode.Parse(File.ReadAllText(CheckResultSamples.PathOf("problem1-timeout")))!;
        document["findings"]![0]!["locations"]![0]!["path"] = "/home/runner/work/orders/orders/tests/A.cs";

        Assert.False(Validate(document.ToJsonString()).IsValid);
    }

    [Fact]
    public void EveryEnumValueIsInAGolden()
    {
        JsonNode schema = JsonNode.Parse(SchemaText())!;
        var seen = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        foreach (string name in CheckResultSamples.All.Keys)
            Visit(schema, schema, "#", JsonNode.Parse(File.ReadAllText(CheckResultSamples.PathOf(name))), seen);

        var enums = new Dictionary<string, string[]>(StringComparer.Ordinal);
        CollectEnums(schema, "#", enums);

        Assert.NotEmpty(enums);
        Assert.All(
            enums.Where(e => !Exempt.Contains(e.Key)),
            e => Assert.Equal(
                e.Value.Order(StringComparer.Ordinal),
                seen.GetValueOrDefault(e.Key, []).Order(StringComparer.Ordinal)));
    }

    [Fact]
    public void NoSensitiveDataIsInTheSchema()
    {
        JsonNode schema = JsonNode.Parse(SchemaText())!;
        var problems = new List<string>();
        FindSensitive(schema, "#", problems);

        Assert.Empty(problems);
    }

    [Fact]
    public void EveryPropertyHasADescription()
    {
        JsonNode schema = JsonNode.Parse(SchemaText())!;
        var missing = new List<string>();
        FindUndescribed(schema, "#", missing);

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryObjectIsClosed()
    {
        JsonNode schema = JsonNode.Parse(SchemaText())!;
        var open = new List<string>();
        FindOpen(schema, "#", open);

        Assert.Empty(open);
    }

    private static string SchemaText() =>
        File.ReadAllText(RepositoryPaths.Combine("schema", "check-result.schema.json"));

    private static EvaluationResults Validate(string json)
    {
        using JsonDocument document = JsonDocument.Parse(json);
        return Schema.Value.Evaluate(
            document.RootElement,
            new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });
    }

    private static string Describe(EvaluationResults results) =>
        string.Join(
            Environment.NewLine,
            (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}")));

    // Walks an instance with its schema and records, per enum (by schema pointer), the values seen.
    private static void Visit(JsonNode root, JsonNode schema, string pointer, JsonNode? instance, Dictionary<string, HashSet<string>> seen)
    {
        if (instance is null)
            return;

        if (schema["$ref"] is JsonValue reference)
        {
            pointer = reference.GetValue<string>();
            Visit(root, Resolve(root, pointer), pointer, instance, seen);
        }

        if (schema["enum"] is JsonArray)
        {
            if (!seen.TryGetValue(pointer, out HashSet<string>? values))
                seen[pointer] = values = new HashSet<string>(StringComparer.Ordinal);
            values.Add(instance.ToJsonString());
        }

        if (schema["oneOf"] is JsonArray branches)
        {
            for (int i = 0; i < branches.Count; i++)
            {
                JsonNode branch = Resolve(root, branches[i]!);
                if (Matches(branch, instance))
                    Visit(root, branches[i]!, $"{pointer}/oneOf/{i}", instance, seen);
            }
        }

        if (instance is JsonObject obj && schema["properties"] is JsonObject properties)
        {
            foreach (KeyValuePair<string, JsonNode?> property in obj)
            {
                if (properties[property.Key] is JsonNode child)
                    Visit(root, child, $"{pointer}/properties/{property.Key}", property.Value, seen);
            }
        }

        if (instance is JsonArray array && schema["items"] is JsonNode items)
        {
            foreach (JsonNode? item in array)
                Visit(root, items, $"{pointer}/items", item, seen);
        }
    }

    // A oneOf branch matches when every const property it has equals the instance's.
    private static bool Matches(JsonNode branch, JsonNode instance) =>
        branch["properties"] is JsonObject properties
        && properties.All(p => p.Value?["const"] is not JsonNode constant
            || JsonNode.DeepEquals(constant, instance[p.Key]));

    private static void CollectEnums(JsonNode? node, string pointer, Dictionary<string, string[]> enums)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["enum"] is JsonArray values)
                    enums[pointer] = [.. values.Select(v => v!.ToJsonString())];
                foreach (KeyValuePair<string, JsonNode?> child in obj)
                    CollectEnums(child.Value, $"{pointer}/{child.Key}", enums);
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                    CollectEnums(array[i], $"{pointer}/{i}", enums);
                break;
        }
    }

    // A property named failure, stackTrace or runner (at any depth) or anything marked
    // x-xping-sensitive. Judged by the property name under its parent, since message and name are
    // legitimate here.
    private static void FindSensitive(JsonNode? node, string pointer, List<string> problems)
    {
        if (node is not JsonObject obj)
        {
            if (node is JsonArray array)
            {
                for (int i = 0; i < array.Count; i++)
                    FindSensitive(array[i], $"{pointer}/{i}", problems);
            }

            return;
        }

        if (obj.ContainsKey("x-xping-sensitive"))
            problems.Add($"{pointer} is marked x-xping-sensitive");
        if (obj["properties"] is JsonObject properties)
        {
            foreach (string name in properties.Select(p => p.Key))
            {
                if (name is "failure" or "stackTrace" or "runner")
                    problems.Add($"{pointer}/properties/{name}");
            }
        }

        foreach (KeyValuePair<string, JsonNode?> child in obj)
            FindSensitive(child.Value, $"{pointer}/{child.Key}", problems);
    }

    private static void FindUndescribed(JsonNode? node, string pointer, List<string> missing)
    {
        if (node is not JsonObject obj)
            return;

        if (obj["properties"] is JsonObject properties)
        {
            foreach (KeyValuePair<string, JsonNode?> property in properties)
            {
                // A bare $ref takes the description of what it points to.
                bool described = property.Value?["description"] is not null
                    || (property.Value is JsonObject { Count: 1 } reference && reference.ContainsKey("$ref"));
                if (!described)
                    missing.Add($"{pointer}/properties/{property.Key}");
            }
        }

        foreach (KeyValuePair<string, JsonNode?> child in obj)
        {
            if (child.Value is JsonArray array)
            {
                for (int i = 0; i < array.Count; i++)
                    FindUndescribed(array[i], $"{pointer}/{child.Key}/{i}", missing);
            }
            else
            {
                FindUndescribed(child.Value, $"{pointer}/{child.Key}", missing);
            }
        }
    }

    private static void FindOpen(JsonNode? node, string pointer, List<string> open)
    {
        if (node is not JsonObject obj)
            return;

        bool closed = obj["additionalProperties"] is JsonValue value && !value.GetValue<bool>();
        if (obj["properties"] is not null && !closed)
            open.Add(pointer);

        foreach (KeyValuePair<string, JsonNode?> child in obj)
        {
            if (child.Value is JsonArray array)
            {
                for (int i = 0; i < array.Count; i++)
                    FindOpen(array[i], $"{pointer}/{child.Key}/{i}", open);
            }
            else
            {
                FindOpen(child.Value, $"{pointer}/{child.Key}", open);
            }
        }
    }

    private static JsonNode Resolve(JsonNode root, string pointer) =>
        root["$defs"]![pointer.Split('/')[^1]]!;

    private static JsonNode Resolve(JsonNode root, JsonNode node) =>
        node["$ref"] is JsonValue reference ? Resolve(root, reference.GetValue<string>()) : node;
}
