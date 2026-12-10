// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A node of a pipeline file (Spec 086 §5.1).</summary>
/// <param name="line">The 1-based line it starts on.</param>
/// <param name="tag">Its explicit tag (<c>!reference</c>), never resolved; null without one.</param>
/// <param name="height">Levels of mappings and sequences in it: 1 for an empty one, 0 for a scalar.</param>
internal abstract class YamlNode(int line, string? tag, int height)
{
    /// <summary>The 1-based line it starts on.</summary>
    public int Line { get; } = line;

    /// <summary>Its explicit tag, never resolved; null without one.</summary>
    public string? Tag { get; } = tag;

    /// <summary>GitLab's <c>!reference</c>: the value is elsewhere, so it reads as unknown.</summary>
    public bool IsReference => string.Equals(Tag, "!reference", StringComparison.Ordinal);

    /// <summary>Nodes in it, itself included, with every alias expanded.</summary>
    public long Size { get; protected set; } = 1;

    /// <summary>Levels of mappings and sequences in it, itself included; 0 for a scalar.</summary>
    public int Height { get; protected set; } = height;

    /// <summary>The text of a scalar; null for any other node.</summary>
    public string? Scalar => (this as YamlScalar)?.Text;

    /// <summary>
    /// The node as one short line of flow YAML, for messages. Stops soon after 200 characters: an
    /// expanded alias can make a small file's value huge.
    /// </summary>
    public string Render()
    {
        StringBuilder text = new();
        Render(this, text);
        return text.ToString();
    }

    // Recursive, but never deeper than PipelineYaml.MaxDepth.
    private static void Render(YamlNode node, StringBuilder text)
    {
        const int Enough = 200;
        if (text.Length > Enough)
            return;

        if (node.Tag is { } tag)
            text.Append(tag).Append(' ');
        bool first = true;
        switch (node)
        {
            case YamlMapping mapping:
                text.Append('{');
                foreach (YamlEntry entry in mapping.Entries.TakeWhile(_ => text.Length <= Enough))
                {
                    text.Append(first ? " " : ", ").Append(entry.Key).Append(": ");
                    Render(entry.Value, text);
                    first = false;
                }

                text.Append(" }");
                break;
            case YamlSequence sequence:
                text.Append('[');
                foreach (YamlNode item in sequence.Items.TakeWhile(_ => text.Length <= Enough))
                {
                    if (!first)
                        text.Append(", ");
                    Render(item, text);
                    first = false;
                }

                text.Append(']');
                break;
            default:
                text.Append(node.Scalar);
                break;
        }
    }
}

/// <summary>One key of a mapping.</summary>
/// <param name="Key">The key's text.</param>
/// <param name="Line">The 1-based line of the key.</param>
/// <param name="Value">The value.</param>
internal sealed record YamlEntry(string Key, int Line, YamlNode Value);

/// <summary>A mapping: its keys in order, the last value of a duplicate key.</summary>
internal sealed class YamlMapping(int line, string? tag) : YamlNode(line, tag, height: 1)
{
    private readonly List<YamlEntry> _entries = [];
    private readonly Dictionary<string, int> _index = new(StringComparer.Ordinal);

    /// <summary>The keys in order.</summary>
    public IReadOnlyList<YamlEntry> Entries => _entries;

    /// <summary>The value of a key; null when it has none.</summary>
    public YamlNode? this[string key] => Entry(key)?.Value;

    /// <summary>The entry of a key; null when it has none.</summary>
    public YamlEntry? Entry(string key) => _index.TryGetValue(key, out int at) ? _entries[at] : null;

    /// <summary>The text of a key's scalar value; null for anything else.</summary>
    public string? Text(string key) => this[key]?.Scalar;

    internal void Set(YamlEntry entry)
    {
        Size += 1 + entry.Value.Size;
        Height = Math.Max(Height, entry.Value.Height + 1);
        if (_index.TryAdd(entry.Key, _entries.Count))
            _entries.Add(entry);
        else
            _entries[_index[entry.Key]] = entry;
    }

    // YAML 1.1 merge: explicit keys win, and among merged mappings the first wins.
    internal void Merge(YamlNode source)
    {
        IEnumerable<YamlNode> sources = source is YamlSequence sequence ? sequence.Items : [source];
        foreach (YamlMapping mapping in sources.OfType<YamlMapping>())
        {
            foreach (YamlEntry entry in mapping.Entries)
            {
                if (_index.TryAdd(entry.Key, _entries.Count))
                    _entries.Add(entry);
            }
        }

        Size += source.Size;
        Height = Math.Max(Height, source.Height);
    }
}

/// <summary>A sequence.</summary>
internal sealed class YamlSequence(int line, string? tag) : YamlNode(line, tag, height: 1)
{
    private readonly List<YamlNode> _items = [];

    /// <summary>The items in order.</summary>
    public IReadOnlyList<YamlNode> Items => _items;

    internal void Add(YamlNode item)
    {
        _items.Add(item);
        Size += item.Size;
        Height = Math.Max(Height, item.Height + 1);
    }
}

