// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Core.Config;

/// <summary>A line and column in <c>.xping.yml</c>, both 1-based.</summary>
/// <param name="Line">The line.</param>
/// <param name="Column">The column.</param>
internal readonly record struct SourcePosition(int Line, int Column)
{
    /// <summary>The start of the file.</summary>
    internal static SourcePosition Start { get; } = new(1, 1);
}

/// <summary>One config error or warning before it becomes a diagnostic.</summary>
/// <param name="Position">Where it is.</param>
/// <param name="Message">The message, without the location.</param>
internal sealed record ConfigProblem(SourcePosition Position, string Message);

/// <summary>JSON pointers (RFC 6901) into the converted tree, and their names in messages.</summary>
internal static class ConfigPaths
{
    /// <summary>The pointer of a child.</summary>
    /// <param name="parent">The parent's pointer; empty for the root.</param>
    /// <param name="segment">The child's key or index.</param>
    /// <returns>The child's pointer.</returns>
    internal static string Child(string parent, string segment) =>
        parent + "/" + segment.Replace("~", "~0", StringComparison.Ordinal).Replace("/", "~1", StringComparison.Ordinal);

    /// <summary>The pointer of an array item.</summary>
    /// <param name="parent">The array's pointer.</param>
    /// <param name="index">The index.</param>
    /// <returns>The item's pointer.</returns>
    internal static string Child(string parent, int index) => Child(parent, index.ToString(CultureInfo.InvariantCulture));

    /// <summary>A pointer's segments, unescaped.</summary>
    /// <param name="pointer">The pointer; empty for the root.</param>
    /// <returns>The segments.</returns>
    internal static IReadOnlyList<string> Segments(string pointer)
    {
        if (pointer.Length == 0)
            return [];
        return
        [
            .. pointer[1..].Split('/')
                .Select(s => s.Replace("~1", "/", StringComparison.Ordinal).Replace("~0", "~", StringComparison.Ordinal)),
        ];
    }

    /// <summary>The pointer of a list of segments.</summary>
    /// <param name="segments">The segments.</param>
    /// <returns>The pointer.</returns>
    internal static string Pointer(IEnumerable<string> segments) => segments.Aggregate(string.Empty, Child);

    /// <summary>How a location is named in messages: <c>overrides[0].policy.rules</c>.</summary>
    /// <param name="segments">The segments from the root.</param>
    /// <returns>The name; <c>the file</c> for the root.</returns>
    internal static string Display(IReadOnlyList<string> segments)
    {
        if (segments.Count == 0)
            return "the file";
        var name = new StringBuilder();
        foreach (string segment in segments)
        {
            if (segment.Length > 0 && segment.All(char.IsAsciiDigit) && name.Length > 0)
                name.Append('[').Append(segment).Append(']');
            else
                name.Append(name.Length == 0 ? string.Empty : ".").Append(segment);
        }

        return name.ToString();
    }

    /// <summary>The name of a pointer's location in messages.</summary>
    /// <param name="pointer">The pointer.</param>
    /// <returns>The name.</returns>
    internal static string Display(string pointer) => Display(Segments(pointer));
}
