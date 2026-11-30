// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Core.Tests.Facts;

/// <summary>The hand-written fixtures in <c>samples/facts/</c> (Spec 003 §9).</summary>
internal static class FactsFixtures
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "facts");

    public static IReadOnlyList<string> Names { get; } =
    [
        .. System.IO.Directory.GetDirectories(Directory).Select(d => Path.GetFileName(d)).Order(StringComparer.Ordinal),
    ];

    public static string Json(string fixture) => File.ReadAllText(Path.Combine(Directory, fixture, "facts.json"));

    public static ChangeSetFacts Read(string fixture) => FactsJson.Read(Json(fixture));

    /// <summary>
    /// The source one side of a file describes: <c>old.&lt;ext&gt;</c> or <c>new.&lt;ext&gt;</c> beside
    /// <c>facts.json</c>, or in a subfolder named after the file (without extension) when the
    /// fixture has several files.
    /// </summary>
    public static string SourcePath(string fixture, ChangeSetFacts facts, FileFacts file, string side)
    {
        string folder = Path.Combine(Directory, fixture);
        if (facts.Files.Count > 1)
            folder = Path.Combine(folder, Path.GetFileNameWithoutExtension(file.Path));

        string path = side == "old" ? file.OldPath ?? file.Path : file.Path;
        return Path.Combine(folder, side + Path.GetExtension(path));
    }
}
