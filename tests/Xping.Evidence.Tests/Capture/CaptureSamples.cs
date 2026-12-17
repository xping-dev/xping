// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using Xping.Evidence.Tests.Sessions;
using Xping.Session.Models.Runs;
using Xping.Testing;

namespace Xping.Evidence.Tests.Capture;

/// <summary>
/// The hand-built groups (Spec 080 §11, <c>samples/capture/groups/</c>), placed in a temporary
/// folder: session files gzipped, and the facts a test is about changed.
/// </summary>
internal static class CaptureSamples
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "capture", "groups");

    /// <summary>The run every sample group records: GitHub run 12345, attempt 1.</summary>
    public static RunContext Run(int? attempt = 1, string id = "12345") =>
        new() { Provider = CiProvider.GitHub, RunId = id, RunAttempt = attempt };

    /// <summary>Writes a sample group as <paramref name="group"/>.</summary>
    /// <param name="sample">The sample's name.</param>
    /// <param name="group">The group's folder, created here.</param>
    /// <param name="startedAt">Moves the group, its sessions with it, to this start; null keeps the sample's times.</param>
    /// <param name="summary">Changes the summary.</param>
    /// <param name="session">Changes each session.</param>
    /// <returns>The group's folder.</returns>
    public static string Place(
        string sample,
        string group,
        string? startedAt = null,
        Action<JsonObject>? summary = null,
        Action<JsonObject>? session = null)
    {
        System.IO.Directory.CreateDirectory(group);
        JsonObject head = Parse(Path.Combine(Directory, sample, "summary.json"));
        TimeSpan shift = startedAt is null ? TimeSpan.Zero : Time(startedAt) - Time((string)head["startedAt"]!);
        Shift(head, shift);
        summary?.Invoke(head);
        File.WriteAllText(Path.Combine(group, "summary.json"), head.ToJsonString());

        foreach (string file in System.IO.Directory.EnumerateFiles(Path.Combine(Directory, sample), "session-*.json"))
        {
            JsonObject content = Parse(file);
            Shift(content, shift);
            session?.Invoke(content);
            File.WriteAllBytes(
                Path.Combine(group, Path.GetFileName(file) + ".gz"),
                SessionSamples.Gzip(Encoding.UTF8.GetBytes(content.ToJsonString())));
        }

        return group;
    }

    /// <summary>Sets a summary's or session's run attempt.</summary>
    public static void Attempt(JsonObject document, int attempt) => document["run"]!["runAttempt"] = attempt;

    /// <summary>Removes a summary's or session's run.</summary>
    public static void NoRun(JsonObject document) => document.Remove("run");

    private static JsonObject Parse(string path) => JsonNode.Parse(File.ReadAllText(path))!.AsObject();

    private static DateTimeOffset Time(string text) => DateTimeOffset.Parse(text, CultureInfo.InvariantCulture);

    private static void Shift(JsonObject document, TimeSpan by)
    {
        foreach (string name in (string[])["startedAt", "endedAt"])
        {
            if (document[name] is { } time)
                document[name] = (Time((string)time!) + by).UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
        }
    }
}
