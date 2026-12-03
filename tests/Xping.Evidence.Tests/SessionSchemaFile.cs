// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Json.Schema;
using Xping.Testing;

namespace Xping.Evidence.Tests;

/// <summary>
/// schema/session.schema.json, loaded once: JsonSchema.Net registers a schema by its id globally, so
/// a second load in the same process fails.
/// </summary>
internal static class SessionSchemaFile
{
    private static readonly Lazy<JsonSchema> Loaded = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("schema", "session.schema.json"))));

    public static JsonSchema Schema => Loaded.Value;
}
