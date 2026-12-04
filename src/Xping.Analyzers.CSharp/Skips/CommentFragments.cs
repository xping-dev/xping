// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// Reads commented-out code as members (Spec 015 §10.2): comment runs between members, their text
/// uncommented, parsed one member at a time from the lines that can start one.
/// </summary>
internal static class CommentFragments
{
    // §10.2: a line that can start a member declaration begins with one of these, or with `[`.
    private static readonly string[] StartKeywords =
    [
        "public", "private", "internal", "protected", "static", "async", "abstract", "sealed", "partial", "class", "record", "void",
    ];

    private static readonly HashSet<string> TestAttributeNames = new(
        TestAttributes.Frameworks.SelectMany(f => f.Tests), StringComparer.Ordinal);

    /// <summary>Reads the comment runs of a parsed file.</summary>
    /// <param name="parsed">The file's trees.</param>
    /// <param name="wanted">Whether to parse a run, by the 0-based line it ends on.</param>
    /// <param name="cancellationToken">Cancels the parse.</param>
    /// <returns>The commented-out tests and the lines every kept member owns.</returns>
    public static CommentScan Read(ParsedSource parsed, Func<int, bool> wanted, CancellationToken cancellationToken)
    {
        SourceText text = parsed.First.GetText(cancellationToken);
        string all = text.ToString();
        if (!all.Contains("//", StringComparison.Ordinal) && !all.Contains("/*", StringComparison.Ordinal))
            return CommentScan.Empty;

        List<CommentedTest> tests = [];
        HashSet<int> owned = [];
        int count = text.Lines.Count;
        int i = 0;
        while (i < count)
        {
            cancellationToken.ThrowIfCancellationRequested();
            LineKind kind = Classify(text, i, out int column);
            if (kind == LineKind.Block)
            {
                // A line that starts with `/*` may be text inside a multi-line string: only a real
                // comment is a run, and it ends where the parser ends it.
                int start = text.Lines[i].Start + column;
                if (BlockCommentEnd(parsed, start, cancellationToken) is not { } end)
                {
                    i++;
                    continue;
                }

                int last = text.Lines.GetLineFromPosition(end - 1).LineNumber;
                if (wanted(last))
                    Block(parsed, text, start, tests, owned, cancellationToken);
                i = last + 1;
                continue;
            }

            if (kind != LineKind.Comment)
            {
                i++;
                continue;
            }

            int first = i;
            int lastComment = i;
            for (int j = i + 1; j < count; j++)
            {
                LineKind next = Classify(text, j, out _);
                if (next == LineKind.Comment)
                    lastComment = j;
                else if (next != LineKind.Blank)
                    break;
            }

            if (wanted(lastComment))
                Lines(parsed, text, first, lastComment, tests, owned, cancellationToken);
            i = lastComment + 1;
        }

        return tests.Count == 0 && owned.Count == 0 ? CommentScan.Empty : new CommentScan(tests, owned);
    }

    private enum LineKind
    {
        Blank,
        Comment,
        Doc,
        Block,
        Other,
    }

    // A run of `//` lines, blank lines between them included.
    private static void Lines(
        ParsedSource parsed, SourceText text, int first, int last, List<CommentedTest> tests, HashSet<int> owned, CancellationToken cancellationToken)
    {
        string raw = text.ToString(TextSpan.FromBounds(text.Lines[first].Start, text.Lines[last].End));
        if (!NamesATestAttribute(raw))
            return;

        List<int> commentStarts = [];
        for (int line = first; line <= last; line++)
        {
            if (Classify(text, line, out int column) == LineKind.Comment)
                commentStarts.Add(text.Lines[line].Start + column);
        }

        if (FreeIn(parsed, commentStarts, SyntaxKind.SingleLineCommentTrivia, cancellationToken) is not { } tree)
            return;

        // §10.2 Text: each line loses its first `//`, written as spaces so columns map back as
        // they are; a marker line stays a comment, so it stays in the member's attached block.
        string[] lines = new string[last - first + 1];
        Dictionary<int, int> columns = [];
        for (int line = first; line <= last; line++)
        {
            string content = text.Lines[line].ToString();
            if (Classify(text, line, out int column) != LineKind.Comment)
            {
                lines[line - first] = string.Empty;
                continue;
            }

            columns[line] = column;
            lines[line - first] = IsMarker(content[column..])
                ? content
                : string.Concat(content.AsSpan(0, column), "  ", content.AsSpan(column + 2));
        }

        DeclarationScope scope = DeclarationScope.At(tree, commentStarts[0], cancellationToken);
        Members(lines, first, columns, scope, tests, owned);
    }

