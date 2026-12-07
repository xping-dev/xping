// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Results;
using Xping.Reporters.Comment;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Tests.Comment;

/// <summary>Renders comments and reads them back the way a CommonMark renderer splits code from text.</summary>
internal static class CommentFixtures
{
    // Built from code points so no editor or tool turns them into something else.
    public const char WordJoiner = (char)0x2060;
    public const char Replacement = (char)0xFFFD;

    public static string J { get; } = WordJoiner.ToString();

    public static string R { get; } = Replacement.ToString();

    public static string Footer { get; } =
        $"<sub>Xping 0\\.{J}4\\.{J}0\\+9a8b7c6 · [Feedback]({CommentReport.FeedbackUrl})</sub>\n";

    private static readonly string[] OwnTags =
        ["<!-- xping:check -->", "<sub>", "</sub>", "<br>", "<details>", "</details>", "<summary>", "</summary>"];

    public static string Body(CheckResult result, CiProvider provider = CiProvider.GitHub) =>
        CommentReport.Render(result, provider).Markdown;

    /// <summary>
    /// Splits Markdown into code span contents and the text outside them: backslash escapes are
    /// skipped outside spans, and a backtick run opens a span closed by the next run of the same
    /// length (CommonMark).
    /// </summary>
    public static (List<string> Code, string Plain) Split(string markdown)
    {
        List<string> code = [];
        StringBuilder plain = new();
        int i = 0;
        while (i < markdown.Length)
        {
            char c = markdown[i];
            if (c == '\\' && i + 1 < markdown.Length && IsAsciiPunctuation(markdown[i + 1]))
            {
                plain.Append(c).Append(markdown[i + 1]);
                i += 2;
                continue;
            }

            if (c != '`')
            {
                plain.Append(c);
                i++;
                continue;
            }

            int length = Run(markdown, i);
            int search = i + length;
            int close = -1;
            while (search < markdown.Length)
            {
                if (markdown[search] != '`')
                {
                    search++;
                    continue;
                }

                int run = Run(markdown, search);
                if (run == length)
                {
                    close = search;
                    break;
                }

                search += run;
            }

            if (close < 0)
            {
                plain.Append(markdown, i, length);
                i += length;
                continue;
            }

            code.Add(markdown[(i + length)..close]);
            plain.Append(' ');
            i = close + length;
        }

        return (code, plain.ToString());
    }

    /// <summary>The text outside code spans, without the constant footer and the reporter's own tags.</summary>
    public static string PlainWithoutOwnMarkup(string markdown)
    {
        string body = markdown.EndsWith(Footer, StringComparison.Ordinal) ? markdown[..^Footer.Length] : markdown;
        string plain = Split(body).Plain;
        foreach (string tag in OwnTags)
            plain = plain.Replace(tag, " ", StringComparison.Ordinal);
        return plain;
    }

    public static int Count(string text, string value)
    {
        int count = 0;
        int index = text.IndexOf(value, StringComparison.Ordinal);
        while (index >= 0)
        {
            count++;
            index = text.IndexOf(value, index + value.Length, StringComparison.Ordinal);
        }

        return count;
    }

    private static bool IsAsciiPunctuation(char c) => c < 0x80 && (char.IsPunctuation(c) || char.IsSymbol(c));

    private static int Run(string text, int start)
    {
        int end = start;
        while (end < text.Length && text[end] == '`')
            end++;
        return end - start;
    }
}
