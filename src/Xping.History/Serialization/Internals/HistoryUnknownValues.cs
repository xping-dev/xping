// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;

namespace Xping.History.Serialization.Internals;

/// <summary>
/// Spec 006 §4's rule for enum values a newer minor may add, applied to the tree before it is
/// validated: an unknown optional value reads as absent. The blocks history shares with sessions
/// (environment, timeout budget, signature) follow Spec 001 §5 for their own required values, as
/// session files do. Any other unknown required value is left for the schema to refuse.
/// </summary>
internal static class HistoryUnknownValues
{
    public static void Apply(JsonObject root, string kind)
    {
        switch (kind)
        {
            case HistoryKinds.Run:
                ApplyToRun(root);
                break;
            case HistoryKinds.Shard:
                ApplyToShard(root);
                break;
        }
    }

    private static void ApplyToRun(JsonObject run)
    {
        if (run["environment"] is JsonObject environment)
        {
            if (IsUnknown<EnvironmentKeySource>(environment, "keySource"))
                environment["keySource"] = WireNames<EnvironmentKeySource>.Of(EnvironmentKeySource.Auto);

            if (environment["runnerClass"] is JsonObject runnerClass)
            {
                DropIfUnknown<RunnerOs>(runnerClass, "os");
                DropIfUnknown<RunnerArch>(runnerClass, "arch");
            }

            if (environment["runner"] is JsonObject runner)
                DropIfUnknown<RunnerType>(runner, "type");
        }

        foreach (JsonObject test in Objects(run["tests"]))
        {
            if (test["timeoutBudget"] is JsonObject budget && IsUnknown<TimeoutBudgetKind>(budget, "kind"))
                test.Remove("timeoutBudget");

            foreach (JsonObject attempt in Objects(test["attempts"]))
            {
                if (attempt["signature"] is JsonObject signature && !KeepSignature(signature))
                    attempt.Remove("signature");
            }
        }
    }

    private static void ApplyToShard(JsonObject shard)
    {
        foreach (JsonObject entry in Objects(shard["entries"]))
        {
            if (entry["window"] is not JsonArray window)
                continue;

            foreach (JsonNode? sample in window)
            {
                if (sample is JsonArray { Count: 5 } values && values[4] is JsonObject signature && !KeepSignature(signature))
                    values.RemoveAt(4);
            }
        }
    }

    /// <returns>False when the signature has to go: one in an unknown dialect compares with nothing.</returns>
    private static bool KeepSignature(JsonObject signature)
    {
        if (IsUnknown<SignatureDialect>(signature, "dialect"))
            return false;

        if (IsUnknown<SignatureQuality>(signature, "quality"))
            signature["quality"] = WireNames<SignatureQuality>.Of(SignatureQuality.Degraded);

        DropIfUnknown<FailureSite>(signature, "site");
        return true;
    }

    private static IEnumerable<JsonObject> Objects(JsonNode? array) =>
        array is JsonArray items ? items.OfType<JsonObject>() : [];

    private static void DropIfUnknown<TEnum>(JsonObject owner, string property)
        where TEnum : struct, Enum
    {
        if (IsUnknown<TEnum>(owner, property))
            owner.Remove(property);
    }

    // Only a string counts as unknown: a number or an object where a name belongs is a broken file,
    // not a newer one, and the schema refuses it.
    private static bool IsUnknown<TEnum>(JsonObject owner, string property)
        where TEnum : struct, Enum =>
        owner[property] is JsonValue value
        && value.GetValueKind() == JsonValueKind.String
        && !WireNames<TEnum>.IsKnown(value.GetValue<string>());
}
