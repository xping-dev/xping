// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Xping.Core.Config;
using Xping.Testing;

namespace Xping.Core.Tests.Config;

public sealed class ConfigSchemaTests
{
    private static JsonObject Schema() =>
        (JsonObject)JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("schema", "config.schema.json")))!;

    [Fact]
    public void TheEmbeddedSchemaIsTheSchemaFile()
    {
        Assert.Equal(File.ReadAllText(RepositoryPaths.Combine("schema", "config.schema.json")), ConfigSchema.Text);
        Assert.Equal("urn:xping:schema:config:v1", Schema()["$id"]!.GetValue<string>());
        Assert.Equal("https://json-schema.org/draft/2020-12/schema", Schema()["$schema"]!.GetValue<string>());
    }

    [Fact]
    public void TheSchemaDefaultsMatchTheDefaultConfig()
    {
        JsonObject properties = Schema()["properties"]!.AsObject();
        XpingConfig defaults = XpingConfig.Default;
        JsonObject history = properties["history"]!["properties"]!.AsObject();

        Assert.Equal(defaults.History.Ref, history["ref"]!["default"]!.GetValue<string>());
        Assert.Equal(defaults.History.RetainDays, history["retainDays"]!["default"]!.GetValue<int>());
        Assert.Equal(defaults.History.Window, history["window"]!["default"]!.GetValue<int>());
        Assert.Equal(FailureMessages.None, defaults.History.FailureMessages);
        Assert.Equal("none", history["failureMessages"]!["default"]!.GetValue<string>());
        Assert.Equal(
            defaults.Analysis.Snapshots.Select(g => g.Pattern),
            properties["analysis"]!["properties"]!["snapshots"]!["default"]!.AsArray().Select(n => n!.GetValue<string>()));
        Assert.Null(defaults.Analysis.Tests);
        Assert.Null(defaults.Analysis.Production);
        foreach (string list in new[] { "overrides", "suppressions", "results" })
            Assert.Empty(properties[list]!["default"]!.AsArray());
        Assert.Empty(defaults.Overrides);
        Assert.Empty(defaults.Suppressions);
        Assert.Empty(defaults.Results);
        Assert.Empty(properties["policy"]!["properties"]!["categories"]!["default"]!.AsObject());
        Assert.Empty(properties["policy"]!["properties"]!["rules"]!["default"]!.AsObject());
        Assert.Null(defaults.Policy.Base.Default);
        Assert.Null(defaults.Policy.Agents);
        Assert.Null(defaults.Capture.RerunCommand);
        Assert.Equal(XpingConfig.CurrentSchemaVersion, defaults.SchemaVersion);
    }

    [Fact]
    public void EverySchemaPropertyHasADescription()
    {
        var missing = new List<string>();
        Walk(Schema(), "#", missing);

        Assert.Empty(missing);
    }

    [Fact]
    public void EveryObjectIsClosed()
    {
        var open = new List<string>();
        WalkObjects(Schema(), "#", open);

        Assert.Empty(open);
    }

    private static void Walk(JsonNode? node, string path, List<string> missing)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["properties"] is JsonObject properties)
                {
                    foreach (KeyValuePair<string, JsonNode?> property in properties)
                    {
                        if (property.Value?["description"] is null)
                            missing.Add(path + "/properties/" + property.Key);
                    }
                }

                foreach (KeyValuePair<string, JsonNode?> child in obj)
                    Walk(child.Value, path + "/" + child.Key, missing);
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                    Walk(array[i], path + "/" + i, missing);
                break;
        }
    }

    // An object with fixed properties must refuse others; maps (propertyNames) are closed by their names.
    private static void WalkObjects(JsonNode? node, string path, List<string> open)
    {
        switch (node)
        {
            case JsonObject obj:
                if (obj["type"]?.GetValue<string>() == "object" && obj["propertyNames"] is null
                    && obj["additionalProperties"]?.GetValue<bool>() != false)
                {
                    open.Add(path);
                }

                foreach (KeyValuePair<string, JsonNode?> child in obj)
                    WalkObjects(child.Value, path + "/" + child.Key, open);
                break;
            case JsonArray array:
                for (int i = 0; i < array.Count; i++)
                    WalkObjects(array[i], path + "/" + i, open);
                break;
        }
    }
}
