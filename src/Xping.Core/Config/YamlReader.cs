// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using YamlDotNet.Core;
using YamlDotNet.Core.Events;

namespace Xping.Core.Config;

/// <summary>The YAML subset of <c>.xping.yml</c> as a JSON tree, with a position for every node (Spec 005 §4).</summary>
internal sealed class YamlTree
{
    /// <summary>The document's root: a mapping for any sensible file, null for a document that is only null.</summary>
    internal JsonNode? Root { get; set; }

    /// <summary>Where each value starts, by JSON pointer. The root is at <c>""</c>.</summary>
    internal Dictionary<string, SourcePosition> Values { get; } = new(StringComparer.Ordinal);

    /// <summary>Where the key of each mapping value is, by the value's JSON pointer.</summary>
    internal Dictionary<string, SourcePosition> Keys { get; } = new(StringComparer.Ordinal);

    /// <summary>Pointers whose value already has an error (an integer out of range); the schema's is dropped.</summary>
    internal HashSet<string> Reported { get; } = new(StringComparer.Ordinal);

    /// <summary>Where a value is; the start of the file when unknown.</summary>
    /// <param name="pointer">The value's pointer.</param>
    /// <returns>The position.</returns>
    internal SourcePosition ValueAt(string pointer) => Values.GetValueOrDefault(pointer, SourcePosition.Start);

    /// <summary>Where a value's key is; the value's position when it has no key.</summary>
    /// <param name="pointer">The value's pointer.</param>
    /// <returns>The position.</returns>
    internal SourcePosition KeyAt(string pointer) => Keys.TryGetValue(pointer, out SourcePosition key) ? key : ValueAt(pointer);
}

/// <summary>
/// Reads the YAML event stream once, without recursion, into a <see cref="YamlTree"/>. YamlDotNet's
/// representation model isn't used: its loader recurses once per nesting level (a PR-written file
/// of 200,000 <c>[</c> would overflow the stack, which .NET can't catch) and throws on the first
/// duplicate key instead of reporting each one.
/// </summary>
internal static partial class YamlReader
{
    /// <summary>The deepest nesting read. v1 needs 6.</summary>
    internal const int MaxDepth = 16;

    /// <summary>Reads <paramref name="text"/>.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="problems">Receives every error found.</param>
    /// <returns>
    /// The tree; null when an anchor, alias, tag, nesting over <see cref="MaxDepth"/>, a second
    /// document or a syntax error was found. Those end parsing before the tree is used.
    /// </returns>
    internal static YamlTree? Read(string text, List<ConfigProblem> problems)
    {
        var builder = new Builder();
        builder.Run(text);
        if (builder.Fatal.Count > 0)
        {
            problems.AddRange(builder.Fatal);
            return null;
        }

        problems.AddRange(builder.Errors);
        return builder.Tree;
    }

    private static SourcePosition At(Mark mark) =>
        new((int)Math.Min(mark.Line, int.MaxValue), (int)Math.Min(mark.Column, int.MaxValue));

    [GeneratedRegex(@"^\(Line: \d+, Col: \d+, Idx: \d+\) - \(Line: \d+, Col: \d+, Idx: \d+\): ")]
    private static partial Regex LocationPrefix();

    private sealed class Frame
    {
        /// <summary>The mapping or sequence being built; null when the node is discarded (a complex key, a duplicate).</summary>
        public JsonNode? Node { get; init; }

        public string? Pointer { get; init; }

        public bool IsMapping { get; init; }

        public bool ExpectKey { get; set; } = true;

        public string? Key { get; set; }

        public SourcePosition KeyPosition { get; set; }
    }

    private sealed class Builder
    {
        private readonly List<Frame> _stack = [];
        private JsonNode? _root;
        private bool _hasRoot;
        private SourcePosition _rootPosition = SourcePosition.Start;

        public List<ConfigProblem> Fatal { get; } = [];

        public List<ConfigProblem> Errors { get; } = [];

        public YamlTree Tree { get; } = new();

        public void Run(string text)
        {
            int documents = 0;
            var parser = new Parser(new StringReader(text));
            try
            {
                while (parser.MoveNext())
                {
                    switch (parser.Current)
                    {
                        case DocumentStart start:
                            if (++documents > 1)
                            {
                                Fatal.Add(new(At(start.Start), "a second YAML document isn't allowed; the file holds one document"));
                                return;
                            }

                            break;
                        case AnchorAlias alias:
                            Fatal.Add(new(At(alias.Start), "aliases ('*name') aren't supported; write the value out"));
                            Deliver(null, At(alias.Start), keyText: null, plain: false);
                            break;
                        case Scalar scalar:
                            CheckNode(scalar);
                            OnScalar(scalar);
                            break;
                        case MappingStart or SequenceStart:
                            CheckNode((NodeEvent)parser.Current);
                            if (_stack.Count >= MaxDepth)
                            {
                                Fatal.Add(new(At(parser.Current.Start), $"nested deeper than {MaxDepth} levels"));
                                return;
                            }

                            Open(parser.Current is MappingStart, At(parser.Current.Start));
                            break;
                        case MappingEnd or SequenceEnd:
                            Close();
                            break;
                    }
                }
            }
            catch (YamlException ex)
            {
                string message = LocationPrefix().Replace(ex.Message, string.Empty);
                Fatal.Add(new(At(ex.Start), "not valid YAML: " + message));
                return;
            }

            // No document at all (an empty or comment-only file) reads as an empty mapping, which then
            // lacks schemaVersion (Spec 005 §4).
            Tree.Root = _hasRoot ? _root : new JsonObject();
            Tree.Values[string.Empty] = _hasRoot ? _rootPosition : SourcePosition.Start;
        }

