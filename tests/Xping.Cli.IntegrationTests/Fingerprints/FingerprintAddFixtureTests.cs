// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Fingerprints;

/// <summary>Every <c>samples/fingerprint-add/</c> case through the whole command (Spec 042 §14.2, breakdown acceptance).</summary>
public sealed class FingerprintAddFixtureTests
{
    public static TheoryData<string> Cases { get; } =
    [
        "file-spelling",
        "project-attribute",
        "comment-fallback",
        "attribute-option",
        "attribute-refused",
        "placement",
        "encodings",
        "twins",
        "problems",
        "left-alone",
        "paths",
        "check-clean",
        "check-problems",
        "check-paths",
    ];

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryFixtureGivesItsAfterTree(string name)
    {
        using TempGitRepo repo = FingerprintAdd.Repo(name);

        var (exitCode, output, _) = FingerprintAdd.Run(repo, FingerprintAdd.Arguments(name));

        string after = Path.Combine(FingerprintAdd.Samples, name, "after");
        Assert.Equal(FingerprintAdd.Files(after), FingerprintAdd.Files(repo.Root));
        foreach (string file in FingerprintAdd.Files(after))
        {
            Assert.True(
                File.ReadAllBytes(Path.Combine(after, file)).AsSpan().SequenceEqual(File.ReadAllBytes(Path.Combine(repo.Root, file))),
                $"{name}: {file} differs from after/.");
        }

        Assert.Equal(File.ReadAllText(Path.Combine(FingerprintAdd.Samples, name, "stdout.txt")), output);
        Assert.Equal(ExpectedExit(name), exitCode);
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void RunningTwiceChangesNothing(string name)
    {
        using TempGitRepo repo = FingerprintAdd.Repo(name, "after");
        DateTime old = new(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
        IReadOnlyList<string> files = FingerprintAdd.Files(repo.Root);
        foreach (string file in files)
            File.SetLastWriteTimeUtc(Path.Combine(repo.Root, file), old);

        var (exitCode, _, _) = FingerprintAdd.Run(repo, FingerprintAdd.Arguments(name));

        Assert.Equal(files, FingerprintAdd.Files(repo.Root));
        Assert.All(files, file => Assert.Equal(old, File.GetLastWriteTimeUtc(Path.Combine(repo.Root, file))));
        Assert.Equal(ExpectedExit(name), exitCode);
    }

    [Fact]
    public void EveryCaseHasItsFiles()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            foreach (string part in (string[])["before", "after"])
                Assert.True(Directory.Exists(Path.Combine(FingerprintAdd.Samples, name, part)), $"{name} has no {part}/.");
            foreach (string part in (string[])["args.txt", "exit.txt", "stdout.txt"])
                Assert.True(File.Exists(Path.Combine(FingerprintAdd.Samples, name, part)), $"{name} has no {part}.");
        }
    }

    /// <summary>
    /// Rewrites every case's <c>stdout.txt</c>, and <c>after/</c> for the cases the writer alone can't
    /// produce (<c>--attribute</c>, and <c>--check</c>, whose <c>after/</c> is its <c>before/</c>). Review the diff byte by byte.
    /// </summary>
    [Fact(Explicit = true)]
    public void RegenerateFingerprintAddCommandFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
            Regenerate(name);
    }

    private static void Regenerate(string name)
    {
        using TempGitRepo repo = FingerprintAdd.Repo(name);
        var (_, output, _) = FingerprintAdd.Run(repo, FingerprintAdd.Arguments(name));
        File.WriteAllText(Path.Combine(FingerprintAdd.Samples, name, "stdout.txt"), output);
        if (name is not ("attribute-option" or "attribute-refused") && !name.StartsWith("check-", StringComparison.Ordinal))
            return;

        string after = Path.Combine(FingerprintAdd.Samples, name, "after");
        if (Directory.Exists(after))
            Directory.Delete(after, recursive: true);
        FingerprintAdd.CopyTree(repo.Root, after);
    }

    private static int ExpectedExit(string name) =>
        int.Parse(File.ReadAllText(Path.Combine(FingerprintAdd.Samples, name, "exit.txt")).Trim(), CultureInfo.InvariantCulture);
}
