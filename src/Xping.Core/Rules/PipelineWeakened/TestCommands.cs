// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.RegularExpressions;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A command that runs tests (Spec 086 §5.3).</summary>
/// <param name="Runner">The runner's name in §5.3's table.</param>
/// <param name="Text">The command from the runner's first word, collapsed.</param>
/// <param name="Arguments">The words after the ones that name the runner, quotes removed.</param>
/// <param name="Line">The file line the command starts on.</param>
internal sealed record TestCommand(string Runner, string Text, IReadOnlyList<string> Arguments, int Line);

/// <summary>What joins a segment to the one before it on its line.</summary>
internal enum SegmentOperator
{
    /// <summary>The line's first segment.</summary>
    None,

    /// <summary><c>&amp;&amp;</c>.</summary>
    And,

    /// <summary><c>||</c>.</summary>
    Or,

    /// <summary><c>;</c>.</summary>
    Then,

    /// <summary><c>|</c>.</summary>
    Pipe,
}

/// <summary>One command of a logical line.</summary>
/// <param name="Operator">What joins it to the segment before it.</param>
/// <param name="OperatorLine">The file line of that operator.</param>
/// <param name="Text">The segment, collapsed.</param>
/// <param name="Words">Its words, quotes removed.</param>
/// <param name="Line">The file line it starts on.</param>
/// <param name="Test">The test command it is; null for any other.</param>
internal sealed record ScriptSegment(
    SegmentOperator Operator, int OperatorLine, string Text, IReadOnlyList<string> Words, int Line, TestCommand? Test);

/// <summary>A script line, continuation lines joined.</summary>
/// <param name="Text">The line, collapsed.</param>
/// <param name="Segments">Its segments, in order.</param>
internal sealed record LogicalLine(string Text, IReadOnlyList<ScriptSegment> Segments);

/// <summary>Reads a step's script and finds its test commands (Spec 086 §5.3).</summary>
internal static partial class TestCommands
{
    // §5.3's table: every way a runner's command starts.
    private static readonly (string Runner, string[] Start)[] Starts =
    [
        ("dotnet", ["dotnet", "test"]),
        ("dotnet", ["dotnet", "vstest"]),
        ("dotnet", ["dotnet.exe", "test"]),
        ("dotnet", ["dotnet.exe", "vstest"]),
        ("vstest", ["vstest.console"]),
        ("vstest", ["vstest.console.exe"]),
        ("pytest", ["pytest"]),
        ("pytest", ["py.test"]),
        ("pytest", ["python", "-m", "pytest"]),
        ("pytest", ["python3", "-m", "pytest"]),
        ("node", ["npm", "test"]),
        ("node", ["npm", "t"]),
        ("node", ["npm", "run", "test"]),
        ("node", ["yarn", "test"]),
        ("node", ["yarn", "run", "test"]),
        ("node", ["pnpm", "test"]),
        ("node", ["pnpm", "run", "test"]),
        ("node", ["jest"]),
        ("node", ["vitest"]),
        ("maven", ["mvn"]),
        ("maven", ["mvnw"]),
        ("gradle", ["gradle"]),
        ("gradle", ["gradlew"]),
        ("go", ["go", "test"]),
        ("xping", ["xping", "check"]),
        ("xping", ["xping.exe", "check"]),
    ];

    // The goals and tasks of which one has to be there.
    private static readonly Dictionary<string, string[]> Goals = new(StringComparer.Ordinal)
    {
        ["maven"] = ["test", "verify", "package", "install", "deploy"],
        ["gradle"] = ["test", "check", "build"],
    };

    private static readonly string[] Prefixes = ["time", "sudo", "env", "exec", "npx"];

    /// <summary>Splits a script into its logical lines.</summary>
    /// <param name="script">The script.</param>
    /// <returns>The lines, comment lines left out.</returns>
    public static IReadOnlyList<LogicalLine> Read(YamlScalar script)
    {
        ArgumentNullException.ThrowIfNull(script);
        List<LogicalLine> result = [];
        JoinedLine joined = new(script);
        int start = 0;
        string text = script.Text;
        while (start < text.Length)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0)
                end = text.Length;
            string line = text[start..end].TrimEnd('\r');
            if (!line.TrimStart().StartsWith('#'))
            {
                bool continues = Continues(line);
                joined.Append(continues ? line[..^1] : line, start);
                if (!continues)
                    joined.Flush(result);
            }

