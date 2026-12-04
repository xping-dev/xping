// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules;
using Xping.Core.Rules.Fingerprints;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Rules.Fingerprints;

/// <summary>
/// XP006–XP008's unit-case builder (Spec 033 §10.2): tests with fingerprints and hand-made changes
/// with <c>PairedBy</c> and <c>Score</c>, so a case doesn't depend on the matcher's thresholds.
/// </summary>
internal static class Fp
{
    public const string Cart = "tests/Acme.Tests/CartTests.cs";
    public const string Other = "tests/Acme.Tests/OrderTests.cs";
    public const string F = "3f2b9c1e-8d4a-4f6b-9a0c-2e7d5b1f8a93";
    public const string G = "7c1d0e2f-4a5b-4c6d-8e9f-0a1b2c3d4e5f";
    public const string H = "b4c5d6e7-1f2a-4b3c-9d4e-5f6a7b8c9d0e";

    public static FingerprintDuplicatedRule Xp006 { get; } = new();

    public static FingerprintChangedRule Xp007 { get; } = new();

    public static FingerprintMissingRule Xp008 { get; } = new();

    public static IRule[] AllRules { get; } = [Xp006, Xp007, Xp008];

    /// <summary>A test <c>Acme.Tests.&lt;type&gt;.&lt;method&gt;</c>.</summary>
    public static TestFacts T(string method, string? fingerprint = null, int line = 10, string type = "CartTests") =>
        RuleSamples.Test($"Acme.Tests.{type}.{method}", fingerprint, line);

    public static TestFacts Disabled(this TestFacts test) =>
        test with { Disabled = new DisabledFact { How = DisabledHow.AttributeRemoved } };

    public static TestFacts Skipped(this TestFacts test) =>
        test with { Skip = new SkipFact { How = SkipHow.Attribute, Span = test.Span } };

    public static FileFacts File(
        TestFacts[]? old,
        TestFacts[]? @new,
        string path = Cart,
        string language = "csharp",
        FileChangeStatus status = FileChangeStatus.Modified) =>
        new()
        {
            Path = path,
            Status = status,
            Language = language,
            Old = status == FileChangeStatus.Added ? null : new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = old ?? [] },
            New = status == FileChangeStatus.Deleted ? null : new FactsSide { Analysis = SideAnalysis.Analyzed, Tests = @new ?? [] },
        };

    public static TestVersion Base(FileFacts file, TestFacts test) => new(file, LocationSide.Base, test);

    public static TestVersion Head(FileFacts file, TestFacts test) => new(file, LocationSide.Head, test);

    public static TestChange Unchanged(FileFacts file, TestFacts test) =>
        new(TestChangeKind.Unchanged, Base(file, test), Head(file, test), TestPairing.Name);

    public static TestChange Modified(FileFacts file, TestFacts old, TestFacts @new) =>
        new(TestChangeKind.Modified, Base(file, old), Head(file, @new), TestPairing.Name);

    public static TestChange Pair(TestChangeKind kind, TestVersion old, TestVersion @new, TestPairing by, double? score = null, bool isPrimary = true) =>
        new(kind, old, @new, by, score ?? (by is TestPairing.Body or TestPairing.Containment ? 0.9 : null), isPrimary: isPrimary);

    public static TestChange Added(FileFacts file, TestFacts test) => new(TestChangeKind.Added, null, Head(file, test));

    public static TestChange Deleted(FileFacts file, TestFacts test) => new(TestChangeKind.Deleted, Base(file, test), null);

    /// <summary>The changed files of a change list: each file once, a test file.</summary>
    public static IReadOnlyList<ChangedFile> ChangedFiles(IEnumerable<TestChange> changes) =>
        [
            .. changes
                .Select(c => c.Subject.File)
                .Distinct()
                .Select(Changed),
        ];

    public static ChangedFile Changed(FileFacts file) =>
        new(new SourceFilePair(file.Path, file.OldPath, file.Status, file.Language, null, null), FileRole.Test);

    /// <summary>
    /// Evaluates one rule and runs Spec 004 §8's three harness checks on the same inputs. Asserts the
    /// rule asked the search only for values <see cref="FingerprintValues.Of"/> lists (§4.5).
    /// </summary>
    public static IReadOnlyList<Finding> Run(
        IRule rule,
        IReadOnlyList<TestChange> changes,
        InMemoryFingerprintSearch? search = null,
        IReadOnlyList<ChangedFile>? changedFiles = null)
    {
        search ??= new InMemoryFingerprintSearch();
        RuleInputs inputs = new(TestChanges: changes, ChangedFiles: changedFiles ?? ChangedFiles(changes), FingerprintSearch: search);
        RuleHarness.AssertWellFormed(rule, inputs);
        RuleHarness.AssertDeterministic(rule, inputs);
        RuleHarness.AssertHistoryInvariant(rule, inputs);
        IReadOnlyList<Finding> findings = RuleHarness.Evaluate(rule, inputs);

        IReadOnlyList<string> prefetched = FingerprintValues.Of(changes);
        Assert.All(search.Asked, value => Assert.Contains(value, prefetched));
        return findings;
    }

    /// <summary>The method part of each finding's subject name, in finding order.</summary>
    public static string[] Subjects(IEnumerable<Finding> findings) =>
        [.. findings.Select(f => ((TestSubject)f.Subject).Name.Split('.')[^1])];

    public static Finding On(IEnumerable<Finding> findings, string method) =>
        Assert.Single(findings, f => ((TestSubject)f.Subject).Name.EndsWith("." + method, StringComparison.Ordinal));

    public static string[] Kinds(Finding finding) => [.. finding.Evidence.Select(e => e.Kind)];

    public static Evidence Item(Finding finding, string kind) => Assert.Single(finding.Evidence, e => e.Kind == kind);
}
