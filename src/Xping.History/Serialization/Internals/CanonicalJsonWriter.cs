// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using Xping.History.Model;

namespace Xping.History.Serialization.Internals;

/// <summary>
/// A JSON writer for Spec 006 §2's canonical form: no whitespace, except that an array opened with
/// <c>lines: true</c> puts each element on its own line and its closing bracket on the next.
/// </summary>
/// <remarks>
/// Not <see cref="Utf8JsonWriter"/>: it can't put a line break between elements without also
/// indenting everything else.
/// </remarks>
internal sealed class CanonicalJsonWriter
{
    private const string TimestampFormat = "yyyy-MM-dd'T'HH:mm:ss.fff'Z'";

    private readonly StringBuilder _text = new();
    private readonly Stack<Frame> _frames = new();
    private bool _afterName;

    public void BeginObject()
    {
        BeforeValue();
        _text.Append('{');
        _frames.Push(new Frame(lines: false));
    }

    public void EndObject()
    {
        _frames.Pop();
        _text.Append('}');
    }

    public void BeginArray(bool lines = false)
    {
        BeforeValue();
        _text.Append('[');
        _frames.Push(new Frame(lines));
    }

    public void EndArray()
    {
        Frame frame = _frames.Pop();
        if (frame.Lines && frame.Count > 0)
            _text.Append('\n');
        _text.Append(']');
    }

    public void Name(string name)
    {
        BeforeValue();
        AppendString(name);
        _text.Append(':');
        _afterName = true;
    }

    public void String(string value)
    {
        BeforeValue();
        AppendString(value);
    }

    public void Integer(long value)
    {
        BeforeValue();
        _text.Append(value.ToString(CultureInfo.InvariantCulture));
    }

    public void True()
    {
        BeforeValue();
        _text.Append("true");
    }

    public void Null()
    {
        BeforeValue();
        _text.Append("null");
    }

    /// <summary>A measured duration in milliseconds, at <see cref="HistoryDuration"/>'s precision (Spec 006 §2).</summary>
    /// <exception cref="OverflowException">The value is not finite or too large.</exception>
    public void Duration(double milliseconds)
    {
        BeforeValue();

        // Through decimal: double rounding would turn 1.05 into 1.0.
        _text.Append(HistoryDuration.Round((decimal)milliseconds).ToString("0.#", CultureInfo.InvariantCulture));
    }

    /// <summary>A declared timeout budget in milliseconds, rounded half away from zero to 0.01 ms (Spec 006 §2).</summary>
    public void Budget(decimal milliseconds)
    {
        BeforeValue();
        decimal rounded = Math.Round(milliseconds, 2, MidpointRounding.AwayFromZero);
        _text.Append(rounded.ToString("0.##", CultureInfo.InvariantCulture));
    }

    /// <summary>ISO 8601 UTC with milliseconds; finer digits are dropped.</summary>
    public void Timestamp(DateTimeOffset value) =>
        String(value.UtcDateTime.ToString(TimestampFormat, CultureInfo.InvariantCulture));

    public void Property(string name, string? value)
    {
        if (value is null)
            return;
        Name(name);
        String(value);
    }

    public void Property(string name, long? value)
    {
        if (value is null)
            return;
        Name(name);
        Integer(value.Value);
    }

    public void DurationProperty(string name, double? value)
    {
        if (value is null)
            return;
        Name(name);
        Duration(value.Value);
    }

    public void TimestampProperty(string name, DateTimeOffset? value)
    {
        if (value is null)
            return;
        Name(name);
        Timestamp(value.Value);
    }

    /// <summary>The text, ending with a newline.</summary>
    public override string ToString() => _text.ToString() + "\n";

    // The relaxed encoder keeps keys such as fqn:Ns.Class<T>.Method("a") readable for teams that
    // query history; the output is never embedded in HTML.
    private void AppendString(string value)
    {
        _text.Append('"');
        _text.Append(JsonEncodedText.Encode(value, JavaScriptEncoder.UnsafeRelaxedJsonEscaping).Value);
        _text.Append('"');
    }

    private void BeforeValue()
    {
        if (_afterName)
        {
            _afterName = false;
            return;
        }

        if (!_frames.TryPeek(out Frame? frame))
            return;

        if (frame.Count > 0)
            _text.Append(',');
        if (frame.Lines)
            _text.Append('\n');
        frame.Count++;
    }

    private sealed class Frame(bool lines)
    {
        public bool Lines { get; } = lines;

        public int Count { get; set; }
    }
}
