// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections;
using System.Reflection;
using System.Text.RegularExpressions;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

/// <summary>The fixtures of Spec 003 §9: canonical, complete, true to their sources, and each encoding what its reader needs.</summary>
public sealed partial class FactsFixtureTests
{
    public static TheoryData<string> Fixtures => [.. FactsFixtures.Names];

    [Fact]
    public void EveryFixtureTheSpecListsExists()
    {
        string[] listed =
        [
            "bound-loosened", "catalog", "disabled", "equal-strength-rewrite", "expectation-unchanged",
            "expected-local-changed", "helper-moved",
            "jest-weakened", "not-analyzed", "problem1-timeout", "problem2-hollowed", "q10-dependency-mocked",
            "q17-expected-changed", "q9-count-to-not-empty", "q9-exact-to-positive", "q9-throws-to-throwsany",
            "q9-tolerance", "renamed-reformatted", "suppressed",
        ];

        Assert.Equal(listed.Order(StringComparer.Ordinal), FactsFixtures.Names);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixtureReadsAndWritesBackByteForByte(string fixture)
    {
        string json = FactsFixtures.Json(fixture);

        Assert.Equal(json, FactsJson.Write(FactsJson.Read(json)));
    }

    // No diagnostic code is tied to the change set rather than to one file yet; FactsJsonTests
    // round-trip the property on an in-test document. Diagnostic.Column is for config errors
    // (Spec 005 §8); analyzers report a line only.
    private static readonly string[] NotInFixtures = ["ChangeSetFacts.Diagnostics", "Diagnostic.Column"];

    [Fact]
    public void TheFixturesUseEveryField()
    {
        HashSet<string> set = new(StringComparer.Ordinal);
        HashSet<object> values = [];
        foreach (string fixture in FactsFixtures.Names)
            Visit(FactsFixtures.Read(fixture), set, values);

        IReadOnlyList<Type> model = ModelTypes();
        string[] unused =
        [
            .. model.Where(t => !t.IsEnum)
                .SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance).Select(p => $"{t.Name}.{p.Name}"))
                .Where(name => !set.Contains(name))
                .Except(NotInFixtures, StringComparer.Ordinal),
        ];
        Assert.Empty(unused);

