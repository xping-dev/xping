// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Assertions;
using Xping.Analyzers.CSharp.Mocks;
using Xping.Core.Facts;
using Xping.Testing;

namespace Xping.Analyzers.CSharp.Tests.Mocks;

/// <summary>Where an asserted value comes from (Spec 016 §8).</summary>
public sealed class ValueOriginTests
{
    [Fact]
    public void MockReturnNeedsASetupForThatMember()
    {
        string setUp = MockHarness.XUnit("""
            var calc = new Mock<IFeeCalculator>();
            calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
            Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
            """);
        string other = MockHarness.XUnit("""
            var calc = new Mock<IFeeCalculator>();
            calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
            Assert.Equal(0m, calc.Object.Surcharge(new Order(10m)));
            """);
        string throws = MockHarness.XUnit("""
            var calc = new Mock<IFeeCalculator>();
            calc.Setup(c => c.Calculate(It.IsAny<Order>())).Throws<InvalidOperationException>();
            Assert.Equal(0m, calc.Object.Calculate(new Order(10m)));
            """);

        Assert.Equal(new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = "calc" }, MockHarness.OneOrigin(setUp));
        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(other)?.Kind);
        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(throws)?.Kind);
    }

    [Fact]
    public void APartialMockWithoutASetupIsUnknown()
    {
        string none = MockHarness.XUnit("""
            var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
            Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
            """);
        string after = MockHarness.XUnit("""
            var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
            var fee = calc.Object.Calculate(new Order(10m));
            calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
            Assert.Equal(42.50m, fee);
            """);
        string before = MockHarness.XUnit("""
            var calc = new Mock<FeeCalculator>(TaxTable.Default) { CallBase = true };
            calc.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(42.50m);
            var fee = calc.Object.Calculate(new Order(10m));
            Assert.Equal(42.50m, fee);
            """);
        string specific = MockHarness.XUnit(
            """
            var calc = Substitute.ForPartsOf<FeeCalculator>(TaxTable.Default);
            var order = new Order(10m);
            calc.Calculate(order).Returns(42.50m);
            Assert.Equal(42.50m, calc.Calculate(order));
            """,
            usings: "using NSubstitute;");

        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(none)?.Kind);
        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(after)?.Kind);
        Assert.Equal(ValueOriginKind.MockReturn, MockHarness.OneOrigin(before)?.Kind);
        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(specific)?.Kind);
    }

    [Fact]
    public void AMethodOnAMockReturnIsUnknown()
    {
        string property = MockHarness.XUnit("""
            var repo = new Mock<IOrderRepository>();
            repo.Setup(r => r.Find(It.IsAny<int>())).Returns(new Order(10m));
            var order = repo.Object.Find(1);
            Assert.Equal(10m, order.Total);
            """);
        string method = MockHarness.XUnit("""
            var repo = new Mock<IOrderRepository>();
            repo.Setup(r => r.Find(It.IsAny<int>())).Returns(new Order(10m));
            var order = repo.Object.Find(1);
            Assert.Equal(11.90m, order.TotalWithTax());
            """);

        Assert.Equal(ValueOriginKind.MockReturn, MockHarness.OneOrigin(property)?.Kind);
        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(method)?.Kind);
    }

    [Fact]
    public void ADependencyMockGivesRealCall()
    {
        string source = MockHarness.XUnit("""
            var repo = new Mock<IOrderRepository>();
            repo.Setup(r => r.Find(It.IsAny<int>())).Returns(new Order(10m));
            var calc = new FeeCalculator(repo.Object);
            var fee = calc.Calculate(new Order(10m));
            Assert.Equal(42.50m, fee);
            """);

        Assert.Equal(new ValueOrigin { Kind = ValueOriginKind.RealCall }, MockHarness.OneOrigin(source));
    }

    [Fact]
    public void AStaticPropertyIsUnknown()
    {
        string property = MockHarness.XUnit("Assert.Equal(TimeSpan.FromDays(1), Sandbox.RatesAge);");
        string call = MockHarness.XUnit("Assert.Equal(3, Catalog.Load().Prices.Count);");

        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(property)?.Kind);
        Assert.Equal(ValueOriginKind.RealCall, MockHarness.OneOrigin(call)?.Kind);
    }

    [Fact]
    public void ANinthNameIsUnknown()
    {
        static string Chain(int names)
        {
            // n1 is the first name; each further local adds one.
            IEnumerable<string> copies = Enumerable.Range(2, names - 1).Select(i => $"var n{i} = n{i - 1};");
            return MockHarness.XUnit($"""
                var calc = new FeeCalculator(TaxTable.Default);
                var n1 = calc.Calculate(new Order(10m));
                {string.Join("\n", copies)}
                Assert.Equal(42.50m, n{names});
                """);
        }

        // calc is a name too: n1…n7 and calc make eight, n1…n8 and calc nine.
        Assert.Equal(ValueOriginKind.RealCall, MockHarness.OneOrigin(Chain(7))?.Kind);
        Assert.Equal(ValueOriginKind.Unknown, MockHarness.OneOrigin(Chain(8))?.Kind);
    }

    [Fact]
    public void ThrowsAndCallsAssertionsHaveNoValueOrigin()
    {
        string source = MockHarness.XUnit("""
            var gateway = new Mock<IPriceGateway>();
            var publisher = new PricePublisher(gateway.Object);
            Assert.Throws<ArgumentNullException>(() => publisher.Publish(null!));
            gateway.Verify(g => g.Send(It.IsAny<Price>()), Times.Never());
            """);

        TestFacts test = MockHarness.OneTest(source);

        Assert.Equal(2, test.Assertions.Count);
        Assert.All(test.Assertions, a => Assert.Null(a.ValueOrigin));
    }

    [Fact]
    public void ASetupInAFollowedHelperCounts()
    {
        string source = MockHarness.XUnit(
            """
            var calc = new Mock<IFeeCalculator>();
            Arrange(calc, 42.50m);
            Assert.Equal(42.50m, calc.Object.Calculate(new Order(10m)));
            """,
            members: """
            private static void Arrange(Mock<IFeeCalculator> calculator, decimal fee) =>
                calculator.Setup(c => c.Calculate(It.IsAny<Order>())).Returns(fee);
            """);

        Assert.Equal(new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = "calc" }, MockHarness.OneOrigin(source));
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void EveryValueOrCountSubjectHasAValueOrigin(string path)
    {
        foreach (TestFacts test in MockHarness.Facts(File.ReadAllText(path)))
        {
            foreach (AssertionFact assertion in test.Assertions)
            {
                bool traced = assertion.Subject is { Aspect: SubjectAspect.Value or SubjectAspect.Count };
                Assert.True(
                    traced == assertion.ValueOrigin is not null,
                    $"{test.Name}, {assertion.Text}: valueOrigin {(traced ? "missing" : "written")}.");
            }
        }
    }

    [Theory]
    [MemberData(nameof(Sources))]
    public void TheLiteralOriginAndTheTrivialLevelAgree(string path)
    {
        foreach ((string name, ExtractedAssertions assertions, ExtractedMocks mocks) in MockHarness.ExtractWithAssertions(File.ReadAllText(path)))
        {
            for (int i = 0; i < assertions.Assertions.Count; i++)
            {
                AssertionSource source = assertions.Sources[i];
                if (source.Root is null || source.Aspect is not (SubjectAspect.Value or SubjectAspect.Count))
                    continue;

                // The level rule Spec 013 §7.3 applies to the same root in the same scopes.
                bool constant = ConstantValues.IsConstant(source.Root, source.Scopes.ScopeOf);
                bool literal = mocks.Origins[i]?.Kind == ValueOriginKind.Literal;
                Assert.True(constant == literal, $"{name}, {assertions.Assertions[i].Text}: constant {constant}, literal {literal}.");
                if (literal)
                    Assert.Equal(AssertionLevel.Trivial, assertions.Assertions[i].Level);
            }
        }
    }

    /// <summary>Every source of Spec 016 §11.1 and Spec 013 §14.1.</summary>
    public static TheoryData<string> Sources { get; } =
    [
        .. new[] { "mocks", "assertions" }
            .SelectMany(root => Directory.GetDirectories(RepositoryPaths.Combine("samples", root)))
            .SelectMany(folder => Directory.GetFiles(folder, "*.cs"))
            .Order(StringComparer.Ordinal),
    ];
}
