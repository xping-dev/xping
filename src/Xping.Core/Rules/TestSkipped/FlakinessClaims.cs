// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules.TestSkipped;

/// <summary>Where a claim comes from (Spec 030 §6.2), in source order.</summary>
internal enum ClaimFrom
{
    /// <summary>The new skip's reason.</summary>
    SkipReason,

    /// <summary>The PR title.</summary>
    Title,

    /// <summary>The PR description.</summary>
    Description,

    /// <summary>One commit message.</summary>
    CommitMessage,
}

/// <summary>A keyword's first match in a text: where it starts and which keyword (§6.1).</summary>
internal readonly record struct KeywordMatch(int Index, string Keyword);

/// <summary>A claim source that matches (§6.2).</summary>
/// <param name="From">Which source.</param>
/// <param name="Text">The source's text, untrusted.</param>
/// <param name="Match">Its first match.</param>
internal sealed record ClaimSource(ClaimFrom From, string Text, KeywordMatch Match)
{
    /// <summary>The line of the first match, cut near it (§6.4). Raw: quote it before output.</summary>
    public string Excerpt => FlakinessClaims.Excerpt(Text, Match.Index);
}

/// <summary>The claim a finding cites (§6.3).</summary>
/// <param name="Source">The source.</param>
/// <param name="NamesTest">Whether the source names this finding's test; false for a skip reason.</param>
/// <param name="Targeted">Whether the run has at least one naming PR source.</param>
internal sealed record CitedClaim(ClaimSource Source, bool NamesTest, bool Targeted);

/// <summary>
/// Spec 030 §6: keyword matching, naming and the claim each finding cites. Linear in the text;
/// no regex runs over untrusted text.
/// </summary>
internal static class FlakinessClaims
{
    /// <summary>
    /// The keywords (§6.1), a code constant, not config (Spec 005 §6.7). Lower case; the space in
    /// <c>randomly fail</c> matches any run of whitespace within a line. Spec 065 measures them.
    /// </summary>
    public static IReadOnlyList<string> Keywords { get; } =
        ["flaky", "flake", "flakiness", "intermittent", "unstable", "randomly fail"];

    // Excerpts start this far before a match that starts more than LongLine code units into its line.
    private const int LongLine = 40;
    private const int Lead = 30;

    /// <summary>
    /// The first keyword match by position; at one position, the first keyword in
    /// <see cref="Keywords"/>. Null when none matches.
    /// </summary>
    public static KeywordMatch? FirstMatch(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        for (int i = 0; i < text.Length; i++)
        {
            if (i > 0 && IsWordChar(text[i - 1]))
                continue;

            foreach (string keyword in Keywords)
            {
                if (MatchesAt(text, i, keyword))
                    return new KeywordMatch(i, keyword);
            }
        }

        return null;
    }

    /// <summary>
    /// §6.2: the text holds <paramref name="shortName"/>, ordinal and case-sensitive, with no
    /// letter, digit or <c>_</c> directly before or after it.
    /// </summary>
    public static bool Names(string text, string shortName)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(shortName);
        if (shortName.Length == 0)
            return false;

        int index = text.IndexOf(shortName, StringComparison.Ordinal);
        while (index >= 0)
        {
            int end = index + shortName.Length;
            if ((index == 0 || !IsWordChar(text[index - 1])) && (end == text.Length || !IsWordChar(text[end])))
                return true;
            index = text.IndexOf(shortName, index + 1, StringComparison.Ordinal);
        }

