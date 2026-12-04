// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Rules;

namespace Xping.Cli.Tests.ReferenceDocs;

/// <summary><c>config.md</c>, from <c>schema/config.schema.json</c> and the full sample (Spec 046 §5).</summary>
internal static class ConfigPage
{
    public const string SchemaUrl = "https://docs.xping.io/schema/config.schema.json";

    // The keywords the schema uses today (§5). Anything else throws, so a schema change the page
    // can't show fails the test and whoever made it decides how to render it.
    private static readonly HashSet<string> Supported =
    [
        "$ref", "title", "description", "type", "properties", "additionalProperties", "propertyNames",
        "required", "items", "oneOf", "anyOf", "enum", "default", "pattern", "minimum", "maximum",
        "minLength", "maxLength", "minItems", "minProperties",
    ];

    private static readonly HashSet<string> RootOnly = ["$schema", "$id", "$defs", "x-xping-version"];

    public static GeneratedPage Render(string schemaText, string sampleText)
    {
        ArgumentNullException.ThrowIfNull(sampleText);
        JsonObject root = JsonNode.Parse(schemaText)?.AsObject()
            ?? throw new InvalidDataException("The config schema is not a JSON object.");
        var walker = new Walker(root);
        List<string> sections = [];
        walker.Walk("", root, required: false, isRoot: true, sections);

        List<string> blocks =
        [
            "# .xping.yml reference",
            Markdown.Escape(Text(root, "description") ?? throw new InvalidDataException("The schema root has no description.")),
            $"The JSON Schema for this file is <{SchemaUrl}>.",
            "On a pull request, `policy` is read from both the base branch and the pull request, and the stricter level wins, "
                + "so a pull request can't lower the policy that checks it.",
            "## Example",
            "```yaml\n" + sampleText.Replace("\r\n", "\n", StringComparison.Ordinal).TrimEnd('\n') + "\n```",
            "## Keys",
            .. sections,
            "## Rule IDs and categories",
            Markdown.Table(
                ["Rule", "Title", "Category", "Default", "Locked"],
                RuleCatalog.All.Select(rule => (IReadOnlyList<string>)
                [
                    $"[{rule.Id}](rules/{RulePages.FileName(rule)})",
                    Markdown.Escape(rule.Title),
                    RulePages.Category(rule.Category),
                    RulePages.Level(rule.DefaultLevel),
                    rule.LevelLocked ? "yes" : "no",
                ])),
        ];
        return ReferenceDocs.Page("config.md", blocks);
    }

    private static string? Text(JsonObject node, string key) =>
        node[key] is JsonValue value && value.TryGetValue(out string? text) ? text : null;

    private sealed class Walker(JsonObject root)
    {
        private readonly JsonObject _defs = root["$defs"]?.AsObject() ?? [];

        public void Walk(string path, JsonObject useSite, bool required, bool isRoot, List<string> sections)
        {
            Check(useSite, path, isRoot);
            JsonObject node = Resolve(useSite, path);

            if (!isRoot)
                sections.Add(Section(path, useSite, node, required));

            HashSet<string> requiredKeys = [.. Strings(node["required"])];
            if (node["properties"] is JsonObject properties)
            {
                foreach ((string name, JsonNode? child) in properties)
                    Walk(Join(path, name), Object(child, Join(path, name)), requiredKeys.Contains(name), isRoot: false, sections);
            }

            if (node["items"] is JsonObject items && Resolve(items, path + "[]")["properties"] is not null)
                Walk(path + "[]", items, required: false, isRoot: false, sections);

            if (node["additionalProperties"] is JsonObject value)
                Walk($"{path}.<{KeyTitle(node, path)}>", value, required: false, isRoot: false, sections);
        }

