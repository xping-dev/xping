// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Rules;

namespace Xping.Core.Config;

/// <summary>
/// The checks after the schema (Spec 005 §8): what JsonSchema.Net can't report in a usable shape
/// (test/path exclusivity, a policy that sets nothing), globs, the history branch, and the rule IDs.
/// Each looks only at values of the right type, so a value the schema refused isn't reported twice.
/// </summary>
internal static class ConfigChecks
{
    /// <summary>Every problem the checks find.</summary>
    /// <param name="tree">The converted file, with a mapping at the root.</param>
    /// <returns>The problems.</returns>
    internal static IEnumerable<ConfigProblem> Run(YamlTree tree)
    {
        var root = (JsonObject)tree.Root!;
        return [.. SchemaVersion(root, tree), .. Structure(root, tree), .. Globs(root, tree), .. HistoryRef(root, tree), .. RuleIds(root, tree)];
    }

    // The schema's anchored patterns run on .NET Regex, where '$' also matches before a final '\n', so
    // "2.0\n" or "XP001\n" passes the schema. Each pattern is re-checked here for that one case; any other
    // mismatch already has the schema's error.
    private static bool PassesSchemaOnlyByNewline(string value, Func<string, bool> exact) =>
        value.Length > 1 && value[^1] == '\n' && exact(value[..^1]);

    private static IEnumerable<ConfigProblem> SchemaVersion(JsonObject root, YamlTree tree)
    {
        if (AsString(root["schemaVersion"]) is { } version && PassesSchemaOnlyByNewline(version, IsVersionShaped))
        {
            yield return new(
                tree.ValueAt("/schemaVersion"),
                $"'{Escaped(version)}' is not a schema version; write \"major.minor\", such as \"1.0\"");
        }
    }

    private static bool IsVersionShaped(string text)
    {
        int dot = text.IndexOf('.', StringComparison.Ordinal);
        return dot > 0 && dot < text.Length - 1
            && text.AsSpan(0, dot).IndexOfAnyExceptInRange('0', '9') < 0
            && text.AsSpan(dot + 1).IndexOfAnyExceptInRange('0', '9') < 0;
    }

    private static IEnumerable<ConfigProblem> Structure(JsonObject root, YamlTree tree)
    {
        if (root["policy"] is JsonObject policy && policy["agents"] is JsonObject agents)
        {
            foreach (ConfigProblem problem in Layer(agents, "/policy/agents", tree))
                yield return problem;
        }

        foreach ((JsonObject item, string pointer) in Items(root["overrides"], "/overrides"))
        {
            if (item["policy"] is JsonObject layer)
            {
                foreach (ConfigProblem problem in Layer(layer, pointer + "/policy", tree))
                    yield return problem;
            }
        }

        foreach ((JsonObject item, string pointer) in Items(root["suppressions"], "/suppressions"))
        {
            bool test = item.ContainsKey("test");
            bool path = item.ContainsKey("path");
            if (test && path)
                yield return new(tree.KeyAt(pointer + "/path"), "suppression has both 'test' and 'path'; give exactly one");
            else if (!test && !path)
                yield return new(tree.ValueAt(pointer), "suppression has neither 'test' nor 'path'; give exactly one");
        }
    }

    // §2: a layer needs a default, or non-empty categories or rules. As the last matching override, an
    // empty one would mask an earlier entry while setting nothing.
    private static IEnumerable<ConfigProblem> Layer(JsonObject layer, string pointer, YamlTree tree)
    {
        bool hasEntry = layer.ContainsKey("default")
            || layer["categories"] is JsonObject { Count: > 0 }
            || layer["rules"] is JsonObject { Count: > 0 };
        if (!hasEntry)
        {
            yield return new(
                tree.ValueAt(pointer),
                $"{ConfigPaths.Display(pointer)} sets nothing; give it a default, or a non-empty categories or rules");
        }
    }

