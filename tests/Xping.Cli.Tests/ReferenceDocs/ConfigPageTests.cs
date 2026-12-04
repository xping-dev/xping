// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Xping.Testing;

namespace Xping.Cli.Tests.ReferenceDocs;

// Spec 046 §5: config.md from the schema.
public sealed class ConfigPageTests
{
    private static readonly string Schema = File.ReadAllText(RepositoryPaths.Combine("schema", "config.schema.json"));
    private static readonly string Sample = File.ReadAllText(RepositoryPaths.Combine("samples", "config", "full.xping.yml"));

    private static string Page => ConfigPage.Render(Schema, Sample).Content;

    [Fact]
    public void EverySchemaKeyHasASection()
    {
        string[] headings =
        [
            .. Page.Split('\n')
                .Where(line => line.StartsWith("### `", StringComparison.Ordinal))
                .Select(line => line[5..^1]),
        ];

        Assert.Equal(KeyPaths(), headings);
    }

    [Fact]
    public void ConstraintBranchesRenderAsOneLine()
    {
        string page = Page;

        Assert.Contains("Exactly one of `test`, `path`.", Section(page, "suppressions[]"), StringComparison.Ordinal);
        Assert.Contains("At least one of `default`, non-empty `categories`, non-empty `rules`.", Section(page, "policy.agents"), StringComparison.Ordinal);
        Assert.Contains("At least one of `default`, non-empty `categories`, non-empty `rules`.", Section(page, "overrides[].policy"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownSchemaKeywordThrows()
    {
        JsonObject schema = JsonNode.Parse(Schema)!.AsObject();
        schema["properties"]!["history"]!["if"] = new JsonObject { ["required"] = new JsonArray("ref") };

        InvalidDataException e = Assert.Throws<InvalidDataException>(() => ConfigPage.Render(schema.ToJsonString(), Sample));
        Assert.Contains("if", e.Message, StringComparison.Ordinal);
        Assert.Contains("history", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ABranchWithATypeThrows()
    {
        JsonObject schema = JsonNode.Parse(Schema)!.AsObject();
        schema["properties"]!["suppressions"]!["items"]!["oneOf"]!.AsArray().Add(new JsonObject { ["type"] = "string" });

        Assert.Throws<InvalidDataException>(() => ConfigPage.Render(schema.ToJsonString(), Sample));
    }

    [Fact]
    public void TheExampleIsTheFullSample() =>
        Assert.Contains("## Example\n\n```yaml\n" + Sample.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') + "\n```\n", Page, StringComparison.Ordinal);

    [Fact]
    public void ASectionShowsTypeRequiredDefaultAndValues()
    {
        string page = Page;

        Assert.Contains("- Required: yes", Section(page, "schemaVersion"), StringComparison.Ordinal);
        Assert.DoesNotContain("Required", Section(page, "policy"), StringComparison.Ordinal);
        Assert.Contains("- Values: 10 to 10000\n- Default: `100`", Section(page, "history.window"), StringComparison.Ordinal);
        Assert.Contains("- Type: level (string)\n- Values: `off`, `info`, `warn`, `block`", Section(page, "policy.default"), StringComparison.Ordinal);
        Assert.Contains("- Default: `[\"**/*.verified.*\", \"**/__snapshots__/**\", \"**/*.snap\"]`", Section(page, "analysis.snapshots"), StringComparison.Ordinal);
        Assert.Contains("fp:\\<value\\>", Section(page, "suppressions[].test"), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("{}", "{}")]
    [InlineData("[]", "[]")]
    [InlineData("\"warn\"", "warn")]
    [InlineData("90", "90")]
    [InlineData("[\"**/*.snap\", \"tests/**\"]", "[\"**/*.snap\", tests/**]")]
    [InlineData("\"1.0\"", "\"1.0\"")]
    [InlineData("\"a: b\"", "\"a: b\"")]
    public void DefaultsAreYamlFlow(string json, string yaml) =>
        Assert.Equal(yaml, ConfigPage.Yaml(JsonNode.Parse(json)!));

    private static string Section(string page, string path)
    {
        int start = page.IndexOf($"### `{path}`\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No section for {path}.");
        int end = page.IndexOf("\n#", start + 1, StringComparison.Ordinal);
        return page[start..(end < 0 ? page.Length : end)];
    }

    // Every property path, independently of the renderer: through $ref, items and maps, never
    // into oneOf or anyOf branches.
    private static List<string> KeyPaths()
    {
        JsonObject root = JsonNode.Parse(Schema)!.AsObject();
        JsonObject defs = root["$defs"]!.AsObject();
        List<string> paths = [];
        Visit(root, "");
        return paths;

        JsonObject Resolve(JsonObject node) =>
            node["$ref"] is JsonValue reference ? defs[reference.GetValue<string>()["#/$defs/".Length..]]!.AsObject() : node;

        void Visit(JsonObject node, string path)
        {
            node = Resolve(node);
            if (node["properties"] is JsonObject properties)
            {
                foreach ((string name, JsonNode? child) in properties)
                {
                    string childPath = path.Length == 0 ? name : path + "." + name;
                    paths.Add(childPath);
                    Visit(child!.AsObject(), childPath);
                }
            }

            if (node["items"] is JsonObject items && Resolve(items)["properties"] is not null)
            {
                paths.Add(path + "[]");
                Visit(items, path + "[]");
            }

            if (node["additionalProperties"] is JsonObject value)
            {
                string title = Resolve(node["propertyNames"]!.AsObject())["title"]!.GetValue<string>();
                paths.Add($"{path}.<{title}>");
                Visit(value, $"{path}.<{title}>");
            }
        }
    }
}
