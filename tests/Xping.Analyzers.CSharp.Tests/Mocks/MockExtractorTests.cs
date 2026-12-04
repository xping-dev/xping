// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp.Mocks;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Tests.Mocks;

public sealed class MockExtractorTests
{
    [Fact]
    public void LibrariesApplyOnlyWhenInPlay()
    {
        const string body = """
            var calculator = new Mock<IFeeCalculator>();
            var clock = Substitute.For<IClock>();
            var table = A.Fake<ITaxTable>();
            var fixture = new Fixture();
            var order = fixture.Create<Order>();
            """;

        ExtractedMocks without = MockHarness.Single(MockHarness.XUnit(body, usings: ""));
        Assert.Equal(["table"], without.Mocks.Select(m => m.Variable));
        Assert.DoesNotContain(without.Constructions, c => c.Via == ConstructionVia.Factory);

        ExtractedMocks with = MockHarness.Single(MockHarness.XUnit(body, usings: "using Moq;\nusing NSubstitute;\nusing AutoFixture.Xunit2;"));
        Assert.Equal(["calculator", "clock", "table"], with.Mocks.Select(m => m.Variable));
        Assert.Equal(["moq", "nsubstitute", "fakeiteasy"], with.Mocks.Select(m => m.Library));
        Assert.Contains(with.Constructions, c => c is { Type: "Order", Via: ConstructionVia.Factory, Variable: "order" });
    }

    [Fact]
    public void ACallOnAnUnknownReceiverIsNotASetup()
    {
        MockFact mock = MockHarness.OneMock(MockHarness.XUnit(
            """
            var calculator = Substitute.For<IFeeCalculator>();
            signature.Returns(42m);
            other.Calculate(order).Returns(42m);
            builder.Setup(c => c.Calculate(order)).Returns(42m);
            calculator.Calculate(order).Returns(42m);
            """,
            usings: "using Moq;\nusing NSubstitute;"));

        MockSetup setup = Assert.Single(mock.Setups);
        Assert.Equal("Calculate", setup.Member);
        Assert.Equal("42", setup.Returns!.Fingerprint);
    }

    [Fact]
    public void AMockWithoutAVariableIsNotWritten()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            var calculator = new FeeCalculator(Mock.Of<IFeeRepository>(), new Mock<ITaxTable>().Object);
            Assert.Equal(5, Mock.Of<ICalc>(c => c.Get() == 5).Get());
            """));

        Assert.Empty(extracted.Mocks);
        ConstructionFact construction = Assert.Single(extracted.Constructions);
        Assert.Equal("FeeCalculator", construction.Type);
    }

    [Fact]
    public void AMockTypedMemberIsAMockHoweverItIsAssigned()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            "_repository.Setup(r => r.Load()).Returns(table);",
            members: """
                private readonly Mock<IFeeRepository> _repository;

                public FeeCalculatorTests() => _repository = new Mock<IFeeRepository>();

