// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xping.Session.Serialization.Internals;

/// <summary>
/// Writes a duration as a non-negative JSON number of milliseconds with up to 4 decimals (tick
/// precision), and reads it back.
/// </summary>
/// <remarks>
/// Not .NET <c>TimeSpan</c> strings: teams query session files from any language. Written from the
/// tick count as text, so no floating-point rounding can change the bytes.
/// </remarks>
internal sealed class MillisecondsConverter : JsonConverter<TimeSpan>
{
    private static readonly decimal MaxMilliseconds = (decimal)TimeSpan.MaxValue.Ticks / TimeSpan.TicksPerMillisecond;

    public override TimeSpan Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.Number || !reader.TryGetDecimal(out decimal milliseconds))
            throw new JsonException("A duration must be a number of milliseconds.");

        if (milliseconds < 0)
            throw new JsonException("A duration cannot be negative.");

        // Checked before multiplying: the product overflows decimal itself for large enough input.
        if (milliseconds > MaxMilliseconds)
            throw new JsonException("The duration is too long.");

        decimal ticks = Math.Round(milliseconds * TimeSpan.TicksPerMillisecond, MidpointRounding.AwayFromZero);
        return ticks > TimeSpan.MaxValue.Ticks
            ? throw new JsonException("The duration is too long.")
            : TimeSpan.FromTicks((long)ticks);
    }

    public override void Write(Utf8JsonWriter writer, TimeSpan value, JsonSerializerOptions options)
    {
        if (value < TimeSpan.Zero)
            throw new JsonException("A duration cannot be negative.");

        long whole = value.Ticks / TimeSpan.TicksPerMillisecond;
        long fraction = value.Ticks % TimeSpan.TicksPerMillisecond;

        string text = fraction == 0
            ? whole.ToString(CultureInfo.InvariantCulture)
            : whole.ToString(CultureInfo.InvariantCulture) + "." + fraction.ToString("D4", CultureInfo.InvariantCulture).TrimEnd('0');

        writer.WriteRawValue(text, skipInputValidation: true);
    }
}
