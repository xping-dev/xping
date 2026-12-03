// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;

namespace Xping.Analyzers.CSharp.Tests;

public sealed class CSharpTestDiscoveryTests
{
    [Theory]
    [InlineData("Fact")]
    [InlineData("FactAttribute")]
    [InlineData("Xunit.Fact")]
    [InlineData("global::Xunit.FactAttribute")]
    [InlineData("X::Fact")]
    public void AttributesMatchByNameInEverySpelling(string attribute)
    {
        DiscoveredTest test = Assert.Single(Discover($"class C {{ [{attribute}] public void M() {{ }} }}").Tests);

        Assert.Equal("C.M", test.DeclaringName);
        Assert.Equal("xunit", test.Framework);
    }

    [Theory]
    [InlineData("struct")]
    [InlineData("record struct")]
    [InlineData("interface")]
    public void AFactInAStructIsNotATest(string kind) =>
        Assert.Empty(Discover($"{kind} S {{ [Fact] public void M() {{ }} }}").Tests);

    [Fact]
    public void AFactInARecordClassIsATest() =>
        Assert.Equal("R.M", Assert.Single(Discover("record R { [Fact] public void M() { } }").Tests).DeclaringName);

    [Fact]
    public void ACustomAttributeIsNotATest() =>
        Assert.Empty(Discover("class C { [IntegrationFact] public void A() { } [Trait(\"a\", \"b\")] public void B() { } }").Tests);

    [Fact]
    public void ALocalFunctionIsNotATest() =>
        Assert.Empty(Discover("class C { void M() { [Fact] void Local() { } } }").Tests);

    [Theory]
    [InlineData("using NUnit.Framework;\nclass C { [Theory] public void M(int a) { } }", "nunit")]
    [InlineData("global using NUnit.Framework;\nclass C { [Theory] public void M(int a) { } }", "nunit")]
    [InlineData("class C { [NUnit.Framework.Theory] public void M(int a) { } }", "nunit")]
    [InlineData("class C { [OneTimeSetUp] public void Init() { } [Theory] public void M(int a) { } }", "nunit")]
    [InlineData("class C { [Theory] public void M([Values(1)] int a) { } }", "nunit")]
    [InlineData("using Xunit;\nclass C { [Theory] public void M(int a) { } }", "xunit")]
    [InlineData("class C { [Theory] public void M(int a) { } }", "xunit")]
    public void TheoryIsNUnitOnlyWithAnNUnitSignal(string source, string framework) =>
        Assert.Equal(framework, Discover(source).Tests.Single(t => t.MethodName == "M").Framework);

    [Fact]
    public void AMethodWithParametersIsParameterized()
    {
        FileDiscovery file = Discover("""
            class C
            {
                [Fact] public void None() { }
                [Theory, InlineData(1)] public void Data(int a) { }
                [Test] public void Values([Values(1, 2)] int a) { }
                [TestCaseSource("Cases")] public void FromASource(int a) { }
            }
            """);

        Assert.Equal([false, true, true, true], file.Tests.Select(t => t.Parameterized));
    }

    [Fact]
    public void AnMSTestMethodRunsOnlyOnATestClass()
    {
        FileDiscovery file = Discover("""
            namespace N;
            public class Plain { [TestMethod] public void A() { } }
            [TestClass] public class Marked { [TestMethod] public void B() { } }
            public abstract class Base { [TestMethod] public void C() { } }
            [TestClass] public class Derived : Base { }
            public class Unmarked : Base { }
            [STATestClass] public class Sta : Base { }
            """);

        Assert.Equal(
            ["N.Derived.C", "N.Marked.B", "N.Sta.C"],
            RunNames(file));
    }

    [Fact]
    public void AnXUnitTestRunsOnEveryConcreteDerivedClassInTheFile()
    {
        FileDiscovery file = Discover("""
            namespace N
            {
                public abstract class Base { [Fact] public void A() { } [Fact] public void B() { } }
                public class First : Base { }
                public class Second : Base { public new void B() { } }
                public class Third : Second { }
                public class Generic<T> : Base { }
            }
            """);

        Assert.Equal(
            ["N.First.A", "N.First.B", "N.Generic`1.A", "N.Generic`1.B", "N.Second.A", "N.Third.A"],
            RunNames(file));
    }

