// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Xping.Reporters.Text;

namespace Xping.Cli.Fingerprints;

/// <summary>Why a test without a fingerprint got none (Spec 042 §5.3, §4.3, §11.2).</summary>
internal enum NotAddedReason
{
    /// <summary>A native marker's first argument isn't a plain string literal.</summary>
    NotLiteral,

    /// <summary>Its markers disagree.</summary>
    Conflict,

    /// <summary>No anchor for the marker.</summary>
    NoPlace,

    /// <summary>Its <c>#if</c> twins disagree.</summary>
    TwinsDisagree,

    /// <summary>Its file can't be written back unchanged.</summary>
    Encoding,

    /// <summary>Its file is read-only.</summary>
    ReadOnly,

    /// <summary>Its file changed on disk between reading and writing.</summary>
    Changed,

    /// <summary>A write error (XPD046) stopped the run before its file was written.</summary>
    WriteFailed,
}

/// <summary>A file that got (or would get) fingerprints.</summary>
/// <param name="Path">Repo-relative, <c>/</c>.</param>
/// <param name="Attributes">Fingerprints written in an attribute, a filled literal included.</param>
/// <param name="Comments">Fingerprints written in a comment.</param>
internal sealed record MarkedFile(string Path, int Attributes, int Comments)
{
    /// <summary>Gets every fingerprint written.</summary>
    public int Count => Attributes + Comments;
}

/// <summary>A test that got no fingerprint, with the reason.</summary>
/// <param name="Path">Repo-relative, <c>/</c>.</param>
/// <param name="Line">Its span's start line in the file as it is after the run.</param>
/// <param name="Name">Its declaring name.</param>
/// <param name="Reason">Why.</param>
internal sealed record NotAddedTest(string Path, int Line, string Name, NotAddedReason Reason);

/// <summary>What a run of <c>fingerprint add</c> did, for the report (Spec 042 §9.1).</summary>
/// <param name="DryRun">Whether nothing was written.</param>
/// <param name="Marked">The files that got fingerprints, by path.</param>
/// <param name="ClassFiles">The attribute class files added, by path.</param>
/// <param name="NotAdded">The tests not added, by path, then line.</param>
/// <param name="Generated">The generated files left alone.</param>
/// <param name="NotTestFiles">The given files that aren't test files.</param>
/// <param name="EmptyDirectories">The given directories with no test file.</param>
internal sealed record FingerprintAddOutcome(
    bool DryRun,
    IReadOnlyList<MarkedFile> Marked,
    IReadOnlyList<string> ClassFiles,
    IReadOnlyList<NotAddedTest> NotAdded,
    int Generated,
    IReadOnlyList<string> NotTestFiles,
    IReadOnlyList<string> EmptyDirectories);

/// <summary>Writes <c>fingerprint add</c>'s report to stdout (Spec 042 §9.1, §9.2).</summary>
internal static class FingerprintReport
{
    /// <summary>Writes the report: a few lines for people, every path and name made printable.</summary>
    /// <param name="output">Stdout.</param>
    /// <param name="outcome">What the run did.</param>
    public static void Write(TextWriter output, FingerprintAddOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(outcome);

        string verb = outcome.DryRun ? "Would add" : "Added";
        int total = outcome.Marked.Sum(f => f.Count);
        if (total == 0)
        {
            // Tests planned to get one but left unmarked by their file still lack one: "every test
            // has a fingerprint" would contradict the "Not added" list.
            output.WriteLine(outcome.NotAdded.Any(t => IsFileReason(t.Reason))
                ? $"{verb} no fingerprints."
                : "Every test has a fingerprint.");
        }
        else
        {
            output.WriteLine($"{verb} {Count(total, "fingerprint")} in {Count(outcome.Marked.Count, "file")}.");
            foreach (MarkedFile file in outcome.Marked)
                output.WriteLine($"  {Printable(file.Path)}: {Number(file.Count)} ({Kinds(file)})");
        }

        foreach (string path in outcome.ClassFiles)
            output.WriteLine($"{verb} the attribute class: {Printable(path)}");

        if (outcome.NotAdded.Count > 0)
        {
            output.WriteLine($"Not added ({Number(outcome.NotAdded.Count)}):");
            foreach (NotAddedTest test in outcome.NotAdded)
                output.WriteLine($"  {Printable(test.Path)}:{Number(test.Line)} {Printable(test.Name)}: {Text(test.Reason)}");
        }

        WriteTrailer(output, outcome.Generated, outcome.NotTestFiles, outcome.EmptyDirectories);
    }