    // A `/* … */` comment: a run of its own.
    private static void Block(
        ParsedSource parsed, SourceText text, int start, List<CommentedTest> tests, HashSet<int> owned, CancellationToken cancellationToken)
    {
        if (FreeIn(parsed, [start], SyntaxKind.MultiLineCommentTrivia, cancellationToken) is not { } tree)
            return;

        SyntaxTrivia comment = tree.GetRoot(cancellationToken).FindTrivia(start);
        int end = comment.Span.End;
        if (!NamesATestAttribute(text.ToString(TextSpan.FromBounds(start, end))))
            return;

        // The comment's content in place; its delimiters and whatever shares their lines become spaces.
        int first = text.Lines.GetLineFromPosition(start).LineNumber;
        int last = text.Lines.GetLineFromPosition(end).LineNumber;
        string[] lines = new string[last - first + 1];
        for (int line = first; line <= last; line++)
        {
            TextLine textLine = text.Lines[line];
            char[] chars = new char[textLine.End - textLine.Start];
            for (int p = textLine.Start; p < textLine.End; p++)
                chars[p - textLine.Start] = p >= start + 2 && p < end - 2 ? text[p] : ' ';
            lines[line - first] = new string(chars);
        }

        DeclarationScope scope = DeclarationScope.At(tree, start, cancellationToken);
        Members(lines, first, columns: null, scope, tests, owned);
    }

    // §10.2 Fragments: one member at a time, from each line that can start one.
    private static void Members(
        string[] lines, int firstLine, IReadOnlyDictionary<int, int>? columns, DeclarationScope scope, List<CommentedTest> tests, HashSet<int> owned)
    {
        IReadOnlyList<string> fragmentNamespace = [];
        int s = 0;
        while (s < lines.Length)
        {
            string trimmed = lines[s].Trim();
            if (NamespaceOf(trimmed) is { } segments)
            {
                fragmentNamespace = segments;
                s++;
                continue;
            }

            if (!IsStart(trimmed))
            {
                s++;
                continue;
            }

            string fragment = string.Join('\n', Attempt(lines, s));
            if (CSharpParser.ParseMember(fragment) is not { } member)
            {
                s++;
                continue;
            }

            SourceText fragmentText = SourceText.From(fragment);
            int fromLine = firstLine + s;
            int lastLine = fromLine + fragmentText.Lines.GetLinePosition(member.Span.End).Line;
            for (int line = fromLine; line <= lastLine; line++)
                owned.Add(line);

            DeclarationMap map = new(
                p =>
                {
                    LinePosition position = fragmentText.Lines.GetLinePosition(p);
                    return new LinePosition(fromLine + position.Line, position.Character);
                },
                columns);

            List<(MethodDeclarationSyntax Method, string Name)> found = [];
            scope.WithNamespace(fragmentNamespace).Tests(member, found);
            tests.AddRange(found.Select(f => new CommentedTest(f.Name, f.Method, map)));

            s = lastLine - firstLine + 1;
        }
    }

    // The lines of an attempt from line s. When it starts at a marker, the prose lines between the
    // markers and the member's first line are comments again, so the markers stay attached across
    // them (Spec 012 §6.2) instead of the prose failing the parse.
    private static string[] Attempt(string[] lines, int s)
    {
        string[] attempt = lines[s..];
        if (!lines[s].TrimStart().StartsWith("//", StringComparison.Ordinal))
            return attempt;

        for (int k = 1; k < attempt.Length; k++)
        {
            string trimmed = attempt[k].Trim();
            if (trimmed.Length == 0 || trimmed.StartsWith("//", StringComparison.Ordinal))
                continue;
            if (IsStart(trimmed))
                break;

            attempt[k] = AsComment(attempt[k]);
        }

        return attempt;
    }

    // `//` in the two columns before the text (where a `//` run had it), so columns stay as they are.
    private static string AsComment(string line)
    {
        int column = line.Length - line.TrimStart().Length;
        return column >= 2
            ? string.Concat(line.AsSpan(0, column - 2), "//", line.AsSpan(column))
            : "//" + line;
    }

    // The first tree in which every start is a comment of the kind outside every non-type member
    // and attribute list (§10.2 Where), or null.
    private static SyntaxTree? FreeIn(ParsedSource parsed, IReadOnlyList<int> starts, SyntaxKind kind, CancellationToken cancellationToken)
    {
        SyntaxTree[] trees = parsed.Second is null ? [parsed.First] : [parsed.First, parsed.Second];
        foreach (SyntaxTree tree in trees)
        {
            SyntaxNode root = tree.GetRoot(cancellationToken);
            if (starts.All(p => IsFree(root, p, kind)))
                return tree;
        }

        return null;
    }

    // The end of the block comment that starts at the position in either tree, or null when no
    // tree has one there.
    private static int? BlockCommentEnd(ParsedSource parsed, int start, CancellationToken cancellationToken)
    {
        SyntaxTree[] trees = parsed.Second is null ? [parsed.First] : [parsed.First, parsed.Second];
        foreach (SyntaxTree tree in trees)
        {
            SyntaxTrivia trivia = tree.GetRoot(cancellationToken).FindTrivia(start);
            if (trivia.IsKind(SyntaxKind.MultiLineCommentTrivia) && trivia.SpanStart == start)
                return trivia.Span.End;
        }

        return null;
    }

