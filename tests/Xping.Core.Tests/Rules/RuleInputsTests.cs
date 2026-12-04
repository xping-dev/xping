// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Matching;
using Xping.Core.Rules;
using Xping.Core.Rules.Inputs;
using static Xping.Core.Tests.Rules.RuleSamples;

namespace Xping.Core.Tests.Rules;

public sealed class RuleInputsTests
{
    [Fact]
    public void DeclarationKeysOfAFingerprintedTestAreJustTheFingerprint() =>
        Assert.Equal(
            ["fp:cart-adds"],
            DeclarationKeys.Of(Test("Shop.Tests.CartTestsBase.AddsItem", "cart-adds", concreteClasses: ["Shop.Tests.SqlCartTests"])));

    [Fact]
    public void DeclarationKeysOfAnUnfingerprintedInheritedTestIncludeEachConcreteClass() =>
        Assert.Equal(
            ["fqn:Shop.Tests.CartTestsBase.AddsItem", "fqn:Shop.Tests.MemoryCartTests.AddsItem", "fqn:Shop.Tests.SqlCartTests.AddsItem"],
            DeclarationKeys.Of(Test(
                "Shop.Tests.CartTestsBase.AddsItem",
                concreteClasses: ["Shop.Tests.SqlCartTests", "Shop.Tests.MemoryCartTests", "Shop.Tests.SqlCartTests"])));

    [Fact]
    public void DeclarationKeysAreEscapedLikeExecutionKeys()
    {
        Assert.Equal([@"fp:a\#b"], DeclarationKeys.Of(Test("A.B.M", "a#b")));
        Assert.Equal(@"fp:a\#b", DeclarationKeys.Subject(Test("A.B.M", "a#b")));
        Assert.Equal("fqn:A.B.M", DeclarationKeys.Subject(Test("A.B.M", concreteClasses: ["A.C"])));
    }

    [Fact]
    public void ATestVersionRefusesAMissingSide()
    {
        TestFacts test = Test("A.B.M");
        FileFacts added = File("a.cs", FileChangeStatus.Added, @new: [test]);
        FileFacts deleted = File("a.cs", FileChangeStatus.Deleted, old: [test]);

        Assert.Throws<ArgumentException>(() => Base(added, test));
        Assert.Throws<ArgumentException>(() => Head(deleted, test));
        Assert.Equal(LocationSide.Head, Head(added, test).Side);
        Assert.Equal(LocationSide.Base, Base(deleted, test).Side);
    }

    [Fact]
    public void ATestVersionRefusesATestThatIsNotInTheFileOnThatSide()
    {
        TestFacts old = Test("A.B.Old");
        FileFacts file = File("a.cs", old: [old], @new: [Test("A.B.New")]);

        Assert.Throws<ArgumentException>(() => Head(file, old));
    }

    [Fact]
    public void ATestVersionUsesThePathOnItsSide()
    {
        TestFacts test = Test("A.B.M");
        FileFacts renamed = File("tests/Core/A.cs", FileChangeStatus.Renamed, old: [test], @new: [test], oldPath: "tests/Legacy/A.cs");

        Assert.Equal("tests/Legacy/A.cs", Base(renamed, test).Path);
        Assert.Equal("tests/Core/A.cs", Head(renamed, test).Path);
    }

