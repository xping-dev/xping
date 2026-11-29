// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using Xping.Session.Models;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Executions;
using Xping.Session.Models.Runs;

namespace Xping.Session.Serialization.Internals;

/// <summary>
/// Applies Spec 001 §5's rules for enum values a newer minor may add, on the document tree before
/// it is bound to the model.
/// </summary>
/// <remarks>
/// Only a string this version doesn't know counts as unknown. Anything else that is wrong (a number,
/// a missing required value) is left for the deserializer to refuse, because it is not a newer file
/// but a broken one. The tree is parsed with case-insensitive names, so lookups here are too.
/// </remarks>
internal static class UnknownValues
{
    public static void Apply(JsonObject session, List<SkippedExecution> skipped)
    {
        if (IsUnknown<TestSessionState>(session, "state"))
            session["state"] = Name(TestSessionState.Partial);

        if (session["run"] is JsonObject run && IsUnknown<CiProvider>(run, "provider"))
            session.Remove("run");

        if (session["environment"] is JsonObject environment)
            ApplyToEnvironment(environment);

        if (session["executions"] is not JsonArray executions)
            return;

        var unusable = new List<int>();

        for (int index = 0; index < executions.Count; index++)
        {
            if (executions[index] is not JsonObject execution)
                continue;

            string? reason = ApplyToExecution(execution);
            if (reason is null)
                continue;

            unusable.Add(index);
            skipped.Add(new SkippedExecution(index, reason));
        }

        for (int i = unusable.Count - 1; i >= 0; i--)
            executions.RemoveAt(unusable[i]);
    }

    private static void ApplyToEnvironment(JsonObject environment)
    {
        if (IsUnknown<EnvironmentKeySource>(environment, "keySource"))
            environment["keySource"] = Name(EnvironmentKeySource.Auto);

        if (environment["runnerClass"] is JsonObject runnerClass)
        {
            DropIfUnknown<RunnerOs>(runnerClass, "os");
            DropIfUnknown<RunnerArch>(runnerClass, "arch");
        }

        if (environment["runner"] is JsonObject runner)
            DropIfUnknown<RunnerType>(runner, "type");
    }

    /// <returns>Why the execution can't be read, or <see langword="null"/> when it can.</returns>
    private static string? ApplyToExecution(JsonObject execution)
    {
        if (IsUnknown<TestOutcome>(execution, "outcome"))
            return Unknown(execution, "outcome");

        JsonObject? attempt = execution["attempt"] as JsonObject;
        if (attempt is not null && IsUnknown<AttemptOrigin>(attempt, "origin"))
            return Unknown(attempt, "attempt.origin", "origin");

        JsonObject? identity = execution["identity"] as JsonObject;
        if (identity is not null && IsUnknown<IdentityKeyKind>(identity, "keyKind"))
            return Unknown(identity, "identity.keyKind", "keyKind");

        if (identity is not null)
            DropIfUnknown<CaseIdSource>(identity, "caseIdSource");

        if (execution["timeoutBudget"] is JsonObject budget && IsUnknown<TimeoutBudgetKind>(budget, "kind"))
            execution.Remove("timeoutBudget");

        if (execution["failure"] is JsonObject failure)
        {
            DropIfUnknown<FailureSite>(failure, "site");

            if (failure["signature"] is JsonObject signature)
            {
                if (IsUnknown<SignatureDialect>(signature, "dialect"))
                {
                    // A signature in a dialect this version doesn't know can't be compared with anything.
                    failure.Remove("signature");
                }
                else
                {
                    if (IsUnknown<SignatureQuality>(signature, "quality"))
                        signature["quality"] = Name(SignatureQuality.Degraded);

                    DropIfUnknown<FailureSite>(signature, "site");
                }
            }
        }

        return null;
    }

    private static string Unknown(JsonObject owner, string path, string? property = null) =>
        $"Unknown {path} '{owner[property ?? path]!.GetValue<string>()}'.";

    private static void DropIfUnknown<TEnum>(JsonObject owner, string property)
        where TEnum : struct, Enum
    {
        if (IsUnknown<TEnum>(owner, property))
            owner.Remove(property);
    }

    private static bool IsUnknown<TEnum>(JsonObject owner, string property)
        where TEnum : struct, Enum =>
        owner[property] is JsonValue value
        && value.GetValueKind() == JsonValueKind.String
        && !Names<TEnum>.All.Contains(value.GetValue<string>());

    private static string Name<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        Names<TEnum>.Of(value);

    /// <summary>The wire names of an enum's values, as the serializer writes them.</summary>
    private static class Names<TEnum>
        where TEnum : struct, Enum
    {
        private static readonly Dictionary<string, string> ByMember = typeof(TEnum)
            .GetFields(BindingFlags.Public | BindingFlags.Static)
            .ToDictionary(
                field => field.Name,
                field => field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name
                    ?? JsonNamingPolicy.CamelCase.ConvertName(field.Name),
                StringComparer.Ordinal);

        // The serializer reads enum values case-insensitively, so this does too.
        public static readonly HashSet<string> All = new(ByMember.Values, StringComparer.OrdinalIgnoreCase);

        public static string Of(TEnum value) => ByMember[value.ToString()];
    }
}
