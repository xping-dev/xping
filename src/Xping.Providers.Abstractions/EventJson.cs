// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;

namespace Xping.Providers;

/// <summary>Tolerant reads from a payload: a missing or mistyped property is <see langword="null"/>.</summary>
internal static class EventJson
{
    /// <summary>The object at <paramref name="name"/>, or <see langword="null"/>.</summary>
    public static JsonElement? Child(this JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
            && element.TryGetProperty(name, out JsonElement child)
            && child.ValueKind == JsonValueKind.Object
            ? child
            : null;

    /// <summary>The string or number at a path of property names, as text; else <see langword="null"/>.</summary>
    public static string? Text(this JsonElement element, params ReadOnlySpan<string> path)
    {
        JsonElement current = element;
        foreach (string name in path)
        {
            if (current.ValueKind != JsonValueKind.Object || !current.TryGetProperty(name, out current))
                return null;
        }

        return current.ValueKind switch
        {
            JsonValueKind.String => current.GetString(),
            JsonValueKind.Number => current.GetRawText(),
            _ => null,
        };
    }
}
