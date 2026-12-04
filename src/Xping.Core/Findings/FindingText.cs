// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Core.Findings;

/// <summary>
/// Builds finding <c>message</c> and evidence <c>text</c> (Spec 004 §4.3). Input goes in
/// CommonMark code spans, so reporters can render it as code and escape everything else.
/// </summary>
public static class FindingText
{
    /// <summary>The most UTF-16 code units in a message or evidence text.</summary>
    public const int MaxSentenceLength = 200;

    /// <summary>The most UTF-16 code units of input inside one code span.</summary>
    public const int MaxSpanContentLength = 80;

    private const char Ellipsis = '…';

    /// <summary>
    /// A name as a code span. A name over 80 code units is cut in the middle, so both ends stay
    /// readable. Control characters become spaces.
    /// </summary>
    /// <param name="name">A test, class or file name.</param>
    /// <returns>The code span.</returns>
    public static string Name(string name)
    {
        ArgumentNullException.ThrowIfNull(name);

        // A line break inside a code span could end the paragraph in a reporter: keep it on one line.
        string clean = string.Create(name.Length, name, static (chars, source) =>
        {
            for (int i = 0; i < source.Length; i++)
                chars[i] = char.IsControl(source[i]) ? ' ' : source[i];
        });
        return CodeSpan(CutMiddle(clean, MaxSpanContentLength));
    }

    /// <summary>
    /// Untrusted text (PR text, a source line) as a code span: whitespace and control characters
    /// collapsed to one space, trimmed, cut at 80 code units with <c>…</c>.
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The code span.</returns>
    public static string Quote(string text) => CodeSpan(Collapse(text));

    /// <summary>
    /// What <see cref="Quote"/> puts in its code span: whitespace and control characters collapsed
    /// to one space, trimmed, cut at 80 code units with <c>…</c>. For evidence <c>data</c> that
    /// holds the same text as a quote (Spec 030 §6.4).
    /// </summary>
    /// <param name="text">The text.</param>
    /// <returns>The collapsed text.</returns>
    internal static string Collapse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);

        StringBuilder collapsed = new(text.Length);
        bool pendingSpace = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c) || char.IsControl(c))
            {
                pendingSpace = collapsed.Length > 0;
                continue;
            }

            if (pendingSpace)
                collapsed.Append(' ');
            pendingSpace = false;
            collapsed.Append(c);
        }

        return CutEnd(collapsed.ToString(), MaxSpanContentLength);
    }

    /// <summary>
    /// Cuts a sentence at 200 code units with a trailing <c>…</c>. Never cuts inside a code span or
    /// a surrogate pair: a span that crosses the limit is dropped whole.
    /// </summary>
    /// <param name="sentence">The sentence.</param>
    /// <returns>The sentence, at most 200 code units.</returns>
    public static string Sentence(string sentence)
    {
        ArgumentNullException.ThrowIfNull(sentence);
        if (sentence.Length <= MaxSentenceLength)
            return sentence;

        int cut = MaxSentenceLength - 1;
        foreach ((int start, int end) in CodeSpans(sentence))
        {
            if (start >= cut)
                break;
            if (end > cut)
            {
                cut = start;
                break;
            }
        }

        if (cut > 0 && char.IsHighSurrogate(sentence[cut - 1]))
            cut--;
        return sentence[..cut].TrimEnd() + Ellipsis;
    }

    /// <summary>
    /// Wraps content in a CommonMark code span: the fence is one backtick longer than the longest
    /// run inside, padded with a space where the content would otherwise lose or merge characters.
    /// </summary>
    /// <param name="content">The content.</param>
    /// <returns>The code span.</returns>
    public static string CodeSpan(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        // An all-space span keeps its spaces; an empty one isn't a code span at all.
        if (content.Length == 0)
            return "` `";

        int longest = 0;
        int run = 0;
        foreach (char c in content)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        string fence = new('`', longest + 1);
        bool backtickEnd = content[0] == '`' || content[^1] == '`';

        // CommonMark strips one space from each end when both ends have one.
        bool spaceEnds = content[0] == ' ' && content[^1] == ' ' && content.AsSpan().Trim(' ').Length > 0;
        string pad = backtickEnd || spaceEnds ? " " : string.Empty;
        return fence + pad + content + pad + fence;
    }

    // The code spans of a sentence as [start, end) ranges, fences included, in order. A backtick
    // run opens a span when a run of the same length closes it (CommonMark).
    private static IEnumerable<(int Start, int End)> CodeSpans(string text)
    {
        int i = 0;
        while (i < text.Length)
        {
            if (text[i] != '`')
            {
                i++;
                continue;
            }

            int length = RunLength(text, i);
            int search = i + length;
            int close = -1;
            while (search < text.Length)
            {
                if (text[search] != '`')
                {
                    search++;
                    continue;
                }

                int closing = RunLength(text, search);
                if (closing == length)
                {
                    close = search;
                    break;
                }

                search += closing;
            }

            if (close < 0)
            {
                i += length;
                continue;
            }

            yield return (i, close + length);
            i = close + length;
        }
    }

    private static int RunLength(string text, int start)
    {
        int end = start;
        while (end < text.Length && text[end] == '`')
            end++;
        return end - start;
    }

    // Keeps the start and end, joined by '…', in at most max code units.
    private static string CutMiddle(string text, int max)
    {
        if (text.Length <= max)
            return text;

        int keep = max - 1;
        int head = (keep + 1) / 2;
        int tailStart = text.Length - (keep - head);
        if (char.IsHighSurrogate(text[head - 1]))
            head--;
        if (char.IsLowSurrogate(text[tailStart]))
            tailStart++;
        return string.Concat(text.AsSpan(0, head), Ellipsis.ToString(), text.AsSpan(tailStart));
    }

    // Keeps the start and a trailing '…', in at most max code units.
    private static string CutEnd(string text, int max)
    {
        if (text.Length <= max)
            return text;

        int cut = max - 1;
        if (char.IsHighSurrogate(text[cut - 1]))
            cut--;
        return text[..cut].TrimEnd() + Ellipsis;
    }
}
