// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

/// <summary>In-test documents for the JSON form; the hand-written fixtures are in <c>samples/facts/</c> (<see cref="FactsFixtures"/>).</summary>
internal static class FactsSamples
{
    public static Span At(int line, int column = 5, int endLine = 0, int endColumn = 40) =>
        new() { Line = line, Column = column, EndLine = endLine == 0 ? line : endLine, EndColumn = endColumn };

    // Every property of the model set at least once.
    public static ChangeSetFacts Full() => new()
    {
        Diagnostics = [DiagnosticCodes.Create(DiagnosticCodes.FileNotAnalyzed, "The new version of b.py was not analyzed.", "b.py", 3)],
        Files =
        [
            new FileFacts
            {
                Path = "tests/FeeTests.cs",
                OldPath = "tests/OldFeeTests.cs",
                Status = FileChangeStatus.Renamed,
                Language = "csharp",
                Old = new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = [FullTest()] },
                New = new FactsSide { Analysis = SideAnalysis.NotAnalyzed, NotAnalyzedReason = NotAnalyzedReason.ParseError },
                Diagnostics = [StaticAnalysis.FileNotAnalyzed("tests/FeeTests.cs", "new", NotAnalyzedReason.ParseError)],
            },
        ],
    };

    public static TestFacts FullTest() => new()
    {
        Name = "Acme.Tests.FeeTests.Refunds",
        ConcreteClasses = ["Acme.Tests.DerivedA", "Acme.Tests.DerivedB"],
        Fingerprint = "3f2b9c1e",
        Parameterized = true,
        Framework = "xunit",
        Span = At(10, 5, 30, 6),
        Disabled = new DisabledFact { How = DisabledHow.AttributeRemoved },
        Skip = new SkipFact { How = SkipHow.Attribute, Conditional = true, Reason = "flaky <on CI>", Span = At(11) },
        Assertions =
        [
            new AssertionFact
            {
                Matcher = "xunit:Assert.InRange",
                Level = AssertionLevel.Bounded,
                Subject = new AssertionSubject { Root = "fee", Aspect = SubjectAspect.Value },
                Parameters =
                [
                    new NumericParameter { Role = ParameterRole.LowerBound, Value = 1 },
                    new NumericParameter { Role = ParameterRole.UpperBound, Value = 10.5 },
                ],
                Expected = new ExpectedValue { Fingerprint = "42.5", Literal = true },
                ValueOrigin = new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = "calculator" },
                Site = new AssertionSite { Swallowed = true, InLoop = true, ViaHelper = "AssertFee" },
                Span = At(20),
                Text = "Assert.InRange(fee, 1, 10.5);",
            },
        ],
        HelperCalls = [new HelperCall { Name = "AssertRefund", Span = At(21) }],
        Timeouts =
        [
            new TimeoutFact
            {
                Source = "cancellationToken",
                Value = new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = 250 },
                Span = At(14),
                Text = "new CancellationTokenSource(TimeSpan.FromMilliseconds(250))",
            },
        ],
        Mocks =
        [
            new MockFact
            {
                Variable = "calculator",
                Library = "moq",
                Type = "IFeeCalculator",
                Partial = true,
                Setups = [new MockSetup { Member = "Calculate", Returns = new ExpectedValue { Fingerprint = "42.5", Literal = true }, Span = At(16) }],
                Span = At(15),
                Text = "new Mock<IFeeCalculator>()",
            },
        ],
        Constructions = [new ConstructionFact { Type = "FeeService", Variable = "sut", Via = ConstructionVia.New, Span = At(17) }],
        ClassUnderTest = new ClassUnderTest
        {
            Type = "FeeService",
            Confidence = Confidence.High,
            From = [ClassUnderTestSignal.Name, ClassUnderTestSignal.Construction],
        },
        Suppressions = [new SuppressionFact { Rules = ["XP001"], Reason = "requirement changed", Span = At(9) }],
        Body = new BodyFacts { Hash = BodyHash.Of(["var", "$", "=", "1", ";"]), Tokens = ["var", "$", "=", "1", ";"] },
    };

    public static ChangeSetFacts OneTest(TestFacts test) => new()
    {
        Files =
        [
            new FileFacts
            {
                Path = "tests/FeeTests.cs",
                Status = FileChangeStatus.Added,
                Language = "csharp",
                New = new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = [test] },
            },
        ],
    };
}
