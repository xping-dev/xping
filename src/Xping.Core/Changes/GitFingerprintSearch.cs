// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Runtime.ExceptionServices;
using System.Text;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Changes;

/// <summary>
/// The fingerprint search on head (Spec 033 §4.4): <c>git grep</c> for the values, then one parse per
/// matched test file through the language's <see cref="IFingerprintMarkerReader"/>. The cost grows
/// with the values and the files that hold them, not with the repo. Not thread-safe: rules call it
/// from the engine's one thread.
/// </summary>
public sealed class GitFingerprintSearch : IFingerprintSearch
{
    /// <summary>The most files one value may match before it is too common.</summary>
    public const int MaxFilesPerValue = 1000;

    /// <summary>The most files one search reads in all.</summary>
    public const int MaxFilesRead = 5000;

    // Windows caps a command line at 32 767 characters; this leaves room for git's own options.
    private const int MaxArgumentLength = 24_000;

    private static readonly string[] GrepOptions = ["grep", "-F", "-l", "-z", "-I", "--no-color", "--no-recurse-submodules"];

    private readonly GitRunner _git;
    private readonly string _repoRoot;
    private readonly string? _commitSha;
    private readonly bool _noLazyFetch;
    private readonly ClassificationOptions _classification;
    private readonly Dictionary<string, IFingerprintMarkerReader> _readers;
    private readonly string[] _pathspecs;

    // Paths given a read (or skipped while reading), for the budget; and the files parsed.
    private readonly HashSet<string> _read = new(StringComparer.Ordinal);
    private readonly SortedDictionary<string, IReadOnlyList<MarkedTest>> _parsed = new(StringComparer.Ordinal);

    // Every value looked up lands in exactly one of these.
    private readonly Dictionary<string, IReadOnlyList<FingerprintUse>> _uses = new(StringComparer.Ordinal);
    private readonly Dictionary<string, int> _tooCommon = new(StringComparer.Ordinal);
    private readonly Dictionary<string, ExceptionDispatchInfo> _failed = new(StringComparer.Ordinal);

    private GitFingerprintSearch(
        GitRunner git,
        string repoRoot,
        string? commitSha,
        ClassificationOptions classification,
        IReadOnlyList<IFingerprintMarkerReader> readers,
        bool noLazyFetch)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        ArgumentNullException.ThrowIfNull(classification);
        ArgumentNullException.ThrowIfNull(readers);

        _git = git;
        _repoRoot = repoRoot;
        _commitSha = commitSha;
        _noLazyFetch = noLazyFetch;
        _classification = classification;

        // The first reader for a language wins, as with the analyzers.
        _readers = new Dictionary<string, IFingerprintMarkerReader>(StringComparer.Ordinal);
        foreach (IFingerprintMarkerReader reader in readers)
        {
            foreach (string language in reader.Languages)
                _readers.TryAdd(language, reader);
        }

