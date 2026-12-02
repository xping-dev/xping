// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xping.History.Serialization.Internals;

/// <summary>
/// The wire names of an enum's values: <see cref="JsonStringEnumMemberNameAttribute"/> when set,
/// else camelCase, as every Xping contract writes them. Matched case-sensitively, as the schema does.
/// </summary>
/// <typeparam name="TEnum">The enum.</typeparam>
internal static class WireNames<TEnum>
    where TEnum : struct, Enum
{
    private static readonly Dictionary<TEnum, string> ByValue = typeof(TEnum)
        .GetFields(BindingFlags.Public | BindingFlags.Static)
        .ToDictionary(
            field => (TEnum)field.GetValue(null)!,
            field => field.GetCustomAttribute<JsonStringEnumMemberNameAttribute>()?.Name
                ?? JsonNamingPolicy.CamelCase.ConvertName(field.Name));

    private static readonly Dictionary<string, TEnum> ByName =
        ByValue.ToDictionary(pair => pair.Value, pair => pair.Key, StringComparer.Ordinal);

    public static string Of(TEnum value) => ByValue[value];

    public static bool IsKnown(string name) => ByName.ContainsKey(name);

    public static TEnum Parse(string name) =>
        ByName.TryGetValue(name, out TEnum value)
            ? value
            : throw new FormatException($"'{name}' is not a {typeof(TEnum).Name} value.");
}
