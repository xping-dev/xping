// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Xping.Core.Facts;

/// <summary>
/// Reads and writes the JSON form of static facts (Spec 003 §5), in canonical form: fixed property
/// order, no nulls, no empty lists, no <c>false</c>, the §2 ordering. The same facts always give
/// the same bytes.
/// </summary>
public static class FactsJson
{
    /// <summary>The <c>factsVersion</c> this build reads and writes.</summary>
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions Options = CreateOptions();

    /// <summary>Writes the facts in canonical form, with a trailing newline.</summary>
    /// <param name="facts">The facts.</param>
    /// <returns>The JSON.</returns>
    /// <exception cref="ArgumentException">A side that wasn't analyzed has tests.</exception>
    public static string Write(ChangeSetFacts facts)
    {
        ArgumentNullException.ThrowIfNull(facts);
        return JsonSerializer.Serialize(FactsCanonicalForm.Of(facts), Options) + "\n";
    }

    /// <summary>
    /// Reads facts. Nulls and unknown properties are ignored; an unknown value of a closed enum
    /// reads as absent (§5).
    /// </summary>
    /// <param name="json">The JSON.</param>
    /// <returns>The facts.</returns>
    /// <exception cref="JsonException">The JSON is malformed or a required property is missing.</exception>
    /// <exception cref="NotSupportedException">The <c>factsVersion</c> isn't <see cref="CurrentVersion"/>.</exception>
    public static ChangeSetFacts Read(string json)
    {
        ArgumentNullException.ThrowIfNull(json);

        if (JsonNode.Parse(json) is not JsonObject root)
            throw new JsonException("Static facts must be a JSON object.");

        CheckVersion(root);
        FactsUnknownValues.Apply(root);

        ChangeSetFacts facts = root.Deserialize<ChangeSetFacts>(Options)
            ?? throw new JsonException("Static facts must be a JSON object.");

        return facts with
        {
            Files = [.. facts.Files.Select(file => file with
            {
                // The JSON form leaves the file out of a file's own diagnostics; the model keeps it.
                Diagnostics = [.. file.Diagnostics.Select(d => d with { File = file.Path })],
            }),
            ],
        };
    }

    /// <summary>One test in its canonical JSON form (§5), as a node, for comparing two tests (Spec 017 §6.1).</summary>
    internal static JsonNode TestNode(TestFacts test)
    {
        ArgumentNullException.ThrowIfNull(test);
        return JsonSerializer.SerializeToNode(FactsCanonicalForm.Test(test), Options)
            ?? throw new InvalidOperationException("A test always writes as a JSON object.");
    }

    private static void CheckVersion(JsonObject root)
    {
        JsonNode? version = root["factsVersion"];
        if (version is JsonValue value
            && value.GetValueKind() == JsonValueKind.Number
            && value.TryGetValue(out int number)
            && number == CurrentVersion)
        {
            return;
        }

        string found = version is null ? "none" : version.ToJsonString();
        throw new NotSupportedException(
            $"Static facts have factsVersion {found}; this Xping reads factsVersion {CurrentVersion} only. Regenerate the file.");
    }

    private static JsonSerializerOptions CreateOptions()
    {
        JsonSerializerOptions options = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
            WriteIndented = true,
            IndentSize = 2,
            NewLine = "\n",

            // Facts quote source code; escaping <, > and quotes as \uXXXX would make the files unreadable.
            // Characters outside the BMP (emoji) are still escaped as surrogate pairs; §5 accepts that.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
            TypeInfoResolver = new DefaultJsonTypeInfoResolver { Modifiers = { OmitEmpty } },

            // Diagnostic is a positional record: without this a missing code, severity or message
            // would bind to a default instead of being refused like a missing required property.
            RespectRequiredConstructorParameters = true,
        };
        options.Converters.Add(new JsonStringEnumConverter(JsonNamingPolicy.CamelCase, allowIntegerValues: false));
        options.MakeReadOnly();
        return options;
    }

    // An empty list or a false flag is never written: absent reads back as the same value.
    private static void OmitEmpty(JsonTypeInfo type)
    {
        foreach (JsonPropertyInfo property in type.Properties)
        {
            if (property.PropertyType == typeof(bool))
                property.ShouldSerialize = static (_, value) => value is true;
            else if (property.PropertyType != typeof(string) && typeof(IEnumerable).IsAssignableFrom(property.PropertyType))
                property.ShouldSerialize = static (_, value) => HasItems(value);
        }
    }

    // Any IEnumerable, not only ICollection: a list the caller passed as it was (BodyFacts.Tokens
    // isn't rebuilt by the canonical form) may be, say, an ArraySegment, and must still be written.
    private static bool HasItems(object? value) => value switch
    {
        ICollection collection => collection.Count > 0,
        IEnumerable items => items.Cast<object?>().Any(),
        _ => false,
    };
}