    private static IEnumerable<ConfigProblem> Globs(JsonObject root, YamlTree tree)
    {
        var lists = new List<(JsonNode? List, string Pointer)>
        {
            (root["results"], "/results"),
        };
        if (root["analysis"] is JsonObject analysis)
        {
            foreach (string key in new[] { "tests", "production", "snapshots" })
                lists.Add((analysis[key], "/analysis/" + key));
        }

        foreach ((JsonObject item, string pointer) in Items(root["overrides"], "/overrides"))
            lists.Add((item["paths"], pointer + "/paths"));

        var patterns = new List<(JsonNode? Value, string Pointer)>();
        foreach ((JsonNode? list, string pointer) in lists)
        {
            if (list is JsonArray array)
                patterns.AddRange(array.Select((value, i) => (value, ConfigPaths.Child(pointer, i))));
        }

        foreach ((JsonObject item, string pointer) in Items(root["suppressions"], "/suppressions"))
            patterns.Add((item["path"], pointer + "/path"));

        foreach ((JsonNode? value, string pointer) in patterns)
        {
            if (AsString(value) is { Length: > 0 } pattern && GlobPattern.TryParse(pattern, out string? error) is null)
                yield return new(tree.ValueAt(pointer), error!);
        }
    }

    private static IEnumerable<ConfigProblem> HistoryRef(JsonObject root, YamlTree tree)
    {
        if (root["history"] is JsonObject history
            && AsString(history["ref"]) is { Length: > 0 } name
            && BranchName.Problem(name) is { } problem)
        {
            yield return new(tree.ValueAt("/history/ref"), $"history.ref '{name}' is not a valid branch name: {problem}");
        }
    }

    // Pass 2's rule-ID check. A key that isn't even shaped like a rule ID has its error from the schema.
    private static IEnumerable<ConfigProblem> RuleIds(JsonObject root, YamlTree tree)
    {
        var maps = new List<(JsonNode? Map, string Pointer)>();
        if (root["policy"] is JsonObject policy)
        {
            maps.Add((policy["rules"], "/policy/rules"));
            if (policy["agents"] is JsonObject agents)
                maps.Add((agents["rules"], "/policy/agents/rules"));
        }

        foreach ((JsonObject item, string pointer) in Items(root["overrides"], "/overrides"))
        {
            if (item["policy"] is JsonObject layer)
                maps.Add((layer["rules"], pointer + "/policy/rules"));
        }

        foreach ((JsonNode? map, string pointer) in maps)
        {
            if (map is not JsonObject rules)
                continue;
            foreach (string id in rules.Select(r => r.Key).Where(IsUnknownRuleId))
                yield return new(tree.KeyAt(ConfigPaths.Child(pointer, id)), UnknownRule(id));
        }

        foreach ((JsonObject item, string pointer) in Items(root["suppressions"], "/suppressions"))
        {
            if (item["rules"] is not JsonArray ids)
                continue;
            for (int i = 0; i < ids.Count; i++)
            {
                if (AsString(ids[i]) is { } id && IsUnknownRuleId(id))
                    yield return new(tree.ValueAt(ConfigPaths.Child(pointer + "/rules", i)), UnknownRule(id));
            }
        }
    }

    // An ID the schema refused already has its error. One it let through by the trailing-newline gap
    // is not a rule ID; an exact one must be in the catalog.
    private static bool IsUnknownRuleId(string id) =>
        PassesSchemaOnlyByNewline(id, IsRuleIdShaped) || (IsRuleIdShaped(id) && RuleCatalog.Find(id) is null);

    private static bool IsRuleIdShaped(string id) =>
        id.Length == 5 && id.StartsWith("XP", StringComparison.Ordinal)
        && id.AsSpan(2).IndexOfAnyExceptInRange('0', '9') < 0;

    private static string UnknownRule(string id) =>
        IsRuleIdShaped(id)
            ? $"'{id}' is not a rule this Xping knows; the rules are {RuleCatalog.All[0].Id} to {RuleCatalog.All[^1].Id}"
            : $"'{Escaped(id)}' is not a rule ID; write XP and three digits, such as XP001";

    private static string Escaped(string value) => value.Replace("\n", "\\n", StringComparison.Ordinal);

    private static IEnumerable<(JsonObject Item, string Pointer)> Items(JsonNode? list, string pointer)
    {
        if (list is not JsonArray array)
            yield break;
        for (int i = 0; i < array.Count; i++)
        {
            if (array[i] is JsonObject item)
                yield return (item, ConfigPaths.Child(pointer, i));
        }
    }

    private static string? AsString(JsonNode? node) =>
        node is JsonValue value && value.GetValueKind() == JsonValueKind.String ? value.GetValue<string>() : null;
}
