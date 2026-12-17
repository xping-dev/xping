// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;
using Xping.Session.Models;
using Xping.Session.Models.Runs;
using Xping.Session.Serialization;
using Xping.Session.Store.Internals;

namespace Xping.Evidence.Capture;

/// <summary>Writes one capture group (Spec 080 §4.8, §5.1). Every file is written as <c>.tmp</c>, then renamed.</summary>
public sealed partial class CaptureGroupWriter
{
    /// <summary>How many groups are kept without a run to place them in (§4.8).</summary>
    public const int KeptGroups = 10;

    private CaptureGroupWriter(string directory) => Directory = directory;

    /// <summary>The group's folder.</summary>
    public string Directory { get; }

    /// <summary>The group's folder name: <paramref name="startedAt"/> as UTC seconds, and the id's first 8 hex digits.</summary>
    /// <param name="startedAt">When the capture started (<c>T0</c>).</param>
    /// <param name="captureId">The capture's id.</param>
    /// <returns>The name, e.g. <c>20261202T101500Z-3f2b9c1e</c>.</returns>
    public static string Name(DateTime startedAt, Guid captureId) =>
        startedAt.ToUniversalTime().ToString("yyyyMMdd'T'HHmmss'Z'", CultureInfo.InvariantCulture) + "-" + captureId.ToString("N")[..8];

    /// <summary>Whether a folder name is a group's, so pruning never touches anything else.</summary>
    /// <param name="name">The folder name.</param>
    /// <returns>Whether it matches §5.1's pattern.</returns>
    public static bool IsGroupName(string name) => GroupName().IsMatch(name);

    /// <summary>Creates the group's folder in the capture folder.</summary>
    /// <param name="captureFolder">The capture folder (<c>.xping/capture</c>).</param>
    /// <param name="startedAt">When the capture started.</param>
    /// <param name="captureId">The capture's id.</param>
    /// <returns>The writer.</returns>
    /// <exception cref="IOException">The folder couldn't be created.</exception>
    /// <exception cref="UnauthorizedAccessException">The folder couldn't be created.</exception>
    public static CaptureGroupWriter Create(string captureFolder, DateTime startedAt, Guid captureId)
    {
        string directory = Path.Combine(captureFolder, Name(startedAt, captureId));
        System.IO.Directory.CreateDirectory(directory);
        return new CaptureGroupWriter(directory);
    }

    /// <summary>Writes a session as gzip JSON, named as the SDK names its files (Spec 022).</summary>
    /// <param name="session">The session, unchanged.</param>
    /// <param name="writtenAt">Now, for a session without times.</param>
    /// <returns>The file's name.</returns>
    /// <exception cref="IOException">It couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">It couldn't be written.</exception>
    public string WriteSession(TestSession session, DateTime writtenAt)
    {
        ArgumentNullException.ThrowIfNull(session);
        string name = SessionFileName.For(session, writtenAt);
        byte[] json = Encoding.UTF8.GetBytes(SessionDocument.Write(session));
        using MemoryStream buffer = new();
        using (GZipStream gzip = new(buffer, CompressionLevel.Optimal, leaveOpen: true))
            gzip.Write(json);
        Replace(Path.Combine(Directory, name), buffer.ToArray());
        return name;
    }

    /// <summary>Writes <c>summary.json</c>.</summary>
    /// <param name="summary">The summary.</param>
    /// <exception cref="IOException">It couldn't be written.</exception>
    /// <exception cref="UnauthorizedAccessException">It couldn't be written.</exception>
    public void WriteSummary(CaptureSummary summary)
    {
        ArgumentNullException.ThrowIfNull(summary);
        Replace(Path.Combine(Directory, CaptureGroups.SummaryFileName), new UTF8Encoding(false).GetBytes(summary.Write()));
    }

    /// <summary>
    /// Deletes old groups before a new one is written (§4.8). In CI, groups of other runs; groups
    /// without a run beyond the <see cref="KeptGroups"/> newest. Locally, groups beyond the newest
    /// <see cref="KeptGroups"/>. Only folders named like a group are touched; never one of this run.
    /// </summary>
    /// <param name="captureFolder">The capture folder.</param>
    /// <param name="run">This run; null locally.</param>
    /// <returns>The folders that couldn't be deleted, with the reason.</returns>
    public static IReadOnlyList<string> Prune(string captureFolder, RunContext? run)
    {
        if (!System.IO.Directory.Exists(captureFolder))
            return [];

        string[] groups;
        try
        {
            groups =
            [
                .. new DirectoryInfo(captureFolder).EnumerateDirectories()
                    .Where(d => IsGroupName(d.Name) && (d.Attributes & FileAttributes.ReparsePoint) == 0)
                    .Select(d => d.FullName)
                    .OrderByDescending(Path.GetFileName, StringComparer.Ordinal),
            ];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // §4.8: a prune that fails is a warning; the new group is still written.
            return [$"{captureFolder}: {ex.Message}"];
        }
        List<string> delete = [];
        if (run is null)
        {
            delete.AddRange(groups.Skip(KeptGroups));
        }
        else
        {
            List<string> runless = [];
            foreach (string group in groups)
            {
                string summary = Path.Combine(group, CaptureGroups.SummaryFileName);
                CaptureSummaryHead? head = File.Exists(summary) ? CaptureSummaryReader.Read(summary, out _) : null;
                if (head is not { HasRun: true })
                    runless.Add(group);
                else if (CaptureGroups.Mismatch(head, run) is not null)
                    delete.Add(group);
            }

            delete.AddRange(runless.Skip(KeptGroups));
        }

        List<string> failed = [];
        foreach (string group in delete)
        {
            try
            {
                System.IO.Directory.Delete(group, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add($"{group}: {ex.Message}");
            }
        }

        return failed;
    }

    private static void Replace(string path, byte[] bytes)
    {
        string temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, overwrite: true);
    }

    [GeneratedRegex("^[0-9]{8}T[0-9]{6}Z-[0-9a-f]{8}$", RegexOptions.CultureInvariant)]
    private static partial Regex GroupName();
}