    [Fact]
    public void ABaseIsResolvedInCSharpLookupOrderWithinTheFile()
    {
        FileDiscovery file = Discover("""
            using Alias = Other.Base;
            namespace Other { public abstract class Base { [Fact] public void FromOther() { } } }
            namespace Acme.Shop
            {
                public abstract class Base { [Fact] public void FromShop() { } }
                namespace Tests
                {
                    public class ByParent : Base { }
                    public class ByQualified : Other.Base { }
                    public class ByGlobal : global::Acme.Shop.Base { }
                    public class ByAlias : Alias { }
                    public class Outer
                    {
                        public abstract class Base { [Fact] public void FromNested() { } }
                        public class ByNested : Base { }
                    }
                }
            }
            """);

        Assert.Equal(
            [
                "Acme.Shop.Tests.ByAlias.FromOther",
                "Acme.Shop.Tests.ByGlobal.FromShop",
                "Acme.Shop.Tests.ByParent.FromShop",
                "Acme.Shop.Tests.ByQualified.FromOther",
                "Acme.Shop.Tests.Outer+ByNested.FromNested",
            ],
            RunNames(file));
    }

    [Fact]
    public void AnAmbiguousOrMissingBaseIsNotFollowed()
    {
        FileDiscovery file = Discover("""
            using A;
            using B;
            namespace A { public abstract class TestBase { [Fact] public void FromA() { } } }
            namespace B { public abstract class TestBase { [Fact] public void FromB() { } } }
            namespace C
            {
                public class Ambiguous : TestBase { }
                public class Missing : PackageBase { }
            }
            """);

        Assert.Empty(RunNames(file));
    }

    [Fact]
    public void AMatchingAliasWithAnUnscannedTargetStopsTheLookup()
    {
        FileDiscovery file = Discover("""
            using FileBase = Pkg.FileBase;
            using Acme;
            namespace Acme
            {
                public abstract class Base { [Fact] public void T() { } }
                public abstract class FileBase { [Fact] public void U() { } }
            }
            namespace Acme.Tests
            {
                using Base = Pkg.Base;
                public class D : Base { }
            }
            namespace Other
            {
                public class E : FileBase { }
            }
            """);

        Assert.Empty(RunNames(file));
    }

    [Fact]
    public void AnAliasTargetIsResolvedFromItsEnclosingNamespace()
    {
        FileDiscovery file = Discover("""
            namespace Acme.Shared { public abstract class Base { [Fact] public void T() { } } }
            namespace Shared { public abstract class Base { [Fact] public void U() { } } }
            namespace Acme.Tests
            {
                using B = Shared.Base;
                public class D : B { }
            }
            namespace Other
            {
                using G = global::Shared.Base;
                public class E : G { }
            }
            """);

        Assert.Equal(["Acme.Tests.D.T", "Other.E.U"], RunNames(file));
    }

    [Fact]
    public void AUsingNamespaceIsResolvedFromItsEnclosingNamespace()
    {
        FileDiscovery file = Discover("""
            namespace Acme.Shared { public abstract class TestBase { [Fact] public void T() { } } }
            namespace Shared { public abstract class TestBase { [Fact] public void U() { } } }
            namespace Acme.Tests
            {
                using Shared;
                public class D : TestBase { }
            }
            namespace Other
            {
                using global::Shared;
                public class E : TestBase { }
            }
            """);

        Assert.Equal(["Acme.Tests.D.T", "Other.E.U"], RunNames(file));
    }

    [Theory]
    [InlineData("public interface Fixture { }")]
    [InlineData("public struct Fixture { }")]
    [InlineData("public enum Fixture { }")]
    [InlineData("public delegate void Fixture();")]
    public void ANearerNonClassTypeStopsTheLookup(string nonClass)
    {
        FileDiscovery file = Discover($$"""
            namespace Acme { public abstract class Fixture { [Fact] public void T() { } } }
            namespace Acme.Tests
            {
                {{nonClass}}
                public class D : Fixture { }
            }
            """);

        Assert.Empty(RunNames(file));
    }

