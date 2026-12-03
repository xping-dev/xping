// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;
using Xping.Core.Facts;
using Xping.Session.Identity;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>The identity scan across files (Spec 012 §7, §9).</summary>
public sealed class CSharpIdentityScannerTests
{
    private static readonly string[] CrossFileFolders =
        ["inheritance-cross-file", "inheritance-ambiguous", "nested-generic-partial", "same-name-two-projects"];

    [Fact]
    public void AnInheritedTestGetsOneEntryPerConcreteClass()
    {
        IdentityScan scan = Scan(
            ("Base.cs", "namespace Shop.Tests { public abstract class CartBase { [Fact, TestFingerprint(\"pin\")] public void Adds() { } } }"),
            ("Api.cs", "namespace Shop.Tests { public class ApiCart : CartBase { } }"),
            ("Web.cs", "namespace Shop.Tests.Web { public class WebCart : CartBase { } }"));

        Assert.Equal(
            [
                new IdentityScanEntry("Shop.Tests.ApiCart.Adds", new FingerprintEntry("pin", "Shop.Tests.CartBase.Adds", false)),
                new IdentityScanEntry("Shop.Tests.Web.WebCart.Adds", new FingerprintEntry("pin", "Shop.Tests.CartBase.Adds", false)),
            ],
            scan.Entries);
        Assert.Equal(1, scan.Tests);
        Assert.Equal(3, scan.FilesRead);
    }

    [Fact]
    public void AGenericBaseTestRunsOnItsClosedDerivedClass()
    {
        IdentityScan scan = Scan(
            ("Base.cs", "namespace Shop.Tests { public abstract class Base<T> { [Test] public void Generic() { } } }"),
            ("Ints.cs", "namespace Shop.Tests { public class Ints : Base<int> { } }"),
            ("Fixture.cs", "namespace Shop.Tests { [TestFixture(typeof(int))] public class Fixture<T> : Base<T> { } }"));

        Assert.Equal(
            ["Shop.Tests.Fixture`1.Generic", "Shop.Tests.Ints.Generic"],
            scan.Entries.Select(e => e.RunName));
        Assert.All(scan.Entries, e => Assert.Equal("Shop.Tests.Base`1.Generic", e.Entry.DeclaringFullyQualifiedName));
    }

    [Fact]
    public void AnAmbiguousBaseIsNotFollowed()
    {
        IdentityScan scan = Scan(
            ("A.cs", "namespace A { public abstract class TestBase { [Fact] public void FromA() { } } }"),
            ("B.cs", "namespace B { public abstract class TestBase { [Fact] public void FromB() { } } }"),
            ("D.cs", "using A;\nusing B;\nnamespace Shop.Tests { public class D : TestBase { } }"));

        Assert.Empty(scan.Entries);
        Assert.Equal(2, scan.Tests);
    }

    [Fact]
    public void ABaseOutOfScopeIsNotFollowed()
    {
        IdentityScan scan = Scan(
            ("Base.cs", "namespace Elsewhere { public abstract class TestBase { [Fact] public void T() { } } }"),
            ("D.cs", "namespace Shop.Tests { public class D : TestBase { } }"));

        Assert.Empty(scan.Entries);
    }

    [Fact]
    public void AGlobalUsingInAnotherFileBringsABaseIntoScope()
    {
        IdentityScan scan = Scan(
            ("Usings.cs", "global using Shared;"),
            ("Base.cs", "namespace Shared { public abstract class TestBase { [Fact] public void T() { } } }"),
            ("D.cs", "namespace Shop.Tests { public class D : TestBase { } }"));

        Assert.Equal("Shop.Tests.D.T", Assert.Single(scan.Entries).RunName);
    }

    [Fact]
    public void AGlobalAliasStopsTheLookupBeforeAUsingNamespace()
    {
        // C# binds TestBase to the alias (a package class), not to Legacy's scanned TestBase.
        IdentityScan scan = Scan(
            ("GlobalUsings.cs", "global using TestBase = Acme.Testing.TestBase;\nglobal using Acme.Legacy;"),
            ("Legacy.cs", "namespace Acme.Legacy { public abstract class TestBase { [Fact] public void Old() { } } }"),
            ("CartTests.cs", "using Acme.Legacy;\nnamespace Shop.Tests { public class CartTests : TestBase { } }"));

        Assert.Empty(scan.Entries);
        Assert.Equal(1, scan.Tests);
    }