    private static bool IsFree(SyntaxNode root, int position, SyntaxKind kind)
    {
        SyntaxTrivia trivia = root.FindTrivia(position);
        bool kindMatches = trivia.IsKind(kind)
            || (kind == SyntaxKind.SingleLineCommentTrivia && trivia.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia));
        if (!kindMatches || trivia.SpanStart != position)
            return false;

        for (SyntaxNode? node = trivia.Token.Parent; node is not null; node = node.Parent)
        {
            bool member = node is MemberDeclarationSyntax and not BaseTypeDeclarationSyntax and not BaseNamespaceDeclarationSyntax;
            if ((member || node is AttributeListSyntax) && node.Span.Contains(position))
                return false;
        }

        return true;
    }

    private static LineKind Classify(SourceText text, int line, out int column)
    {
        string content = text.Lines[line].ToString();
        column = 0;
        while (column < content.Length && char.IsWhiteSpace(content[column]))
            column++;
        if (column == content.Length)
            return LineKind.Blank;

        ReadOnlySpan<char> rest = content.AsSpan(column);
        if (rest.StartsWith("///", StringComparison.Ordinal) && (rest.Length == 3 || rest[3] != '/'))
            return LineKind.Doc;
        if (rest.StartsWith("//", StringComparison.Ordinal))
            return LineKind.Comment;
        return rest.StartsWith("/*", StringComparison.Ordinal) ? LineKind.Block : LineKind.Other;
    }

    private static bool IsMarker(string comment) =>
        FingerprintMarkers.ParseComment(comment) is not null || InlineSuppressions.Parse(comment) is not null;

    private static bool IsStart(string trimmed)
    {
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
            return IsMarker(trimmed);
        if (trimmed.StartsWith('['))
            return true;

        foreach (string keyword in StartKeywords)
        {
            if (trimmed.StartsWith(keyword, StringComparison.Ordinal)
                && (trimmed.Length == keyword.Length || !IsNameChar(trimmed[keyword.Length])))
            {
                return true;
            }
        }

        return false;
    }

    // `namespace A.B;` or `namespace A.B {`: the segments, or null when the line isn't one.
    private static List<string>? NamespaceOf(string trimmed)
    {
        const string Keyword = "namespace";
        if (!trimmed.StartsWith(Keyword, StringComparison.Ordinal)
            || trimmed.Length == Keyword.Length
            || !char.IsWhiteSpace(trimmed[Keyword.Length]))
        {
            return null;
        }

        string name = trimmed[Keyword.Length..].TrimEnd('{', ';', ' ', '\t').Trim();
        List<string> segments = [.. name.Split('.').Select(s => s.Trim())];
        return segments.TrueForAll(s => s.Length > 0 && s.All(IsNameChar)) ? segments : null;
    }

    // §10.2 pre-filter: a test attribute name (Spec 012 §4.2) as the last dotted segment of a
    // name after `[` or `,` and optional whitespace. Ordinal, no parse.
    private static bool NamesATestAttribute(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('[' or ','))
                continue;

            int p = i + 1;
            while (p < text.Length && char.IsWhiteSpace(text[p]))
                p++;
            int start = p;
            while (p < text.Length && (IsNameChar(text[p]) || text[p] is '.' or ':'))
                p++;

            string name = text[start..p];
            string last = name[(name.LastIndexOfAny(['.', ':']) + 1)..];
            if (last.Length > "Attribute".Length && last.EndsWith("Attribute", StringComparison.Ordinal))
                last = last[..^"Attribute".Length];
            if (TestAttributeNames.Contains(last))
                return true;
        }

        return false;
    }

    private static bool IsNameChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '@';
}

/// <summary>What <see cref="CommentFragments.Read"/> found in one file.</summary>
/// <param name="Tests">The commented-out tests (Spec 015 §10.2).</param>
/// <param name="OwnedLines">The 0-based lines of every member kept from a comment run, markers included.</param>
internal sealed record CommentScan(IReadOnlyList<CommentedTest> Tests, IReadOnlySet<int> OwnedLines)
{
    /// <summary>No runs, or none that kept a member.</summary>
    public static CommentScan Empty { get; } = new([], new HashSet<int>());
}

/// <summary>A test method read from a comment run (Spec 015 §10.2).</summary>
/// <param name="Name">The declaring name (Spec 012 §5).</param>
/// <param name="Declaration">The method, parsed from the uncommented text.</param>
/// <param name="Map">Maps its positions back to the file.</param>
internal sealed record CommentedTest(string Name, MethodDeclarationSyntax Declaration, DeclarationMap Map);