        return false;
    }

    /// <summary>
    /// §6.4: the line (split on <c>\n</c>, <c>\r</c> dropped) holding <paramref name="index"/>;
    /// from 30 code units before the match with a leading <c>…</c> when the match starts more than
    /// 40 code units into the line.
    /// </summary>
    public static string Excerpt(string text, int index)
    {
        ArgumentNullException.ThrowIfNull(text);
        int lineStart = index == 0 ? 0 : text.LastIndexOf('\n', index - 1) + 1;
        int lineEnd = text.IndexOf('\n', index);
        if (lineEnd < 0)
            lineEnd = text.Length;

        string before = text[lineStart..index].Replace("\r", string.Empty, StringComparison.Ordinal);
        string line = before + text[index..lineEnd].Replace("\r", string.Empty, StringComparison.Ordinal);
        int column = before.Length;
        if (column <= LongLine)
            return line;

        int start = column - Lead;
        if (char.IsLowSurrogate(line[start]))
            start--;
        return "…" + line[start..];
    }

    /// <summary>
    /// A test's short name (§2): for C#, the member name after the last <c>.</c> (Spec 017 §4.2
    /// step 4); for other languages, the whole name until Specs 072–074 define a member name.
    /// </summary>
    public static string ShortName(TestVersion version)
    {
        ArgumentNullException.ThrowIfNull(version);
        string name = version.Test.Name;
        return string.Equals(version.File.Language, "csharp", StringComparison.Ordinal)
            ? name[(name.LastIndexOf('.') + 1)..]
            : name;
    }

    /// <summary>The skip reason as a claim source, when it matches.</summary>
    public static ClaimSource? FromReason(string? reason) =>
        reason is not null && FirstMatch(reason) is { } match ? new ClaimSource(ClaimFrom.SkipReason, reason, match) : null;

    // A letter, digit or '_' (§6.1, §6.2).
    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c == '_';

    private static bool MatchesAt(string text, int index, string keyword)
    {
        int t = index;
        foreach (char k in keyword)
        {
            if (k == ' ')
            {
                int start = t;
                while (t < text.Length && text[t] is not ('\n' or '\r') && char.IsWhiteSpace(text[t]))
                    t++;
                if (t == start)
                    return false;
                continue;
            }

            if (t >= text.Length || char.ToLowerInvariant(text[t]) != k)
                return false;
            t++;
        }

        return true;
    }
}

/// <summary>
/// The run's PR claim sources (§6.2, §6.3): which match, which name a changed test, and so which
/// claim each finding gets.
/// </summary>
internal sealed class PullRequestClaims
{
    private readonly ClaimSource[] _sources;
    private readonly bool[] _naming;

    private PullRequestClaims(ClaimSource[] sources, bool[] naming)
    {
        _sources = sources;
        _naming = naming;
        Targeted = naming.Any(n => n);
    }

    /// <summary>Whether the run has at least one naming source (§6.3).</summary>
    public bool Targeted { get; }

    /// <summary>The matching PR sources of a run, and which of them name a changed test.</summary>
    /// <param name="text">The PR text; null when not available.</param>
    /// <param name="changes">Every test change of the run.</param>
    public static PullRequestClaims Of(PullRequestText? text, IReadOnlyList<TestChange> changes)
    {
        List<ClaimSource> sources = [];
        if (text is not null)
        {
            Add(sources, ClaimFrom.Title, text.Title);
            Add(sources, ClaimFrom.Description, text.Description);
            foreach (string? message in text.CommitMessages)
                Add(sources, ClaimFrom.CommitMessage, message);
        }

        if (sources.Count == 0)
            return new PullRequestClaims([], []);

        string[] names = [.. changes.Select(c => FlakinessClaims.ShortName(c.Subject)).Distinct(StringComparer.Ordinal)];
        bool[] naming = [.. sources.Select(s => names.Any(n => FlakinessClaims.Names(s.Text, n)))];
        return new PullRequestClaims([.. sources], naming);
    }

    /// <summary>
    /// The claim a finding cites (§6.3): its own skip-reason claim when it has one; otherwise the
    /// first naming source that names its test; when none names it, the first general source.
    /// </summary>
    public CitedClaim? For(ClaimSource? own, string shortName)
    {
        if (own is not null)
            return new CitedClaim(own, NamesTest: false, Targeted);

        for (int i = 0; i < _sources.Length; i++)
        {
            if (_naming[i] && FlakinessClaims.Names(_sources[i].Text, shortName))
                return new CitedClaim(_sources[i], NamesTest: true, Targeted);
        }

        for (int i = 0; i < _sources.Length; i++)
        {
            if (!_naming[i])
                return new CitedClaim(_sources[i], NamesTest: false, Targeted);
        }

        return null;
    }

    private static void Add(List<ClaimSource> sources, ClaimFrom from, string? text)
    {
        if (text is not null && FlakinessClaims.FirstMatch(text) is { } match)
            sources.Add(new ClaimSource(from, text, match));
    }
}
