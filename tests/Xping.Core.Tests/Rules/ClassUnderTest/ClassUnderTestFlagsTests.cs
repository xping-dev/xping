// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Rules.ClassUnderTest;

public sealed class ClassUnderTestFlagsTests
{
    private static readonly IDeclaredTypeReader[] Readers = [new LineReader()];

    [Fact]
    public void AChangedProductionFileDeclaringTheGuessSetsChanged()
    {
        // Q17: FeeCalculatorTests edited together with the FeeCalculator it tests.
        TestChange change = Modified("FeeCalculator");

        ClassUnderTestChange flag = Flag(change, Production("src/Billing/FeeCalculator.cs", "FeeCalculator"));

        Assert.Equal(new ClassUnderTestChange("FeeCalculator", true, ["src/Billing/FeeCalculator.cs"]), flag);
    }

    [Fact]
    public void NoMatchingFileIsFalse()
    {
        ClassUnderTestChange flag = Flag(Modified("FeeCalculator"), Production("src/Billing/Invoice.cs", "Invoice"));

        Assert.Equal(new ClassUnderTestChange("FeeCalculator", false, []), flag);
    }

    [Fact]
    public void AnIncompleteFileOfTheLanguageMakesItUnknown()
    {
        ChangedFile capped = new(
            new SourceFilePair("src/Big.cs", null, FileChangeStatus.Modified, "csharp", null, null, ContentOmitted.FileCap),
            FileRole.Production);

        ClassUnderTestChange flag = Flag(Modified("FeeCalculator"), capped, Production("src/Invoice.cs", "Invoice"));

        Assert.Null(flag.Changed);
        Assert.Equal("FeeCalculator", flag.Type);
        Assert.Empty(flag.Paths);
    }

    [Fact]
    public void AnIncompleteFileOfAnotherLanguageDoesNot()
    {
        // No reader reads TypeScript, so the file is listed as incomplete, for TypeScript tests only.
        ChangedFile script = Production("web/feeCalculator.ts", "FeeCalculator", language: "typescript");

        ClassUnderTestChange flag = Flag(Modified("FeeCalculator"), script);

        Assert.False(flag.Changed);
    }

    [Fact]
    public void TheInterfacePrefixMatches()
    {
        ClassUnderTestChange flag = Flag(Modified("FeeCalculator"), Production("src/IFeeCalculator.cs", "IFeeCalculator"));

        Assert.True(flag.Changed);
        Assert.Equal(["src/IFeeCalculator.cs"], flag.Paths);
    }

    [Fact]
    public void ASubstringDoesNotMatch()
    {
        ClassUnderTestChange flag = Flag(
            Modified("FeeCalculator"), Production("src/FeeCalculatorRepository.cs", "FeeCalculatorRepository"));

        Assert.False(flag.Changed);
    }

    [Theory]
    [InlineData("Billing.FeeCalculator")]
    [InlineData("global::Billing.FeeCalculator")]
    [InlineData("FeeCalculator<Order>")]
    [InlineData("Billing.FeeCalculator<Dictionary<string, Order>>")]
    public void QualifiedAndGenericGuessesMatchBySimpleName(string guess)
    {
        ClassUnderTestChange flag = Flag(Modified(guess), Production("src/FeeCalculator.cs", "FeeCalculator"));

        Assert.True(flag.Changed);
        Assert.Equal(guess, flag.Type);
    }

    [Fact]
    public void ADeletedProductionFileCounts()
    {
        ChangedFile deleted = new(
            new SourceFilePair("src/FeeCalculator.cs", null, FileChangeStatus.Deleted, "csharp", "FeeCalculator", null),
            FileRole.Production);

        ClassUnderTestChange flag = Flag(Modified("FeeCalculator"), deleted);

        Assert.True(flag.Changed);
        Assert.Equal(["src/FeeCalculator.cs"], flag.Paths);
    }

    [Fact]
    public void ADeletedTestUsesItsOldGuess()
    {
        FileFacts file = File("tests/FeeCalculatorTests.cs", FileChangeStatus.Deleted, old: [Guessing("Calculates", "FeeCalculator")]);
        TestChange change = Deleted(file, file.Old!.Tests[0]);

        ClassUnderTestChange flag = Flag(change, Production("src/FeeCalculator.cs", "FeeCalculator"));

        Assert.True(flag.Changed);
        Assert.Equal("FeeCalculator", flag.Type);
    }

