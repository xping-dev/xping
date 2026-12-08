// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;

namespace Xping.Reporters.Json;

/// <summary>
/// The JSON settings and string writing <see cref="CheckResultJson"/> and the SARIF log share
/// (Spec 007 §8, Spec 037 §2): two-space indent, <c>\n</c>, and no <c>##</c> in the bytes.
/// </summary>
internal static class LogSafeJson
{
    /// <summary>The encoder both writers use.</summary>
    public static JavaScriptEncoder Encoder { get; } = JavaScriptEncoder.UnsafeRelaxedJsonEscaping;

    /// <summary>Two-space indent, <c>\n</c> line ends, <see cref="Encoder"/>.</summary>
    public static JsonWriterOptions Options { get; } = new()
    {
        Indented = true,
        IndentCharacter = ' ',
        IndentSize = 2,

        // Not Environment.NewLine: the same result must give the same bytes on every OS.
        NewLine = "\n",
        Encoder = Encoder,
    };

    /// <summary>Writes a property whose value is <paramref name="value"/>.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="name">The property name; never holds <c>##</c>.</param>
    /// <param name="value">The value.</param>
    public static void String(Utf8JsonWriter writer, string name, string value)
    {
        ArgumentNullException.ThrowIfNull(value, name);
        writer.WritePropertyName(name);
        StringValue(writer, value);
    }

    /// <summary>
    /// Writes <paramref name="value"/> as a JSON string with every <c>#</c> in a run of two or more
    /// written as <c>#</c>.
    /// </summary>
    /// <param name="writer">The writer.</param>
    /// <param name="value">The value.</param>
    /// <param name="inArray">Whether the value is an array item (see <see cref="Raw"/>).</param>
    public static void StringValue(Utf8JsonWriter writer, string value, bool inArray = false)
    {
        // An Azure DevOps agent runs any line holding "##vso[" or "##[" as a log command (Spec 036
        // §8). The encoder decides per character and can't do that, so such a string is escaped
        // here and written raw; the value reads back the same.
        if (!value.Contains("##", StringComparison.Ordinal))
        {
            writer.WriteStringValue(value);
            return;
        }

        // The encoder never escapes '#' and no escape sequence contains one, so the runs of '#' in
        // the encoded text are exactly the runs in the value.
        string encoded = JsonEncodedText.Encode(value, Encoder).Value;
        var builder = new StringBuilder(encoded.Length + 16).Append('"');
        for (int i = 0; i < encoded.Length; i++)
        {
            bool inRun = encoded[i] == '#'
                && ((i > 0 && encoded[i - 1] == '#') || (i + 1 < encoded.Length && encoded[i + 1] == '#'));
            if (inRun)
                builder.Append("\\u0023");
            else
                builder.Append(encoded[i]);
        }

        Raw(writer, builder.Append('"').ToString(), inArray);
    }

    /// <summary>Writes a raw JSON value.</summary>
    /// <param name="writer">The writer.</param>
    /// <param name="json">The value's JSON.</param>
    /// <param name="inArray">Whether the value is an array item.</param>
    public static void Raw(Utf8JsonWriter writer, string json, bool inArray)
    {
        // Utf8JsonWriter writes the comma before a raw array item but not the line break and
        // indent it writes before every other item, so they are added here (whitespace before a
        // JSON value is valid, and the writer's validation accepts it).
        if (inArray)
            json = "\n" + new string(' ', writer.CurrentDepth * Options.IndentSize) + json;
        writer.WriteRawValue(json);
    }
}
