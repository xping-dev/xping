// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Xping.Core.Rules;

namespace Xping.Core.Config;

/// <summary>
/// Builds the model from a tree that passed every check, so every value has its schema type and
/// every pattern parses.
/// </summary>
internal static class ConfigBinder
{
    internal static XpingConfig Bind(JsonObject root, YamlTree tree)
    {
        XpingConfig defaults = XpingConfig.Default;
        var policy = root["policy"] as JsonObject;
        return new XpingConfig(
            root["schemaVersion"]!.GetValue<string>(),
            new PolicyConfig(
                policy is null ? PolicyLayer.Empty : Layer(policy),
                policy?["agents"] is JsonObject agents ? Layer(agents) : null),
            [.. Items(root["overrides"]).Select(o => new PolicyOverride(
                Globs(o.Item["paths"])!, Layer((JsonObject)o.Item["policy"]!), Line(tree, "/overrides", o.Index)))],
            [.. Items(root["suppressions"]).Select(s => Suppression(s.Item, Line(tree, "/suppressions", s.Index)))],
            Globs(root["results"]) ?? [],
            History(root["history"] as JsonObject, defaults.History),
            Analysis(root["analysis"] as JsonObject),
            new CaptureConfig((root["capture"] as JsonObject)?["rerunCommand"]?.GetValue<string>()));
    }

    private static PolicyLayer Layer(JsonObject layer) => new(
        layer["default"] is JsonNode level ? Level(level) : null,
        (layer["categories"] as JsonObject ?? []).ToDictionary(c => Category(c.Key), c => Level(c.Value!)),
        (layer["rules"] as JsonObject ?? []).ToDictionary(r => r.Key, r => Level(r.Value!), StringComparer.Ordinal));

    private static Suppression Suppression(JsonObject item, int line)
    {
        SuppressionTarget target = item["test"] is JsonNode test
            ? new TestTarget(test.GetValue<string>())
            : new PathTarget(Glob(item["path"]!));
        return new Suppression(
            [.. item["rules"]!.AsArray().Select(r => r!.GetValue<string>())],
            target,
            item["reason"]!.GetValue<string>(),
            line);
    }

    private static HistoryConfig History(JsonObject? history, HistoryConfig defaults) => history is null
        ? defaults
        : new HistoryConfig(
            history["ref"]?.GetValue<string>() ?? defaults.Ref,
            history["retainDays"]?.GetValue<int>() ?? defaults.RetainDays,
            history["window"]?.GetValue<int>() ?? defaults.Window,
            history["failureMessages"]?.GetValue<string>() switch
            {
                null => defaults.FailureMessages,
                "excerpt" => FailureMessages.Excerpt,
                _ => FailureMessages.None,
            });

    private static AnalysisConfig Analysis(JsonObject? analysis) => analysis is null
        ? AnalysisConfig.Default
        : new AnalysisConfig(
            Globs(analysis["tests"]),
            Globs(analysis["production"]),
            Globs(analysis["snapshots"]) ?? AnalysisConfig.Default.Snapshots);

    private static List<GlobPattern>? Globs(JsonNode? list) =>
        list is JsonArray array ? [.. array.Select(p => Glob(p!))] : null;

    private static GlobPattern Glob(JsonNode pattern) => GlobPattern.TryParse(pattern.GetValue<string>(), out _)!;

    private static PolicyLevel Level(JsonNode level) => level.GetValue<string>() switch
    {
        "off" => PolicyLevel.Off,
        "info" => PolicyLevel.Info,
        "warn" => PolicyLevel.Warn,
        "block" => PolicyLevel.Block,
        string other => throw new InvalidOperationException($"'{other}' passed the schema as a level."),
    };

    private static RuleCategory Category(string name) => name switch
    {
        "weakening" => RuleCategory.Weakening,
        "triage" => RuleCategory.Triage,
        "fingerprint" => RuleCategory.Fingerprint,
        "review" => RuleCategory.Review,
        "pipeline" => RuleCategory.Pipeline,
        _ => throw new InvalidOperationException($"'{name}' passed the schema as a category."),
    };

    private static IEnumerable<(JsonObject Item, int Index)> Items(JsonNode? list) =>
        list is JsonArray array ? array.Select((item, i) => ((JsonObject)item!, i)) : [];

    private static int Line(YamlTree tree, string list, int index) =>
        tree.ValueAt(ConfigPaths.Child(list, index)).Line;
}
