// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;

namespace Xping.Core.Rerun;

/// <summary>What <c>dotnet test</c> runs tests with.</summary>
public enum DotnetTestMode
{
    /// <summary>VSTest, the default.</summary>
    VSTest,

    /// <summary>Microsoft.Testing.Platform, chosen in <c>global.json</c>.</summary>
    Mtp,
}

/// <summary>Reads <see cref="DotnetTestMode"/> from <c>global.json</c> (Spec 081 §4).</summary>
public static class DotnetTestModes
{
    private static readonly JsonDocumentOptions Options = new()
    {
        AllowDuplicateProperties = false,
        AllowTrailingCommas = true,
        CommentHandling = JsonCommentHandling.Skip,
    };

    /// <summary>The mode a <c>global.json</c> selects, read as the .NET SDK reads it.</summary>
    /// <param name="globalJsonText">The file's text; null when there is none.</param>
    /// <returns>
    /// <see cref="DotnetTestMode.Mtp"/> when <c>test.runner</c> is Microsoft.Testing.Platform;
    /// <see cref="DotnetTestMode.VSTest"/> otherwise, also for unreadable text.
    /// </returns>
    public static DotnetTestMode FromGlobalJson(string? globalJsonText)
    {
        if (globalJsonText is null)
            return DotnetTestMode.VSTest;

        try
        {
            using JsonDocument document = JsonDocument.Parse(globalJsonText.TrimStart('\uFEFF'), Options);
            return Property(document.RootElement, "test") is { } test
                && Property(test, "runner") is { ValueKind: JsonValueKind.String } runner
                && string.Equals(runner.GetString(), "Microsoft.Testing.Platform", StringComparison.OrdinalIgnoreCase)
                    ? DotnetTestMode.Mtp
                    : DotnetTestMode.VSTest;
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a string holding a lone surrogate.
            return DotnetTestMode.VSTest;
        }
    }

    private static JsonElement? Property(JsonElement element, string name)
    {
        if (element.ValueKind != JsonValueKind.Object)
            return null;

        foreach (JsonProperty property in element.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
                return property.Value;
        }

        return null;
    }
}