/// <summary>A scalar: its text, whatever type a YAML schema would give it.</summary>
internal sealed class YamlScalar : YamlNode
{
    private readonly IReadOnlyList<string> _source;
    private readonly ScalarStyle _style;
    private readonly int _column;
    private readonly int _endLine;
    private List<(int Offset, int Line)>? _map;

    internal YamlScalar(Scalar scalar, string? tag, IReadOnlyList<string> source)
        : base(PipelineYaml.ToInt(scalar.Start.Line), tag, height: 0)
    {
        Text = scalar.Value;
        _source = source;
        _style = scalar.Style;
        _column = PipelineYaml.ToInt(scalar.Start.Column);
        _endLine = PipelineYaml.ToInt(scalar.End.Line);
    }

    /// <summary>Its text.</summary>
    public string Text { get; }

    /// <summary>Whether a <c>&lt;&lt;</c> here is a merge key.</summary>
    public bool IsPlain => _style == ScalarStyle.Plain;

    /// <summary>The file line a character of <see cref="Text"/> is on.</summary>
    /// <param name="offset">An offset into <see cref="Text"/>.</param>
    /// <returns>The 1-based line.</returns>
    public int LineAt(int offset)
    {
        _map ??= _style == ScalarStyle.Literal ? LiteralMap() : Map();
        return _map.Count == 0 ? Line : _map[Floor(_map, offset)].Line;
    }

    /// <summary>The last entry that starts at or before an offset; the first when none does.</summary>
    /// <param name="map">The entries, by start.</param>
    /// <param name="offset">The offset.</param>
    /// <returns>The entry's index.</returns>
    internal static int Floor(List<(int Start, int Value)> map, int offset)
    {
        int at = map.BinarySearch((offset, 0), Comparer<(int Start, int Value)>.Create((a, b) => a.Start.CompareTo(b.Start)));
        return Math.Max(0, at >= 0 ? at : ~at - 1);
    }

    // A literal block keeps every line.
    private List<(int Offset, int Line)> LiteralMap()
    {
        List<(int Offset, int Line)> map = [(0, Line + 1)];
        for (int at = Text.IndexOf('\n', StringComparison.Ordinal); at >= 0; at = Text.IndexOf('\n', at + 1))
            map.Add((at + 1, map[^1].Line + 1));
        return map;
    }

    // Folding and quoting change the text, so the lines are found again: each source line's content
    // is in the text, in order. A line with escapes isn't found and counts with the one before it.
    private List<(int Offset, int Line)> Map()
    {
        List<(int Offset, int Line)> map = [];
        int from = 0;
        for (int line = Line; line <= Math.Min(_endLine, _source.Count); line++)
        {
            bool first = line == Line;
            if (first && _style == ScalarStyle.Folded)
                continue;

            string raw = _source[line - 1];
            string content = (first ? raw[Math.Clamp(_column - 1, 0, raw.Length)..] : raw).Trim();
            if (_style is ScalarStyle.SingleQuoted or ScalarStyle.DoubleQuoted)
                content = content.Trim('\'', '"').Trim();
            if (content.Length == 0)
                continue;

            int at = Text.IndexOf(content, from, StringComparison.Ordinal);
            if (at < 0)
                continue;
            map.Add((at, line));
            from = at + content.Length;
        }

        return map;
    }
}

/// <summary>
/// A pipeline file as a tree (Spec 086 §5.1). Not Spec 005's <c>YamlReader</c>, which refuses the
/// anchors, aliases and tags pipelines use.
/// </summary>
internal sealed class PipelineYaml
{
    /// <summary>The deepest nesting read, aliases expanded.</summary>
    internal const int MaxDepth = 64;

    /// <summary>The most nodes read, aliases expanded.</summary>
    internal const int MaxNodes = 100_000;

    // What YamlDotNet counts as the end of a line, so its line numbers index Lines.
    private static readonly string[] LineBreaks =
        ["\r\n", "\n", "\r", ((char)0x85).ToString(), ((char)0x2028).ToString(), ((char)0x2029).ToString()];

    private PipelineYaml(YamlNode? root, IReadOnlyList<string> lines, bool unreadable, int? errorLine)
    {
        Root = root as YamlMapping;
        Lines = lines;
        IsUnreadable = unreadable;
        ErrorLine = errorLine;
    }

    /// <summary>The root mapping; null for an unreadable file, an empty one or one with another root.</summary>
    public YamlMapping? Root { get; }

    /// <summary>The file's lines as written.</summary>
    public IReadOnlyList<string> Lines { get; }

    /// <summary>It doesn't parse, or is over a limit.</summary>
    public bool IsUnreadable { get; }

    /// <summary>The line of the error that made it unreadable, when it is a line of the file.</summary>
    public int? ErrorLine { get; }