    [Fact]
    public void ATestChangeHasTheSidesItsKindNeeds()
    {
        TestFacts test = Test("A.B.M");
        FileFacts file = File("a.cs", old: [test], @new: [test]);

        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Added, Base(file, test), Head(file, test)));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Deleted, Base(file, test), Head(file, test)));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Modified, null, Head(file, test)));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Modified, Head(file, test), Head(file, test)));
        Assert.Equal(LocationSide.Base, Deleted(file, test).Subject.Side);
        Assert.Equal(LocationSide.Head, Paired(TestChangeKind.Modified, file, test, test).Subject.Side);
    }

    [Fact]
    public void PairedByIsAbsentExactlyForAddedAndDeleted()
    {
        TestFacts test = Test("A.B.M");
        FileFacts file = File("a.cs", old: [test], @new: [test]);

        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Modified, Base(file, test), Head(file, test)));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Added, null, Head(file, test), TestPairing.Name));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Deleted, Base(file, test), null, TestPairing.Body, 1.0));
        Assert.Null(Added(file, test).PairedBy);
        Assert.Equal(TestPairing.Name, Paired(TestChangeKind.Modified, file, test, test).PairedBy);
    }

    [Fact]
    public void ScoreGoesWithBodyAndContainment()
    {
        TestFacts test = Test("A.B.M");
        FileFacts file = File("a.cs", old: [test], @new: [test]);

        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Renamed, Base(file, test), Head(file, test), TestPairing.Body));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Split, Base(file, test), Head(file, test), TestPairing.Containment));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Modified, Base(file, test), Head(file, test), TestPairing.Name, 0.9));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Moved, Base(file, test), Head(file, test), TestPairing.Fingerprint, 1.0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TestChange(TestChangeKind.Renamed, Base(file, test), Head(file, test), TestPairing.Body, 0));
        Assert.Throws<ArgumentOutOfRangeException>(() => new TestChange(TestChangeKind.Renamed, Base(file, test), Head(file, test), TestPairing.Body, 1.01));
        Assert.Equal(1.0, new TestChange(TestChangeKind.Renamed, Base(file, test), Head(file, test), TestPairing.Body, 1.0).Score);
    }

    [Fact]
    public void AmbiguousWithOnlyOnAddedAndDeleted()
    {
        TestFacts test = Test("A.B.M");
        FileFacts file = File("a.cs", old: [test], @new: [test]);

        Assert.Throws<ArgumentException>(() => new TestChange(
            TestChangeKind.Renamed, Base(file, test), Head(file, test), TestPairing.Body, 1.0, [Head(file, test)]));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Deleted, Base(file, test), null, ambiguousWith: [Base(file, test)]));
        Assert.Throws<ArgumentException>(() => new TestChange(TestChangeKind.Added, null, Head(file, test), ambiguousWith: [Head(file, test)]));
        Assert.Single(new TestChange(TestChangeKind.Deleted, Base(file, test), null, ambiguousWith: [Head(file, test)]).AmbiguousWith);
        Assert.Empty(Deleted(file, test).AmbiguousWith);
    }

    [Fact]
    public void ASplitHasOnePrimaryChange()
    {
        string[] x = [.. Enumerable.Range(1, 23).Select(i => $"x{i}")];
        string[] y = [.. Enumerable.Range(1, 23).Select(i => $"y{i}")];
        TestFacts whole = Bodied(Test("A.B.Whole", line: 1), [.. x, .. y]);
        TestFacts first = Bodied(Test("A.B.First", line: 1), x);
        TestFacts second = Bodied(Test("A.B.Second", line: 11), y);
        FileFacts file = File("a.cs", old: [whole], @new: [second, first]);

        IReadOnlyList<TestChange> changes = TestChangeMatcher.Match(new ChangeSetFacts { Files = [file] }, TestContext.Current.CancellationToken).Changes;

        Assert.All(changes, c => Assert.Equal(TestChangeKind.Split, c.Kind));
        Assert.Equal([true, false], changes.Select(c => c.IsPrimary));
        Assert.Equal("A.B.First", changes[0].New!.Test.Name);
        Assert.Throws<ArgumentException>(() => new TestChange(
            TestChangeKind.Merged, Base(file, whole), Head(file, first), TestPairing.Containment, 1.0, isPrimary: false));
    }

    private static TestFacts Bodied(TestFacts test, string[] tokens) =>
        test with { Body = new BodyFacts { Hash = BodyHash.Of(tokens), Tokens = tokens } };

    [Fact]
    public void AnUndeclaredInputThrows()
    {
        RuleContext context = new(Descriptor("XP999", Required(RuleInput.TestChanges)), new RuleInputs(TestChanges: []));

        Assert.Empty(context.TestChanges!);
        UndeclaredRuleInputException error = Assert.Throws<UndeclaredRuleInputException>(() => context.Results);
        Assert.Equal("XP999", error.RuleId);
        Assert.Equal(RuleInput.Results, error.Input);
        Assert.Throws<UndeclaredRuleInputException>(() => context.ChangedFiles);
        Assert.Throws<UndeclaredRuleInputException>(() => context.Baselines);
        Assert.Throws<UndeclaredRuleInputException>(() => context.PullRequestText);
        Assert.Throws<UndeclaredRuleInputException>(() => context.FingerprintSearch);
    }

    [Fact]
    public void ADeclaredMissingInputIsNull()
    {
        RuleDescriptor everything = Descriptor(
            "XP999",
            [.. Enum.GetValues<RuleInput>().Select(input => Optional(input))]);
        RuleContext context = new(everything, new RuleInputs());

        Assert.Null(context.TestChanges);
        Assert.Null(context.ChangedFiles);
        Assert.Null(context.Results);
        Assert.Null(context.Baselines);
        Assert.Null(context.PullRequestText);
        Assert.Null(context.FingerprintSearch);
    }

    [Fact]
    public void EveryCatalogRuleCanReadWhatItDeclares()
    {
        foreach (RuleDescriptor descriptor in RuleCatalog.All)
        {
            RuleContext context = new(descriptor, new RuleInputs());
            foreach (RuleInputRequirement requirement in descriptor.Inputs)
            {
                object? value = requirement.Input switch
                {
                    RuleInput.TestChanges => context.TestChanges,
                    RuleInput.ChangedFiles => context.ChangedFiles,
                    RuleInput.Results => context.Results,
                    RuleInput.Baselines => context.Baselines,
                    RuleInput.PullRequestText => context.PullRequestText,
                    RuleInput.FingerprintSearch => context.FingerprintSearch,
                    _ => throw new InvalidOperationException(),
                };
                Assert.Null(value);
            }
        }
    }
}