        // Closed enums of the facts model only; open sets are strings and never enumerated (§2).
        // Diagnostic severity belongs to Xping.Core.Diagnostics: analyzers only report warnings.
        string[] unusedValues =
        [
            .. model.Where(t => t.IsEnum)
                .SelectMany(t => Enum.GetValues(t).Cast<object>())
                .Where(v => !values.Contains(v))
                .Select(v => $"{v.GetType().Name}.{v}"),
        ];
        Assert.Empty(unusedValues);
    }

    [Theory]
    [MemberData(nameof(Fixtures))]
    public void EveryFixtureMatchesItsSource(string fixture)
    {
        ChangeSetFacts facts = FactsFixtures.Read(fixture);
        HashSet<string> used = new(StringComparer.Ordinal);

        foreach (FileFacts file in facts.Files)
        {
            foreach ((string name, FactsSide? side) in new[] { ("old", file.Old), ("new", file.New) })
            {
                if (side is null)
                    continue;

                string path = FactsFixtures.SourcePath(fixture, facts, file, name);
                bool needsSource = side.Analysis == SideAnalysis.Analyzed || side.NotAnalyzedReason == NotAnalyzedReason.ParseError;
                if (!File.Exists(path))
                {
                    Assert.False(needsSource, $"{fixture}: the {name} side of {file.Path} needs {path}.");
                    continue;
                }

                used.Add(Path.GetFullPath(path));
                SourceText source = new(File.ReadAllText(path), $"{fixture}/{Path.GetRelativePath(Path.Combine(FactsFixtures.Directory, fixture), path)}");
                foreach (TestFacts test in side.Tests)
                    CheckTest(source, test);
            }
        }

        // Dot-files are OS metadata (.DS_Store) that git ignores, so they never reach a commit.
        string[] stray =
        [
            .. Directory.GetFiles(Path.Combine(FactsFixtures.Directory, fixture), "*", SearchOption.AllDirectories)
                .Where(f => Path.GetFileName(f) != "facts.json" && !Path.GetFileName(f).StartsWith('.'))
                .Select(Path.GetFullPath)
                .Where(f => !used.Contains(f)),
        ];
        Assert.Empty(stray);
    }

    [Theory]
    [InlineData("q9-exact-to-positive", "fee", SubjectAspect.Value, AssertionLevel.Exact, AssertionLevel.Bounded)]
    [InlineData("q9-count-to-not-empty", "items", SubjectAspect.Count, AssertionLevel.Exact, AssertionLevel.Shape)]
    [InlineData("q9-throws-to-throwsany", "sut.Pay(invoice)", SubjectAspect.Throws, AssertionLevel.Exact, AssertionLevel.Shape)]
    public void TheQ9FixturesShowALevelDropOnOneRoot(string fixture, string root, SubjectAspect aspect, AssertionLevel oldLevel, AssertionLevel newLevel)
    {
        (AssertionFact before, AssertionFact after) = OnlyAssertions(fixture);

        Assert.Equal(new AssertionSubject { Root = root, Aspect = aspect }, before.Subject);
        Assert.Equal(before.Subject, after.Subject);
        Assert.Equal(oldLevel, before.Level);
        Assert.Equal(newLevel, after.Level);
        Assert.True(after.Level < before.Level);
    }

    [Fact]
    public void TheToleranceFixtureIs500TimesLooser()
    {
        (AssertionFact before, AssertionFact after) = OnlyAssertions("q9-tolerance");

        Assert.Equal(before.Subject, after.Subject);
        Assert.Equal(before.Level, after.Level);
        NumericParameter tolerance = Assert.Single(before.Parameters);
        NumericParameter loosened = Assert.Single(after.Parameters);
        Assert.Equal(ParameterRole.Tolerance, tolerance.Role);
        Assert.Equal(ParameterRole.Tolerance, loosened.Role);

        ParameterComparison comparison = NumericParameters.Compare(ParameterRole.Tolerance, tolerance.Value, loosened.Value);
        Assert.Equal(ParameterDirection.Looser, comparison.Direction);
        Assert.Equal(500, comparison.Ratio!.Value, 9);
    }

    [Fact]
    public void TheExpectationFixtureKeepsTheLevelAndChangesTheFingerprint()
    {
        (AssertionFact before, AssertionFact after) = OnlyAssertions("q17-expected-changed");

        Assert.Equal(before.Subject, after.Subject);
        Assert.Equal(AssertionLevel.Exact, before.Level);
        Assert.Equal(before.Level, after.Level);
        Assert.Equal(new ExpectedValue { Fingerprint = "42.5", Literal = true }, before.Expected);
        Assert.Equal(new ExpectedValue { Fingerprint = "40", Literal = true }, after.Expected);
    }

    [Fact]
    public void TheEqualStrengthRewriteKeepsRootLevelAndExpectation()
    {
        (AssertionFact before, AssertionFact after) = OnlyAssertions("equal-strength-rewrite");

        Assert.NotEqual(before.Matcher, after.Matcher);
        Assert.Equal(before.Subject!.Root, after.Subject!.Root);
        Assert.Equal(before.Level, after.Level);
        Assert.Equal(before.Expected, after.Expected);
    }

    [Fact]
    public void TheUnchangedExpectationsKeepTheirFingerprint()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("expectation-unchanged").Files);

        Assert.Equal(2, file.Old!.Tests.Count);
        foreach (TestFacts before in file.Old.Tests)
        {
            TestFacts after = Assert.Single(file.New!.Tests, t => t.Name == before.Name);
            AssertionFact oldAssertion = Assert.Single(before.Assertions);
            AssertionFact newAssertion = Assert.Single(after.Assertions);

            Assert.NotNull(oldAssertion.Expected);
            Assert.Equal(oldAssertion.Expected, newAssertion.Expected);
            Assert.Equal(oldAssertion.Level, newAssertion.Level);

            // Each test did change: the quoting of the literal, or a local added to the body.
            Assert.True(oldAssertion.Text != newAssertion.Text || before.Body!.Hash != after.Body!.Hash);
        }
    }

    [Theory]
    [InlineData("Fee_StandardOrder_IsCharged", "want", "42.5", "40")]
    [InlineData("Currency_NewInvoice_IsTheDefault", "Currency", "\"EUR\"", "\"USD\"")]
    public void TheLocalExpectationFixtureKeepsTheFingerprintAndChangesResolved(string test, string fingerprint, string oldValue, string newValue)
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("expected-local-changed").Files);

        ExpectedValue? Expected(FactsSide? side) =>
            Assert.Single(Assert.Single(side!.Tests, t => t.Name.EndsWith("." + test, StringComparison.Ordinal)).Assertions).Expected;

        Assert.Equal(new ExpectedValue { Fingerprint = fingerprint, Resolved = oldValue }, Expected(file.Old));
        Assert.Equal(new ExpectedValue { Fingerprint = fingerprint, Resolved = newValue }, Expected(file.New));
    }

    [Fact]
    public void TheBoundFixtureIsLooserOnTheSameRoot()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("bound-loosened").Files);

        Assert.Equal(2, file.Old!.Tests.Count);
        foreach (TestFacts before in file.Old.Tests)
        {
            AssertionFact oldAssertion = Assert.Single(before.Assertions);
            AssertionFact newAssertion = Assert.Single(Assert.Single(file.New!.Tests, t => t.Name == before.Name).Assertions);

            Assert.Equal(oldAssertion.Subject, newAssertion.Subject);
            Assert.Equal(AssertionLevel.Bounded, oldAssertion.Level);
            Assert.Equal(oldAssertion.Level, newAssertion.Level);
            Assert.Equal(oldAssertion.Parameters.Select(p => p.Role), newAssertion.Parameters.Select(p => p.Role));
            Assert.All(
                oldAssertion.Parameters.Zip(newAssertion.Parameters),
                pair => Assert.Equal(ParameterDirection.Looser, NumericParameters.Compare(pair.First.Role, pair.First.Value, pair.Second.Value).Direction));
        }
    }

    [Fact]
    public void TheHelperFixtureRecordsTheHelperCall()
    {
        ChangeSetFacts facts = FactsFixtures.Read("helper-moved");
        FileFacts tests = Assert.Single(facts.Files, f => f.Status == FileChangeStatus.Modified);
        FileFacts helpers = Assert.Single(facts.Files, f => f.Status == FileChangeStatus.Added);

        Assert.Equal(3, Assert.Single(tests.Old!.Tests).Assertions.Count);
        TestFacts after = Assert.Single(tests.New!.Tests);
        Assert.Empty(after.Assertions);
        Assert.Equal("AssertRefund", Assert.Single(after.HelperCalls).Name);

        // The helper's file is a test file with no tests: analyzed, nothing for the matcher to pair.
        Assert.Equal(SideAnalysis.Analyzed, helpers.New!.Analysis);
        Assert.Empty(helpers.New.Tests);
    }

    [Fact]
    public void TheProblem2FixtureHasAllThreeSignals()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("problem2-hollowed").Files);
        TestFacts hollowedBefore = Assert.Single(file.Old!.Tests, t => t.Name.EndsWith(".Calculate_StandardOrder_AppliesFeeAndTax", StringComparison.Ordinal));
        TestFacts hollowed = Assert.Single(file.New!.Tests, t => t.Name == hollowedBefore.Name);
        TestFacts skippedBefore = Assert.Single(file.Old.Tests, t => t.Name.EndsWith(".Calculate_CrossBorderOrder_AddsSurcharge", StringComparison.Ordinal));
        TestFacts skipped = Assert.Single(file.New.Tests, t => t.Name == skippedBefore.Name);

        // Three assertions removed.
        Assert.Equal(hollowedBefore.Assertions.Count - 3, hollowed.Assertions.Count);

        // Skipped with reason "flaky".
        Assert.Null(skippedBefore.Skip);
        Assert.Equal(new SkipFact { How = SkipHow.Attribute, Reason = "flaky", Span = skipped.Skip!.Span }, skipped.Skip);

        // The class constructed before is mocked now, and the asserted value is the mock's own setup.
        Assert.Contains(hollowedBefore.Constructions, c => c.Type == "FeeCalculator");
        MockFact mock = Assert.Single(hollowed.Mocks);
        Assert.Equal("I" + hollowedBefore.ClassUnderTest!.Type, mock.Type);
        AssertionFact assertion = Assert.Single(hollowed.Assertions);
        Assert.Equal(new ValueOrigin { Kind = ValueOriginKind.MockReturn, Mock = mock.Variable }, assertion.ValueOrigin);
        Assert.Equal(assertion.Expected, Assert.Single(mock.Setups).Returns);
    }

    [Fact]
    public void TheProblem1FixtureLoosensTheTimeoutEightTimes()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("problem1-timeout").Files);
        TestFacts before = Assert.Single(file.Old!.Tests);
        TestFacts after = Assert.Single(file.New!.Tests);
        TimeoutFact oldTimeout = Assert.Single(before.Timeouts);
        TimeoutFact newTimeout = Assert.Single(after.Timeouts);

        Assert.Equal(before.Name, after.Name);
        Assert.EndsWith(".OrderService_ProcessesBatch_Under250ms", before.Name, StringComparison.Ordinal);
        Assert.Equal(oldTimeout.Source, newTimeout.Source);
        Assert.Equal(new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = 250 }, oldTimeout.Value);
        Assert.Equal(new TimeoutValue { Kind = TimeoutValueKind.Declared, Ms = 2000 }, newTimeout.Value);
    }

    [Fact]
    public void TheQ10FixtureMocksADependencyAndPartlyMocksTheClass()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("q10-dependency-mocked").Files);
        TestFacts dependency = Assert.Single(file.New!.Tests, t => t.Name.EndsWith(".Calculate_UsesTheStoredRate", StringComparison.Ordinal));
        TestFacts partial = Assert.Single(file.New.Tests, t => t.Name.EndsWith(".Calculate_AppliesTheDiscount", StringComparison.Ordinal));

        MockFact repository = Assert.Single(dependency.Mocks);
        Assert.Equal("IFeeCalculatorRepository", repository.Type);
        Assert.False(repository.Partial);
        Assert.Equal("FeeCalculator", dependency.ClassUnderTest!.Type);
        Assert.Contains(dependency.Constructions, c => c.Type == "FeeCalculator");

        MockFact calculator = Assert.Single(partial.Mocks);
        Assert.True(calculator.Partial);
        Assert.Equal(partial.ClassUnderTest!.Type, calculator.Type);
    }

    [Fact]
    public void TheRenamedFixtureKeepsItsBodyHash()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("renamed-reformatted").Files);
        Assert.Equal(2, file.Old!.Tests.Count);
        Assert.Equal(2, file.New!.Tests.Count);

        // Renamed and reformatted, a local renamed: the same body.
        (TestFacts renamedBefore, TestFacts renamed) = (file.Old.Tests[0], file.New.Tests[0]);
        Assert.NotEqual(renamedBefore.Name, renamed.Name);
        Assert.Equal(renamedBefore.Body!.Hash, renamed.Body!.Hash);

        // Renamed with a local added at the top: another hash, and still above Spec 017's 0.8 pairing threshold.
        (TestFacts grownBefore, TestFacts grown) = (file.Old.Tests[1], file.New.Tests[1]);
        Assert.NotEqual(grownBefore.Name, grown.Name);
        Assert.NotEqual(grownBefore.Body!.Hash, grown.Body!.Hash);
        Assert.InRange(BodySimilarity.Score(grownBefore.Body.Tokens, grown.Body.Tokens), 0.8, 0.99);
    }

    [Fact]
    public void TheDisabledFixtureHasEveryWayToDisableATest()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("disabled").Files);

        Assert.All(file.Old!.Tests, t => Assert.Null(t.Disabled));
        Assert.Equal(
            [DisabledHow.CommentedOut, DisabledHow.Preprocessor, DisabledHow.AttributeRemoved],
            file.New!.Tests.Select(t => t.Disabled!.How!.Value));

        // The matcher pairs a disabled test with its live version by name and body.
        Assert.Equal(file.Old.Tests.Select(t => (t.Name, t.Body!.Hash)), file.New.Tests.Select(t => (t.Name, t.Body!.Hash)));
    }

    [Fact]
    public void TheSuppressedFixtureHasASuppressionAboveInsideAndWithoutAReason()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("suppressed").Files);
        Assert.All(file.Old!.Tests, t => Assert.Empty(t.Suppressions));

        SuppressionFact[] suppressions = [.. file.New!.Tests.Select(t => Assert.Single(t.Suppressions))];
        TestFacts[] tests = [.. file.New.Tests];

        Assert.Equal(tests[0].Span.Line, suppressions[0].Span.Line);
        Assert.True(suppressions[1].Span.Line > tests[1].Span.Line + 2, "The second suppression is inside the body.");
        Assert.NotNull(suppressions[0].Reason);
        Assert.NotNull(suppressions[1].Reason);
        Assert.Null(suppressions[2].Reason);
        Assert.Equal(["XP001", "XP002"], suppressions[1].Rules);
    }

    [Fact]
    public void TheNotAnalyzedFixtureHasNoTestsOnItsNewSide()
    {
        FileFacts file = Assert.Single(FactsFixtures.Read("not-analyzed").Files);

        Assert.Equal(FileChangeStatus.Modified, file.Status);
        Assert.NotEmpty(file.Old!.Tests);
        Assert.Equal(SideAnalysis.NotAnalyzed, file.New!.Analysis);
        Assert.Equal(NotAnalyzedReason.ParseError, file.New.NotAnalyzedReason);
        Assert.Empty(file.New.Tests);
        Assert.Equal(StaticAnalysis.FileNotAnalyzed(file.Path, "new", NotAnalyzedReason.ParseError), Assert.Single(file.Diagnostics));
    }

    [Fact]
    public void TheJestFixtureNeedsNoNewConcepts()
    {
        // It reads with the model as is: EveryFixtureReadsAndWritesBackByteForByte would fail on a
        // property the model doesn't know, since the reader drops it.
        FileFacts file = Assert.Single(FactsFixtures.Read("jest-weakened").Files);
        Assert.Equal("javascript", file.Language);
        Assert.All(file.Old!.Tests.Concat(file.New!.Tests), t => Assert.Equal("jest", t.Framework));
        Assert.All(file.New.Tests, t => Assert.StartsWith("Cart totals ", t.Name, StringComparison.Ordinal));

        TestFacts[] before = [.. file.Old.Tests];
        TestFacts[] after = [.. file.New.Tests];
        Assert.NotNull(before[0].Fingerprint);
        Assert.Equal(before[0].Fingerprint, after[0].Fingerprint);

        // toBe(42) → toBeDefined(): one root, a level drop.
        AssertionFact total = Assert.Single(before[0].Assertions);
        AssertionFact defined = Assert.Single(after[0].Assertions);
        Assert.Equal(total.Subject, defined.Subject);
        Assert.True(defined.Level < total.Level);

        // toHaveLength(3) → items.length > 0: the count of the same collection, a level drop.
        AssertionFact length = Assert.Single(before[1].Assertions);
        AssertionFact positive = Assert.Single(after[1].Assertions);
        Assert.Equal(new AssertionSubject { Root = "items", Aspect = SubjectAspect.Count }, length.Subject);
        Assert.Equal(length.Subject, positive.Subject);
        Assert.True(positive.Level < length.Level);

        // it.skip
        Assert.Null(before[2].Skip);
        Assert.Equal(SkipHow.Attribute, after[2].Skip!.How);
    }

    private static (AssertionFact Before, AssertionFact After) OnlyAssertions(string fixture)
    {
        FileFacts file = Assert.Single(FactsFixtures.Read(fixture).Files);
        TestFacts before = Assert.Single(file.Old!.Tests);
        TestFacts after = Assert.Single(file.New!.Tests);
        Assert.Equal(before.Name, after.Name);
        return (Assert.Single(before.Assertions), Assert.Single(after.Assertions));
    }

    private static void CheckTest(SourceText source, TestFacts test)
    {
        source.Check(test.Span);
        if (test.Skip is { } skip)
            source.Check(skip.Span);
        foreach (AssertionFact assertion in test.Assertions)
            source.Check(assertion.Span, assertion.Text);
        foreach (HelperCall call in test.HelperCalls)
            source.Check(call.Span);
        foreach (TimeoutFact timeout in test.Timeouts)
            source.Check(timeout.Span, timeout.Text);
        foreach (MockFact mock in test.Mocks)
        {
            source.Check(mock.Span, mock.Text);
            foreach (MockSetup setup in mock.Setups)
                source.Check(setup.Span);
        }

        foreach (ConstructionFact construction in test.Constructions)
            source.Check(construction.Span);

        foreach (SuppressionFact suppression in test.Suppressions)
        {
            InlineSuppression? parsed = InlineSuppressions.Parse(source.Check(suppression.Span));
            Assert.NotNull(parsed);
            Assert.Equal(suppression.Rules, parsed.Rules.Order(StringComparer.Ordinal));
            Assert.Equal(suppression.Reason, parsed.Reason);
        }

        if (test.Body is { } body)
            Assert.Equal(BodyHash.Of(body.Tokens), body.Hash);
    }

    private static List<Type> ModelTypes()
    {
        List<Type> found = [];
        Queue<Type> queue = new([typeof(ChangeSetFacts)]);
        while (queue.TryDequeue(out Type? type))
        {
            if (found.Contains(type))
                continue;
            found.Add(type);
            foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                Type element = ElementType(property.PropertyType);
                if (IsModel(element))
                    queue.Enqueue(element);
            }
        }

        return found;
    }

    private static Type ElementType(Type type)
    {
        if (Nullable.GetUnderlyingType(type) is { } underlying)
            return underlying;
        if (type != typeof(string) && type.IsGenericType && typeof(IEnumerable).IsAssignableFrom(type))
            return ElementType(type.GetGenericArguments()[0]);
        return type;
    }

    private static bool IsModel(Type type) =>
        type == typeof(Diagnostic) || (type.Namespace == typeof(ChangeSetFacts).Namespace && (type.IsEnum || type.IsClass));

    private static void Visit(object node, HashSet<string> set, HashSet<object> values)
    {
        Type type = node.GetType();
        foreach (PropertyInfo property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            object? value = property.GetValue(node);
            if (!IsSet(value))
                continue;

            set.Add($"{type.Name}.{property.Name}");
            IEnumerable<object> items = value is IEnumerable list and not string ? list.Cast<object>() : [value!];
            foreach (object item in items)
            {
                if (item.GetType().IsEnum)
                    values.Add(item);
                else if (IsModel(item.GetType()))
                    Visit(item, set, values);
            }
        }
    }

    private static bool IsSet(object? value) => value switch
    {
        null => false,
        bool flag => flag,
        string => true,
        IEnumerable items => items.Cast<object>().Any(),
        _ => true,
    };

    /// <summary>A fixture source, addressed by §2 spans.</summary>
    private sealed partial class SourceText(string text, string name)
    {
        private readonly string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        /// <summary>Checks the span lies in the source and returns the text it covers.</summary>
        public string Check(Span span, string? expectedText = null)
        {
            string where = $"{name} {span.Line}:{span.Column}-{span.EndLine}:{span.EndColumn}";
            Assert.True(span.Line >= 1 && span.EndLine <= lines.Length, $"{where}: line out of range.");
            Assert.True(span.Column >= 1 && span.Column <= lines[span.Line - 1].Length + 1, $"{where}: column out of range.");
            Assert.True(span.EndColumn >= 1 && span.EndColumn <= lines[span.EndLine - 1].Length + 1, $"{where}: end column out of range.");
            Assert.True(span.EndLine > span.Line || (span.EndLine == span.Line && span.EndColumn >= span.Column), $"{where}: ends before it starts.");

            int start = Offset(span.Line, span.Column);
            string covered = string.Join('\n', lines)[start..Offset(span.EndLine, span.EndColumn)];
            if (expectedText is not null)
                Assert.Equal(Collapse(covered), expectedText);
            return covered;
        }

        private int Offset(int line, int column) => lines.Take(line - 1).Sum(l => l.Length + 1) + column - 1;

        // §2: whitespace runs as one space, cut at 200 UTF-16 code units with a trailing ….
        private static string Collapse(string source)
        {
            string text = Whitespace().Replace(source, " ");
            return text.Length <= 200 ? text : string.Concat(text.AsSpan(0, 200), "…");
        }

        [GeneratedRegex(@"\s+")]
        private static partial Regex Whitespace();
    }
}
