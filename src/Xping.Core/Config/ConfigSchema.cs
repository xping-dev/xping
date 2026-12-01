// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Json.Schema;

namespace Xping.Core.Config;

/// <summary>
/// The embedded <c>schema/config.schema.json</c>: the validator, and a navigator from an instance
/// path to the schema node that describes it (for scalar typing, known keys and messages).
/// </summary>
internal static class ConfigSchema
{
    internal const string ResourceName = "Xping.Core.Config.config.schema.json";

    private static readonly Lazy<string> LazyText = new(LoadText);

    private static readonly Lazy<JsonObject> LazyRoot = new(() => Materialize((JsonObject)JsonNode.Parse(LazyText.Value)!));

    // A private registry: the global one refuses a second schema with the same $id, which a test
    // that builds the schema file itself would otherwise trip over.
    private static readonly Lazy<JsonSchema> LazyValidator = new(() =>
        JsonSchema.FromText(LazyText.Value, new BuildOptions { SchemaRegistry = new SchemaRegistry() }));

    /// <summary>The schema text, as embedded.</summary>
    internal static string Text => LazyText.Value;

    /// <summary>The schema as a JSON tree. Don't modify it.</summary>
    internal static JsonObject Root => LazyRoot.Value;

    /// <summary>The compiled validator.</summary>
    internal static JsonSchema Validator => LazyValidator.Value;

    /// <summary>The schema node for an instance path, with <c>$ref</c> resolved; null when the path is unknown.</summary>
    /// <param name="path">Object keys and array indexes, from the root.</param>
    /// <returns>The node.</returns>
    internal static JsonObject? NodeAt(IReadOnlyList<string> path)
    {
        JsonObject? node = Root;
        foreach (string segment in path)
        {
            node = Child(node, segment);
            if (node is null)
                return null;
        }

        return node;
    }

    /// <summary>The schema node for one step down from <paramref name="node"/>.</summary>
    /// <param name="node">An object or array schema node.</param>
    /// <param name="segment">A key or an index.</param>
    /// <returns>The child's node with <c>$ref</c> resolved; null when there is none.</returns>
    internal static JsonObject? Child(JsonObject? node, string segment)
    {
        if (node is null)
            return null;
        if (IsType(node, "array"))
            return Resolve(node["items"] as JsonObject);
        if (node["properties"] is JsonObject properties && properties[segment] is JsonObject property)
            return Resolve(property);
        return Resolve(node["additionalProperties"] as JsonObject);
    }

    /// <summary>Follows local <c>$ref</c>s (<c>#/$defs/name</c>). Sibling keywords of a <c>$ref</c> are descriptive only.</summary>
    /// <param name="node">A schema node.</param>
    /// <returns>The node it refers to, or the node itself.</returns>
    internal static JsonObject? Resolve(JsonObject? node)
    {
        while (node?["$ref"] is JsonValue reference)
        {
            string name = reference.GetValue<string>().Split('/')[^1];
            node = Root["$defs"]?[name] as JsonObject;
        }

        return node;
    }

    /// <summary>The keys a closed object node allows; null when the node isn't a closed object.</summary>
    /// <param name="node">A schema node.</param>
    /// <returns>Its property names, in schema order.</returns>
    internal static IReadOnlyList<string>? KnownKeys(JsonObject? node)
    {
        if (node?["additionalProperties"] is not JsonValue closed || closed.GetValue<bool>())
            return null;
        return node["properties"] is JsonObject properties ? [.. properties.Select(p => p.Key)] : [];
    }

    /// <summary>Whether a node's <c>type</c> is <paramref name="type"/>.</summary>
    /// <param name="node">A schema node.</param>
    /// <param name="type">A JSON Schema type name.</param>
    /// <returns>True when it is.</returns>
    internal static bool IsType(JsonObject? node, string type) =>
        node?["type"] is JsonValue value && string.Equals(value.GetValue<string>(), type, StringComparison.Ordinal);

    // JsonObject builds its lookup table on first access; doing it once here, under the Lazy lock,
    // makes the shared tree safe for concurrent reads.
    private static JsonObject Materialize(JsonObject root)
    {
        var pending = new Stack<JsonNode>([root]);
        while (pending.TryPop(out JsonNode? node))
        {
            IEnumerable<JsonNode?> children = node switch
            {
                JsonObject obj => obj.Select(p => p.Value),
                JsonArray array => array,
                _ => [],
            };
            foreach (JsonNode? child in children)
            {
                if (child is not null)
                    pending.Push(child);
            }
        }

        return root;
    }

    private static string LoadText()
    {
        using Stream stream = typeof(ConfigSchema).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"Embedded resource {ResourceName} is missing.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
