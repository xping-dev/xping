// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;

namespace Xping.Core.Facts;

/// <summary>
/// Applies §2's reading rules to the document tree before it is bound to the model: a <c>null</c>
/// is absent, and so is an unknown value of a closed enum (§5 says what happens to the object
/// that needed it).
/// </summary>
/// <remarks>
/// Only a string this version doesn't know counts as unknown. A number or a missing required value
/// is left for the deserializer to refuse: that is a broken file, not a newer one.
/// </remarks>
internal static class FactsUnknownValues
{
    public static void Apply(JsonObject root)
    {
        RemoveNulls(root);

        Each(root, "diagnostics", Diagnostic);
        Each(root, "files", File);
    }

    private static bool File(JsonObject file)
    {
        if (IsUnknown<FileChangeStatus>(file, "status"))
            return false;

        Side(file, "old");
        Side(file, "new");
        Each(file, "diagnostics", Diagnostic);
        return true;
    }

    private static void Side(JsonObject file, string name)
    {
        if (file[name] is not JsonObject side)
            return;

        // A side read as analyzed would make its missing tests look deleted; unknown is safer.
        if (IsUnknown<SideAnalysis>(side, "analysis"))
            side["analysis"] = Name(SideAnalysis.NotAnalyzed);
        DropIfUnknown<NotAnalyzedReason>(side, "notAnalyzedReason");

        if (side["analysis"] is JsonValue analysis
            && analysis.GetValueKind() == JsonValueKind.String
            && string.Equals(analysis.GetValue<string>(), Name(SideAnalysis.NotAnalyzed), StringComparison.OrdinalIgnoreCase))
        {
            side.Remove("tests");
        }

        Each(side, "tests", Test);
    }

    private static bool Test(JsonObject test)
    {
        // Disabled and skipped stay so: only the detail of how is lost.
        if (test["disabled"] is JsonObject disabled)
            DropIfUnknown<DisabledHow>(disabled, "how");
        if (test["skip"] is JsonObject skip)
            DropIfUnknown<SkipHow>(skip, "how");

        Each(test, "assertions", Assertion);
        Each(test, "timeouts", Timeout);
        Each(test, "constructions", c => !IsUnknown<ConstructionVia>(c, "via"));

        if (test["classUnderTest"] is JsonObject guess)
        {
            if (IsUnknown<Confidence>(guess, "confidence"))
                test.Remove("classUnderTest");
            else if (guess["from"] is JsonArray from)
                RemoveWhere(from, item => item is JsonValue value && IsUnknownName<ClassUnderTestSignal>(value));
        }

        return true;
    }

    private static bool Assertion(JsonObject assertion)
    {
        DropIfUnknown<AssertionLevel>(assertion, "level");
        if (assertion["subject"] is JsonObject subject)
            DropIfUnknown<SubjectAspect>(subject, "aspect");
        Each(assertion, "parameters", p => !IsUnknown<ParameterRole>(p, "role"));
        if (assertion["valueOrigin"] is JsonObject origin && IsUnknown<ValueOriginKind>(origin, "kind"))
            assertion.Remove("valueOrigin");
        return true;
    }

    private static bool Timeout(JsonObject timeout)
    {
        // Dropping the timeout would read as "timeout removed"; unresolved is never compared.
        if (timeout["value"] is JsonObject value && IsUnknown<TimeoutValueKind>(value, "kind"))
            timeout["value"] = new JsonObject { ["kind"] = Name(TimeoutValueKind.Unresolved) };
        return true;
    }

    private static bool Diagnostic(JsonObject diagnostic) => !IsUnknown<DiagnosticSeverity>(diagnostic, "severity");

    // Keeps the objects for which keep returns true; non-objects are left for the deserializer.
    private static void Each(JsonObject owner, string property, Func<JsonObject, bool> keep)
    {
        if (owner[property] is JsonArray items)
            RemoveWhere(items, item => item is JsonObject obj && !keep(obj));
    }

    private static void RemoveWhere(JsonArray items, Func<JsonNode?, bool> remove)
    {
        for (int i = items.Count - 1; i >= 0; i--)
        {
            if (remove(items[i]))
                items.RemoveAt(i);
        }
    }

    private static void RemoveNulls(JsonNode? node)
    {
        switch (node)
        {
            case JsonObject obj:
                foreach (string name in obj.Where(p => p.Value is null).Select(p => p.Key).ToList())
                    obj.Remove(name);
                foreach (KeyValuePair<string, JsonNode?> property in obj)
                    RemoveNulls(property.Value);
                break;
            case JsonArray array:
                RemoveWhere(array, item => item is null);
                foreach (JsonNode? item in array)
                    RemoveNulls(item);
                break;
        }
    }

    private static void DropIfUnknown<TEnum>(JsonObject owner, string property)
        where TEnum : struct, Enum
    {
        if (IsUnknown<TEnum>(owner, property))
            owner.Remove(property);
    }

    private static bool IsUnknown<TEnum>(JsonObject owner, string property)
        where TEnum : struct, Enum =>
        owner[property] is JsonValue value && IsUnknownName<TEnum>(value);

    private static bool IsUnknownName<TEnum>(JsonValue value)
        where TEnum : struct, Enum =>
        value.GetValueKind() == JsonValueKind.String && !Names<TEnum>.All.Contains(value.GetValue<string>());

    private static string Name<TEnum>(TEnum value)
        where TEnum : struct, Enum =>
        JsonNamingPolicy.CamelCase.ConvertName(value.ToString());

    private static class Names<TEnum>
        where TEnum : struct, Enum
    {
        // The enum converter reads names case-insensitively; this agrees with it.
        public static readonly HashSet<string> All = new(
            Enum.GetNames<TEnum>().Select(JsonNamingPolicy.CamelCase.ConvertName),
            StringComparer.OrdinalIgnoreCase);
    }
}
