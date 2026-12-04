// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xping.Core.Policy;
using Xping.Core.Rules;

namespace Xping.Core.Config;

/// <summary>
/// The checks after the schema (Spec 005 §8): what JsonSchema.Net can't report in a usable shape
/// (test/path exclusivity, a policy that sets nothing), globs, the history branch, and the rule IDs.
/// Each looks only at values of the right type, so a value the schema refused isn't reported twice.
/// </summary>
internal static partial class ConfigChecks
{
    /// <summary>Every problem the checks find.</summary>
    /// <param name="tree">The converted file, with a mapping at the root.</param>
    /// <returns>The problems.</returns>
    internal static IEnumerable<ConfigProblem> Run(YamlTree tree)
    {
        var root = (JsonObject)tree.Root!;
        return
        [
            .. SchemaVersion(root, tree), .. Structure(root, tree), .. Globs(root, tree), .. HistoryRef(root, tree),
            .. RuleIds(root, tree), .. LockedRules(root, tree), .. Overlay(root, tree),
        ];
    }

    // Why each locked rule is locked, for the message (Spec 004 §3.2).
    private static readonly Dictionary<string, string> LockReasons = new(StringComparer.Ordinal)
    {
        [Rules.RuleIds.FailureTriage] = "failure triage never gates",
    };

    // Pass 2, §6.1: no entry may name a locked rule or its category. Every layer that can, root,
    // overlay and each override's.
    private static IEnumerable<ConfigProblem> LockedRules(JsonObject root, YamlTree tree)
    {
        foreach ((JsonObject layer, string pointer) in Layers(root))
        {
            if (layer["rules"] is JsonObject rules)
            {
                foreach (string id in rules.Select(r => r.Key))
                {
                    if (RuleCatalog.Find(id) is { LevelLocked: true } rule)
                        yield return new(tree.KeyAt(ConfigPaths.Child(pointer + "/rules", id)), Locked(rule, id));
                }
            }

            if (layer["categories"] is JsonObject categories)
            {
                foreach (string name in categories.Select(c => c.Key))
                {
                    if (ConfigValues.Category(name) is { } category
                        && RuleCatalog.All.FirstOrDefault(r => r.Category == category && r.LevelLocked) is { } rule)
                    {
                        yield return new(tree.KeyAt(ConfigPaths.Child(pointer + "/categories", name)), Locked(rule, name));
                    }
                }
            }
        }
    }

    private static string Locked(RuleDescriptor rule, string named)
    {
        string level = ConfigValues.Name(rule.DefaultLevel);
        string why = LockReasons.TryGetValue(rule.Id, out string? reason) ? $" ({reason})" : string.Empty;
        return string.Equals(named, rule.Id, StringComparison.Ordinal)
            ? $"{rule.Id} can't be configured: its level is fixed at {level}{why}"
            : $"category '{named}' can't be configured: {rule.Id}'s level is fixed at {level}{why}";
    }

