// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Changes;

/// <summary>Why a test file was left out of the identity scan (Spec 012 §9.2).</summary>
public enum TestFileSkip
{
    /// <summary>Over <see cref="GitChangeSource.MaxBlobSize"/> on disk.</summary>
    TooLarge,

    /// <summary>A NUL byte in the first 8 000 bytes, with no BOM (Spec 011 §7.4).</summary>
    Binary,

    /// <summary>A symbolic link: its target is read, if at all, under its own path.</summary>
    Symlink,

    /// <summary>A directory on disk, such as a submodule's gitlink.</summary>
    Directory,

    /// <summary>
    /// Not on disk (a sparse checkout, a deletion not yet staged) or not readable when the scan
    /// got to it.
    /// </summary>
    Missing,

    /// <summary>A path that can't be a repo path, such as one that isn't valid UTF-8.</summary>
    UnusablePath,
}

/// <summary>The test files of the working tree, with the ones left out by reason.</summary>
/// <param name="Files">The files read, ordinal by path.</param>
/// <param name="Skipped">The paths left out, escaped for a message, ordinal, by reason; only reasons with paths.</param>
public sealed record TestFileListing(
    IReadOnlyList<SourceFile> Files,
    IReadOnlyDictionary<TestFileSkip, IReadOnlyList<string>> Skipped);

/// <summary>Lists and reads every test file the identity scan needs (Spec 012 §9.2).</summary>
public static class TestFiles
{
    private const int PathsShown = 5;

    /// <summary>
    /// Lists tracked and untracked-not-ignored files (<c>git ls-files --cached --others
    /// --exclude-standard</c>), keeps those classified <see cref="FileRole.Test"/> in one of
    /// <paramref name="languages"/>, and reads them from the working tree. No file cap.
    /// </summary>
    /// <param name="git">Runs git.</param>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="options">The command's classification options (Spec 011 §6).</param>
    /// <param name="languages">The languages a registered identity scanner reads.</param>
    /// <param name="cancellationToken">Stops the listing.</param>
    /// <returns>The files read and the ones skipped.</returns>
    /// <exception cref="ChangeSetException">git can't be run or failed (XPD024).</exception>
    public static TestFileListing List(
        GitRunner git,
        string repoRoot,
        ClassificationOptions options,
        IReadOnlyCollection<string> languages,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(repoRoot);
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(languages);

        GitResult result;
        try
        {
            result = git.Run(
                repoRoot,
                ["ls-files", "--cached", "--others", "--exclude-standard", "-z", "--full-name", "--", ":/"],
                cancellationToken);
        }
        catch (GitException e)
        {
            throw new ChangeSetException($"git ls-files can't be run: {e.Message}");
        }

        if (!result.Succeeded)
            throw new ChangeSetException($"git ls-files failed: {result.Error.Trim()}");

        List<SourceFile> files = [];
        Dictionary<TestFileSkip, List<string>> skipped = [];
        foreach (RawPath path in Paths(result.Output.Span))
        {
            cancellationToken.ThrowIfCancellationRequested();

            // A path that isn't text is classified by its escaped form: it is skipped either way,
            // and counted only when it would have been a test.
            string classified = path.Text ?? path.Display;
            if (!languages.Contains(FileClassifier.LanguageOf(classified), StringComparer.Ordinal)
                || FileClassifier.Classify(classified, options) != FileRole.Test)
            {
                continue;
            }

            if (path.Text is not { } text || !Findings.RepoPaths.IsRepoRelative(text))
            {
                Skip(skipped, TestFileSkip.UnusablePath, path.Display);
                continue;
            }

            (string? content, TestFileSkip skip) = Read(Path.Combine(repoRoot, text));
            if (content is null)
                Skip(skipped, skip, path.Display);
            else
                files.Add(new SourceFile(text, content));
        }

        // Files are ordered by their path, skipped paths by their escaped form: the two differ
        // where escaping rewrites a character (U+202E becomes `‮`).
        files.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return new TestFileListing(
            files,
            skipped.ToDictionary(
                s => s.Key,
                s => (IReadOnlyList<string>)[.. s.Value.Order(StringComparer.Ordinal)]));
    }