    [Fact]
    public void AGlobalAliasInAnUnparsedFileStillStopsTheLookup()
    {
        IdentityScan scan = Scan(
            ("GlobalUsings.cs", "global using LegacyBase = Acme.Packaged.LegacyBase;\nclass Broken {"),
            ("Usings.cs", "global using Acme.Legacy;"),
            ("Legacy.cs", "namespace Acme.Legacy { public abstract class LegacyBase { [Fact] public void Old() { } } }"),
            ("CartTests.cs", "namespace Shop.Tests { public class ByGlobalAlias : LegacyBase { } }"));

        Assert.Empty(scan.Entries);
    }

    [Fact]
    public void ANearerStepBeatsAGlobalUsing()
    {
        IdentityScan scan = Scan(
            ("Usings.cs", "global using Shared;"),
            ("Base.cs", "namespace Shared { public abstract class TestBase { [Fact] public void FromGlobalUsing() { } } }"),
            ("Near.cs", "namespace Shop { public abstract class TestBase { [Fact] public void FromParent() { } } }"),
            ("D.cs", "namespace Shop.Tests { public class D : TestBase { } }"));

        Assert.Equal("Shop.Tests.D.FromParent", Assert.Single(scan.Entries).RunName);
    }

    [Fact]
    public void AnOverrideDropsTheInheritedEntry()
    {
        IdentityScan scan = Scan(
            ("Base.cs", "namespace T { public abstract class Base { [Fact] public virtual void M() { } [Fact] public void N() { } } }"),
            ("Middle.cs", "namespace T { public class Middle : Base { public override void M() { } } }"),
            ("Bottom.cs", "namespace T { public class Bottom : Middle { } }"),
            ("Other.cs", "namespace T { public class Other : Base { } }"));

        Assert.Equal(
            ["T.Bottom.N", "T.Middle.N", "T.Other.M", "T.Other.N"],
            scan.Entries.Select(e => e.RunName));
    }

    [Fact]
    public void PartialPartsInTwoFilesAreOneClass()
    {
        IdentityScan scan = Scan(
            ("Base.cs", "namespace T { public abstract class Base { [Fact] public void FromBase() { } } }"),
            ("One.cs", "namespace T { public partial class Split : IThing { [Fact] public void One() { } } }"),
            ("Two.cs", "namespace T { public partial class Split : Base { [Fact] public void Two() { } } }"));

        Assert.Equal(["T.Split.FromBase", "T.Split.One", "T.Split.Two"], scan.Entries.Select(e => e.RunName));
    }

    [Fact]
    public void EveryTestGivesAnEntryWithOrWithoutAFingerprint()
    {
        IdentityScan scan = Scan(
            ("A/CartTests.cs", "namespace Shop.Tests { public class CartTests { [Fact, TestFingerprint(\"pin\")] public void Adds() { } } }"),
            ("B/CartTests.cs", "namespace Shop.Tests { public class CartTests { [Fact] public void Adds() { } [Fact] public void Removes() { } } }"));
        FingerprintLookup lookup = FingerprintLookup.From(scan.Entries.Select(e => (e.RunName, e.Entry)));

        // Without fingerprint first (§9.3).
        Assert.Equal(
            [
                new IdentityScanEntry("Shop.Tests.CartTests.Adds", new FingerprintEntry(null, "Shop.Tests.CartTests.Adds", false)),
                new IdentityScanEntry("Shop.Tests.CartTests.Adds", new FingerprintEntry("pin", "Shop.Tests.CartTests.Adds", false)),
                new IdentityScanEntry("Shop.Tests.CartTests.Removes", new FingerprintEntry(null, "Shop.Tests.CartTests.Removes", false)),
            ],
            scan.Entries);
        Assert.Null(lookup.Find("Shop.Tests.CartTests.Adds", hasCaseId: false));
        Assert.Equal(new FingerprintEntry(null, "Shop.Tests.CartTests.Removes", false), lookup.Find("Shop.Tests.CartTests.Removes", hasCaseId: false));
    }

    [Fact]
    public void ATestInAnAbstractClassWithNoConcreteClassGivesNoEntry()
    {
        IdentityScan scan = Scan(("Base.cs", "public abstract class Base { [Fact] public void M() { } }"));

        Assert.Empty(scan.Entries);
        Assert.Equal(1, scan.Tests);
    }

    [Fact]
    public void ASyntaxErrorSkipsTheFileInTheScan()
    {
        IdentityScan scan = Scan(
            ("Good.cs", "namespace T { public class Good { [Fact] public void M() { } } }"),
            ("Broken.cs", "namespace T { public class Broken { [Fact] public void M( { } } }"));

        Assert.Equal(["T.Good.M"], scan.Entries.Select(e => e.RunName));
        Assert.Equal(["Broken.cs"], scan.Unparsed);
        Assert.Equal(1, scan.Tests);
        Assert.Equal(2, scan.FilesRead);
    }