            start = end + 1;
        }

        joined.Flush(result);
        return result;
    }

    /// <summary>The test command a list of words is.</summary>
    /// <param name="words">The words, quotes removed.</param>
    /// <param name="runner">The runner.</param>
    /// <param name="first">The index of the runner's first word.</param>
    /// <param name="count">How many words name the runner.</param>
    /// <returns>False when it isn't a test command.</returns>
    public static bool TryMatch(IReadOnlyList<string> words, out string runner, out int first, out int count)
    {
        ArgumentNullException.ThrowIfNull(words);
        runner = string.Empty;
        count = 0;
        first = SkipPrefixes(words, 0);

        // `xping capture [options] -- <command>` runs the command and keeps its exit code.
        while (first + 1 < words.Count
            && ProgramName(words[first]) is "xping" or "xping.exe"
            && string.Equals(words[first + 1], "capture", StringComparison.Ordinal))
        {
            int separator = first + 2;
            while (separator < words.Count && !string.Equals(words[separator], "--", StringComparison.Ordinal))
                separator++;
            first = SkipPrefixes(words, separator + 1);
        }

        foreach ((string name, string[] start) in Starts)
        {
            if (!StartsWith(words, first, start))
                continue;
            if (Goals.TryGetValue(name, out string[]? goals) && !HasGoal(words, first + start.Length, goals))
                continue;
            runner = name;
            count = start.Length;
            return true;
        }

        return false;
    }

    /// <summary>Runs of whitespace as one space, trimmed (§2).</summary>
    /// <param name="text">The text.</param>
    /// <returns>The collapsed text.</returns>
    public static string Collapse(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Join(' ', text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
    }

    /// <summary>The words of a text that isn't a shell line: no operators.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The words, quotes removed.</returns>
    public static IReadOnlyList<string> WordsOf(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. Split(text, operators: false).SelectMany(s => s.Words).Select(w => w.Text)];
    }

    private static bool Continues(string line) =>
        line.Length >= 2 && line[^1] is '\\' or '`' or '^' && char.IsWhiteSpace(line[^2]);

    private static int SkipPrefixes(IReadOnlyList<string> words, int from)
    {
        while (from < words.Count && (Assignment().IsMatch(words[from]) || Prefixes.Contains(ProgramName(words[from]), StringComparer.Ordinal)))
            from++;
        return from;
    }

    private static string ProgramName(string word) =>
        word[(word.LastIndexOfAny(['/', '\\']) + 1)..];

    private static bool StartsWith(IReadOnlyList<string> words, int from, string[] start)
    {
        if (from + start.Length > words.Count || !string.Equals(ProgramName(words[from]), start[0], StringComparison.OrdinalIgnoreCase))
            return false;
        for (int i = 1; i < start.Length; i++)
        {
            if (!string.Equals(words[from + i], start[i], StringComparison.Ordinal))
                return false;
        }

        return true;
    }

    private static bool HasGoal(IReadOnlyList<string> words, int from, string[] goals)
    {
        for (int i = from; i < words.Count; i++)
        {
            // `gradle assemble -x test` names the task to leave it out.
            if (words[i] is "-x" or "--exclude-task")
                i++;
            else if (goals.Contains(words[i], StringComparer.Ordinal))
                return true;
        }

        return false;
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*=")]
    private static partial Regex Assignment();

    // Splits at unquoted operators, and into words at unquoted whitespace. `${{ ... }}` groups too:
    // an expression's `||` is the provider's, not the shell's. With operators, a `#` that starts a
    // word is a comment: the last segment ends there.
    private static List<RawSegment> Split(string text, bool operators, int from = 0)
    {
        List<RawSegment> segments = [];
        RawSegment current = new(SegmentOperator.None, from, from, from, []);
        StringBuilder word = new();
        int wordStart = -1;
        char quote = '\0';
        int at = from;
        int end = text.Length;

        void EndWord()
        {
            if (wordStart >= 0)
                current.Words.Add(new RawWord(word.ToString(), wordStart));
            word.Clear();
            wordStart = -1;
        }

        while (at < text.Length)
        {
            char c = text[at];
            if (quote != '\0')
            {
                if (c == quote)
                {
                    quote = '\0';
                }
                else if (quote == '"' && c == '\\' && at + 1 < text.Length && text[at + 1] == '\\')
                {
                    // An escaped backslash, as outside quotes: the quote after it still closes
                    // (`"C:\\out\\"`). Both stay, as a Windows path has them.
                    word.Append(@"\\");
                    at++;
                }
                else if (quote == '"' && c == '\\' && at + 1 < text.Length && text[at + 1] == '"')
                {
                    word.Append('"');
                    at++;
                }
                else
                {
                    word.Append(c);
                }

                at++;
                continue;
            }

            // `\"` is a quote character, not an opening quote (`/p:Threshold=\"80,70\"`). An escaped
            // backslash leaves the quote after it alone; both stay, as a Windows path has them.
            if (c == '\\' && at + 1 < text.Length && text[at + 1] is '"' or '\\')
            {
                if (wordStart < 0)
                    wordStart = at;
                word.Append(text[at + 1] == '"' ? "\"" : @"\\");
                at += 2;
                continue;
            }

            if (c is '"' or '\'')
            {
                quote = c;
                if (wordStart < 0)
                    wordStart = at;
                at++;
                continue;
            }

            if (string.CompareOrdinal(text, at, "${{", 0, 3) == 0)
            {
                int close = text.IndexOf("}}", at, StringComparison.Ordinal);
                if (close >= 0)
                {
                    if (wordStart < 0)
                        wordStart = at;
                    word.Append(text, at, close + 2 - at);
                    at = close + 2;
                    continue;
                }
            }

            (SegmentOperator found, int length) = operators ? OperatorAt(text, at) : default;
            if (found != SegmentOperator.None)
            {
                EndWord();
                segments.Add(current with { End = at });
                current = new RawSegment(found, at, at + length, at + length, []);
                at += length;
                continue;
            }

            if (operators && c == '#' && wordStart < 0)
            {
                end = at;
                break;
            }

            if (char.IsWhiteSpace(c))
            {
                EndWord();
            }
            else
            {
                if (wordStart < 0)
                    wordStart = at;
                word.Append(c);
            }

            at++;
        }

        EndWord();
        segments.Add(current with { End = end });
        return segments;
    }

    private static (SegmentOperator Operator, int Length) OperatorAt(string text, int at)
    {
        char next = at + 1 < text.Length ? text[at + 1] : '\0';
        return (text[at], next) switch
        {
            ('&', '&') => (SegmentOperator.And, 2),
            ('|', '|') => (SegmentOperator.Or, 2),
            ('|', _) => (SegmentOperator.Pipe, 1),
            (';', _) => (SegmentOperator.Then, 1),
            _ => (SegmentOperator.None, 0),
        };
    }

    private sealed record RawWord(string Text, int Start);

    private sealed record RawSegment(SegmentOperator Operator, int OperatorAt, int Start, int End, List<RawWord> Words);

    // A logical line under construction: where each joined part came from in the script.
    private sealed class JoinedLine(YamlScalar script)
    {
        private readonly StringBuilder _text = new();
        private readonly List<(int At, int Offset)> _parts = [];

        public void Append(string text, int offset)
        {
            _parts.Add((_text.Length, offset));
            _text.Append(text);
        }

        public void Flush(List<LogicalLine> lines)
        {
            string text = _text.ToString();
            int start = 0;
            while (start < text.Length)
            {
                List<RawSegment> segments = Split(text, operators: true, start);
                int end = segments[^1].End;
                string line = text[start..end];
                if (!string.IsNullOrWhiteSpace(line))
                    lines.Add(new LogicalLine(Collapse(line), [.. segments.Select(s => Segment(text, s))]));

                // A ` \` that ends a comment joins nothing: the part after it is a line of its own.
                int next = end < text.Length ? YamlScalar.Floor(_parts, end) + 1 : _parts.Count;
                start = next < _parts.Count ? _parts[next].At : text.Length;
            }

            _text.Clear();
            _parts.Clear();
        }

        private ScriptSegment Segment(string text, RawSegment raw)
        {
            string[] words = [.. raw.Words.Select(w => w.Text)];
            TestCommand? test = null;
            if (TryMatch(words, out string runner, out int first, out int count))
            {
                int start = raw.Words[first].Start;
                test = new TestCommand(runner, Collapse(text[start..raw.End]), words[(first + count)..], LineAt(start));
            }

            int at = raw.Words.Count > 0 ? raw.Words[0].Start : raw.Start;
            return new ScriptSegment(raw.Operator, LineAt(raw.OperatorAt), Collapse(text[raw.Start..raw.End]), words, LineAt(at), test);
        }

        private int LineAt(int at)
        {
            (int partAt, int offset) = _parts[YamlScalar.Floor(_parts, at)];
            return script.LineAt(offset + at - partAt);
        }
    }
}