        private string Section(string path, JsonObject useSite, JsonObject node, bool required)
        {
            List<string> facts = [$"- Type: {TypeText(node, path)}"];
            if (required)
                facts.Add("- Required: yes");
            if (Values(node) is { } values)
                facts.Add("- Values: " + values);
            if (node["items"] is JsonObject items && Resolve(items, path + "[]") is var item && Values(item) is { } itemValues)
                facts.Add("- Each item: " + itemValues);
            if (node["propertyNames"] is JsonObject names && Values(Resolve(names, path)) is { } keyValues)
                facts.Add("- Keys: " + keyValues);
            if (node["default"] is { } defaultValue)
                facts.Add("- Default: " + Markdown.Code(Yaml(defaultValue)));

            string description = Text(useSite, "description") ?? Text(node, "description")
                ?? throw new InvalidDataException($"{path} has no description.");
            List<string> lines = [Markdown.Escape(description)];
            if (Constraint(node, path) is { } constraint)
                lines.Add(constraint);

            return $"### {Markdown.Code(path)}\n\n{string.Join(" ", lines)}\n\n{string.Join("\n", facts)}";
        }

        // oneOf and anyOf are constraints today, not alternative types (§5): each branch only
        // requires keys, and may add minProperties to one it requires.
        private static string? Constraint(JsonObject node, string path)
        {
            if (node["oneOf"] is JsonArray oneOf)
                return $"Exactly one of {string.Join(", ", Branches(oneOf, path + " oneOf"))}.";
            if (node["anyOf"] is JsonArray anyOf)
                return $"At least one of {string.Join(", ", Branches(anyOf, path + " anyOf"))}.";
            return null;
        }

        private static IEnumerable<string> Branches(JsonArray branches, string where)
        {
            foreach (JsonNode? branchNode in branches)
            {
                JsonObject branch = Object(branchNode, where);
                if (branch.Any(p => p.Key is not ("required" or "properties")))
                    throw new InvalidDataException($"A branch of {where} has {string.Join(", ", branch.Select(p => p.Key))}: only required and properties render.");

                string[] keys = Strings(branch["required"]);
                if (keys.Length != 1)
                    throw new InvalidDataException($"A branch of {where} requires {keys.Length} keys; the page shows one per branch.");

                string key = keys[0];
                bool nonEmpty = false;
                if (branch["properties"] is JsonObject properties)
                {
                    foreach ((string name, JsonNode? sub) in properties)
                    {
                        JsonObject subSchema = Object(sub, where);
                        if (name != key || subSchema.Any(p => p.Key is not ("description" or "minProperties")))
                            throw new InvalidDataException($"A branch of {where} declares {name} in a way the page can't show.");
                        nonEmpty = subSchema["minProperties"]?.GetValue<int>() >= 1;
                    }
                }

                yield return (nonEmpty ? "non-empty " : string.Empty) + Markdown.Code(key);
            }
        }

        private string TypeText(JsonObject node, string path)
        {
            string type = Text(node, "type") ?? throw new InvalidDataException($"{path} has no type.");
            string? title = Text(node, "title");
            string text = type switch
            {
                "string" or "integer" or "number" or "boolean" => type,
                "array" => "list, each item " + Article(TypeText(Resolve(Object(node["items"], path + "[]"), path + "[]"), path + "[]")),
                "object" when node["additionalProperties"] is JsonObject value =>
                    $"mapping from {KeyTitle(node, path)} to {TypeText(Resolve(value, path), path)}",
                "object" => "mapping",
                _ => throw new InvalidDataException($"{path} has type {type}, which the page can't show."),
            };
            return title is null || type == "array" ? text : $"{title} ({text})";
        }

        private static string Article(string text) =>
            (text.Length > 0 && "aeiou".Contains(text[0], StringComparison.Ordinal) ? "an " : "a ") + text;

        private string KeyTitle(JsonObject node, string path) =>
            node["propertyNames"] is JsonObject names && Text(Resolve(names, path), "title") is { } title
                ? title
                : throw new InvalidDataException($"The map {path} has no propertyNames title.");

        private static string? Values(JsonObject node)
        {
            List<string> parts = [];
            if (node["enum"] is JsonArray values)
                parts.Add(string.Join(", ", values.Select(v => Markdown.Code(v!.GetValue<string>()))));
            if (Text(node, "pattern") is { } pattern)
                parts.Add("matches " + Markdown.Code(pattern));
            if (Range(node, "minimum", "maximum", string.Empty) is { } range)
                parts.Add(range);
            if (Range(node, "minLength", "maxLength", " character") is { } length)
                parts.Add(length);
            if (Int(node, "minItems") is { } minItems)
                parts.Add($"at least {Count(minItems, "item")}");
            if (Int(node, "minProperties") is { } minProperties)
                parts.Add($"at least {Count(minProperties, "entry", "entries")}");
            return parts.Count == 0 ? null : string.Join("; ", parts);
        }