        private void CheckNode(NodeEvent node)
        {
            if (!node.Anchor.IsEmpty)
                Fatal.Add(new(At(node.Start), "anchors ('&name') aren't supported; write the value out"));
            if (!node.Tag.IsEmpty)
                Fatal.Add(new(At(node.Start), "explicit tags such as '!!str' aren't supported"));
        }

        private void OnScalar(Scalar scalar)
        {
            SourcePosition position = At(scalar.Start);
            bool plain = scalar.Style == ScalarStyle.Plain;
            if (IsKeyPosition())
            {
                Deliver(null, position, scalar.Value, plain);
                return;
            }

            string? pointer = ChildPointer();
            Record(pointer, position);
            Deliver(Convert(scalar.Value, plain, pointer, position), position, keyText: null, plain);
        }

        private JsonValue? Convert(string value, bool plain, string? pointer, SourcePosition position)
        {
            if (!plain)
                return JsonValue.Create(value);
            if (value is "" or "~" or "null")
                return null;

            // YAML 1.1 would read off, yes and 0100 as other types; here only a plain integer where
            // the schema expects one is a number (Spec 005 §4).
            if (pointer is not null && IsIntegerText(value) && ExpectsInteger(pointer))
            {
                if (int.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int number))
                    return JsonValue.Create(number);
                Errors.Add(new(position, ConfigMessages.OutOfRange(pointer, value)));
                Tree.Reported.Add(pointer);
            }

            return JsonValue.Create(value);
        }

        private static bool IsIntegerText(string value)
        {
            int start = value.StartsWith('-') ? 1 : 0;
            return value.Length > start && value.AsSpan(start).IndexOfAnyExceptInRange('0', '9') < 0;
        }

        private static bool ExpectsInteger(string pointer) =>
            ConfigSchema.IsType(ConfigSchema.NodeAt(ConfigPaths.Segments(pointer)), "integer");

        private bool IsKeyPosition() => _stack.Count > 0 && _stack[^1].IsMapping && _stack[^1].ExpectKey;

        private string? ChildPointer()
        {
            if (_stack.Count == 0)
                return string.Empty;
            Frame top = _stack[^1];
            if (top.Pointer is null)
                return null;
            if (top.Node is JsonArray array)
                return ConfigPaths.Child(top.Pointer, array.Count);
            return top.Key is null ? null : ConfigPaths.Child(top.Pointer, top.Key);
        }

        private void Record(string? pointer, SourcePosition position)
        {
            if (pointer is null)
                return;
            Tree.Values[pointer] = position;
            if (_stack.Count > 0 && _stack[^1].IsMapping)
                Tree.Keys[pointer] = _stack[^1].KeyPosition;
        }

        private void Open(bool mapping, SourcePosition position)
        {
            string? pointer;
            if (IsKeyPosition())
            {
                Errors.Add(new(position, "a key must be a plain or quoted string, not a mapping or a list"));
                pointer = null;
            }
            else
            {
                pointer = ChildPointer();
                Record(pointer, position);
            }

            JsonNode? node = pointer is null ? null : mapping ? new JsonObject() : new JsonArray();
            if (_stack.Count == 0)
                _rootPosition = position;
            _stack.Add(new Frame { Node = node, Pointer = pointer, IsMapping = mapping });
        }

        private void Close()
        {
            Frame frame = _stack[^1];
            _stack.RemoveAt(_stack.Count - 1);
            Deliver(frame.Node, SourcePosition.Start, keyText: null, plain: false);
        }

        private void Deliver(JsonNode? value, SourcePosition position, string? keyText, bool plain)
        {
            if (_stack.Count == 0)
            {
                _root = value;
                _hasRoot = true;
                if (value is not JsonObject and not JsonArray)
                    _rootPosition = position;
                return;
            }

            Frame top = _stack[^1];
            if (!top.IsMapping)
            {
                (top.Node as JsonArray)?.Add(value);
                return;
            }

            if (top.ExpectKey)
            {
                top.ExpectKey = false;
                top.Key = null;
                if (keyText is null || top.Node is not JsonObject keys)
                    return;
                if (plain && string.Equals(keyText, "<<", StringComparison.Ordinal))
                {
                    Errors.Add(new(position, "merge keys ('<<') aren't supported; write the keys out"));
                    return;
                }

                if (keys.ContainsKey(keyText))
                {
                    Errors.Add(new(position, $"duplicate key '{keyText}'"));
                    return;
                }

                top.Key = keyText;
                top.KeyPosition = position;
                return;
            }

            top.ExpectKey = true;
            if (top.Node is JsonObject target && top.Key is not null)
                target[top.Key] = value;
        }
    }
}
