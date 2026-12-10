// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Xping.Session.Models;
using Xping.Session.Serialization.Internals;

namespace Xping.Session.Serialization;

/// <summary>
/// Reads and writes session documents (Spec 001 §5).
/// </summary>
/// <remarks>
/// <para>
/// Major <see cref="SessionSchema.CurrentMajor"/>, any minor, is read; unknown properties are
/// ignored. A newer major is refused. A missing, integer or malformed <c>schemaVersion</c> is not a
/// session, and a <c>0.1</c> one is an older major: files written by the <c>Xping.Sdk.*</c>
/// 1.0.0-rc packages are not read.
/// </para>
/// <para>
/// Unknown enum values, which a newer minor may add, are read the cautious way: an execution with an
/// unknown outcome, attempt origin or key kind is skipped (guessing could turn a failure into a pass
/// or mix histories); an unknown state reads as partial; an unknown optional value reads as absent.
/// </para>
/// </remarks>
public static class SessionDocument
{
    private static readonly Regex VersionPattern = new(@"^([0-9]+)\.([0-9]+)\z", RegexOptions.CultureInvariant);

    private static readonly JsonNodeOptions NodeOptions = new() { PropertyNameCaseInsensitive = true };

    /// <summary>Reads <paramref name="json"/> into a session.</summary>
    /// <param name="json">The document.</param>
    /// <returns>The session and the executions that were skipped.</returns>
    /// <exception cref="UnsupportedSchemaVersionException">The document's major version is newer than this library's.</exception>
    /// <exception cref="JsonException">The document is not a session.</exception>
    public static SessionReadResult Read(string json)
    {
        if (json is null)
            throw new ArgumentNullException(nameof(json));

        try
        {
            if (JsonNode.Parse(json, NodeOptions) is not JsonObject document)
                throw new JsonException("A session document must be a JSON object.");

            string version = CheckVersion(document["schemaVersion"]);

            var skipped = new List<SkippedExecution>();
            UnknownValues.Apply(document, skipped);

            TestSession session = document.Deserialize<TestSession>(XpingSerializerOptions.FileOptions)
                ?? throw new JsonException("A session document must be a JSON object.");

            // Nullable annotations aren't checked on collection elements.
            if (session.Executions.Contains(null!))
                throw new JsonException("executions must not contain null.");

            return new SessionReadResult(session, skipped, version);
        }
        catch (ArgumentException ex)
        {
            // Two property names differing only in case: with case-insensitive names that is a
            // duplicate key, and a broken file rather than a bug.
            throw new JsonException("The document repeats a property name.", ex);
        }
    }

    /// <summary>Writes a session as the current schema version.</summary>
    /// <param name="session">The session.</param>
    /// <param name="indented">Whether to indent the output.</param>
    /// <returns>The document.</returns>
    public static string Write(TestSession session, bool indented = false) =>
        JsonSerializer.Serialize(
            session ?? throw new ArgumentNullException(nameof(session)),
            indented ? XpingSerializerOptions.IndentedOptions : XpingSerializerOptions.FileOptions);

    private static string CheckVersion(JsonNode? node)
    {
        string? text = node is JsonValue value && value.GetValueKind() == JsonValueKind.String
            ? value.GetValue<string>()
            : null;

        Match match = VersionPattern.Match(text ?? string.Empty);
        if (!match.Success || !int.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int major))
            throw new JsonException("schemaVersion must be a \"major.minor\" string, e.g. \"" + SessionSchema.Current + "\".");

        if (major > SessionSchema.CurrentMajor)
            throw new UnsupportedSchemaVersionException(text!);

        if (major < SessionSchema.CurrentMajor)
            throw new JsonException($"Session schema version {text} does not exist.");

        return text!;
    }
}

/// <summary>What <see cref="SessionDocument.Read"/> read.</summary>
/// <param name="Session">The session, without the skipped executions.</param>
/// <param name="Skipped">The executions left out, in file order.</param>
/// <param name="Version">The <c>schemaVersion</c> the document declared.</param>
public sealed record SessionReadResult(TestSession Session, IReadOnlyList<SkippedExecution> Skipped, string Version)
{
    /// <summary>
    /// Gets a value indicating whether writing <see cref="Session"/> back keeps everything the file
    /// held: nothing was skipped, and the file is not a newer minor whose unknown parts were dropped.
    /// </summary>
    public bool IsLossless => Skipped.Count == 0 && string.Equals(Version, SessionSchema.Current, StringComparison.Ordinal);
}

/// <summary>An execution <see cref="SessionDocument.Read"/> left out.</summary>
/// <param name="Index">The execution's index in the file's <c>executions</c> array.</param>
/// <param name="Reason">Why it was left out, for a diagnostic.</param>
public sealed record SkippedExecution(int Index, string Reason);

/// <summary>A session document's major version is newer than this library reads.</summary>
public sealed class UnsupportedSchemaVersionException : Exception
{
    /// <summary>Creates the exception.</summary>
    public UnsupportedSchemaVersionException()
    {
    }

    /// <summary>Creates the exception for <paramref name="version"/>.</summary>
    /// <param name="version">The version the document declared.</param>
    public UnsupportedSchemaVersionException(string version)
        : base($"Session schema version {version} is newer than {SessionSchema.Current}, the newest this version of Xping reads. Upgrade Xping.")
    {
        Version = version;
    }

    /// <summary>Creates the exception with a message and a cause.</summary>
    /// <param name="message">The message.</param>
    /// <param name="innerException">The cause.</param>
    public UnsupportedSchemaVersionException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>Gets the version the document declared.</summary>
    public string? Version { get; }
}