    /// <summary>
    /// XPD027 (§9.6): one per scan when test files were skipped or couldn't be parsed, with the
    /// count and up to five paths per reason. Null when the scan is complete.
    /// </summary>
    /// <param name="skipped">The skipped paths by reason, escaped (<see cref="TestFileListing.Skipped"/>).</param>
    /// <param name="unparsed">The paths with syntax errors, from every scanner (<see cref="IdentityScan.Unparsed"/>).</param>
    /// <returns>The diagnostic, or null.</returns>
    public static Diagnostic? IncompleteDiagnostic(
        IReadOnlyDictionary<TestFileSkip, IReadOnlyList<string>> skipped,
        IReadOnlyList<string> unparsed)
    {
        ArgumentNullException.ThrowIfNull(skipped);
        ArgumentNullException.ThrowIfNull(unparsed);

        List<string> parts = [];
        foreach (TestFileSkip reason in Enum.GetValues<TestFileSkip>())
        {
            if (skipped.TryGetValue(reason, out IReadOnlyList<string>? paths) && paths.Count > 0)
                parts.Add($"{Count(paths.Count)} {Why(reason)}: {Listed(paths)}");
        }

        if (unparsed.Count > 0)
        {
            List<string> escaped = [.. unparsed.Order(StringComparer.Ordinal).Select(PathText.Escape)];
            parts.Add($"{Count(unparsed.Count)} with syntax errors: {Listed(escaped)}");
        }

        return parts.Count == 0
            ? null
            : DiagnosticCodes.Create(
                DiagnosticCodes.IdentityScanIncomplete,
                "The identity scan left out " + string.Join("; ", parts)
                    + ". Their tests stay keyed by name, not fingerprint, in TRX and JUnit results.");
    }

    // `ls-files -z` ends every path with a NUL. During a merge conflict `--cached` lists a path once
    // per stage, so paths are deduplicated; an untracked nested repository is listed as its folder.
    private static List<RawPath> Paths(ReadOnlySpan<byte> output)
    {
        List<RawPath> paths = [];
        HashSet<string> seen = new(StringComparer.Ordinal);
        while (!output.IsEmpty)
        {
            int nul = output.IndexOf((byte)0);
            ReadOnlySpan<byte> path = nul < 0 ? output : output[..nul];
            output = nul < 0 ? [] : output[(nul + 1)..];
            if (path.IsEmpty || path[^1] == (byte)'/')
                continue;

            RawPath raw = RawPath.FromBytes(path);
            if (seen.Add(raw.Display))
                paths.Add(raw);
        }

        return paths;
    }

    // The text, or why there is none. A symlink is checked first: FileInfo follows it otherwise.
    private static (string? Text, TestFileSkip Skip) Read(string fullPath)
    {
        try
        {
            FileInfo info = new(fullPath);
            if (info.LinkTarget is not null)
                return (null, TestFileSkip.Symlink);
            if (System.IO.Directory.Exists(fullPath))
                return (null, TestFileSkip.Directory);
            if (!info.Exists)
                return (null, TestFileSkip.Missing);
            if (info.Length > GitChangeSource.MaxBlobSize)
                return (null, TestFileSkip.TooLarge);

            // The file may have grown since it was measured.
            byte[] bytes = File.ReadAllBytes(fullPath);
            if (bytes.LongLength > GitChangeSource.MaxBlobSize)
                return (null, TestFileSkip.TooLarge);

            LoadedSide side = SourceDecoder.Decode(bytes);
            return side.Text is null ? (null, TestFileSkip.Binary) : (side.Text, default);
        }
        catch (IOException)
        {
            return (null, TestFileSkip.Missing);
        }
        catch (UnauthorizedAccessException)
        {
            return (null, TestFileSkip.Missing);
        }
    }

    private static void Skip(Dictionary<TestFileSkip, List<string>> skipped, TestFileSkip reason, string display)
    {
        if (!skipped.TryGetValue(reason, out List<string>? list))
            skipped[reason] = list = [];
        list.Add(display);
    }

    private static string Count(int count) => count == 1 ? "1 test file" : $"{count} test files";

    private static string Why(TestFileSkip reason) => reason switch
    {
        TestFileSkip.TooLarge => "over 1 MiB",
        TestFileSkip.Binary => "that look binary",
        TestFileSkip.Symlink => "that are symlinks",
        TestFileSkip.Directory => "that are directories or submodules",
        TestFileSkip.Missing => "missing or unreadable on disk",
        TestFileSkip.UnusablePath => "whose path can't be a repo path",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    private static string Listed(IReadOnlyList<string> paths)
    {
        StringBuilder text = new();
        text.AppendJoin(", ", paths.Take(PathsShown));
        if (paths.Count > PathsShown)
            text.Append(", …");
        return text.ToString();
    }
}
