// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.IO.Compression;
using Xping.Evidence.Sessions;
using Xping.Testing;

namespace Xping.Evidence.Tests.Sessions;

/// <summary>The SDK session fixtures (Spec 022 §11), imported with Spec 020 §13's fixed context.</summary>
internal static class SessionSamples
{
    private const string InputSuffix = ".input.json";

    public static string Directory { get; } = RepositoryPaths.Combine("samples", "sessions");

    public static SessionImporter Importer { get; } = new();

    /// <summary>Every <c>sdk/</c> input, by its case name.</summary>
    public static IEnumerable<string> Cases() =>
        System.IO.Directory.EnumerateFiles(Path.Combine(Directory, "sdk"), "*" + InputSuffix)
            .Select(f => Path.GetFileName(f)[..^InputSuffix.Length])
            .Order(StringComparer.Ordinal);

    public static string InputOf(string name) => Path.Combine(Directory, "sdk", name + InputSuffix);

    public static string ExpectedOf(string name) => Path.Combine(Directory, "sdk", name + ".session.json");

    public static string PathOf(params string[] parts) => Path.Combine([Directory, .. parts]);

    public static ImportContext Context() => JUnit.JUnitSamples.Context();

    public static Task<ImportResult> ImportAsync(string path, ImportContext? context = null) =>
        Importer.ImportAsync(path, context ?? Context(), TestContext.Current.CancellationToken);

    public static byte[] Gzip(byte[] bytes)
    {
        using var output = new MemoryStream();
        using (var gzip = new GZipStream(output, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(bytes);

        return output.ToArray();
    }
}
