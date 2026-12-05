// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Fingerprints;
using Xping.Core.Facts;

namespace Xping.Cli.Tests.Fingerprints;

/// <summary>Spec 042 §8, §9.2: what <c>--check</c> finds and prints.</summary>
public sealed class FingerprintCheckTests
{
    private const string Value = "3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93";
    private const string Other = "4e5f6a7b-8c9d-4e0f-9a1b-2c3d4e5f6a7b";

    private static PlannedTest Test(string name, int line, TestAction action, params string[] values) => new(
        name,
        new Span { Line = line, Column = 5, EndLine = line + 3, EndColumn = 6 },
        values.Length == 1 && action == TestAction.HasFingerprint ? values[0] : null,
        values,
        action,
        Marker: action == TestAction.Add ? MarkerKind.Comment : null,
        AttributeName: null,
        ValueIndex: action == TestAction.Add ? 0 : null,
        TwinValue: null);

    private static FingerprintPlan Plan(string path, params PlannedTest[] tests) =>
        new(path, string.Empty, FilePlanStatus.Planned, tests, ProjectAttributeName: null, ValuesNeeded: 0);

    private static string Write(FingerprintCheckOutcome outcome)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FingerprintReport.WriteCheck(output, outcome);
        return output.ToString();
    }

    [Fact]
    public void MarkedTestsAndMarkerProblemsAreMissing()
    {
        IReadOnlyList<MissingTest> missing = FingerprintCheck.Missing(
        [
            Plan(
                "b/BTests.cs",
                Test("B.Has", 3, TestAction.HasFingerprint, Value),
                Test("B.Copy", 9, TestAction.CopyFromTwin),
                Test("B.Bad", 6, TestAction.NotLiteral)),
            Plan("a/ATests.cs", Test("A.New", 7, TestAction.Add), Test("A.Twin", 2, TestAction.TwinsDisagree, Value, Other)),
        ]);

        Assert.Equal(
            [
                new MissingTest("a/ATests.cs", 2, "A.Twin", NotAddedReason.TwinsDisagree),
                new MissingTest("a/ATests.cs", 7, "A.New", null),
                new MissingTest("b/BTests.cs", 6, "B.Bad", NotAddedReason.NotLiteral),
                new MissingTest("b/BTests.cs", 9, "B.Copy", null),
            ],
            missing);
    }

    [Fact]
    public void TwinsAndOverloadsAreOneUse()
    {
        IReadOnlyList<DuplicateFingerprint> duplicates = FingerprintCheck.Duplicates(
            [Plan("a/ATests.cs", Test("A.Runs", 9, TestAction.HasFingerprint, Value), Test("A.Runs", 3, TestAction.HasFingerprint, Value))],
            _ => true);

        Assert.Empty(duplicates);
    }

    [Fact]
    public void AValueOnTwoTestsIsADuplicateWithEveryUse()
    {
        IReadOnlyList<DuplicateFingerprint> duplicates = FingerprintCheck.Duplicates(
            [
                Plan("b/BTests.cs", Test("B.Removes", 30, TestAction.HasFingerprint, Value)),
                Plan(
                    "a/ATests.cs",
                    Test("A.Removes", 12, TestAction.HasFingerprint, Value),
                    Test("A.Removes", 4, TestAction.HasFingerprint, Value),
                    Test("A.Conflict", 20, TestAction.Conflict, Other, Value)),
            ],
            _ => true);

        DuplicateFingerprint duplicate = Assert.Single(duplicates);
        Assert.Equal(Value, duplicate.Value);
        Assert.Equal(
            [
                new FingerprintUse("a/ATests.cs", 4, "A.Removes"),
                new FingerprintUse("a/ATests.cs", 20, "A.Conflict"),
                new FingerprintUse("b/BTests.cs", 30, "B.Removes"),
            ],
            duplicate.Uses);
    }

    [Fact]
    public void WithPathsOnlyDuplicatesWithAUseInThemAreListed()
    {
        FingerprintPlan[] plans =
        [
            Plan("a/ATests.cs", Test("A.One", 3, TestAction.HasFingerprint, Value)),
            Plan("b/BTests.cs", Test("B.One", 3, TestAction.HasFingerprint, Value), Test("B.Two", 9, TestAction.HasFingerprint, Other)),
            Plan("b/CTests.cs", Test("C.Two", 3, TestAction.HasFingerprint, Other)),
        ];

        IReadOnlyList<DuplicateFingerprint> duplicates = FingerprintCheck.Duplicates(plans, p => p.StartsWith("a/", StringComparison.Ordinal));

        Assert.Equal(Value, Assert.Single(duplicates).Value);
    }

    [Fact]
    public void CheckListsMissingThenDuplicates() =>
        Assert.Equal(
            """
            Tests without a fingerprint (2):
              tests/Shop.Tests/CartTests.cs:14 Shop.Tests.CartTests.AddsItem
              tests/Shop.Tests/OrderTests.cs:40 Shop.Tests.OrderTests.Ships: the fingerprint attribute's first argument isn't a plain string literal.
            Fingerprints on more than one test (1):
              3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93
                tests/Shop.Tests/CartTests.cs:30 Shop.Tests.CartTests.Removes
                tests/Shop.Tests/CartCopyTests.cs:30 Shop.Tests.CartCopyTests.Removes
            Run `xping fingerprint add` to add the missing ones. For a duplicate, keep the value on the test whose history it holds, delete the marker from the others, then run `xping fingerprint add`.
            Skipped 1 generated file.

            """.ReplaceLineEndings("\n"),
            Write(new FingerprintCheckOutcome(
                12,
                [
                    new MissingTest("tests/Shop.Tests/CartTests.cs", 14, "Shop.Tests.CartTests.AddsItem", null),
                    new MissingTest("tests/Shop.Tests/OrderTests.cs", 40, "Shop.Tests.OrderTests.Ships", NotAddedReason.NotLiteral),
                ],
                [
                    new DuplicateFingerprint(
                        Value,
                        [
                            new FingerprintUse("tests/Shop.Tests/CartTests.cs", 30, "Shop.Tests.CartTests.Removes"),
                            new FingerprintUse("tests/Shop.Tests/CartCopyTests.cs", 30, "Shop.Tests.CartCopyTests.Removes"),
                        ]),
                ],
                Generated: 1,
                NotTestFiles: [],
                EmptyDirectories: [])));

    [Fact]
    public void OnlyDuplicatesGiveOnlyTheirHint() =>
        Assert.EndsWith(
            "\nFor a duplicate, keep the value on the test whose history it holds, delete the marker from the others, then run `xping fingerprint add`.\n",
            Write(new FingerprintCheckOutcome(
                2,
                [],
                [new DuplicateFingerprint(Value, [new FingerprintUse("a.cs", 1, "A.A"), new FingerprintUse("b.cs", 1, "B.B")])],
                0,
                [],
                [])),
            StringComparison.Ordinal);

    [Fact]
    public void ACleanCheckCountsTheTests() =>
        Assert.Equal(
            "All 1812 tests have a unique fingerprint.\nNot a test file: src/Cart.cs\n",
            Write(new FingerprintCheckOutcome(1812, [], [], 0, ["src/Cart.cs"], [])));
}