        // unit is singular ("" or " character"); it takes an s after any bound but 1.
        private static string? Range(JsonObject node, string minKey, string maxKey, string unit) =>
            (Int(node, minKey), Int(node, maxKey)) switch
            {
                ({ } min, { } max) => $"{N(min)} to {N(max)}{Plural(unit, max)}",
                ({ } min, null) => $"at least {N(min)}{Plural(unit, min)}",
                (null, { } max) => $"at most {N(max)}{Plural(unit, max)}",
                _ => null,
            };

        private static string Plural(string unit, int n) => unit.Length == 0 || n == 1 ? unit : unit + "s";

        private static string Count(int n, string one, string? many = null) =>
            $"{N(n)} {(n == 1 ? one : many ?? one + "s")}";

        private static string N(int n) => n.ToString(CultureInfo.InvariantCulture);

        private static int? Int(JsonObject node, string key) => node[key]?.GetValue<int>();

        private JsonObject Resolve(JsonObject useSite, string path)
        {
            if (Text(useSite, "$ref") is not { } reference)
                return useSite;

            const string Prefix = "#/$defs/";
            if (!reference.StartsWith(Prefix, StringComparison.Ordinal)
                || _defs[reference[Prefix.Length..]] is not JsonObject target)
            {
                throw new InvalidDataException($"{path}: $ref {reference} doesn't name a $defs entry.");
            }

            Check(target, reference, isRoot: false);
            JsonObject merged = Resolve(target, reference).DeepClone().AsObject();
            foreach ((string key, JsonNode? value) in useSite)
            {
                if (key != "$ref")
                    merged[key] = value?.DeepClone();
            }

            return merged;
        }

        private static void Check(JsonObject node, string path, bool isRoot)
        {
            foreach ((string key, _) in node)
            {
                if (!Supported.Contains(key) && !(isRoot && RootOnly.Contains(key)))
                    throw new InvalidDataException($"Schema keyword {key} at {(path.Length == 0 ? "the root" : path)} is not supported by the reference page.");
            }
        }

        private static JsonObject Object(JsonNode? node, string path) =>
            node as JsonObject ?? throw new InvalidDataException($"{path} is not a schema object.");

        private static string[] Strings(JsonNode? node) =>
            node is JsonArray array ? [.. array.Select(item => item!.GetValue<string>())] : [];

        private static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;
    }

    /// <summary>A schema default as YAML flow: <c>{}</c>, <c>[]</c>, <c>warn</c>, quoted where YAML needs it.</summary>
    public static string Yaml(JsonNode node) => node switch
    {
        JsonObject obj when obj.Count == 0 => "{}",
        JsonObject obj => "{" + string.Join(", ", obj.Select(p => $"{Scalar(p.Key)}: {Yaml(p.Value!)}")) + "}",
        JsonArray array => "[" + string.Join(", ", array.Select(item => Yaml(item!))) + "]",
        JsonValue value when value.GetValueKind() == JsonValueKind.String => Scalar(value.GetValue<string>()),
        JsonValue value => value.ToJsonString(),
        _ => throw new InvalidDataException("A default is null."),
    };

    // Plain when YAML reads it back as the same string; else double-quoted (JSON escapes are valid YAML).
    private static string Scalar(string text)
    {
        bool plain = text.Length > 0
            && !"-?:,[]{}#&*!|>'\"%@`".Contains(text[0], StringComparison.Ordinal)
            && !text.Contains(": ", StringComparison.Ordinal)
            && !text.Contains(" #", StringComparison.Ordinal)
            && text.IndexOfAny([',', '[', ']', '{', '}']) < 0
            && text.Trim() == text
            && !double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out _)
            && text is not ("true" or "false" or "null" or "~" or "yes" or "no" or "on" or "off");
        return plain ? text : JsonSerializer.Serialize(text);
    }
}
