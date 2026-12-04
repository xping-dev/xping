// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Xping.Core.Diagnostics;
using Xping.Evidence.Sessions;
using Xping.Session.Models;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Tests.Sessions;

/// <summary>
/// The store fixtures (Spec 022 §11, <c>samples/sessions/stores/</c>): each case's files gzipped
/// into a temporary <c>sessions/</c> directory under their names, and the selection expected of it.
/// </summary>
internal static class StoreCases
{
    public static string Directory { get; } = SessionSamples.PathOf("stores");

    public static IEnumerable<string> Names() =>
        System.IO.Directory.EnumerateDirectories(Directory)
            .Select(d => Path.GetFileName(d))
            .Order(StringComparer.Ordinal);

    /// <summary>Writes a case's files into <paramref name="sessions"/>, gzipped.</summary>
    public static IReadOnlyList<(string FileName, string Source)> Write(string name, string sessions)
    {
        System.IO.Directory.CreateDirectory(sessions);
        string folder = Path.Combine(Directory, name);
        using JsonDocument files = JsonDocument.Parse(File.ReadAllText(Path.Combine(folder, "files.json")));

        List<(string, string)> written = [];
        foreach (JsonElement entry in files.RootElement.EnumerateArray())
        {
            string fileName = entry.GetProperty("fileName").GetString()!;
            string source = Path.Combine(folder, entry.GetProperty("session").GetString()!);
            File.WriteAllBytes(Path.Combine(sessions, fileName), SessionSamples.Gzip(File.ReadAllBytes(source)));
            written.Add((fileName, source));
        }

        return written;
    }

    /// <summary>The case's context: Spec 020 §13's, with the case's run.</summary>
    public static ImportContext Context(string name)
    {
        using JsonDocument expected = Expected(name);
        JsonElement run = expected.RootElement.GetProperty("context").GetProperty("run");
        return SessionSamples.Context() with
        {
            Run = run.ValueKind == JsonValueKind.Null
                ? null
                : new RunContext
                {
                    Provider = Enum.Parse<CiProvider>(run.GetProperty("provider").GetString()!, ignoreCase: true),
                    RunId = run.GetProperty("runId").GetString(),
                    RunAttempt = run.TryGetProperty("runAttempt", out JsonElement attempt) ? attempt.GetInt32() : null,
                },
        };
    }

    public static JsonDocument Expected(string name) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, name, "expected.json")));

    /// <summary>The selection in the shape of <c>expected.json</c>, without the context.</summary>
    public static string Describe(StoreSelection selection, string sessions)
    {
        DateTime? latestEnd = selection.Sessions.Select(s => s.EndedAt ?? s.StartedAt).Max();
        return JsonSerializer.Serialize(new
        {
            sessions = selection.Sessions.Select(s => new { id = s.SessionId.ToString(), executions = s.Executions.Count }),
            latestEnd = latestEnd?.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", System.Globalization.CultureInfo.InvariantCulture),
            diagnostics = selection.Diagnostics.Select(d => new { code = d.Code, file = Relative(d, sessions) }),
        });
    }

    /// <summary><c>expected.json</c> without the context, in <see cref="Describe"/>'s shape.</summary>
    public static string DescribeExpected(string name)
    {
        using JsonDocument expected = Expected(name);
        JsonElement root = expected.RootElement;
        return JsonSerializer.Serialize(new
        {
            sessions = root.GetProperty("sessions").EnumerateArray()
                .Select(s => new { id = s.GetProperty("id").GetString(), executions = s.GetProperty("executions").GetInt32() }),
            latestEnd = root.GetProperty("latestEnd").GetString(),
            diagnostics = root.GetProperty("diagnostics").EnumerateArray()
                .Select(d => new { code = d.GetProperty("code").GetString(), file = d.GetProperty("file").GetString() }),
        });
    }

    /// <summary>The time a session's file name should carry (<see cref="SessionFileName.For"/>).</summary>
    public static DateTime? NameTimeOf(string source)
    {
        try
        {
            TestSession session = SessionDocument.Read(File.ReadAllText(source)).Session;
            return session.StartedAt ?? session.EndedAt;
        }
        catch (Exception e) when (e is JsonException or InvalidDataException or UnsupportedSchemaVersionException)
        {
            return null;
        }
    }

    private static string? Relative(Diagnostic diagnostic, string sessions) =>
        diagnostic.File is null ? null
        : string.Equals(diagnostic.File, sessions, StringComparison.Ordinal) ? "."
        : Path.GetFileName(diagnostic.File);
}
