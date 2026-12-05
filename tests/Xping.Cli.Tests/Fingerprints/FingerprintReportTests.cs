// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Fingerprints;

namespace Xping.Cli.Tests.Fingerprints;

/// <summary>Spec 042 §9.1: what <c>fingerprint add</c> prints.</summary>
public sealed class FingerprintReportTests
{
    private static string Write(FingerprintAddOutcome outcome)
    {
        using StringWriter output = new() { NewLine = "\n" };
        FingerprintReport.Write(output, outcome);
        return output.ToString();
    }

    private static readonly FingerprintAddOutcome Outcome = new(
        DryRun: false,
        [
            new MarkedFile("tests/Shop.Tests/CartTests.cs", 9, 0),
            new MarkedFile("tests/Tools.Tests/LexerTests.cs", 2, 1),
            new MarkedFile("tests/Tools.Tests/ParserTests.cs", 0, 1),
        ],
        ["tests/Shop.Tests/TestFingerprintAttribute.cs"],
        [
            new NotAddedTest("tests/Shop.Tests/OrderTests.cs", 40, "Shop.Tests.OrderTests.Ships", NotAddedReason.NotLiteral),
            new NotAddedTest("tests/Shop.Tests/OrderTests.cs", 52, "Shop.Tests.OrderTests.Refunds", NotAddedReason.Conflict),
        ],
        Generated: 2,
        NotTestFiles: ["src/Shop/Cart.cs"],
        EmptyDirectories: ["docs"]);

    [Fact]
    public void TheReportFollowsThePlans() =>
        Assert.Equal(
            """
            Added 13 fingerprints in 3 files.
              tests/Shop.Tests/CartTests.cs: 9 (attribute)
              tests/Tools.Tests/LexerTests.cs: 3 (2 attribute, 1 comment)
              tests/Tools.Tests/ParserTests.cs: 1 (comment)
            Added the attribute class: tests/Shop.Tests/TestFingerprintAttribute.cs
            Not added (2):
              tests/Shop.Tests/OrderTests.cs:40 Shop.Tests.OrderTests.Ships: the fingerprint attribute's first argument isn't a plain string literal.
              tests/Shop.Tests/OrderTests.cs:52 Shop.Tests.OrderTests.Refunds: its fingerprint markers disagree; keep the one that holds its history.
            Skipped 2 generated files.
            Not a test file: src/Shop/Cart.cs
            No test files in: docs

            """.ReplaceLineEndings("\n"),
            Write(Outcome));

    [Fact]
    public void ADryRunSaysWould()
    {
        string text = Write(Outcome with { DryRun = true });

        Assert.StartsWith("Would add 13 fingerprints in 3 files.\n", text, StringComparison.Ordinal);
        Assert.Contains("\nWould add the attribute class: tests/Shop.Tests/TestFingerprintAttribute.cs\n", text, StringComparison.Ordinal);
    }

    [Fact]
    public void NothingToAddSaysEveryTestHasOne() =>
        Assert.Equal(
            "Every test has a fingerprint.\nNot added (1):\n  a/BTests.cs:3 B.C: no place for a marker that Xping would read; add one by hand.\nSkipped 1 generated file.\n",
            Write(new FingerprintAddOutcome(false, [], [], [new NotAddedTest("a/BTests.cs", 3, "B.C", NotAddedReason.NoPlace)], 1, [], [])));

    [Fact]
    public void NoneAddedAfterAWriteErrorDoesNotSayEveryTestHasOne() =>
        Assert.StartsWith(
            "Added no fingerprints.\nNot added (1):\n",
            Write(new FingerprintAddOutcome(false, [], [], [new NotAddedTest("a/BTests.cs", 3, "B.C", NotAddedReason.WriteFailed)], 0, [], [])),
            StringComparison.Ordinal);

    [Fact]
    public void ADryRunWithOnlyReadOnlyFilesSaysWouldAddNone() =>
        Assert.StartsWith(
            "Would add no fingerprints.\nNot added (1):\n",
            Write(new FingerprintAddOutcome(true, [], [], [new NotAddedTest("a/BTests.cs", 3, "B.C", NotAddedReason.ReadOnly)], 0, [], [])),
            StringComparison.Ordinal);

    [Fact]
    public void OneFingerprintIsSingular() =>
        Assert.StartsWith(
            "Added 1 fingerprint in 1 file.\n",
            Write(new FingerprintAddOutcome(false, [new MarkedFile("a/BTests.cs", 0, 1)], [], [], 0, [], [])),
            StringComparison.Ordinal);

    [Fact]
    public void NamesAreMadePrintable() =>
        Assert.Contains(
            "a/BTests.cs:3 B.C?D: ",
            Write(new FingerprintAddOutcome(false, [], [], [new NotAddedTest("a/BTests.cs", 3, "B.C\u001bD", NotAddedReason.TwinsDisagree)], 0, [], [])),
            StringComparison.Ordinal);
}