    /// <summary>Writes <c>--check</c>'s report (Spec 042 §9.2): every list in full.</summary>
    /// <param name="output">Stdout.</param>
    /// <param name="outcome">What the check found.</param>
    public static void WriteCheck(TextWriter output, FingerprintCheckOutcome outcome)
    {
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(outcome);

        if (!outcome.Failed)
        {
            output.WriteLine($"All {Count(outcome.Tests, "test")} {(outcome.Tests == 1 ? "has" : "have")} a unique fingerprint.");
        }
        else
        {
            if (outcome.Missing.Count > 0)
            {
                output.WriteLine($"Tests without a fingerprint ({Number(outcome.Missing.Count)}):");
                foreach (MissingTest test in outcome.Missing)
                {
                    string why = test.Reason is { } reason ? ": " + Text(reason) : string.Empty;
                    output.WriteLine($"  {Printable(test.Path)}:{Number(test.Line)} {Printable(test.Name)}{why}");
                }
            }

            if (outcome.Duplicates.Count > 0)
            {
                output.WriteLine($"Fingerprints on more than one test ({Number(outcome.Duplicates.Count)}):");
                foreach (DuplicateFingerprint duplicate in outcome.Duplicates)
                {
                    output.WriteLine($"  {Printable(duplicate.Value)}");
                    foreach (FingerprintUse use in duplicate.Uses)
                        output.WriteLine($"    {Printable(use.Path)}:{Number(use.Line)} {Printable(use.Name)}");
                }
            }

            List<string> hint = [];
            if (outcome.Missing.Count > 0)
                hint.Add("Run `xping fingerprint add` to add the missing ones.");
            if (outcome.Duplicates.Count > 0)
                hint.Add("For a duplicate, keep the value on the test whose history it holds, delete the marker from the others, then run `xping fingerprint add`.");
            output.WriteLine(string.Join(' ', hint));
        }

        WriteTrailer(output, outcome.Generated, outcome.NotTestFiles, outcome.EmptyDirectories);
    }

    private static void WriteTrailer(TextWriter output, int generated, IReadOnlyList<string> notTestFiles, IReadOnlyList<string> emptyDirectories)
    {
        if (generated > 0)
            output.WriteLine($"Skipped {Count(generated, "generated file")}.");

        foreach (string path in notTestFiles)
            output.WriteLine($"Not a test file: {Printable(path)}");
        foreach (string path in emptyDirectories)
            output.WriteLine($"No test files in: {Printable(path)}");
    }

    /// <summary>The report's text for a reason, ending with a full stop.</summary>
    /// <param name="reason">The reason.</param>
    /// <returns>The text.</returns>
    public static string Text(NotAddedReason reason) => reason switch
    {
        NotAddedReason.NotLiteral => "the fingerprint attribute's first argument isn't a plain string literal.",
        NotAddedReason.Conflict => "its fingerprint markers disagree; keep the one that holds its history.",
        NotAddedReason.NoPlace => "no place for a marker that Xping would read; add one by hand.",
        NotAddedReason.TwinsDisagree => "its `#if` twins carry different fingerprints; give it the one that holds its history.",
        NotAddedReason.Encoding => "the file can't be written back unchanged (encoding).",
        NotAddedReason.ReadOnly => "the file is read-only.",
        NotAddedReason.Changed => "the file changed on disk while xping ran; run it again.",
        NotAddedReason.WriteFailed => "a write error stopped xping before this file was written.",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    // A reason that comes from the test's file, not the test: it was planned to get a fingerprint.
    private static bool IsFileReason(NotAddedReason reason) =>
        reason is NotAddedReason.Encoding or NotAddedReason.ReadOnly or NotAddedReason.Changed or NotAddedReason.WriteFailed;

    private static string Kinds(MarkedFile file) => (file.Attributes, file.Comments) switch
    {
        (_, 0) => "attribute",
        (0, _) => "comment",
        _ => $"{Number(file.Attributes)} attribute, {Number(file.Comments)} comment",
    };

    private static string Count(int count, string noun) => $"{Number(count)} {noun}{(count == 1 ? string.Empty : "s")}";

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static string Printable(string text) => TerminalText.Printable(text, TerminalCharset.Unicode);
}
