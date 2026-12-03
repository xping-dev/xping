// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Spikes.RoslynPerf;

/// <summary>Spec 011 §6.2's built-in test rule for C#, minus the default snapshot globs (Spec 005).</summary>
internal static class TestPaths
{
    private static readonly string[] ExactFolders = ["test", "tests", "__tests__", "spec", "specs"];
    private static readonly string[] FolderSuffixes = [".test", ".tests", "-test", "-tests", "_test", "_tests"];

    public static bool IsCSharp(string path) => path.EndsWith(".cs", StringComparison.Ordinal);

    public static bool IsTest(string path)
    {
        if (!IsCSharp(path) || IsSnapshot(path))
            return false;

        string[] segments = path.Split('/');
        string file = segments[^1];
        if (file.EndsWith("Test.cs", StringComparison.Ordinal) || file.EndsWith("Tests.cs", StringComparison.Ordinal))
            return true;

        for (int i = 0; i < segments.Length - 1; i++)
        {
            string s = segments[i];
            if (ExactFolders.Any(f => s.Equals(f, StringComparison.OrdinalIgnoreCase)))
                return true;
            if (FolderSuffixes.Any(f => s.EndsWith(f, StringComparison.OrdinalIgnoreCase)))
                return true;
            if (s.EndsWith("Test", StringComparison.Ordinal) || s.EndsWith("Tests", StringComparison.Ordinal))
                return true;
        }

        return false;
    }

    // Default analysis.snapshots: **/*.verified.*, **/__snapshots__/**, **/*.snap.
    private static bool IsSnapshot(string path) =>
        path.Contains(".verified.", StringComparison.Ordinal)
        || path.StartsWith("__snapshots__/", StringComparison.Ordinal)
        || path.Contains("/__snapshots__/", StringComparison.Ordinal);
}