    [Fact]
    public void TheOtherVersionsGuessIsTried()
    {
        FileFacts oldFile = File("tests/FeeCalculatorTests.cs", FileChangeStatus.Deleted, old: [Guessing("Calculates", "FeeCalculator")]);
        FileFacts newFile = File("tests/PricingTests.cs", FileChangeStatus.Added, @new: [Guessing("Calculates", "PricingService")]);
        TestChange change = new(
            TestChangeKind.Moved, Base(oldFile, oldFile.Old!.Tests[0]), Head(newFile, newFile.New!.Tests[0]), TestPairing.Name);

        ClassUnderTestChange flag = Flag(change, Production("src/FeeCalculator.cs", "FeeCalculator"));

        Assert.Equal(new ClassUnderTestChange("FeeCalculator", true, ["src/FeeCalculator.cs"]), flag);
    }

    [Fact]
    public void WithNoMatchTheSubjectsGuessIsNamed()
    {
        FileFacts file = File(
            "tests/PricingTests.cs",
            old: [Guessing("Calculates", "FeeCalculator")],
            @new: [Guessing("Calculates", "PricingService")]);
        TestChange change = Paired(TestChangeKind.Modified, file, file.Old!.Tests[0], file.New!.Tests[0]);

        ClassUnderTestChange flag = Flag(change, Production("src/Invoice.cs", "Invoice"));

        Assert.Equal(new ClassUnderTestChange("PricingService", false, []), flag);
    }

    [Fact]
    public void OtherFilesAreNotRead()
    {
        // With analysis.production set, tools/Gen.cs is Other: the team said it isn't production.
        ChangedFile generator = new(
            new SourceFilePair("tools/Gen.cs", null, FileChangeStatus.Modified, "csharp", null, null, ContentOmitted.NotNeeded),
            FileRole.Other);

        ClassUnderTestChange flag = Flag(Modified("FeeCalculator"), generator);

        Assert.False(flag.Changed);
    }

    [Fact]
    public void NestedTypesInGenericOuterTypesMatchByTheirOwnName()
    {
        ClassUnderTestChange flag = Flag(Modified("Cache<TKey>.Entry"), Production("src/Cache.cs", "Cache\nEntry"));

        Assert.True(flag.Changed);
        Assert.Equal("Cache<TKey>.Entry", flag.Type);
    }

    [Theory]
    [InlineData("FeeCalculator?")]
    [InlineData("FeeCalculator[]")]
    [InlineData("FeeCalculator?[]")]
    [InlineData("FeeCalculator[,][]")]
    [InlineData("FeeCalculator*")]
    public void ANullableOrArrayGuessMatches(string guess)
    {
        ClassUnderTestChange flag = Flag(Modified(guess), Production("src/FeeCalculator.cs", "FeeCalculator"));

        Assert.True(flag.Changed);
    }

    [Theory]
    [InlineData("Cache<Dictionary<K, V>>.Entry", "Entry")]
    [InlineData("global::Billing.FeeCalculator", "FeeCalculator")]
    [InlineData("Cache<TKey>.Entry", "Entry")]
    [InlineData("FeeCalculator?", "FeeCalculator")]
    [InlineData("FeeCalculator?[]", "FeeCalculator")]
    [InlineData("Billing::FeeCalculator", "FeeCalculator")]
    [InlineData("<T>", "")]
    public void TheSimpleNameDropsArgumentsSuffixesAndQualifiers(string type, string name) =>
        Assert.Equal(name, ClassUnderTestFlags.SimpleName(type));

    [Fact]
    public void APureRenameIsNotAChange()
    {
        ChangedFile moved = new(
            new SourceFilePair("src/Billing/FeeCalculator.cs", "src/FeeCalculator.cs", FileChangeStatus.Renamed, "csharp", "FeeCalculator", "FeeCalculator", SameContent: true),
            FileRole.Production);

        (IReadOnlyList<ProductionTypes> files, _) = DeclaredTypes.Read([moved], Readers, TestContext.Current.CancellationToken);

        Assert.Empty(files);
        Assert.False(Flag(Modified("FeeCalculator"), moved).Changed);
    }

