// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.Json;
using Xping.Session.Models.Runs;

namespace Xping.Evidence.Capture;

/// <summary>What <c>check</c> and <c>record</c> read of a group's summary (Spec 080 §5.2).</summary>
/// <param name="CaptureId">The capture call's id.</param>
/// <param name="StartedAt">When the capture started, UTC.</param>
/// <param name="EndedAt">When its summary was last written, UTC.</param>
/// <param name="Run">The CI run; null without one, or when its provider is one this Xping doesn't know.</param>
/// <param name="HasRun">Whether the summary records a run at all.</param>
/// <param name="HeadCommit">The commit captured; null when absent or not a full SHA.</param>
public sealed record CaptureSummaryHead(
    string CaptureId, DateTime StartedAt, DateTime EndedAt, CaptureRun? Run, bool HasRun, string? HeadCommit);

/// <summary>Reads a group's <c>summary.json</c> (Spec 080 §5.2, §6.1).</summary>
public static class CaptureSummaryReader
{
    // As Spec 022 §4.1 reads a session's head. The writer puts both names first.
    private const int HeadSize = 4 * 1024;

    private static ReadOnlySpan<byte> Bom => [0xEF, 0xBB, 0xBF];

    /// <summary>
    /// Whether a file is a capture summary: its head is a JSON object with top-level
    /// <c>schemaVersion</c> and <c>captureId</c>. Never throws.
    /// </summary>
    /// <param name="path">The file.</param>
    /// <returns>Whether it is one.</returns>
    public static bool CanRead(string path)
    {
        try
        {
            // A pipe reads as length 0 and would block when opened.
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
                return false;

            using FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1);
            byte[] head = new byte[HeadSize];
            int length = stream.ReadAtLeast(head, head.Length, throwOnEndOfStream: false);
            return CanRead(head.AsSpan(0, length));
        }
        catch (Exception e) when (IsUnreadable(e))
        {
            return false;
        }
    }

    /// <summary>Whether a file's head is a capture summary's. Never throws.</summary>
    /// <param name="head">The first bytes.</param>
    /// <returns>Whether it is one.</returns>
    public static bool CanRead(ReadOnlySpan<byte> head)
    {
        if (head.StartsWith(Bom))
            head = head[Bom.Length..];

        var reader = new Utf8JsonReader(head, isFinalBlock: false, state: default);
        bool version = false;
        bool id = false;
        try
        {
            if (!reader.Read() || reader.TokenType != JsonTokenType.StartObject)
                return false;

            while (!(version && id) && reader.Read())
            {
                if (reader.CurrentDepth != 1 || reader.TokenType != JsonTokenType.PropertyName)
                    continue;
                version |= reader.ValueTextEquals("schemaVersion");
                id |= reader.ValueTextEquals("captureId");
            }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            // Broken after the names: a damaged summary, which Read then reports.
        }

        return version && id;
    }

    /// <summary>Reads a summary. Any minor of major 1; unknown fields are ignored.</summary>
    /// <param name="path">The file.</param>
    /// <param name="problem">Why it can't be read, as a sentence; null when it can.</param>
    /// <returns>The summary, or null.</returns>
    public static CaptureSummaryHead? Read(string path, out string? problem)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path) is var bytes && bytes.AsSpan().StartsWith(Bom) ? bytes.AsMemory(Bom.Length) : bytes);
            return Read(document.RootElement, out problem);
        }
        // InvalidOperationException: a string that isn't valid UTF-16, found only when it is read.
        catch (Exception e) when (e is JsonException or InvalidOperationException || IsUnreadable(e))
        {
            problem = e.Message;
            return null;
        }
    }

    private static CaptureSummaryHead? Read(JsonElement root, out string? problem)
    {
        string? version = Text(root, "schemaVersion");
        if (Major(version) is not { } major)
        {
            problem = "its schemaVersion is missing or invalid.";
            return null;
        }

        if (major != 1)
        {
            problem = $"it is capture schema {version}; this Xping reads {CaptureSummary.CurrentSchemaVersion}. Upgrade Xping.";
            return null;
        }

        if (Text(root, "captureId") is not { Length: > 0 } id
            || Time(root, "startedAt") is not { } started
            || Time(root, "endedAt") is not { } ended)
        {
            problem = "its captureId, startedAt or endedAt is missing or invalid.";
            return null;
        }

        problem = null;
        bool hasRun = root.TryGetProperty("run", out JsonElement run) && run.ValueKind == JsonValueKind.Object;
        return new CaptureSummaryHead(id, started, ended, hasRun ? Run(run) : null, hasRun, Commit(Text(root, "headCommit")));
    }

    private static CaptureRun? Run(JsonElement run)
    {
        CiProvider? provider = null;
        string? name = Text(run, "provider");
        foreach (CiProvider value in Enum.GetValues<CiProvider>())
        {
            if (string.Equals(name, JsonNamingPolicy.CamelCase.ConvertName(value.ToString()), StringComparison.Ordinal))
                provider = value;
        }

        int? attempt = run.TryGetProperty("runAttempt", out JsonElement number)
            && number.ValueKind == JsonValueKind.Number
            && number.TryGetInt32(out int n)
                ? n
                : null;
        return provider is { } known ? new CaptureRun(known, Text(run, "runId"), attempt) : null;
    }

    private static string? Text(JsonElement element, string name) =>
        element.ValueKind == JsonValueKind.Object
        && element.TryGetProperty(name, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static DateTime? Time(JsonElement element, string name) =>
        DateTimeOffset.TryParse(
            Text(element, name), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out DateTimeOffset time)
            ? time.UtcDateTime
            : null;

    // It reaches git as an argument, so only a full SHA passes.
    private static string? Commit(string? sha) =>
        sha is { Length: 40 or 64 } && sha.All(char.IsAsciiHexDigit) ? sha : null;

    private static int? Major(string? version) =>
        version?.Split('.') is [var major, var minor]
        && int.TryParse(major, NumberStyles.None, CultureInfo.InvariantCulture, out int value)
        && int.TryParse(minor, NumberStyles.None, CultureInfo.InvariantCulture, out _)
            ? value
            : null;

    private static bool IsUnreadable(Exception e) =>
        e is IOException or UnauthorizedAccessException or System.Security.SecurityException
            or ArgumentException or NotSupportedException;
}
