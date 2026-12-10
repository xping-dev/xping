// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Json;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>A value of a JSON file.</summary>
/// <param name="Kind">The value's first token.</param>
/// <param name="Text">A string's text or a number as written; null for any other value.</param>
/// <param name="Line">The 1-based line it is on; its property's, when it has one.</param>
internal sealed record JsonItem(JsonTokenType Kind, string? Text, int Line)
{
    /// <summary>An object's values by property, the last of a duplicate one; empty for any other value.</summary>
    public Dictionary<string, JsonItem> Properties { get; } = new(StringComparer.Ordinal);

    /// <summary>A list's items; empty for any other value.</summary>
    public List<JsonItem> Items { get; } = [];
}

/// <summary>
/// A JSON file as a tree that keeps lines (Spec 086 §6), which <see cref="JsonDocument"/> doesn't:
/// read with the reader under it, and its depth limit of 64.
/// </summary>
internal static class JsonTree
{
    /// <summary>The root value; null when the text doesn't parse.</summary>
    /// <param name="text">The file's text.</param>
    public static JsonItem? Read(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        byte[] utf8 = Encoding.UTF8.GetBytes(text.TrimStart((char)0xFEFF));
        Utf8JsonReader reader = new(utf8, new JsonReaderOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
        Stack<JsonItem> open = new();
        JsonItem? root = null;
        string property = string.Empty;
        int propertyLine = 0;
        int line = 1;
        int at = 0;
        try
        {
            while (reader.Read())
            {
                int start = (int)reader.TokenStartIndex;
                line += LineBreaks(utf8, at, start);
                at = start;
                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    property = reader.GetString()!;
                    propertyLine = line;
                    continue;
                }

                if (reader.TokenType is JsonTokenType.EndObject or JsonTokenType.EndArray)
                {
                    open.Pop();
                    continue;
                }

                JsonItem? parent = open.Count > 0 ? open.Peek() : null;
                bool inObject = parent?.Kind == JsonTokenType.StartObject;
                string? value = reader.TokenType switch
                {
                    JsonTokenType.String => reader.GetString(),
                    JsonTokenType.Number => Encoding.UTF8.GetString(reader.ValueSpan),
                    _ => null,
                };
                JsonItem item = new(reader.TokenType, value, inObject ? propertyLine : line);
                if (inObject)
                    parent!.Properties[property] = item;
                else
                    parent?.Items.Add(item);
                root ??= item;
                if (item.Kind is JsonTokenType.StartObject or JsonTokenType.StartArray)
                    open.Push(item);
            }
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            // InvalidOperationException: a string whose escapes aren't valid UTF-16.
            return null;
        }

        return root;
    }

    // As SettingsSide splits lines: CRLF, LF, CR.
    private static int LineBreaks(byte[] bytes, int from, int to)
    {
        int count = 0;
        for (int i = from; i < to; i++)
        {
            if (bytes[i] == '\n' || (bytes[i] == '\r' && (i + 1 == bytes.Length || bytes[i + 1] != '\n')))
                count++;
        }

        return count;
    }
}