    [Fact]
    public void AnEditedRenameIsAChange()
    {
        ChangedFile moved = new(
            new SourceFilePair("src/Billing/FeeCalculator.cs", "src/FeeCalculator.cs", FileChangeStatus.Renamed, "csharp", "FeeCalculator", "FeeCalculator\nFeeRule"),
            FileRole.Production);

        Assert.True(Flag(Modified("FeeCalculator"), moved).Changed);
    }

    [Fact]
    public void PathsAreTheChosenGuessesFiles()
    {
        FileFacts file = File(
            "tests/PricingTests.cs",
            old: [Guessing("Calculates", "FeeCalculator")],
            @new: [Guessing("Calculates", "PricingService")]);
        TestChange change = Paired(TestChangeKind.Modified, file, file.Old!.Tests[0], file.New!.Tests[0]);

        ClassUnderTestChange flag = Flag(
            change,
            Production("src/FeeCalculator.cs", "FeeCalculator"),
            Production("src/Pricing/PricingService.cs", "PricingService"),
            Production("src/Pricing/IPricingService.cs", "IPricingService"));

        Assert.Equal(
            new ClassUnderTestChange("PricingService", true, ["src/Pricing/IPricingService.cs", "src/Pricing/PricingService.cs"]),
            flag);
    }

