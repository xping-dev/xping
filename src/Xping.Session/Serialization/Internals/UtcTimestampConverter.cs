// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Xping.Session.Serialization.Internals;

/// <summary>
/// Writes timestamps as ISO 8601 UTC with a <c>Z</c> suffix and no trailing zero digits; reads any
/// ISO 8601 timestamp and converts it to UTC.
/// </summary>
/// <remarks>
/// One fixed format so the same session always serializes to the same bytes. A timestamp without an
/// offset is read as UTC, never as the reader's local time.
/// </remarks>
internal sealed class UtcTimestampConverter : JsonConverter<DateTime>
{
    private const string Format = "yyyy-MM-ddTHH:mm:ss.FFFFFFFZ";

    public override DateTime Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        string? text = reader.TokenType == JsonTokenType.String ? reader.GetString() : null;

        return DateTime.TryParse(
            text,
            CultureInfo.InvariantCulture,
            DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal,
            out DateTime value) && text!.IndexOf('T') > 0
            ? DateTime.SpecifyKind(value, DateTimeKind.Utc)
            : throw new JsonException($"'{text}' is not an ISO 8601 timestamp.");
    }

    public override void Write(Utf8JsonWriter writer, DateTime value, JsonSerializerOptions options)
    {
        DateTime utc = value.Kind == DateTimeKind.Local ? value.ToUniversalTime() : value;
        writer.WriteStringValue(utc.ToString(Format, CultureInfo.InvariantCulture));
    }
}