        // icase: LanguageOf ignores case, so Foo.CS is C# too.
        _pathspecs = [.. _readers.Keys
            .SelectMany(FileClassifier.ExtensionsOf)
            .Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal)
            .Select(extension => ":(glob,icase)**/*" + extension)];
    }

    /// <summary>A search of a commit: <c>check</c> in CI (the head commit) and batch mode (the tuple's head).</summary>
    /// <param name="git">Runs git.</param>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="commitSha">The commit to search.</param>
    /// <param name="classification">The command's classification options (Spec 011 §6).</param>
    /// <param name="readers">The marker readers; a language without one is never searched.</param>
    /// <param name="noLazyFetch">
    /// True when git may not fetch a missing blob (Spec 011 §9's <c>GIT_NO_LAZY_FETCH</c>): <c>check</c>
    /// without a context (Spec 038 §3). A missing blob then fails the search, so only XP006 and XP007 fail.
    /// </param>
    /// <returns>The search.</returns>
    public static GitFingerprintSearch ForCommit(
        GitRunner git,
        string repoRoot,
        string commitSha,
        ClassificationOptions classification,
        IReadOnlyList<IFingerprintMarkerReader> readers,
        bool noLazyFetch = false)
    {
        ArgumentException.ThrowIfNullOrEmpty(commitSha);
        return new GitFingerprintSearch(git, repoRoot, commitSha, classification, readers, noLazyFetch);
    }

    /// <summary>
    /// A search of the working tree, untracked files that aren't ignored included: <c>check --local</c>.
    /// </summary>
    /// <param name="git">Runs git.</param>
    /// <param name="repoRoot">The repository's top-level folder.</param>
    /// <param name="classification">The command's classification options (Spec 011 §6).</param>
    /// <param name="readers">The marker readers; a language without one is never searched.</param>
    /// <returns>The search.</returns>
    public static GitFingerprintSearch ForWorkingTree(
        GitRunner git,
        string repoRoot,
        ClassificationOptions classification,
        IReadOnlyList<IFingerprintMarkerReader> readers) =>
        new(git, repoRoot, null, classification, readers, noLazyFetch: false);

    /// <summary>Files read and parsed so far, for tests and the verbose log.</summary>
    public int FilesParsed => _parsed.Count;

    // The bounds, lowered by tests so a case needs tens of files, not thousands.
    internal int FileCap { get; set; } = MaxFilesPerValue;

    internal int ReadBudget { get; set; } = MaxFilesRead;

    internal int ArgumentBudget { get; set; } = MaxArgumentLength;

    // How many times git grep ran, for tests.
    internal int GrepCalls { get; private set; }

    // Runs between a working-tree file's stat and its read, so tests can change the file in that gap.
    internal Action<string>? BeforeFileRead { get; set; }

    /// <summary>
    /// Looks up many values at once (§4.5). Values already looked up are skipped. A failure other
    /// than cancellation is kept, not thrown: every later <see cref="Find"/> for those values throws it.
    /// </summary>
    /// <param name="fingerprints">Normalized values.</param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <exception cref="ArgumentException">A value is blank.</exception>
    public void Prefetch(IReadOnlyCollection<string> fingerprints, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(fingerprints);
        foreach (string value in fingerprints)
            CheckValue(value);

        List<string> pending = [.. fingerprints.Where(v => !Known(v)).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];
        if (pending.Count == 0)
            return;

        try
        {
            Lookup(pending, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // §4.4: any failure is the rules' XPD030, not a failed check.
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ExceptionDispatchInfo failure = ExceptionDispatchInfo.Capture(ex);
            foreach (string value in pending.Where(v => !Known(v)))
                _failed[value] = failure;
        }
    }

    /// <inheritdoc/>
    public IReadOnlyList<FingerprintUse> Find(string fingerprint, CancellationToken cancellationToken)
    {
        CheckValue(fingerprint);
        if (!Known(fingerprint))
            Prefetch([fingerprint], cancellationToken);

        if (_uses.TryGetValue(fingerprint, out IReadOnlyList<FingerprintUse>? uses))
            return uses;
        if (_tooCommon.TryGetValue(fingerprint, out int files))
            throw new FingerprintTooCommonException(fingerprint, files);

        _failed[fingerprint].Throw();
        throw new InvalidOperationException("Unreachable: a failure was rethrown.");
    }

    private static void CheckValue(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            throw new ArgumentException("A fingerprint to look up can't be blank.", nameof(value));
    }

    private bool Known(string value) =>
        _uses.ContainsKey(value) || _tooCommon.ContainsKey(value) || _failed.ContainsKey(value);

    private void Lookup(List<string> pending, CancellationToken cancellationToken)
    {
        SortedSet<string> matched = Grep(pending, cancellationToken);
        if (pending.Count == 1 || (matched.Count <= FileCap && _read.Count + Unread(matched).Count <= ReadBudget))
        {
            Admit(pending, matched, cancellationToken);
            return;
        }

        // §4.4: one value as common as "Test" must not take the others down with it.
        foreach (string value in pending)
            Admit([value], Grep([value], cancellationToken), cancellationToken);
    }

    // Reads the files of these values and indexes them, or marks the values too common.
    private void Admit(List<string> values, SortedSet<string> matched, CancellationToken cancellationToken)
    {
        List<string> unread = Unread(matched);
        if (matched.Count > FileCap || _read.Count + unread.Count > ReadBudget)
        {
            foreach (string value in values)
                _tooCommon[value] = matched.Count;
            return;
        }

        Read(unread, cancellationToken);
        foreach (string value in values)
            _uses[value] = UsesOf(value);
    }

    // Only test files of a language with a reader are read: production code and snapshots never count.
    private List<string> Unread(SortedSet<string> matched) =>
        [.. matched.Where(path => !_read.Contains(path)
            && _readers.ContainsKey(FileClassifier.LanguageOf(path))
            && FileClassifier.Classify(path, _classification) == FileRole.Test)];

    // A file holding a marker with the value holds the value as text, so every parsed file is a
    // candidate, whichever lookup read it.
    private List<FingerprintUse> UsesOf(string value)
    {
        List<FingerprintUse> uses = [];
        foreach ((string path, IReadOnlyList<MarkedTest> tests) in _parsed)
        {
            foreach (MarkedTest test in tests)
            {
                if (test.Values.Contains(value, StringComparer.Ordinal))
                    uses.Add(new FingerprintUse(path, test.Name, test.Span, string.Equals(test.Fingerprint, value, StringComparison.Ordinal)));
            }
        }

        return
        [
            .. uses
                .OrderBy(u => u.Path, StringComparer.Ordinal)
                .ThenBy(u => u.Span.Line)
                .ThenBy(u => u.Span.Column)
                .ThenBy(u => u.TestName, StringComparer.Ordinal),
        ];
    }

    private SortedSet<string> Grep(List<string> values, CancellationToken cancellationToken)
    {
        SortedSet<string> paths = new(StringComparer.Ordinal);
        foreach (List<string> chunk in Chunks(values))
        {
            List<string> arguments = [.. GrepOptions];
            if (_commitSha is null)
                arguments.Add("--untracked");
            foreach (string value in chunk)
            {
                // Each value after its own -e, so one starting with a dash is a pattern.
                arguments.Add("-e");
                arguments.Add(value);
            }

            if (_commitSha is not null)
                arguments.Add(_commitSha);
            arguments.Add("--");
            arguments.AddRange(_pathspecs);

            GrepCalls++;
            GitResult result = _git.Run(_repoRoot, arguments, new GitRunOptions { NoLazyFetch = _noLazyFetch }, cancellationToken);

            // Exit 1 is "no match", not a failure. But git grep reports a blob it can't read (one
            // missing from a partial clone with lazy fetch off) as an error on stderr and still exits
            // 0 or 1, and a match in that file would be lost: a failure (XPD030), not an answer. A
            // warning (an unreadable global attributes file) loses nothing, so it doesn't count.
            string error = result.Error.Trim();
            if (result.ExitCode is not (0 or 1) || ReportsAnError(error))
                throw new GitException($"git grep failed ({result.ExitCode.ToString(CultureInfo.InvariantCulture)}): {error}");
            if (result.ExitCode == 1)
                continue;

            paths.UnionWith(Paths(result.Output.Span));
        }

        return paths;
    }

    private static bool ReportsAnError(string stderr) =>
        stderr
            .Split('\n')
            .Select(line => line.TrimStart())
            .Any(line => line.StartsWith("error:", StringComparison.Ordinal) || line.StartsWith("fatal:", StringComparison.Ordinal));

    // Values split so no call's arguments pass the budget; a value longer than it goes alone.
    private IEnumerable<List<string>> Chunks(List<string> values)
    {
        int fixedLength = _repoRoot.Length + (_commitSha?.Length ?? 0) + 64
            + GrepOptions.Sum(o => o.Length + 1)
            + _pathspecs.Sum(p => p.Length + 1);
        List<string> chunk = [];
        int length = fixedLength;
        foreach (string value in values)
        {
            int added = value.Length + 4; // "-e", two separators
            if (chunk.Count > 0 && length + added > ArgumentBudget)
            {
                yield return chunk;
                chunk = [];
                length = fixedLength;
            }

            chunk.Add(value);
            length += added;
        }

        if (chunk.Count > 0)
            yield return chunk;
    }

    // `-z -l`: one NUL-terminated name per file; a commit's names start with `<sha>:`.
    private List<string> Paths(ReadOnlySpan<byte> output)
    {
        List<string> paths = [];
        byte[] prefix = _commitSha is null ? [] : Encoding.UTF8.GetBytes(_commitSha + ":");
        while (!output.IsEmpty)
        {
            int nul = output.IndexOf((byte)0);
            ReadOnlySpan<byte> name = nul < 0 ? output : output[..nul];
            output = nul < 0 ? [] : output[(nul + 1)..];
            if (name.StartsWith(prefix))
                name = name[prefix.Length..];
            if (name.IsEmpty)
                continue;

            // A path that isn't UTF-8 can't be a repo path (Spec 012 §9.2).
            if (RawPath.FromBytes(name).Text is { } path && RepoPaths.IsRepoRelative(path))
                paths.Add(path);
        }

        return paths;
    }

    // A path counts as read only once it is parsed or deliberately skipped: after a failure, a later
    // lookup that matches it reads it again (and fails too) instead of finding it missing from _parsed.
    private void Read(List<string> paths, CancellationToken cancellationToken)
    {
        Dictionary<string, byte[]> contents = _commitSha is null ? ReadWorkingTree(paths) : ReadCommit(_commitSha, paths, cancellationToken);
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();

            // Spec 012 §9.2: over 1 MiB, binary or missing is skipped.
            if (contents.TryGetValue(path, out byte[]? bytes)
                && bytes.LongLength <= GitChangeSource.MaxBlobSize
                && SourceDecoder.Decode(bytes).Text is { } text)
            {
                IFingerprintMarkerReader reader = _readers[FileClassifier.LanguageOf(path)];
                _parsed[path] = reader.Read(new SourceFile(path, text), cancellationToken);
            }

            _read.Add(path);
        }
    }

    // Sizes first (cat-file --batch-check), then one cat-file --batch for the blobs within the limit,
    // so a huge matched file is never loaded (as the identity scan, Spec 012 §9.2). A path holding a
    // newline can't be a batch line: skipped.
    private Dictionary<string, byte[]> ReadCommit(string commitSha, List<string> paths, CancellationToken cancellationToken)
    {
        Dictionary<string, byte[]> contents = new(StringComparer.Ordinal);
        List<string> asked = [.. paths.Where(p => !p.Contains('\n', StringComparison.Ordinal))];
        if (asked.Count == 0)
            return contents;

        // One line per input line, in order: `<oid> <type> <size>`, or `<name> missing`.
        byte[] names = Encoding.UTF8.GetBytes(string.Concat(asked.Select(p => commitSha + ":" + p + "\n")));
        string[] checks = CatFile("--batch-check", names, cancellationToken).OutputText.Split('\n');
        Dictionary<string, List<string>> pathsOf = new(StringComparer.Ordinal);
        for (int i = 0; i < asked.Count && i < checks.Length; i++)
        {
            string[] fields = checks[i].Split(' ');
            if (fields.Length == 3
                && string.Equals(fields[1], "blob", StringComparison.Ordinal)
                && long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size)
                && size <= GitChangeSource.MaxBlobSize)
            {
                if (!pathsOf.TryGetValue(fields[0], out List<string>? same))
                    pathsOf[fields[0]] = same = [];
                same.Add(asked[i]);
            }
        }

        if (pathsOf.Count == 0)
            return contents;

        // Asked by id: one record per id, in order: `<oid> blob <size>\n<content>\n`.
        List<string> ids = [.. pathsOf.Keys];
        byte[] input = Encoding.UTF8.GetBytes(string.Concat(ids.Select(id => id + "\n")));
        ReadOnlySpan<byte> output = CatFile("--batch", input, cancellationToken).Output.Span;
        foreach (string id in ids)
        {
            int end = output.IndexOf((byte)'\n');
            string[] fields = end < 0 ? [] : Encoding.UTF8.GetString(output[..end]).Split(' ');

            // Anything else leaves the content's end unknown, so no later record can be trusted.
            if (fields.Length != 3
                || !string.Equals(fields[0], id, StringComparison.Ordinal)
                || !long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size)
                || size > output.Length - end - 1)
            {
                throw new GitException($"git cat-file --batch printed an unexpected record for {id}.");
            }

            output = output[(end + 1)..];
            byte[] bytes = output[..(int)size].ToArray();
            foreach (string path in pathsOf[id])
                contents[path] = bytes;
            output = output[Math.Min((int)size + 1, output.Length)..];
        }

        return contents;
    }

    private GitResult CatFile(string mode, byte[] input, CancellationToken cancellationToken)
    {
        GitResult result = _git.Run(_repoRoot, ["cat-file", mode], new GitRunOptions { Input = input, NoLazyFetch = _noLazyFetch }, cancellationToken);
        if (!result.Succeeded)
            throw new GitException($"git cat-file {mode} failed ({result.ExitCode.ToString(CultureInfo.InvariantCulture)}): {result.Error.Trim()}");
        return result;
    }

    // A file gone since grep saw it is missing, and skipped; any other IO error is the search's failure.
    private Dictionary<string, byte[]> ReadWorkingTree(List<string> paths)
    {
        Dictionary<string, byte[]> contents = new(StringComparer.Ordinal);
        foreach (string path in paths)
        {
            string full = Path.Combine(_repoRoot, path);
            FileInfo info = new(full);
            if (info.LinkTarget is not null || !info.Exists || info.Length > GitChangeSource.MaxBlobSize)
                continue;

            BeforeFileRead?.Invoke(full);
            try
            {
                contents[path] = File.ReadAllBytes(full);
            }
            catch (FileNotFoundException)
            {
                // Deleted after grep listed it.
            }
            catch (DirectoryNotFoundException)
            {
                // Its folder deleted after grep listed it.
            }
        }

        return contents;
    }
}
