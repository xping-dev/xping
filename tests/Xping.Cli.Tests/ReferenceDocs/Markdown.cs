// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;

namespace Xping.Cli.Tests.ReferenceDocs;

/// <summary>Text helpers shared by the page renderers (Spec 046 §7.3).</summary>
internal static class Markdown
{
    /// <summary>
    /// Plain text (a description, a title, a summary) made literal in Markdown: <c>\ ` * _ [ ] &lt; &gt; |</c>
    /// get a backslash, <c>&amp;</c> becomes <c>&amp;amp;</c>, and a leading <c>#</c> or <c>-</c> is escaped.
    /// </summary>
    public static string Escape(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var builder = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            switch (c)
            {
                case '&':
                    builder.Append("&amp;");
                    break;
                case '\\' or '`' or '*' or '_' or '[' or ']' or '<' or '>' or '|':
                    builder.Append('\\').Append(c);
                    break;
                default:
                    builder.Append(c);
                    break;
            }
        }

        if (builder.Length > 0 && builder[0] is '#' or '-')
            builder.Insert(0, '\\');
        return builder.ToString();
    }

    /// <summary>A code span; longer backtick fences when the text holds a backtick.</summary>
    public static string Code(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (!text.Contains('`', StringComparison.Ordinal))
            return "`" + text + "`";

        string fence = new('`', LongestRun(text, '`') + 1);
        return fence + " " + text + " " + fence;
    }

    /// <summary>A code span for a table cell, where a bare <c>|</c> would end the cell (GFM).</summary>
    public static string CodeCell(string text) => Code(text).Replace("|", "\\|", StringComparison.Ordinal);

    /// <summary>A GitHub-style table: header, separator, rows. Cells are written as given.</summary>
    public static string Table(IReadOnlyList<string> header, IEnumerable<IReadOnlyList<string>> rows)
    {
        ArgumentNullException.ThrowIfNull(header);
        ArgumentNullException.ThrowIfNull(rows);
        var builder = new StringBuilder();
        Row(builder, header);
        builder.Append('|').Append(string.Concat(header.Select(_ => "---|"))).Append('\n');
        foreach (IReadOnlyList<string> row in rows)
        {
            if (row.Count != header.Count)
                throw new ArgumentException($"A row has {row.Count} cells, the header {header.Count}.", nameof(rows));
            Row(builder, row);
        }

        return builder.ToString().TrimEnd('\n');
    }

    /// <summary>A heading's anchor as GitHub and docfx make it: lowercase, spaces to hyphens, punctuation dropped.</summary>
    public static string Anchor(string heading)
    {
        ArgumentNullException.ThrowIfNull(heading);
        var builder = new StringBuilder(heading.Length);
        foreach (char c in heading)
        {
            if (char.IsLetterOrDigit(c) || c is '-' or '_')
                builder.Append(char.ToLowerInvariant(c));
            else if (c == ' ')
                builder.Append('-');
        }

        return builder.ToString();
    }

    /// <summary>The lines of <paramref name="markdown"/> outside fenced code blocks.</summary>
    public static IEnumerable<string> LinesOutsideFences(string markdown)
    {
        ArgumentNullException.ThrowIfNull(markdown);
        string? fence = null;
        foreach (string line in markdown.Split('\n'))
        {
            if (fence is null && (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal)))
            {
                fence = line[..(line.TakeWhile(c => c == line[0]).Count())];
                continue;
            }

            if (fence is not null)
            {
                if (line.TrimEnd().StartsWith(fence, StringComparison.Ordinal) && line.Trim().All(c => c == fence[0]))
                    fence = null;
                continue;
            }

            yield return line;
        }
    }

    /// <summary>A sentence with its final period: System.CommandLine's built-in descriptions have none.</summary>
    public static string Sentence(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        text = text.TrimEnd();
        return text.Length == 0 || text[^1] is '.' or '!' or '?' or ':' ? text : text + ".";
    }

    private static void Row(StringBuilder builder, IReadOnlyList<string> cells)
    {
        builder.Append('|');
        foreach (string cell in cells)
            builder.Append(cell.Length == 0 ? " |" : " " + cell + " |");
        builder.Append('\n');
    }

    private static int LongestRun(string text, char c)
    {
        int longest = 0, current = 0;
        foreach (char x in text)
        {
            current = x == c ? current + 1 : 0;
            longest = Math.Max(longest, current);
        }

        return longest;
    }
}