    /// <summary>Reads a file. Never throws.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="skipSpecHeader">
    /// A GitLab file: when the first document holds only <c>spec</c>, the second one is read.
    /// </param>
    /// <returns>The file.</returns>
    public static PipelineYaml Read(string text, bool skipSpecHeader = false)
    {
        ArgumentNullException.ThrowIfNull(text);
        string source = text.Length > 0 && text[0] == (char)0xFEFF ? text[1..] : text;
        string[] lines = source.Split(LineBreaks, StringSplitOptions.None);
        Builder builder = new(lines);
        try
        {
            Parser parser = new(new StringReader(source));
            while (parser.MoveNext())
            {
                ParsingEvent current = parser.Current!;
                if (!builder.Add(current))
                    return Unreadable(lines, current.Start.Line);
                if (current is not DocumentEnd)
                    continue;
                if (!skipSpecHeader || builder.Root is not YamlMapping { Entries: [{ Key: "spec" }] })
                    break;

                // Once: a second header would be the document that is read.
                skipSpecHeader = false;
                builder = new Builder(lines);
            }
        }
        catch (YamlException exception)
        {
            return Unreadable(lines, exception.Start.Line);
        }
        catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or FormatException or OverflowException)
        {
            // The parser's own mistakes on malformed input. Letting one out would drop every XP010
            // finding of the run, which is what a file written to do it would want.
            return Unreadable(lines, 0);
        }

        return new PipelineYaml(builder.Root, lines, unreadable: false, errorLine: null);
    }

    internal static int ToInt(long value) => (int)Math.Min(value, int.MaxValue);

    private static PipelineYaml Unreadable(string[] lines, long line) =>
        new(null, lines, unreadable: true, line >= 1 && line <= lines.Length ? (int)line : null);

    private sealed class Frame(YamlNode node, string? anchor)
    {
        public YamlNode Node { get; } = node;

        public string? Anchor { get; } = anchor;

        public bool ExpectKey { get; set; } = true;

        public string? Key { get; set; }

        public bool IsMergeKey { get; set; }

        public int KeyLine { get; set; }

        public YamlNode? Merged { get; set; }
    }

    // One document, with an explicit stack: a PR-written file of 200,000 "[" must not overflow ours.
    private sealed class Builder(IReadOnlyList<string> lines)
    {
        private readonly List<Frame> _stack = [];
        private readonly Dictionary<string, YamlNode> _anchors = new(StringComparer.Ordinal);
        private long _nodes;

        public YamlNode? Root { get; private set; }

        /// <summary>Takes one event; false when a limit is passed or an alias names nothing.</summary>
        public bool Add(ParsingEvent current)
        {
            switch (current)
            {
                case AnchorAlias alias:
                    // An alias inside its own node isn't registered yet, so a cycle ends here too.
                    if (!_anchors.TryGetValue(alias.Value.Value, out YamlNode? target)
                        || _stack.Count + target.Height > MaxDepth)
                    {
                        return false;
                    }

                    _nodes += target.Size;
                    Deliver(target, ToInt(alias.Start.Line));
                    break;
                case Scalar scalar:
                    _nodes++;
                    YamlScalar node = new(scalar, Tag(scalar), lines);
                    Register(Anchor(scalar), node);
                    Deliver(node, node.Line);
                    break;
                case MappingStart or SequenceStart:
                    _nodes++;
                    if (_stack.Count >= MaxDepth)
                        return false;
                    Open((NodeEvent)current);
                    break;
                case MappingEnd or SequenceEnd:
                    Close();
                    break;
                default:
                    break;
            }

            return _nodes <= MaxNodes;
        }

        private static string? Tag(NodeEvent node) => node.Tag.IsEmpty ? null : node.Tag.Value;

        private static string? Anchor(NodeEvent node) => node.Anchor.IsEmpty ? null : node.Anchor.Value;

        private void Register(string? anchor, YamlNode node)
        {
            if (anchor is not null)
                _anchors[anchor] = node;
        }

        private void Open(NodeEvent start)
        {
            int line = ToInt(start.Start.Line);
            YamlNode node = start is MappingStart ? new YamlMapping(line, Tag(start)) : new YamlSequence(line, Tag(start));
            _stack.Add(new Frame(node, Anchor(start)));
        }

        private void Close()
        {
            Frame frame = _stack[^1];
            _stack.RemoveAt(_stack.Count - 1);
            if (frame.Merged is { } merged)
                ((YamlMapping)frame.Node).Merge(merged);
            Register(frame.Anchor, frame.Node);
            Deliver(frame.Node, frame.Node.Line);
        }

        private void Deliver(YamlNode node, int line)
        {
            if (_stack.Count == 0)
            {
                Root = node;
                return;
            }

            Frame top = _stack[^1];
            if (top.Node is YamlSequence sequence)
            {
                sequence.Add(node);
                return;
            }

            if (top.ExpectKey)
            {
                // A mapping or a list as a key names nothing a pipeline has: its value is dropped.
                top.Key = node.Scalar;
                top.IsMergeKey = node is YamlScalar { IsPlain: true, Text: "<<" };
                top.KeyLine = line;
                top.ExpectKey = false;
                return;
            }

            top.ExpectKey = true;
            if (top.IsMergeKey)
                top.Merged = node;
            else if (top.Key is { } key)
                ((YamlMapping)top.Node).Set(new YamlEntry(key, top.KeyLine, node));
        }
    }
}
