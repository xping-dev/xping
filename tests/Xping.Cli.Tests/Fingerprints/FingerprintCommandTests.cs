// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using Xping.Cli.Fingerprints;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Session.Identity;
using Xping.Testing;
using Xping.Testing.Cli;

namespace Xping.Cli.Tests.Fingerprints;

/// <summary>Spec 042 §3, §4.6: the command's options and the order values are drawn in.</summary>
public sealed class FingerprintCommandTests
{
    private static string TwoTests(string name) =>
        $"using Xunit;\n\nnamespace Shop.Tests;\n\npublic class {name}\n{{\n    [Fact]\n    public void A()\n    {{\n    }}\n\n    [Fact]\n    public void B()\n    {{\n    }}\n}}\n";

    private static (int ExitCode, string Output, string Error) Run(
        TempGitRepo repo, IReadOnlyList<IFingerprintWriter>? writers, params string[] args)
    {
        using var output = new StringWriter();
        using var error = new StringWriter();
        FingerprintServices services = new(writers ?? FingerprintServices.Default.Writers, new SequentialGenerator());
        int exitCode = TestCli.Run(["fingerprint", "add", .. args], output, error, configureServices: s =>
        {
            s.AddSingleton<IWorkspace>(new GitWorkspace(new GitRunner(), repo.Root));
            s.AddSingleton(services);
        });
        return (exitCode, output.ToString(), error.ToString());
    }

    private static TempGitRepo Shop()
    {
        TempGitRepo repo = TempGitRepo.Init();
        repo.Write("tests/Shop.Tests/Shop.Tests.csproj", "<Project Sdk=\"Microsoft.NET.Sdk\">\n</Project>\n");
        repo.Write("tests/Shop.Tests/ATests.cs", TwoTests("ATests"));
        repo.Write("tests/Shop.Tests/BTests.cs", TwoTests("BTests"));
        repo.Commit("shop");
        return repo;
    }

    [Theory]
    [InlineData("--attribute")]
    [InlineData("--dry-run")]
    public void CheckWithAttributeOrDryRunIsAUsageError(string option)
    {
        using TempGitRepo repo = Shop();

        var (exitCode, _, error) = Run(repo, null, "--check", option);

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("--check can't be combined with --attribute or --dry-run.", error, StringComparison.Ordinal);
    }

    [Fact]
    public void APathThatDoesNotExistIsAUsageError()
    {
        using TempGitRepo repo = Shop();

        var (exitCode, _, error) = Run(repo, null, "tests/Nope");

        Assert.Equal(ExitCodes.UsageError, exitCode);
        Assert.Contains("No such file or directory: tests/Nope", error, StringComparison.Ordinal);
    }

    [Fact]
    public void APathOutsideTheRepositoryIsAUsageError()
    {
        using TempGitRepo repo = Shop();
        string outside = Directory.CreateTempSubdirectory("xping-outside-").FullName;
        try
        {
            var (exitCode, output, error) = Run(repo, null, "tests", outside);

            Assert.Equal(ExitCodes.UsageError, exitCode);
            Assert.Contains("lies outside the repository.", error, StringComparison.Ordinal);
            Assert.Empty(output);
            Assert.Equal(TwoTests("ATests"), File.ReadAllText(Path.Combine(repo.Root, "tests/Shop.Tests/ATests.cs")));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void ValuesAreDrawnInPathThenTestOrder()
    {
        using TempGitRepo repo = Shop();
        using ReversingWriter writer = new(FingerprintServices.Default.Writers[0]);

        var (exitCode, _, _) = Run(repo, [writer]);

        Assert.Equal(ExitCodes.Success, exitCode);
        string a = File.ReadAllText(Path.Combine(repo.Root, "tests/Shop.Tests/ATests.cs"));
        string b = File.ReadAllText(Path.Combine(repo.Root, "tests/Shop.Tests/BTests.cs"));
        Assert.True(a.IndexOf(Value(1), StringComparison.Ordinal) < a.IndexOf(Value(2), StringComparison.Ordinal), a);
        Assert.Contains(Value(3), b, StringComparison.Ordinal);
        Assert.Contains(Value(4), b, StringComparison.Ordinal);
    }

    private static string Value(int n) => "00000000-0000-4000-8000-" + n.ToString("D12", CultureInfo.InvariantCulture);

    private sealed class SequentialGenerator : IFingerprintGenerator
    {
        private int _next;

        public string NewFingerprint() => Value(Interlocked.Increment(ref _next));
    }

    /// <summary>
    /// Holds back the plan of the first file until the second's is done, so the plans finish in
    /// reverse order when they run in parallel.
    /// </summary>
    private sealed class ReversingWriter(IFingerprintWriter inner) : IFingerprintWriter, IDisposable
    {
        private readonly ManualResetEventSlim _secondPlanned = new();

        public IReadOnlyList<string> Languages => inner.Languages;

        public IReadOnlyList<AttributeClass> FindAttributeClasses(string path, string text, CancellationToken cancellationToken) =>
            inner.FindAttributeClasses(path, text, cancellationToken);

        public FingerprintPlan Plan(string path, string text, AttributeClass? projectAttribute, CancellationToken cancellationToken)
        {
            FingerprintPlan plan = inner.Plan(path, text, projectAttribute, cancellationToken);
            if (path.EndsWith("BTests.cs", StringComparison.Ordinal))
                _secondPlanned.Set();
            else if (path.EndsWith("ATests.cs", StringComparison.Ordinal))
                _secondPlanned.Wait(TimeSpan.FromSeconds(5), cancellationToken); // Only bounds a run that plans one file at a time.
            return plan;
        }

        public string Apply(FingerprintPlan plan, IReadOnlyList<string> values) => inner.Apply(plan, values);

        public void Dispose() => _secondPlanned.Dispose();
    }
}