    [Fact]
    public void AnInterfaceFirstOnOnePartialPartDoesNotHideTheBase()
    {
        FileDiscovery file = Discover("""
            public interface IFixture { }
            public abstract class TestBase { [Fact] public void T() { } }
            public partial class D : IFixture { }
            public partial class D : TestBase { }
            """);

        Assert.Equal(["D.T"], RunNames(file));
    }

    [Fact]
    public void APartialPartListingOnlyInterfacesDoesNotHideTheBase()
    {
        FileDiscovery file = Discover("""
            using System;
            public abstract class TestBase { [Fact] public void T() { } }
            public partial class D : IDisposable { public void Dispose() { } }
            public partial class D : TestBase { }
            """);

        Assert.Equal(["D.T"], RunNames(file));
    }

    [Fact]
    public void AClassMarkerActiveOnlyWithoutSymbolsCounts()
    {
        FileDiscovery file = Discover("""
            #if !NETFRAMEWORK
            [TestClass]
            #endif
            public class C { [TestMethod] public void M() { } }
            """);

        Assert.Equal(["C.M"], RunNames(file));
    }

    [Fact]
    public void ANonLiteralFingerprintIsXPD026AndUnfingerprinted()
    {
        FileDiscovery file = Discover("""
            class C
            {
                [Fact, TestFingerprint(Ids.Checkout)]
                public void M() { }
            }
            """);

        DiscoveredTest test = Assert.Single(file.Tests);
        Assert.Null(test.Fingerprint);
        Assert.True(test.FingerprintNotLiteral);
        Diagnostic diagnostic = Assert.Single(file.Diagnostics);
        Assert.Equal(DiagnosticCodes.FingerprintNotLiteral, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("t.cs", diagnostic.File);
        Assert.Equal(3, diagnostic.Line);
    }

    [Theory]
    [InlineData("\"a\\tb\"")]
    [InlineData("\"a\\\\b\"")]
    [InlineData("@\"say \"\"hi\"\"\"")]
    [InlineData("\"\"\"\n    multi\n    \"\"\"")]
    [InlineData("@\"two\nlines\"")]
    [InlineData("\"a\"u8")]
    public void AnEscapedLiteralIsNotPlain(string literal)
    {
        DiscoveredTest test = Assert.Single(Discover($"class C {{ [Fact, TestFingerprint({literal})] public void M() {{ }} }}").Tests);

        Assert.Null(test.Fingerprint);
        Assert.True(test.FingerprintNotLiteral);
    }

    [Theory]
    [InlineData("\"fp\"", "fp")]
    [InlineData("@\"fp\"", "fp")]
    [InlineData("\"\"\"fp\"\"\"", "fp")]
    [InlineData("\"\"\"\"say \"hi\" now\"\"\"\"", "say \"hi\" now")]
    [InlineData("\" fp \"", "fp")]
    public void APlainLiteralIsReadAsWritten(string literal, string fingerprint) =>
        Assert.Equal(fingerprint, Assert.Single(Discover($"class C {{ [Fact, TestFingerprint({literal})] public void M() {{ }} }}").Tests).Fingerprint);

    [Fact]
    public void ANonLiteralAttributeHidesItsComment()
    {
        FileDiscovery file = Discover("""
            class C
            {
                // xping:fp from-comment
                [Fact]
                [TestFingerprint(Ids.Value)]
                public void NextToAComment() { }

                [Fact]
                [TestFingerprint(Ids.Value)]
                [TestFingerprint("literal")]
                public void NextToALiteral() { }
            }
            """);

        Assert.All(file.Tests, t =>
        {
            Assert.Null(t.Fingerprint);
            Assert.False(t.FingerprintConflict);
        });
        Assert.Equal([DiagnosticCodes.FingerprintNotLiteral, DiagnosticCodes.FingerprintNotLiteral], file.Diagnostics.Select(d => d.Code));
    }

    [Fact]
    public void ABlankLineBreaksTheMarker()
    {
        FileDiscovery file = Discover("""
            class C
            {
                // xping:fp separated

                [Fact]
                public void M() { }
            }
            """);

        Assert.Null(Assert.Single(file.Tests).Fingerprint);
    }

    [Theory]
    [InlineData("/* block */")]
    [InlineData("#pragma warning disable CA1822")]
    [InlineData("int _field;")]
    public void ABlockCommentADirectiveOrCodeBreaksTheMarker(string between)
    {
        FileDiscovery file = Discover($$"""
            class C
            {
                // xping:fp separated
                {{between}}
                [Fact]
                public void M() { }
            }
            """);

        Assert.Null(Assert.Single(file.Tests).Fingerprint);
    }

    [Fact]
    public void AMarkerBetweenAttributeListsCounts()
    {
        FileDiscovery file = Discover("""
            class C
            {
                [Fact]
                // xping:fp between
                [Trait("a", "b")]
                public void Lists() { }

                [Fact]
                // xping:fp before-modifiers
                public void Modifiers() { }

                // xping:fp above-doc
                /// <summary>Documented.</summary>
                [Fact]
                public void Doc() { }
            }
            """);

        Assert.Equal(["between", "before-modifiers", "above-doc"], file.Tests.Select(t => t.Fingerprint));
    }

    [Fact]
    public void TwoDisagreeingAttributesAreAConflict()
    {
        FileDiscovery file = Discover("""
            class C
            {
                // xping:fp a
                [Fact]
                [TestFingerprint("a")]
                [TestFingerprint("b")]
                public void M() { }
            }
            """);

        DiscoveredTest test = Assert.Single(file.Tests);
        Assert.Null(test.Fingerprint);
        Assert.True(test.FingerprintConflict);
        Assert.Equal(["a", "b", "a"], test.Markers);
        Diagnostic diagnostic = Assert.Single(file.Diagnostics);
        Assert.Equal(DiagnosticCodes.FingerprintConflict, diagnostic.Code);
        Assert.Equal("The fingerprint markers of C.M disagree (\"a\", \"b\"); the test has no fingerprint.", diagnostic.Message);
    }

    [Fact]
    public void ANativeMarkerWinsOverADisagreeingComment()
    {
        FileDiscovery file = Discover("""
            class C
            {
                // xping:fp comment
                [Fact, TestFingerprint("native")]
                public void M() { }
            }
            """);

        DiscoveredTest test = Assert.Single(file.Tests);
        Assert.Equal("native", test.Fingerprint);
        Assert.True(test.FingerprintConflict);
        Assert.EndsWith("keeping \"native\".", Assert.Single(file.Diagnostics).Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AClassOrParameterAttributeIsNotAMarker()
    {
        FileDiscovery file = Discover("""
            [TestFingerprint("class")]
            class C
            {
                [Theory]
                public void M([TestFingerprint("parameter")] int a) { }
            }
            """);

        Assert.Null(Assert.Single(file.Tests).Fingerprint);
        Assert.Empty(file.Diagnostics);
    }

    [Theory]
    [InlineData("NET8_0_OR_GREATER")]
    [InlineData("!NET48")]
    [InlineData("DEBUG")]
    public void ATestUnderAnIfIsFoundWhetherOrNotItsSymbolIsDefined(string condition)
    {
        FileDiscovery file = Discover($$"""
            class C
            {
            #if {{condition}}
                [Fact]
                public void M() { }
            #endif
            }
            """);

        Assert.Equal("C.M", Assert.Single(file.Tests).DeclaringName);
    }

    [Fact]
    public void AnElseBranchIsFound()
    {
        FileDiscovery file = Discover("""
            class C
            {
            #if NET48
                [Fact] public void A() { }
            #else
                [Fact] public void B() { }
            #endif
            }
            """);

        Assert.Equal(["C.A", "C.B"], file.Tests.Select(t => t.DeclaringName));
    }

    [Theory]
    [InlineData("false")]
    [InlineData("A && !A")]
    public void IfFalseIsNotATest(string condition) =>
        Assert.Empty(Discover($"class C\n{{\n#if {condition}\n    [Fact] public void M() {{ }}\n#endif\n}}\n").Tests);

    [Fact]
    public void ATestInBothBranchesIsTwoDeclarations()
    {
        FileDiscovery file = Discover("""
            class C
            {
            #if NET8_0_OR_GREATER
                [Fact] public void M() { }
            #else
                [Fact] public void M() { }
            #endif
            }
            """);

        Assert.Equal(["C.M", "C.M"], file.Tests.Select(t => t.DeclaringName));
        Assert.Equal([4, 6], file.Tests.Select(t => t.Line));
    }

    [Fact]
    public void ATestWithAnIfAroundItsAttributeIsOneTestReadFromTheSecondTree()
    {
        FileDiscovery file = Discover("""
            class C
            {
            #if NET8_0_OR_GREATER
                [TestFingerprint("net8")]
            #endif
                [Fact]
                public void M()
                {
            #if NET8_0_OR_GREATER
                    Assert.True(true);
            #endif
                }
            }
            """);

        DiscoveredTest test = Assert.Single(file.Tests);
        Assert.Equal("net8", test.Fingerprint);
        Assert.Equal(4, test.Line);
    }

    [Fact]
    public void ASyntaxErrorLeavesTheFileUnparsed()
    {
        FileDiscovery file = Discover("class C { [Fact] public void M( { } }");

        Assert.False(file.Parsed);
        Assert.Empty(file.Tests);
        Assert.Empty(file.Diagnostics);
        Assert.All(file.Classes, c => Assert.True(c.IsBlocker));
    }

    [Fact]
    public void AnErrorInTheAllSymbolsTreeLeavesTheFileUnparsed()
    {
        FileDiscovery file = Discover("""
            class C
            #if NET48
                : IDisposable
            #endif
            #if NET8_0
                : IAsyncDisposable
            #endif
            {
                [Fact] public void M() { }
            }
            """);

        Assert.False(file.Parsed);
        Assert.Empty(file.Tests);
    }

    [Fact]
    public void AnActiveErrorDirectiveIsNotASyntaxError()
    {
        FileDiscovery file = Discover("""
            #if NET8_0_OR_GREATER
            using Xunit;
            #else
            #error Unsupported framework
            #endif
            class C { [Fact] public void M() { } }
            """);

        Assert.True(file.Parsed);
        Assert.Single(file.Tests);
    }

    [Fact]
    public void NamesFollowNamespacesNestingAndVerbatimIdentifiers()
    {
        FileDiscovery file = Discover("""
            namespace Acme.Shop
            {
                namespace Tests
                {
                    public class Outer<T>
                    {
                        public class @class
                        {
                            [Fact] public void @event() { }
                            [Fact] public void Generic<TItem>() { }
                        }
                    }
                }
            }
            """);

        Assert.Equal(
            ["Acme.Shop.Tests.Outer`1+class.event", "Acme.Shop.Tests.Outer`1+class.Generic"],
            file.Tests.Select(t => t.DeclaringName));
    }

    [Fact]
    public void LineEndingsDoNotChangeWhatIsFound()
    {
        const string Source = "class C\n{\n    // xping:fp a\n    [Fact]\n    public void M() { }\n}\n";

        DiscoveredTest lf = Assert.Single(Discover(Source).Tests);
        DiscoveredTest crlf = Assert.Single(Discover(Source.Replace("\n", "\r\n", StringComparison.Ordinal)).Tests);

        Assert.Equal((lf.DeclaringName, lf.Fingerprint, lf.Line), (crlf.DeclaringName, crlf.Fingerprint, crlf.Line));
    }

    private static FileDiscovery Discover(string source) =>
        CSharpTestDiscovery.Discover("t.cs", source, TestContext.Current.CancellationToken);

    private static List<string> RunNames(FileDiscovery file)
    {
        ClassResolver resolver = new(file.Classes);
        return [.. file.Tests
            .SelectMany(t => resolver.RunsOn(t).Select(c => c + "." + t.MethodName))
            .Order(StringComparer.Ordinal)];
    }
}
