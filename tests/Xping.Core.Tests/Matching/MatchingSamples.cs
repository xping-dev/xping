// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Core.Facts;
using Xping.Core.Matching;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Tests.Matching;

/// <summary>
/// Builds change sets for the matcher in code (Spec 017 §11.1): a file, a test's name, fingerprint
/// and tokens. Bodies are runs of distinct synthetic words, so shared shingles are easy to count:
/// <c>W("w", 1, 23)</c> is 23 tokens and 20 shingles.
/// </summary>
internal static class MatchingSamples
{
    /// <summary>Tokens <c>{prefix}{from}</c> to <c>{prefix}{to}</c>, all distinct.</summary>
    public static string[] W(string prefix, int from, int to) =>
        [.. Enumerable.Range(from, to - from + 1).Select(i => prefix + i.ToString(CultureInfo.InvariantCulture))];

    /// <summary>A body of the runs given, joined.</summary>
    public static string[] Body(params string[][] runs) => [.. runs.SelectMany(r => r)];

    /// <summary>A test; its span is set by the file from its position.</summary>
    public static TestFacts T(string name, string[]? tokens, string? fingerprint = null) =>
        new()
        {
            Name = name,
            Fingerprint = fingerprint,
            Span = At(1),
            Body = tokens is null ? null : new BodyFacts { Hash = BodyHash.Of(tokens), Tokens = tokens },
        };

    public static Span At(int line) => new() { Line = line, Column = 5, EndLine = line + 8, EndColumn = 6 };

    /// <summary>
    /// A file. Tests on each side get lines 1, 11, 21, … in the order given, unless a test's span
    /// already starts past line 1. A side given as null is absent (added or deleted file).
    /// </summary>
    public static FileFacts F(
        string path,
        TestFacts[]? old,
        TestFacts[]? @new,
        string language = "csharp",
        string? oldPath = null,
        bool oldNotAnalyzed = false,
        bool newNotAnalyzed = false)
    {
        FileChangeStatus status = (old, @new, oldPath) switch
        {
            (null, _, _) when !oldNotAnalyzed => FileChangeStatus.Added,
            (_, null, _) when !newNotAnalyzed => FileChangeStatus.Deleted,
            (_, _, not null) => FileChangeStatus.Renamed,
            _ => FileChangeStatus.Modified,
        };
        return new FileFacts
        {
            Path = path,
            OldPath = oldPath,
            Status = status,
            Language = language,
            Old = Side(old, oldNotAnalyzed, status == FileChangeStatus.Added),
            New = Side(@new, newNotAnalyzed, status == FileChangeStatus.Deleted),
        };
    }

    private static FactsSide? Side(TestFacts[]? tests, bool notAnalyzed, bool absent)
    {
        if (absent)
            return null;
        if (notAnalyzed)
            return new FactsSide { Analysis = SideAnalysis.NotAnalyzed, NotAnalyzedReason = NotAnalyzedReason.ParseError };
        return new FactsSide
        {
            Analysis = SideAnalysis.Analyzed,
            Tests = [.. (tests ?? []).Select((t, i) => t.Span.Line > 1 ? t : t with { Span = At(1 + (10 * i)) })],
        };
    }

    public static TestMatch Run(params FileFacts[] files) => Run(new ChangeSetFacts { Files = files });

    public static TestMatch Run(ChangeSetFacts facts) => TestChangeMatcher.Match(facts, TestContext.Current.CancellationToken);

    /// <summary>
    /// One line per change: <c>&lt;kind&gt; &lt;old path&gt;:&lt;old name&gt; -&gt; &lt;new path&gt;:&lt;new name&gt; &lt;pairedBy&gt; &lt;score&gt;</c>,
    /// <c>-</c> for an absent side or value, as Spec 017 §11.2's <c>expected.txt</c>.
    /// </summary>
    public static string[] Lines(TestMatch match) => [.. match.Changes.Select(Line)];

    public static string Line(TestChange change) => string.Join(
        ' ',
        Kind(change.Kind),
        Side(change.Old),
        "->",
        Side(change.New),
        change.PairedBy is { } how ? Camel(how.ToString()) : "-",
        change.Score is { } score ? score.ToString("0.000", CultureInfo.InvariantCulture) : "-");

    /// <summary>A change with lines, outcome and the fields a line leaves out, for order-independence checks.</summary>
    public static string Full(TestChange change) =>
        $"{Line(change)} {At(change.Old)} {At(change.New)} primary={change.IsPrimary} ambiguous=[{string.Join(",", change.AmbiguousWith.Select(v => $"{v.Path}:{v.Test.Name}{At(v)}"))}]";

    public static string Full(PairingCandidate candidate) => string.Join(
        ' ',
        Side(candidate.Old) + At(candidate.Old),
        Side(candidate.New) + At(candidate.New),
        candidate.Measure,
        candidate.Score.ToString("0.000", CultureInfo.InvariantCulture),
        candidate.RunnerUp.ToString("0.000", CultureInfo.InvariantCulture),
        candidate.Outcome);

    private static string At(TestVersion? version) =>
        version is null ? "" : "@" + version.Test.Span.Line.ToString(CultureInfo.InvariantCulture);

    private static string Side(TestVersion? version) => version is null ? "-" : $"{version.Path}:{version.Test.Name}";

    private static string Kind(TestChangeKind kind) => Camel(kind.ToString());

    private static string Camel(string name) => char.ToLowerInvariant(name[0]) + name[1..];
}
