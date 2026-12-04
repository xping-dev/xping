// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security;
using Microsoft.Extensions.FileSystemGlobbing.Abstractions;

namespace Xping.Evidence.Results;

/// <summary>The file system rules globs and walks share (Spec 023 §4.2.1).</summary>
internal static class ResultFileSystem
{
    public const string GitDirectoryName = ".git";
    public const string StoreDirectoryName = ".xping";

    /// <summary>
    /// Whether a directory entry may be entered: not <c>.git</c>, not a link (a link loop can't hang
    /// the import).
    /// </summary>
    public static bool MayEnter(DirectoryInfo directory) =>
        !string.Equals(directory.Name, GitDirectoryName, StringComparison.Ordinal) && !IsLink(directory);

    /// <summary>Lists a directory's entries; nothing when it can't be listed.</summary>
    public static IEnumerable<FileSystemInfo> List(DirectoryInfo directory)
    {
        try
        {
            // Materialized here, so a listing error surfaces inside this try.
            return [.. directory.EnumerateFileSystemInfos()];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            return [];
        }
    }

    private static bool IsLink(FileSystemInfo entry)
    {
        try
        {
            return entry.Attributes.HasFlag(FileAttributes.ReparsePoint) || entry.LinkTarget is not null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException)
        {
            // What can't be inspected is not entered.
            return true;
        }
    }
}

/// <summary>
/// A directory for FileSystemGlobbing that hides <c>.git</c> and links to directories. The default
/// <see cref="DirectoryInfoWrapper"/> recurses into linked directories, so a link loop would hang a
/// <c>**</c> glob (Spec 023 §4.2.1).
/// </summary>
internal sealed class GlobDirectory(DirectoryInfo directory, bool hidden = false) : DirectoryInfoBase
{
    public override string Name => directory.Name;

    public override string FullName => directory.FullName;

    public override DirectoryInfoBase? ParentDirectory =>
        directory.Parent is { } parent ? new GlobDirectory(parent) : null;

    public override IEnumerable<FileSystemInfoBase> EnumerateFileSystemInfos()
    {
        if (hidden || !directory.Exists)
            yield break;

        foreach (FileSystemInfo entry in ResultFileSystem.List(directory))
        {
            if (entry is DirectoryInfo child)
            {
                if (ResultFileSystem.MayEnter(child))
                    yield return new GlobDirectory(child);
            }
            else if (entry is FileInfo file)
            {
                yield return new FileInfoWrapper(file);
            }
        }
    }

    public override DirectoryInfoBase GetDirectory(string path)
    {
        if (string.Equals(path, "..", StringComparison.Ordinal))
            return ParentDirectory ?? this;

        var child = new DirectoryInfo(Path.Combine(directory.FullName, path));
        return new GlobDirectory(child, hidden: hidden || (child.Exists && !ResultFileSystem.MayEnter(child)));
    }

    public override FileInfoBase GetFile(string path) =>
        new FileInfoWrapper(new FileInfo(Path.Combine(directory.FullName, path)));
}
