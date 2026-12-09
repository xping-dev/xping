// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Fingerprints;

/// <summary>
/// The writer on the <c>samples/fingerprint-add/</c> cases (Spec 042 §14.1, §14.2): each <c>before</c>
/// tree planned and applied gives its <c>after</c> tree, and what it writes is what discovery reads and
/// what a compiler accepts.
/// </summary>
public sealed partial class FingerprintAddFixtureTests
{
    // The cases the writer alone covers, in §14.1's order. attribute-option and attribute-refused
    // need the command's --attribute; the check cases write nothing (Xping.Cli.IntegrationTests runs them).
    public static TheoryData<string> Cases { get; } =
    [
        "file-spelling",
        "project-attribute",
        "comment-fallback",
        "placement",
        "encodings",
        "twins",
        "problems",
        "left-alone",
        "paths",
    ];

    // Also attribute-option, whose after/ (with the generated class) the command writes. Not
    // attribute-refused: its projects declare clashing classes on purpose.
    public static TheoryData<string> CompiledCases { get; } = [.. Cases.Select(c => (string)c.Data), "attribute-option"];

    private const string Guid = "[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}";

    [Theory]
    [MemberData(nameof(Cases))]
    public void EveryFixtureGivesItsAfterTree(string name)
    {
        FingerprintAddFixture before = FingerprintAddFixture.Run(name);
        string after = FingerprintAddFixture.Folder(name, "after");
        string[] afterPaths = [.. Directory.EnumerateFiles(after, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(after, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)];

        Assert.Equal(before.Files.Select(f => f.Path), afterPaths);
        foreach (FixtureFile file in before.Files)
        {
            byte[] expected = File.ReadAllBytes(Path.Combine(after, file.Path));
            Assert.True(
                expected.AsSpan().SequenceEqual(file.Expected),
                $"{name}/{file.Path}: the writer's output differs from after/. Run RegenerateFingerprintAddFixtures and review the diff.");
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void OnlyInsertedTextDiffers(string name)
    {
        FingerprintAddFixture before = FingerprintAddFixture.Run(name);
        foreach (FixtureFile file in before.Files.Where(f => f.Changed))
        {
            string old = FingerprintAddFixture.Text(file.Bytes);
            string next = FingerprintAddFixture.Text(file.Written!);
            int inserted = file.Plan!.Tests.Count(t => t.Marker is not null);

            // A filled literal stands as filled on the old side, so it is no insertion. Then deleting
            // every marker this writer can write gives the same text on both sides, and the new side
            // has exactly one more per marker written.
            old = BlankFingerprint().Replace(old, "$1\"" + Filled + "\"");
            Assert.Equal(Strip(old), Strip(next));
            Assert.Equal(Markers(old) + inserted, Markers(next));
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void DiscoveryReadsEveryWrittenMarker(string name)
    {
        FingerprintAddFixture before = FingerprintAddFixture.Run(name);
        foreach (FixtureFile file in before.Files.Where(f => f.Changed))
        {
            FileDiscovery discovery = CSharpTestDiscovery.Discover(file.Path, FingerprintAddFixture.Text(file.Written!), TestContext.Current.CancellationToken);
            Assert.True(discovery.Parsed);

            FingerprintPlan replanned = new CSharpFingerprintWriter().Plan(
                file.Path, FingerprintAddFixture.Text(file.Written!), null, CancellationToken.None);
            Assert.Equal(file.Plan!.Tests.Select(t => t.Name), replanned.Tests.Select(t => t.Name));
            foreach ((PlannedTest planned, PlannedTest now) in file.Plan.Tests.Zip(replanned.Tests))
            {
                string? expected = planned.Action switch
                {
                    TestAction.Add or TestAction.FillLiteral => file.Values![planned.ValueIndex!.Value],
                    TestAction.CopyFromTwin => planned.TwinValue,
                    _ => planned.Fingerprint,
                };
                Assert.Equal(expected, now.Fingerprint);
            }
        }
    }

    [Theory]
    [MemberData(nameof(Cases))]
    public void ASecondPlanAddsNothing(string name)
    {
        FingerprintAddFixture after = FingerprintAddFixture.Run(name, "after");
        foreach (FixtureFile file in after.Planned.Where(f => f.Writable))
        {
            Assert.Equal(0, file.Plan!.ValuesNeeded);
            Assert.DoesNotContain(file.Plan.Tests, t => t.Action is TestAction.Add or TestAction.FillLiteral or TestAction.CopyFromTwin);
            Assert.False(file.Changed, $"{name}/{file.Path} changes on a second run.");
        }
    }

    [Theory]
    [MemberData(nameof(CompiledCases))]
    public void EveryRewrittenFixtureCompiles(string name)
    {
        string after = FingerprintAddFixture.Folder(name, "after");
        List<string> sources = [.. Directory.EnumerateFiles(after, "*.cs", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(f => FingerprintAddFixture.Text(File.ReadAllBytes(f)))
            .Where(t => !CSharpParser.Parse(t, CancellationToken.None).HasErrors)];

        // The no-symbol build, a .NET 8 build and a .NET Framework xUnit v3 build: twins under #if
        // compile one at a time, so each branch a marker is written into needs a build of its own.
        foreach (string[] symbols in (string[][])[[], ["NET8_0", "NET8_0_OR_GREATER"], ["NETFRAMEWORK", "XUNIT_V3"]])
        {
            CSharpParseOptions options = new(LanguageVersion.Latest, preprocessorSymbols: symbols);
            CSharpCompilation compilation = CSharpCompilation.Create(
                name,
                [.. sources.Append(Stubs).Select(s => CSharpSyntaxTree.ParseText(s, options))],
                References.Value,
                new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

            Microsoft.CodeAnalysis.Diagnostic[] errors = [.. compilation.GetDiagnostics(TestContext.Current.CancellationToken).Where(d => d.Severity == DiagnosticSeverity.Error)];
            Assert.True(errors.Length == 0, $"{name} [{string.Join(';', symbols)}]: {string.Join(Environment.NewLine, errors.Select(e => e.ToString()))}");
        }
    }

    [Fact]
    public void EveryFixtureFolderHasItsTrees()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            Assert.True(Directory.Exists(FingerprintAddFixture.Folder(name, "before")), $"{name} has no before/.");
            Assert.True(Directory.Exists(FingerprintAddFixture.Folder(name, "after")), $"{name} has no after/.");
            Assert.True(File.Exists(Path.Combine(FingerprintAddFixture.Root, name, "args.txt")), $"{name} has no args.txt.");
            Assert.True(File.Exists(Path.Combine(FingerprintAddFixture.Root, name, "exit.txt")), $"{name} has no exit.txt.");
        }
    }

    // Run by hand after a change to the writer or a fixture's before/; review the after/ diff byte by byte.
    [Fact(Explicit = true)]
    public void RegenerateFingerprintAddFixtures()
    {
        foreach (string name in Cases.Select(c => (string)c.Data))
        {
            FingerprintAddFixture before = FingerprintAddFixture.Run(name);
            string after = FingerprintAddFixture.Folder(name, "after");
            if (Directory.Exists(after))
                Directory.Delete(after, recursive: true);
            foreach (FixtureFile file in before.Files)
            {
                string path = Path.Combine(after, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllBytes(path, file.Expected);
            }
        }
    }

    private static string Strip(string text) => InsertedMarker().Replace(text, string.Empty);

    private static int Markers(string text) => InsertedMarker().Count(text);

    private const string Filled = "ffffffff-ffff-4fff-8fff-ffffffffffff";

    // A marker line of its own (attribute or comment) with its line end, or an inline attribute and
    // its space. A line starts after any of the three line ends.
    [GeneratedRegex(@"(?<=\A|[\r\n])[ \t]*(?:\[[^\[\]\r\n]*\(""" + Guid + @"""\)\]|// xping:fp " + Guid + @")(?:\r\n|\n|\r)|\[[^\[\]\r\n]*\(""" + Guid + @"""\)\] ")]
    private static partial Regex InsertedMarker();

    [GeneratedRegex(@"((?:TestFingerprint|XpingFingerprint)(?:Attribute)?\()""[ \t]*""")]
    private static partial Regex BlankFingerprint();

    private static readonly Lazy<MetadataReference[]> References = new(() =>
        [.. ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!)
            .Split(Path.PathSeparator)
            .Where(p => Path.GetFileName(p) is "System.Runtime.dll" or "System.Private.CoreLib.dll" or "netstandard.dll" or "System.Console.dll")
            .Select(p => MetadataReference.CreateFromFile(p))]);

    // The test frameworks and the SDK's attribute, as far as the fixtures use them.
    private const string Stubs = """
        namespace Xunit
        {
            using System;
            public class FactAttribute : Attribute { public string Skip { get; set; } }
            public class TheoryAttribute : FactAttribute { }
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class InlineDataAttribute : Attribute { public InlineDataAttribute(params object[] data) { } }
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = true)]
            public sealed class TraitAttribute : Attribute { public TraitAttribute(string name, string value) { } }
            public static class Assert
            {
                public static void True(bool condition) { }
                public static void Equal<T>(T expected, T actual) { }
            }
        }

        namespace Xunit.Sdk
        {
            public sealed class Placeholder { }
        }

        namespace NUnit.Framework
        {
            using System;
            public sealed class TestAttribute : Attribute { }
            public sealed class TestFixtureAttribute : Attribute { }
        }

        namespace Microsoft.VisualStudio.TestTools.UnitTesting
        {
            using System;
            public sealed class TestClassAttribute : Attribute { }
            public sealed class TestMethodAttribute : Attribute { }
            public sealed class TimeoutAttribute : Attribute { public TimeoutAttribute(int milliseconds) { } }
        }

        namespace Xping.Sdk
        {
            using System;
            [AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
            public sealed class XpingFingerprintAttribute : Attribute { public XpingFingerprintAttribute(string value) { } }
        }
        """;
}