    [Fact]
    public void AClassUnderTestChangeChecksItsShape()
    {
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("", false, []));
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("A", true, []));
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("A", false, ["a.cs"]));
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("A", null, ["a.cs"]));
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("A", true, ["b.cs", "a.cs"]));
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("A", true, ["a.cs", "a.cs"]));
        Assert.Throws<ArgumentException>(() => new ClassUnderTestChange("A", true, [""]));

        Assert.Equal(new ClassUnderTestChange("A", true, ["a.cs", "b.cs"]), new ClassUnderTestChange("A", true, new List<string> { "a.cs", "b.cs" }));
        Assert.Equal(
            new ClassUnderTestChange("A", true, ["a.cs"]).GetHashCode(),
            new ClassUnderTestChange("A", true, new List<string> { "a.cs" }).GetHashCode());
    }

    [Fact]
    public void NoGuessLeavesItAbsent()
    {
        FileFacts file = File("tests/FeeCalculatorTests.cs", old: [Test("Calculates")], @new: [Test("Calculates")]);
        TestChange change = Paired(TestChangeKind.Modified, file, file.Old!.Tests[0], file.New!.Tests[0]);

        IReadOnlyList<TestChange> flagged = Apply([change], Production("src/FeeCalculator.cs", "FeeCalculator"));

        Assert.Null(flagged[0].ClassUnderTest);
    }

    [Fact]
    public void UnchangedTestsGetItToo()
    {
        TestChange change = Modified("FeeCalculator", TestChangeKind.Unchanged);

        ClassUnderTestChange flag = Flag(change, Production("src/FeeCalculator.cs", "FeeCalculator"));

        Assert.True(flag.Changed);
    }

    [Fact]
    public void TheListOrderIsKept()
    {
        TestChange[] changes = [Modified("Zeta"), Modified("Alpha"), Modified("Mid")];

        IReadOnlyList<TestChange> flagged = Apply(changes, Production("src/Alpha.cs", "Alpha"));

        Assert.Equal(["Zeta", "Alpha", "Mid"], flagged.Select(c => c.ClassUnderTest!.Type));
        Assert.Equal([false, true, false], flagged.Select(c => c.ClassUnderTest!.Changed));
        Assert.Equal(changes.Select(c => c with { ClassUnderTest = null }), flagged.Select(c => c with { ClassUnderTest = null }));
    }

    [Fact]
    public void AReaderExceptionIsXPD031AndTheFileIsIncomplete()
    {
        ChangedFile broken = Production("src/Broken.cs", "Broken\nTHROW");
        ChangedFile fine = Production("src/FeeCalculator.cs", "FeeCalculator");

        (IReadOnlyList<ProductionTypes> files, IReadOnlyList<Diagnostic> diagnostics) =
            DeclaredTypes.Read([fine, broken], Readers, TestContext.Current.CancellationToken);

        Diagnostic diagnostic = Assert.Single(diagnostics);
        Assert.Equal(DiagnosticCodes.DeclaredTypesFailed, diagnostic.Code);
        Assert.Equal(DiagnosticSeverity.Warning, diagnostic.Severity);
        Assert.Equal("src/Broken.cs", diagnostic.File);
        Assert.Contains("FormatException", diagnostic.Message, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", diagnostic.Message, StringComparison.Ordinal);

        Assert.Equal(["src/Broken.cs", "src/FeeCalculator.cs"], files.Select(f => f.Path));
        Assert.False(files[0].Complete);
        Assert.True(files[1].Complete);
        Assert.Null(ClassUnderTestFlags.Apply([Modified("Broken")], files)[0].ClassUnderTest!.Changed);
    }

    [Fact]
    public void BothSidesAreReadAndUnited()
    {
        ChangedFile edited = new(
            new SourceFilePair("src/Billing.cs", null, FileChangeStatus.Modified, "csharp", "Invoice\nFeeCalculator", "Invoice\nFeeRule"),
            FileRole.Production);

        (IReadOnlyList<ProductionTypes> files, IReadOnlyList<Diagnostic> diagnostics) =
            DeclaredTypes.Read([edited], Readers, TestContext.Current.CancellationToken);

        Assert.Empty(diagnostics);
        ProductionTypes file = Assert.Single(files);
        Assert.Equal(["FeeCalculator", "FeeRule", "Invoice"], file.Types);
        Assert.True(file.Complete);
    }

    [Fact]
    public void AnOmittedSideMakesTheFileIncompleteButTheOtherIsRead()
    {
        ChangedFile tooLarge = new(
            new SourceFilePair("src/Billing.cs", null, FileChangeStatus.Modified, "csharp", null, "FeeCalculator", ContentOmitted.TooLarge, OmittedSides.Old),
            FileRole.Production);

        ProductionTypes file = Assert.Single(DeclaredTypes.Read([tooLarge], Readers, TestContext.Current.CancellationToken).Files);

        Assert.Equal(["FeeCalculator"], file.Types);
        Assert.False(file.Complete);
    }

    [Fact]
    public void CancellationPropagates()
    {
        using CancellationTokenSource cancelled = new();
        cancelled.Cancel();

        Assert.Throws<OperationCanceledException>(
            () => DeclaredTypes.Read([Production("src/A.cs", "A")], Readers, cancelled.Token));
    }

    [Fact]
    public void AnOperationCanceledWithoutCancellationIsAReaderFailure()
    {
        (IReadOnlyList<ProductionTypes> files, IReadOnlyList<Diagnostic> diagnostics) =
            DeclaredTypes.Read([Production("src/A.cs", "CANCEL")], Readers, TestContext.Current.CancellationToken);

        Assert.False(Assert.Single(files).Complete);
        Assert.Single(diagnostics);
    }

    private static TestFacts Guessing(string name, string type) =>
        Test(name) with { ClassUnderTest = new() { Type = type, Confidence = Confidence.Low } };

    private static TestChange Modified(string guess, TestChangeKind kind = TestChangeKind.Modified)
    {
        FileFacts file = File("tests/SomeTests.cs", old: [Guessing("Works", guess)], @new: [Guessing("Works", guess)]);
        return Paired(kind, file, file.Old!.Tests[0], file.New!.Tests[0]);
    }

    private static ChangedFile Production(string path, string types, string language = "csharp") =>
        new(new SourceFilePair(path, null, FileChangeStatus.Modified, language, types, types), FileRole.Production);

    private static IReadOnlyList<TestChange> Apply(IReadOnlyList<TestChange> changes, params ChangedFile[] files)
    {
        (IReadOnlyList<ProductionTypes> production, _) = DeclaredTypes.Read(files, Readers, TestContext.Current.CancellationToken);
        return ClassUnderTestFlags.Apply(changes, production);
    }

    private static ClassUnderTestChange Flag(TestChange change, params ChangedFile[] files)
    {
        ClassUnderTestChange? flag = Assert.Single(Apply([change], files)).ClassUnderTest;
        Assert.NotNull(flag);
        return flag;
    }

    /// <summary>A C# stand-in: one declared type per line. <c>THROW</c> and <c>CANCEL</c> fail.</summary>
    private sealed class LineReader : IDeclaredTypeReader
    {
        public IReadOnlyList<string> Languages { get; } = ["csharp"];

        public IReadOnlyList<string> Read(string text, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            string[] lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);
            if (lines.Contains("THROW"))
                throw new FormatException("A secret in the message.");
            if (lines.Contains("CANCEL"))
                throw new OperationCanceledException();
            return [.. lines.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        }
    }
}