    // Pass 2, §6.1: an overlay entry may not be lower than the root policy for any rule it decides,
    // scope by scope. Overrides are not consulted. Locked rules are skipped: no default applies to
    // them and naming them is already an error.
    private static IEnumerable<ConfigProblem> Overlay(JsonObject root, YamlTree tree)
    {
        if (root["policy"] is not JsonObject policy || policy["agents"] is not JsonObject agents)
            yield break;

        PolicyLevel? rootDefault = ConfigValues.Level(AsString(policy["default"]));
        Dictionary<RuleCategory, PolicyLevel> rootCategories = CategoryLevels(policy["categories"]);
        Dictionary<string, PolicyLevel> rootRules = RuleLevels(policy["rules"]);
        PolicyLevel? overlayDefault = ConfigValues.Level(AsString(agents["default"]));
        Dictionary<RuleCategory, PolicyLevel> overlayCategories = CategoryLevels(agents["categories"]);
        Dictionary<string, PolicyLevel> overlayRules = RuleLevels(agents["rules"]);
        RuleDescriptor[] rules = [.. RuleCatalog.All.Where(r => !r.LevelLocked)];

        foreach ((string id, PolicyLevel level) in overlayRules)
        {
            RuleDescriptor rule = RuleCatalog.Find(id)!;
            if (rule.LevelLocked)
                continue;
            (PolicyLevel floor, string source) = rootRules.TryGetValue(id, out PolicyLevel r) ? (r, $"policy.rules.{id}")
                : rootCategories.TryGetValue(rule.Category, out PolicyLevel c) ? (c, $"policy.categories.{ConfigValues.Name(rule.Category)}")
                : rootDefault is { } d ? (d, "policy.default")
                : (rule.DefaultLevel, "its catalog default");
            if (level < floor)
                yield return Lower(tree, $"/policy/agents/rules/{id}", $"agents.rules.{id}", level, rule, "level", floor, source);
        }

        foreach ((RuleCategory category, PolicyLevel level) in overlayCategories)
        {
            string name = ConfigValues.Name(category);
            foreach (RuleDescriptor rule in rules.Where(r => r.Category == category && !overlayRules.ContainsKey(r.Id)))
            {
                (PolicyLevel floor, string source) = rootCategories.TryGetValue(category, out PolicyLevel c) ? (c, $"policy.categories.{name}")
                    : rootDefault is { } d ? (d, "policy.default")
                    : (rule.DefaultLevel, "its catalog default");
                if (level < floor)
                {
                    yield return Lower(tree, $"/policy/agents/categories/{name}", $"agents.categories.{name}", level, rule, "category level", floor, source);
                    break;
                }
            }
        }

        if (overlayDefault is { } overlay)
        {
            foreach (RuleDescriptor rule in rules.Where(r => !overlayRules.ContainsKey(r.Id) && !overlayCategories.ContainsKey(r.Category)))
            {
                (PolicyLevel floor, string source) = rootDefault is { } d ? (d, "policy.default") : (rule.DefaultLevel, "its catalog default");
                if (overlay < floor)
                {
                    yield return Lower(tree, "/policy/agents/default", "agents.default", overlay, rule, "default", floor, source);
                    break;
                }
            }
        }
    }

    // ".xping.yml:12:5: agents.default 'info' is lower than XP001's root default ('warn', its catalog
    // default); the agent policy can only raise levels".
    private static ConfigProblem Lower(
        YamlTree tree, string pointer, string entry, PolicyLevel level, RuleDescriptor rule, string scope, PolicyLevel floor, string source) =>
        new(
            tree.KeyAt(pointer),
            $"{entry} '{ConfigValues.Name(level)}' is lower than {rule.Id}'s root {scope} ('{ConfigValues.Name(floor)}', {source}); "
            + "the agent policy can only raise levels");

    // The valid entries of a level map; anything the schema or the rule-ID check refused is skipped.
    private static Dictionary<RuleCategory, PolicyLevel> CategoryLevels(JsonNode? map)
    {
        var levels = new Dictionary<RuleCategory, PolicyLevel>();
        foreach ((string name, PolicyLevel level) in Levels(map))
        {
            if (ConfigValues.Category(name) is { } category)
                levels[category] = level;
        }

        return levels;
    }

    private static Dictionary<string, PolicyLevel> RuleLevels(JsonNode? map) =>
        Levels(map).Where(e => RuleCatalog.Find(e.Name) is not null)
            .ToDictionary(e => e.Name, e => e.Level, StringComparer.Ordinal);

    private static IEnumerable<(string Name, PolicyLevel Level)> Levels(JsonNode? map)
    {
        if (map is not JsonObject entries)
            yield break;
        foreach ((string name, JsonNode? value) in entries)
        {
            if (ConfigValues.Level(AsString(value)) is { } level)
                yield return (name, level);
        }
    }

    private static IEnumerable<(JsonObject Layer, string Pointer)> Layers(JsonObject root)
    {
        if (root["policy"] is JsonObject policy)
        {
            yield return (policy, "/policy");
            if (policy["agents"] is JsonObject agents)
                yield return (agents, "/policy/agents");
        }

        foreach ((JsonObject item, string pointer) in Items(root["overrides"], "/overrides"))
        {
            if (item["policy"] is JsonObject layer)
                yield return (layer, pointer + "/policy");
        }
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

            // Spec 019 §6.6: a reason of only control or format characters (`\u200B`) passes the
            // schema's \S but is no reason. A reason the schema already refused isn't reported twice.
            if (AsString(item["reason"]) is { } reason
                && HasNonSpace().IsMatch(reason)
                && SuppressionReasons.Clean(reason).Length == 0)
            {
                yield return new(tree.ValueAt(pointer + "/reason"), "suppression has no reason");
            }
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
            yield return new(tree.ValueAt("/history/ref"), BranchName.Message(name, problem));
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

    // The schema's pattern for a reason, so the reason check only sees reasons the schema accepted.
    [GeneratedRegex(@"\S", RegexOptions.CultureInvariant)]
    private static partial Regex HasNonSpace();
}
