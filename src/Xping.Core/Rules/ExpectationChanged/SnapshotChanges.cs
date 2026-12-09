// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.ExpectationChanged;

/// <summary>A snapshot file whose content changed (Spec 085 §6).</summary>
/// <param name="Path">The path on head.</param>
/// <param name="OldPath">The path on base; null unless it was renamed.</param>
/// <param name="Entries">
/// For a Jest or Vitest file read as entries (§6.1), every changed key, ordinal; null for any other file.
/// </param>
internal sealed record SnapshotChange(string Path, string? OldPath, IReadOnlyList<string>? Entries);

/// <summary>Finds changed snapshots among the changed files (Spec 085 §6).</summary>
internal static class SnapshotChanges
{
    // Spec 016 §9.2's test-class suffixes, longest first.
    private static readonly string[] ClassSuffixes = ["Fixture", "Should", "Tests", "Specs", "Test", "Spec"];

    private static readonly string[] EntryHeaders = ["// Jest Snapshot v1", "// Vitest Snapshot v1"];

    /// <summary>The snapshots that fire, in path order.</summary>
    /// <param name="files">The changed files.</param>
    /// <returns>The changes.</returns>
    public static IReadOnlyList<SnapshotChange> Find(IReadOnlyList<ChangedFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        return
        [
            .. files
                .Where(f => f.Role == FileRole.Snapshot)
                .Select(f => Change(f.File))
                .OfType<SnapshotChange>()
                .OrderBy(c => c.Path, StringComparer.Ordinal),
        ];
    }

    /// <summary>
    /// The class a Verify or Snapshooter file name starts with, without its test suffix:
    /// <c>FeeCalculatorTests.Calculate.verified.txt</c> → <c>FeeCalculator</c>. For grouping only.
    /// </summary>
    /// <param name="path">The snapshot's path.</param>
    /// <returns>The class, or null when the name doesn't start with a test class.</returns>
    public static string? GuessClass(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        string name = path[(path.LastIndexOf('/') + 1)..].Split('.')[0];
        string? suffix = ClassSuffixes.FirstOrDefault(s => name.Length > s.Length && name.EndsWith(s, StringComparison.Ordinal));
        return suffix is null ? null : name[..^suffix.Length];
    }

    private static SnapshotChange? Change(SourceFilePair file)
    {
        string? oldPath = null;
        switch (file.Status)
        {
            case FileChangeStatus.Modified:
                break;
            case FileChangeStatus.Renamed when !file.SameContent:
                oldPath = file.OldPath;
                break;
            default:
                return null;
        }

        // A file that holds many tests also changes when a test is added to it, so only an entry
        // both sides have counts.
        if (Entries(file.OldText) is { } before && Entries(file.NewText) is { } after)
        {
            string[] changed =
            [
                .. before
                    .Where(e => after.TryGetValue(e.Key, out string? value) && !string.Equals(e.Value, value, StringComparison.Ordinal))
                    .Select(e => e.Key)
                    .Order(StringComparer.Ordinal),
            ];
            return changed.Length == 0 ? null : new SnapshotChange(file.Path, oldPath, changed);
        }

        return new SnapshotChange(file.Path, oldPath, null);
    }

    // §6.1: the `exports[`key`] = `value`;` statements, keys and values as written (line ends aside:
    // a CRLF checkout changes no entry). Null when it isn't such a file or any part can't be read.
    private static Dictionary<string, string>? Entries(string? text)
    {
        if (text is null)
            return null;

        string source = text.TrimStart('﻿').ReplaceLineEndings("\n");
        int end = source.IndexOf('\n', StringComparison.Ordinal);
        string first = end < 0 ? source : source[..end];
        if (!EntryHeaders.Any(h => first.StartsWith(h, StringComparison.Ordinal) && (first.Length == h.Length || !char.IsLetterOrDigit(first[h.Length]))))
            return null;

        Dictionary<string, string> entries = new(StringComparer.Ordinal);
        int at = first.Length;
        while (true)
        {
            SkipSpace(source, ref at);
            if (at == source.Length)
                return entries;
            if (!Take(source, ref at, "exports[")
                || Template(source, ref at) is not { } key
                || !Take(source, ref at, "]")
                || !Take(source, ref at, "=")
                || Template(source, ref at) is not { } value
                || !Take(source, ref at, ";"))
            {
                return null;
            }

            entries[key] = value;
        }
    }

    private static void SkipSpace(string source, ref int at)
    {
        while (at < source.Length && char.IsWhiteSpace(source[at]))
            at++;
    }

    private static bool Take(string source, ref int at, string expected)
    {
        SkipSpace(source, ref at);
        if (string.CompareOrdinal(source, at, expected, 0, expected.Length) != 0)
            return false;
        at += expected.Length;
        return true;
    }

    // A backtick-quoted text: a backslash escapes the character after it.
    private static string? Template(string source, ref int at)
    {
        if (!Take(source, ref at, "`"))
            return null;

        StringBuilder value = new();
        for (; at < source.Length; at++)
        {
            char c = source[at];
            if (c == '`')
            {
                at++;
                return value.ToString();
            }

            value.Append(c);
            if (c == '\\' && ++at < source.Length)
                value.Append(source[at]);
        }

        return null;
    }
}
