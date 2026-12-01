// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Json.Schema;

namespace Xping.History.Serialization.Internals;

/// <summary>The embedded <c>schema/history.schema.json</c>, the validator every history file passes.</summary>
internal static class HistorySchema
{
    internal const string ResourceName = "Xping.History.Serialization.history.schema.json";

    // A private registry: the global one refuses a second schema with the same $id, which a test
    // that loads the schema file itself would otherwise trip over.
    private static readonly Lazy<JsonSchema> Validator = new(() =>
        JsonSchema.FromText(LoadText(), new BuildOptions { SchemaRegistry = new SchemaRegistry() }));

    /// <summary>Validates a document.</summary>
    /// <param name="document">The document.</param>
    /// <returns>Null when it is valid, else the first error with where it is.</returns>
    public static string? Check(JsonElement document)
    {
        // The flag pass is the cheap one; the detailed pass runs only to name what is wrong.
        if (Validator.Value.Evaluate(document, new EvaluationOptions { OutputFormat = OutputFormat.Flag }).IsValid)
            return null;

        EvaluationResults results = Validator.Value.Evaluate(document, new EvaluationOptions { OutputFormat = OutputFormat.List });
        string? first = (results.Details ?? [])
            .Where(d => d.Errors is { Count: > 0 })
            .OrderByDescending(d => d.InstanceLocation.ToString().Length)
            .Select(d => $"{Location(d.InstanceLocation.ToString())}: {d.Errors!.First().Value}")
            .FirstOrDefault();
        return first ?? "it doesn't match the history schema";
    }

    private static string Location(string pointer) => pointer.Length == 0 ? "(root)" : pointer;

    private static string LoadText()
    {
        using Stream stream = typeof(HistorySchema).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
