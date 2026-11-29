// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;

namespace Xping.Session.Diagnostics.Dialects;

/// <summary>
/// Normalizes the file paths Python and JavaScript frames are named by (Spec 001 §4 step 3.3).
/// </summary>
/// <remarks>
/// Those frames have no namespace, so the path is the frame's identity. The part above the
/// repository differs by machine and CI provider (<c>/home/runner/work/r/r/</c>, <c>/builds/g/r/</c>,
/// <c>D:\a\1\s\</c>), and must not reach the hash.
/// </remarks>
internal static class FramePaths
{
    private const int KeptSegments = 3;

    /// <summary>Turns <c>\</c> into <c>/</c> and drops a <c>file://</c> scheme.</summary>
    /// <param name="path">The path as the trace wrote it.</param>
    /// <returns>The path with forward slashes.</returns>
    public static string Slashed(string path)
    {
        string result = path.Replace('\\', '/');

        if (result.StartsWith("file://", StringComparison.OrdinalIgnoreCase))
        {
            result = result.Substring("file://".Length);

            // "file:///C:/src/x.js" leaves "/C:/src/x.js".
            if (result.Length > 2 && result[0] == '/' && result[2] == ':')
                result = result.Substring(1);
        }

        return result;
    }

    /// <summary>
    /// Makes a slashed path repo-relative when it is under the repository root, else keeps only its
    /// last three segments.
    /// </summary>
    /// <param name="slashed">A path from <see cref="Slashed"/>.</param>
    /// <param name="repositoryRoot">The checkout root, when known.</param>
    /// <returns>The normalized path.</returns>
    public static string Normalize(string slashed, string? repositoryRoot)
    {
        if (!string.IsNullOrWhiteSpace(repositoryRoot))
        {
            string root = Slashed(repositoryRoot!.Trim()).TrimEnd('/') + "/";

            // A drive letter means Windows, where paths compare without case.
            StringComparison comparison = root.Length > 1 && root[1] == ':'
                ? StringComparison.OrdinalIgnoreCase
                : StringComparison.Ordinal;

            if (slashed.StartsWith(root, comparison))
                return slashed.Substring(root.Length);
        }

        string[] segments = slashed.Split(['/'], StringSplitOptions.RemoveEmptyEntries);
        return segments.Length <= KeptSegments
            ? string.Join("/", segments)
            : string.Join("/", segments, segments.Length - KeptSegments, KeptSegments);
    }

    /// <summary>Returns whether a slashed path contains a directory segment, anywhere.</summary>
    /// <param name="slashed">A path from <see cref="Slashed"/>.</param>
    /// <param name="segment">The segment, with a trailing <c>/</c>.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    public static bool HasSegment(string slashed, string segment) =>
        slashed.StartsWith(segment, StringComparison.Ordinal) ||
        slashed.IndexOf("/" + segment, StringComparison.Ordinal) >= 0;
}