    [Fact]
    public void AClassInABrokenFileBlocksAnotherwiseUniqueBase()
    {
        IdentityScan scan = Scan(
            ("A.cs", "namespace A { public abstract class TestBase { [Fact] public void T() { } } }"),
            ("B.cs", "namespace B { public abstract class TestBase { [Fact] public void U( { } } }"),
            ("D.cs", "using A;\nusing B;\nnamespace Shop { public class D : TestBase { } }"));

        Assert.Empty(scan.Entries);
        Assert.Equal(["B.cs"], scan.Unparsed);
    }

    [Fact]
    public void TheScanIsTheSameInAnyOrder()
    {
        List<SourceFile> files = [.. CrossFileFolders
            .SelectMany(folder =>
            {
                string root = RepositoryPaths.Combine("samples", "discovery", folder);
                return Directory.GetFiles(root, "*.cs", SearchOption.AllDirectories)
                    .Select(f => new SourceFile(folder + "/" + Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)));
            })];
        IdentityScan expected = CSharpIdentityScanner.Scan(files, parallel: false, TestContext.Current.CancellationToken);
        Assert.NotEmpty(expected.Entries);

        // CA5394: a seeded generator on purpose, so a failing order can be replayed; nothing secret.
#pragma warning disable CA5394
        Random random = new(12);
        for (int i = 0; i < 8; i++)
        {
            SourceFile[] shuffled = [.. files];
            random.Shuffle(shuffled);
#pragma warning restore CA5394
            IdentityScan scan = CSharpIdentityScanner.Scan(shuffled, parallel: i % 2 == 0, TestContext.Current.CancellationToken);

            Assert.Equal(expected.Entries, scan.Entries);
            Assert.Equal(expected.Unparsed, scan.Unparsed);
            Assert.Equal((expected.FilesRead, expected.Tests), (scan.FilesRead, scan.Tests));
        }
    }

    [Fact]
    public void TheScannerReadsCSharp() =>
        Assert.Equal(["csharp"], new CSharpIdentityScanner().Languages);

    [Fact(Explicit = true)]
    public void AScanOfTwentyThousandTestsFitsTheBudget()
    {
        // 2 000 files of 10 tests each, every fifth class derived from a base in another file.
        List<SourceFile> files = [];
        for (int f = 0; f < 2000; f++)
        {
            StringBuilder source = new();
            bool derived = f % 5 == 4;
            source.Append("using Xunit;\n");

            // The base is in another file and namespace: a using brings it into scope (§7.3).
            if (derived)
                source.Append(CultureInfo.InvariantCulture, $"using Acme.Generated.Area{(f - 1) % 40};\n");
            source.Append(CultureInfo.InvariantCulture, $"\nnamespace Acme.Generated.Area{f % 40}\n{{\n");
            string baseList = derived ? $" : Class{f - 1}" : string.Empty;
            source.Append(CultureInfo.InvariantCulture, $"    public class Class{f}{baseList}\n    {{\n");
            for (int t = 0; t < 10; t++)
            {
                source.Append(CultureInfo.InvariantCulture, $"        // xping:fp f{f}-t{t}\n        [Fact]\n        public void Test{f}_{t}()\n        {{\n");
                source.Append("            var cart = new Cart();\n            cart.Add(new Item(\"sku\", 2));\n            Assert.Equal(2, cart.Count);\n        }\n\n");
            }

            source.Append("    }\n}\n");
            files.Add(new SourceFile($"tests/Area{f % 40}/Class{f}Tests.cs", source.ToString()));
        }

        Stopwatch watch = Stopwatch.StartNew();
        IdentityScan scan = new CSharpIdentityScanner().Scan(files, TestContext.Current.CancellationToken);
        watch.Stop();

        Assert.Equal(20_000, scan.Tests);

        // Each of the 400 derived classes also runs its base's 10 tests.
        Assert.Equal(24_000, scan.Entries.Count);
        TestContext.Current.SendDiagnosticMessage($"Scanned {scan.Tests} tests in {watch.Elapsed.TotalSeconds:F2} s.");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(15), $"The scan took {watch.Elapsed.TotalSeconds:F2} s.");
    }

    private static IdentityScan Scan(params (string Path, string Text)[] files) =>
        new CSharpIdentityScanner().Scan([.. files.Select(f => new SourceFile(f.Path, f.Text))], TestContext.Current.CancellationToken);
}