                public void Reset() => _repository = new Mock<IFeeRepository>();
                """));

        MockFact mock = Assert.Single(extracted.Mocks);
        Assert.Equal("_repository", mock.Variable);
        Assert.Equal("IFeeRepository", mock.Type);
        Assert.Equal("_repository", mock.Text);
        Assert.Equal("Load", Assert.Single(mock.Setups).Member);
    }

    [Fact]
    public void AMemberAssignedOutsideItsDeclarationIsNotRead()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            _clock.Now.Returns(epoch);
            _table.Rate.Returns(0.2m);
            Assert.NotNull(_calculator);
            """,
            usings: "using NSubstitute;",
            members: """
                private IClock _clock = Substitute.For<IClock>();
                private readonly ITaxTable _table = Substitute.For<ITaxTable>();
                private FeeCalculator _calculator = new(TaxTable.Default);

                public void Reset()
                {
                    _clock = Substitute.For<IClock>();
                    _calculator = new(TaxTable.Default);
                }
                """));

        MockFact mock = Assert.Single(extracted.Mocks);
        Assert.Equal("_table", mock.Variable);
        Assert.Equal("Rate", Assert.Single(mock.Setups).Member);
        Assert.Empty(extracted.Constructions);
    }

    [Fact]
    public void AMemberTheTestDoesNotUseIsNotListed()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            "Assert.True(true);",
            members: """
                private readonly Mock<IFeeRepository> _repository = new();
                private readonly FeeCalculator _calculator = new(TaxTable.Default);
                """));

        Assert.Empty(extracted.Mocks);
        Assert.Empty(extracted.Constructions);
    }

    [Fact]
    public void CallBaseMakesAMockPartial()
    {
        IReadOnlyList<(string Name, ExtractedMocks Extracted)> tests = MockHarness.Extract("""
            using FakeItEasy;
            using Moq;
            using NSubstitute;
            using Xunit;

            public class FeeCalculatorTests
            {
                [Fact]
                public void Initializer() { var m = new Mock<FeeCalculator> { CallBase = true }; }

                [Fact]
                public void Assignment() { var m = new Mock<FeeCalculator>(); m.CallBase = true; }

                [Fact]
                public void Option() { var m = A.Fake<FeeCalculator>(o => o.CallsBaseMethods()); }

                [Fact]
                public void PartsOf() { var m = Substitute.ForPartsOf<FeeCalculator>(); }

                [Fact]
                public void Full() { var m = new Mock<FeeCalculator> { CallBase = false }; m.CallBase = false; }
            }
            """);

        Assert.Equal([true, true, true, true, false], tests.Select(t => Assert.Single(t.Extracted.Mocks).Partial));
    }

    [Fact]
    public void ACallBaseSetupIsNotASetup()
    {
        MockFact moq = MockHarness.OneMock(MockHarness.XUnit(
            """
            var calculator = new Mock<FeeCalculator>();
            calculator.Setup(c => c.Calculate(It.IsAny<Order>())).CallBase();
            calculator.Setup(c => c.DiscountFor(It.IsAny<Order>())).Returns(0.1m);
            """));
        MockFact fake = MockHarness.OneMock(MockHarness.XUnit(
            """
            var calculator = A.Fake<FeeCalculator>();
            A.CallTo(() => calculator.Calculate(A<Order>._)).CallsBaseMethod();
            """,
            usings: "using FakeItEasy;"));

        Assert.True(moq.Partial);
        Assert.Equal("DiscountFor", Assert.Single(moq.Setups).Member);
        Assert.True(fake.Partial);
        Assert.Empty(fake.Setups);
    }

    [Fact]
    public void AnInterfaceFromAutoFixtureIsNotAConstruction()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            var fixture = new Fixture();
            var calculator = fixture.Create<IFeeCalculator>();
            var orders = fixture.CreateMany<Order>();
            var repository = fixture.Freeze<Mock<IFeeRepository>>();
            var table = fixture.Freeze<TaxTable>();
            """,
            usings: "using AutoFixture;\nusing Moq;"));

        Assert.Equal(
            [("Fixture", ConstructionVia.New, "fixture"), ("TaxTable", ConstructionVia.Factory, "table")],
            extracted.Constructions.Select(c => (c.Type, c.Via, c.Variable!)));
        MockFact mock = Assert.Single(extracted.Mocks);
        Assert.Equal(("repository", "moq", "IFeeRepository"), (mock.Variable, mock.Library, mock.Type));
    }

    [Fact]
    public void OnlyAKnownDelegateTypeIsNotAConstruction()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            var handler = new StubHttpMessageHandler(req => new HttpResponseMessage(HttpStatusCode.OK));
            var lazy = new Lazy<FeeCalculator>(() => new FeeCalculator(table));
            var action = new Action(() => { });
            var func = new Func<int>(() => 1);
            """));

        Assert.Equal(
            ["StubHttpMessageHandler", "HttpResponseMessage", "Lazy<FeeCalculator>", "FeeCalculator"],
            extracted.Constructions.Select(c => c.Type));
    }

    [Fact]
    public void ASutNamedDeclarationIsADeclaredConstruction()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            FeeCalculator sut = Build();
            var subject = Build();
            IFeeCalculator systemUnderTest = mock.Object;
            Assert.Equal(_sut.Rate, _Subject.Rate);
            """,
            members: """
                private readonly Mock<IFeeCalculator> mock = new();
                private readonly TaxTable _sut;
                private readonly IFeeRepository _Subject = Substitute.For<IFeeRepository>();
                """,
            usings: "using Moq;\nusing NSubstitute;"));

        Assert.Equal(
            [("TaxTable", "_sut"), ("FeeCalculator", "sut")],
            extracted.Constructions.Select(c => (c.Type, c.Variable!)));
        Assert.All(extracted.Constructions, c => Assert.Equal(ConstructionVia.Declared, c.Via));
        Assert.Equal(["mock", "_Subject"], extracted.Mocks.Select(m => m.Variable));
    }

    [Fact]
    public void AMockReassignedIsNotTraced()
    {
        MockFact first = MockHarness.Single(MockHarness.XUnit(
            """
            var calculator = new Mock<IFeeCalculator>();
            calculator = new Mock<IFeeCalculator>();
            calculator.Setup(c => c.Calculate(order)).Returns(1m);
            """)).Mocks[0];

        Assert.Empty(first.Setups);
    }

    [Fact]
    public void ASetupFollowsTheHandleThroughLocalsAndMockGet()
    {
        MockFact mock = MockHarness.OneMock(MockHarness.XUnit(
            """
            var calculator = new Mock<IFeeCalculator>();
            var handle = calculator.Object;
            var wrapper = Mock.Get(handle);
            wrapper.Setup(c => c.Inner.Rate).Returns(0.2m);
            """));

        MockSetup setup = Assert.Single(mock.Setups);
        Assert.Equal("Inner.Rate", setup.Member);
        Assert.Equal("0.2", setup.Returns!.Fingerprint);
        Assert.True(setup.Returns.Literal);
    }

    [Fact]
    public void ASetupSpanCoversTheWholeChain()
    {
        MockFact mock = MockHarness.OneMock(MockHarness.XUnit(
            "var c = new Mock<IFeeCalculator>();\n        c.Setup(x => x.Get()).Callback(() => { }).Returns(1).Verifiable();"));

        MockSetup setup = Assert.Single(mock.Setups);
        Assert.Equal(setup.Span.Line, setup.Span.EndLine);
        Assert.Equal("c.Setup(x => x.Get()).Callback(() => { }).Returns(1).Verifiable()".Length, setup.Span.EndColumn - setup.Span.Column);
        Assert.Equal("1", setup.Returns!.Fingerprint);
    }

    [Fact]
    public void AMethodGroupReturnsNoValue()
    {
        MockFact mock = MockHarness.OneMock(MockHarness.XUnit(
            """
            var calc = new Mock<IFeeCalculator>();
            var fee = 5m;
            calc.Setup(c => c.Fee(It.IsAny<decimal>())).Returns(ComputeFee);
            calc.Setup(c => c.Rate).Returns(fee);
            calc.Setup(c => c.Tax).Returns(_tax);
            """,
            members: "private readonly decimal _tax = 0.2m;\n    private static decimal ComputeFee(decimal amount) => amount;"));

        Assert.Equal(["Fee", "Rate", "Tax"], mock.Setups.Select(s => s.Member));
        Assert.Equal([null, "fee", "_tax"], mock.Setups.Select(s => s.Returns?.Fingerprint));
    }

    [Fact]
    public void AMoqReturnsWithADelayStillReturnsItsValue()
    {
        MockFact mock = MockHarness.OneMock(MockHarness.XUnit(
            """
            var gateway = new Mock<IPaymentGateway>();
            gateway.Setup(g => g.ChargeAsync(It.IsAny<decimal>())).ReturnsAsync(42.50m, TimeSpan.FromMilliseconds(10));
            """));

        Assert.Equal("42.5", Assert.Single(mock.Setups).Returns?.Fingerprint);
    }

    [Fact]
    public void NSubstituteReturnsWithSeveralValuesIsMany()
    {
        MockFact mock = MockHarness.OneMock(MockHarness.XUnit(
            """
            var gateway = Substitute.For<IPaymentGateway>();
            gateway.Charge(1m).Returns(1m, 2m);
            """,
            usings: "using NSubstitute;"));

        MockSetup setup = Assert.Single(mock.Setups);
        Assert.Null(setup.Returns);
    }

    [Fact]
    public void CreateOnAMockRepositoryIsNothing()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            var repo = new MockRepository(MockBehavior.Strict);
            var calc = repo.Create<FeeCalculator>();
            var gateway = repo.Create<Mock<IPaymentGateway>>();
            """,
            usings: "using AutoFixture;\nusing Moq;"));

        Assert.Equal(["MockRepository"], extracted.Constructions.Select(c => c.Type));
        Assert.Empty(extracted.Mocks);
    }

    [Fact]
    public void CreateOnATargetTypedMockRepositoryIsNothing()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            MockRepository repo = new(MockBehavior.Strict);
            var calc = repo.Create<FeeCalculator>();
            var other = _repo.Create<FeeCalculator>();
            """,
            usings: "using AutoFixture;\nusing Moq;",
            members: "private readonly MockRepository _repo = new(MockBehavior.Strict);"));

        Assert.Equal(["MockRepository", "MockRepository"], extracted.Constructions.Select(c => c.Type));
        Assert.Empty(extracted.Mocks);
    }

    [Fact]
    public void WhatAMockMemberIsBuiltFromIsAConstruction()
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            """
            _calc.Fee(1m);
            _m.Object.Fee(1m);
            """,
            usings: "using FakeItEasy;\nusing Moq;",
            members: "private readonly IFeeCalculator _calc = A.Fake<IFeeCalculator>(o => o.Wrapping(new FeeCalculator(TaxTable.Default)));\n"
                + "    private readonly Mock<FeeCalculator> _m = new(new TaxTable());"));

        Assert.Equal(["FeeCalculator", "TaxTable"], extracted.Constructions.Select(c => c.Type));
        Assert.Equal(["_calc", "_m"], extracted.Mocks.Select(m => m.Variable));
    }

    [Fact]
    public void CreateOnAMockRepositoryMemberAssignedInTheConstructorIsNothing()
    {
        string source = """
            using AutoFixture;
            using Moq;
            using Xunit;

            public class CartTests
            {
                private readonly MockRepository _repo;

                public CartTests() { _repo = new MockRepository(MockBehavior.Strict); }

                [Fact]
                public void Adds()
                {
                    var calc = _repo.Create<FeeCalculator>();
                    var gateway = _repo.Create<Mock<IPaymentGateway>>();
                    Assert.NotNull(calc);
                }
            }
            """;

        ExtractedMocks extracted = MockHarness.Single(source);

        Assert.Empty(extracted.Constructions);
        Assert.Empty(extracted.Mocks);
    }

    [Theory]
    [InlineData("MockRepository repo = CreateRepository();", "repo", "")]
    [InlineData("", "repo", "MockRepository repo")]
    [InlineData("", "this._repo", "")]
    [InlineData("var repo = new MockRepository(MockBehavior.Strict);", "repo", "")]
    public void CreateOnAnyMockRepositoryHolderIsNothing(string declaration, string receiver, string parameters)
    {
        ExtractedMocks extracted = MockHarness.Single(MockHarness.XUnit(
            $"""
            {declaration}
            var calc = {receiver}.Create<FeeCalculator>();
            var gateway = {receiver}.Create<Mock<IPaymentGateway>>();
            """,
            usings: "using AutoFixture;\nusing Moq;",
            members: "private readonly MockRepository _repo = new(MockBehavior.Strict);\n"
                + "    private static MockRepository CreateRepository() => new(MockBehavior.Strict);",
            parameters: parameters));

        Assert.DoesNotContain(extracted.Constructions, c => c.Type == "FeeCalculator");
        Assert.Empty(extracted.Mocks);
    }
}
