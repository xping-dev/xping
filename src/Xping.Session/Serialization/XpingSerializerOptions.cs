// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Xping.Session.Serialization.Internals;

namespace Xping.Session.Serialization;

/// <summary>
/// The JSON settings session files are written and read with (Spec 001 §2).
/// </summary>
/// <remarks>
/// camelCase names and enum values, nothing written for an absent value, property names matched
/// case-insensitively when read, timestamps in UTC with a <c>Z</c>, durations as milliseconds.
/// Read session files through <see cref="SessionDocument"/>, which also checks the version and
/// applies the rules for unknown enum values.
/// </remarks>
public static class XpingSerializerOptions
{
    /// <summary>Gets the options for session files: compact.</summary>
    public static JsonSerializerOptions FileOptions { get; } = Create(writeIndented: false);

    /// <summary>Gets the same options, indented, for fixtures and test output.</summary>
    public static JsonSerializerOptions IndentedOptions { get; } = Create(writeIndented: true);

    private static JsonSerializerOptions Create(bool writeIndented)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            WriteIndented = writeIndented,

            // Not Environment.NewLine: the same session must give the same bytes on every OS.
            NewLine = "\n",
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            PropertyNameCaseInsensitive = true,

            // `required` only checks a member is present; this also refuses null in a
            // non-nullable one, so `"executions": null` is a bad file rather than a crash later.
            RespectNullableAnnotations = true,
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.Converters.Add(new UtcTimestampConverter());
        options.Converters.Add(new MillisecondsConverter());
        options.MakeReadOnly(populateMissingResolver: true);

        return options;
    }
}
