// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Security;
using Microsoft.Extensions.FileSystemGlobbing;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Git;
using Xping.Core.Runs;
using Xping.Evidence.Capture;
using Xping.Evidence.Sessions;
using Xping.Session.Models;
using Xping.Session.Models.Runs;

namespace Xping.Evidence.Results;

/// <summary>Turns result patterns into files and stores, and those into sessions (Spec 023 §4).</summary>
/// <remarks>
/// Two calls, so a command builds the fingerprint lookup only when a JUnit or TRX file is listed
/// (Spec 012 §9.1, Spec 038 §4.4): <see cref="ListAsync"/> finds the files and their importers
/// without importing anything; <see cref="ImportAsync"/> imports them with the command's context.
/// </remarks>
public sealed class ResultReader
{
    // What CanRead sees of each file (IEvidenceImporter).
    private const int HeadSize = 4 * 1024;

    private readonly IReadOnlyList<IEvidenceImporter> _importers;
    private readonly SessionStoreReader _stores;
    private readonly GitRunner _git;

    /// <summary>Creates a reader.</summary>
    /// <param name="importers">Tried in this order by <c>CanRead</c>; the CLI passes session, TRX, JUnit.</param>
    /// <param name="stores">Selects a store's sessions (Spec 022 §7).</param>
    /// <param name="git">Says which capture groups are on HEAD's line of history (Spec 080 §6.2).</param>
    public ResultReader(IReadOnlyList<IEvidenceImporter> importers, SessionStoreReader stores, GitRunner? git = null)
    {
        ArgumentNullException.ThrowIfNull(importers);
        ArgumentNullException.ThrowIfNull(stores);
        _importers = importers;
        _stores = stores;
        _git = git ?? new GitRunner();
    }

    /// <summary>Expands the patterns, reads each file's head and picks its importer (§4.1–§4.3).</summary>
    /// <param name="patterns">
    /// <see cref="ConfigPrecedence.Results"/>. No patterns: the store
    /// <see cref="SessionStores.Find(string, string?)"/> gives, if any.
    /// </param>
    /// <param name="startDirectory">As <see cref="SessionStores.Find(string, string?)"/>.</param>
    /// <param name="explicitStore">As <see cref="SessionStores.Find(string, string?)"/>.</param>
    /// <param name="run">
    /// The context's run; null locally. With one and no <c>--results</c>, this run's capture groups
    /// replace config <c>results</c> and the store (Spec 080 §6.3).
    /// </param>
    /// <param name="ct">Cancels the listing.</param>
    /// <param name="captureGroups">
    /// Whether the repository's capture folder is looked at when there is no <c>--results</c>.
    /// <c>capture</c> itself passes <see langword="false"/> (Spec 080 §4.3).
    /// </param>
    /// <returns>The files in file order, the stores, the capture groups, and the listing's diagnostics.</returns>
    public async Task<ResultListing> ListAsync(
        ResultPatterns patterns,
        string startDirectory,
        string? explicitStore,
        RunContext? run,
        CancellationToken ct,
        bool captureGroups = true)
    {
        ArgumentNullException.ThrowIfNull(patterns);
        ArgumentException.ThrowIfNullOrEmpty(startDirectory);

        var line = new CommitLine(_git, startDirectory, ct);
        var expansion = new Expansion(patterns, run, line.Holds);
        bool newer = false;
        if (captureGroups && !patterns.FromCommandLine && ReadsCaptureFolder(expansion, run))
        {
            // Spec 080 §6.3: capture read config results and the store for this run already. Reading
            // them again would add files written outside the captured run.
            string? notRead = patterns.Patterns.Count == 0 ? SessionStores.Find(startDirectory, explicitStore) : null;
            if (run is null)
            {
                newer = notRead is not null;
                if (notRead is not null)
                    expansion.Stores.Add(Path.GetFullPath(notRead));
            }
            else if (patterns.Patterns.Count > 0 || Directory.Exists(notRead))
            {
                expansion.Diagnostics.Add(ImportDiagnostics.ResultsFromCaptureOnly(patterns.Patterns, notRead));
            }
        }
        else if (patterns.Patterns.Count == 0)
        {
            if (SessionStores.Find(startDirectory, explicitStore) is { } store)
                expansion.Stores.Add(Path.GetFullPath(store));
        }
        else
        {
            for (int i = 0; i < patterns.Patterns.Count; i++)
                expansion.Expand(i);
        }

        List<ListedFile> files = [];
        var unrecognized = new List<string>[patterns.Patterns.Count];
        foreach ((string path, Origins origins) in expansion.Found.OrderBy(f => f.Key, StringComparer.Ordinal))
        {
            ct.ThrowIfCancellationRequested();
            IEvidenceImporter? importer = await PickAsync(path, origins, expansion.Diagnostics, ct).ConfigureAwait(false);
            if (importer is not null)
            {
                files.Add(new ListedFile(path, importer, origins.Literal, origins.WalkOnly));
            }
            else if (!origins.Literal && !origins.Failed)
            {
                foreach (int pattern in origins.Patterns)
                    (unrecognized[pattern] ??= []).Add(path);
            }
        }

        for (int i = 0; i < unrecognized.Length; i++)
        {
            if (unrecognized[i] is { } paths)
                expansion.Diagnostics.Add(ImportDiagnostics.ResultFilesNotRecognized(patterns.Patterns[i], paths));
        }

        return new ResultListing(
            files,
            [.. expansion.Stores.Order(StringComparer.Ordinal)],
            expansion.Captures(),
            expansion.Diagnostics)
        {
            NewerOfGroupsAndStore = newer,
        };
    }

    // Selects from the repository's capture folder; whether any group is read. Without a run, config
    // patterns (--provider none) are read as before: only check --local, which has none, reads groups.
    private static bool ReadsCaptureFolder(Expansion expansion, RunContext? run)
    {
        ResultPatterns patterns = expansion.Patterns;
        return (run is not null || patterns.Patterns.Count == 0)
            && expansion.SelectCaptures(CaptureGroups.FolderOf(patterns.BaseDirectory));
    }

    /// <summary>Imports the listed files and runs store selection (§4.4).</summary>
    /// <param name="listing">What <see cref="ListAsync"/> returned.</param>
    /// <param name="context">The one context the command built (Specs 008, 012).</param>
    /// <param name="ct">Cancels the import.</param>
    /// <returns>The sessions, the files read and every diagnostic, the listing's first.</returns>
    public async Task<ResultRead> ImportAsync(ResultListing listing, ImportContext context, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(listing);
        ArgumentNullException.ThrowIfNull(context);

        var results = new ImportResult[listing.Files.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, listing.Files.Count),
            new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = Environment.ProcessorCount },
            async (i, token) =>
            {
                ListedFile file = listing.Files[i];
                results[i] = await file.Importer.ImportAsync(file.Path, context, token).ConfigureAwait(false);
            }).ConfigureAwait(false);

        List<RunInput> inputs = [];
        List<ResultFile> files = [];
        List<Diagnostic> diagnostics = [.. listing.Diagnostics];
        for (int i = 0; i < results.Length; i++)
        {
            ListedFile file = listing.Files[i];
            ImportResult result = results[i];
            bool failed = result.HasErrors;

            // A walk is whatever is in the folder, test fixtures and old files included: a file that
            // can't be imported there must not fail the check (§4.3). Its errors become one XPD041.
            if (file.FromWalk && failed)
            {
                diagnostics.AddRange(result.Diagnostics.Where(d => d.Severity != DiagnosticSeverity.Error));
                diagnostics.Add(ImportDiagnostics.ResultFileSkipped(
                    file.Path,
                    string.Join(" ", result.Diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error).Select(d => d.Message))));
            }
            else
            {
                diagnostics.AddRange(result.Diagnostics);
            }

            inputs.AddRange(result.Sessions.Select(s => new RunInput(s, file.Path)));
            files.Add(new ResultFile(
                Display(file.Path, context.RepositoryRoot),
                file.Importer.Format,
                failed ? ResultFileState.Failed : ResultFileState.Imported,
                result.Sessions.Count,
                result.Sessions.Sum(s => s.Executions.Count)));
        }

        List<(string Directory, StoreSelection Selection)> stores = [];
        foreach (string store in listing.Stores)
        {
            StoreSelection selection = await _stores.SelectAsync(store, context, ct).ConfigureAwait(false);
            stores.Add((store, WithoutCaptured(store, selection, listing)));
        }

        IReadOnlyList<CaptureSelection> groups = listing.Groups;
        if (listing.NewerOfGroupsAndStore)
        {
            // Spec 080 §6.3, one and never both: the store when it holds a run that started after the
            // newest group ended, else the groups.
            DateTime? ended = CaptureGroups.Newest(groups.SelectMany(g => g.Groups))?.Summary.EndedAt;
            if (stores.Exists(s => s.Selection.Sessions.Any(session => StartOf(session) > ended)))
                groups = [];
            else
                stores = [];
        }

        foreach (CaptureSelection selection in groups)
        {
            CaptureRead read = await CaptureReader.ReadAsync(selection, context, ct).ConfigureAwait(false);
            diagnostics.AddRange(read.Diagnostics);
            inputs.AddRange(read.Sessions.Select(s => new RunInput(s.Session, s.File)));
            files.AddRange(read.Sessions.Select(s => new ResultFile(
                Display(s.File, context.RepositoryRoot),
                EvidenceFormat.XpingSession,
                ResultFileState.Imported,
                1,
                s.Session.Executions.Count)));
            files.AddRange(read.FailedFiles.Select(f => new ResultFile(
                Display(f, context.RepositoryRoot), EvidenceFormat.XpingSession, ResultFileState.Failed, 0, 0)));
        }

        foreach ((_, StoreSelection selection) in stores)
        {
            diagnostics.AddRange(selection.Diagnostics);
            for (int i = 0; i < selection.Sessions.Count; i++)
            {
                TestSession session = selection.Sessions[i];
                inputs.Add(new RunInput(session, selection.Files[i]));
                files.Add(new ResultFile(
                    Display(selection.Files[i], context.RepositoryRoot),
                    EvidenceFormat.XpingSession,
                    ResultFileState.Imported,
                    1,
                    session.Executions.Count));
            }
        }

        return new ResultRead(inputs, files, diagnostics);
    }

    private static DateTime? StartOf(TestSession session) => session.StartedAt ?? session.EndedAt;

    // Spec 080 §6.3: a store session that started while a selected group was captured is the first
    // run's again (same id), or one a re-run wrote, which would read as a second run of the job. With
    // `.xping` named, only its own groups count; locally, the groups the store is weighed against.
    private static StoreSelection WithoutCaptured(string store, StoreSelection selection, ResultListing listing)
    {
        string? home = Path.GetDirectoryName(store);
        CaptureSummaryHead[] captured =
        [
            .. listing.Groups
                .SelectMany(g => g.Groups)
                .Where(g => listing.NewerOfGroupsAndStore
                    || (Path.GetDirectoryName(g.Directory) is { } folder
                        && CaptureGroups.IsCaptureFolder(new DirectoryInfo(folder))
                        && string.Equals(Path.GetDirectoryName(folder), home, StringComparison.Ordinal)))
                .Select(g => g.Summary),
        ];
        if (captured.Length == 0)
            return selection;

        bool Captured(TestSession session) =>
            StartOf(session) is { } start && captured.Any(g => start >= g.StartedAt && start <= g.EndedAt);

        int[] kept = [.. Enumerable.Range(0, selection.Sessions.Count).Where(i => !Captured(selection.Sessions[i]))];
        HashSet<string> dropped = new(selection.Files.Except(kept.Select(i => selection.Files[i])), StringComparer.Ordinal);
        return selection with
        {
            Sessions = [.. kept.Select(i => selection.Sessions[i])],
            Files = [.. kept.Select(i => selection.Files[i])],
            Diagnostics = [.. selection.Diagnostics.Where(d => d.File is null || !dropped.Contains(d.File))],
        };
    }

    // §4.3: the first importer that reads the head. Null when none does or the head can't be read,
    // with the diagnostic the file's origin calls for.
    private async Task<IEvidenceImporter?> PickAsync(string path, Origins origins, List<Diagnostic> diagnostics, CancellationToken ct)
    {
        // An empty file is an error unless only a walk found it; a head that can't be read is one
        // only for a literal file (§4.3): a locked file in a globbed tree must not fail the check.
        void Unreadable(string reason, bool skip)
        {
            origins.Failed = true;
            diagnostics.Add(skip
                ? ImportDiagnostics.ResultFileSkipped(path, reason)
                : ImportDiagnostics.Unreadable(path, reason));
        }

        byte[] head;
        try
        {
            // A zero-length file is never opened. It is empty (a crashed writer often leaves one),
            // or not a regular file at all: .NET reports pipes, sockets and devices with length 0
            // and can't tell them apart, and opening a pipe blocks until something writes to it.
            if (new FileInfo(path).Length == 0)
            {
                Unreadable("it is empty.", skip: origins.WalkOnly);
                return null;
            }

            FileStream stream = new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, bufferSize: 1, FileOptions.Asynchronous);
            await using (stream.ConfigureAwait(false))
            {
                head = new byte[HeadSize];
                int read = 0;
                while (read < head.Length)
                {
                    int n = await stream.ReadAsync(head.AsMemory(read), ct).ConfigureAwait(false);
                    if (n == 0)
                        break;
                    read += n;
                }

                Array.Resize(ref head, read);
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or SecurityException
                                       or ArgumentException or NotSupportedException)
        {
            Unreadable(e switch
            {
                FileNotFoundException or DirectoryNotFoundException => "it doesn't exist.",
                UnauthorizedAccessException => "access was denied.",
                _ => e.Message,
            }, skip: !origins.Literal);
            return null;
        }

        IEvidenceImporter? importer = _importers.FirstOrDefault(i => i.CanRead(path, head));
        if (importer is null && origins.Literal)
            diagnostics.Add(ImportDiagnostics.FormatUnknown(path));

        return importer;
    }

    // Repository-relative with '/' when under the root, else the full path (§4.4).
    private static string Display(string path, string? repositoryRoot)
    {
        if (repositoryRoot is null)
            return path;

        string relative = Path.GetRelativePath(Path.GetFullPath(repositoryRoot), path);
        bool outside = relative == "."
            || Path.IsPathRooted(relative)
            || relative == ".."
            || relative.StartsWith("../", StringComparison.Ordinal)
            || relative.StartsWith("..\\", StringComparison.Ordinal);
        return outside ? path : relative.Replace('\\', '/');
    }

    // How a file was found, over every pattern that found it.
    private sealed class Origins
    {
        public bool Literal { get; set; }

        public bool Glob { get; set; }

        public bool Walk { get; set; }

        public bool WalkOnly => Walk && !Glob && !Literal;

        // Its head was empty or couldn't be read: already reported.
        public bool Failed { get; set; }

        // The non-literal patterns that found it, for XPD037.
        public SortedSet<int> Patterns { get; } = [];
    }

    // §4.2: the files, stores and capture groups the patterns name.
    private sealed class Expansion(ResultPatterns patterns, RunContext? run, Func<string?, bool> isOnHeadsLine)
    {
        // Every group named or walked into, by folder.
        private readonly SortedDictionary<string, CaptureGroup> _groups = new(StringComparer.Ordinal);

        // Every capture folder, with its selection. Read once, so its diagnostics come once.
        private readonly SortedDictionary<string, CaptureSelection> _captures = new(StringComparer.Ordinal);

        private readonly HashSet<string> _groupsRead = new(StringComparer.Ordinal);

        public ResultPatterns Patterns => patterns;

        public Dictionary<string, Origins> Found { get; } = new(StringComparer.Ordinal);

        public HashSet<string> Stores { get; } = new(StringComparer.Ordinal);

        public List<Diagnostic> Diagnostics { get; } = [];

        public void Expand(int index)
        {
            string pattern = patterns.Patterns[index];
            if (!patterns.FromCommandLine)
            {
                // Config patterns were checked by Spec 005 §7 and are globs at the repo root.
                Glob(index, pattern, Path.GetFullPath(patterns.BaseDirectory), pattern);
                return;
            }

            if (ResultPatternSyntax.Validate(pattern) is { } invalid)
            {
                Diagnostics.Add(invalid);
                return;
            }

            (string prefix, string? glob) = ResultPatternSyntax.Split(ResultPatternSyntax.Normalize(pattern));
            if (glob is not null)
            {
                Glob(index, pattern, Path.GetFullPath(prefix.Length == 0 ? "." : prefix, patterns.BaseDirectory), glob);
                return;
            }

            string full = Path.TrimEndingDirectorySeparator(Path.GetFullPath(prefix, patterns.BaseDirectory));
            if (Directory.Exists(full))
            {
                // `.xping` is walked: its store and its capture folder are both read (Spec 080 §6.3).
                var directory = new DirectoryInfo(full);
                if (!string.Equals(directory.Name, ResultFileSystem.StoreDirectoryName, StringComparison.Ordinal)
                    && SessionStores.TryGetSessionsDirectory(full, out string? sessions))
                {
                    Stores.Add(sessions);
                }
                else
                {
                    Walk(index, directory);
                }
            }
            else if (File.Exists(full))
            {
                Add(full, index, o => o.Literal = true);
            }
            else
            {
                Diagnostics.Add(ImportDiagnostics.Unreadable(full, "it doesn't exist."));
            }
        }

        // Spec 080 §6.2. Whether any group is read.
        public bool SelectCaptures(string folder)
        {
            if (!_captures.TryGetValue(folder, out CaptureSelection? selection))
                _captures[folder] = selection = CaptureGroups.Select(folder, run, isOnHeadsLine, Diagnostics);
            return selection.Groups.Count > 0;
        }

        // A group read whole is not also read through a selection, which may drop some of it.
        public IReadOnlyList<CaptureSelection> Captures() =>
        [
            .. _groups.Values.Select(g => new CaptureSelection(
                null, CaptureSelectionMode.Whole, [g], new Dictionary<SessionSkipReason, int>())),
            .. _captures.Values
                .Select(s => s with { Groups = [.. s.Groups.Where(g => !_groups.ContainsKey(g.Directory))] })
                .Where(s => s.Groups.Count > 0 || s.NotSelected.Count > 0),
        ];

        private void Glob(int index, string pattern, string directory, string glob)
        {
            var matcher = new Matcher(StringComparison.Ordinal);
            matcher.AddInclude(glob);
            var root = new DirectoryInfo(directory);
            int matched = 0;
            foreach (var match in matcher.Execute(new GlobDirectory(root)).Files)
            {
                Add(Path.GetFullPath(Path.Combine(directory, match.Path)), index, o => o.Glob = true);
                matched++;
            }

            if (matched == 0)
                Diagnostics.Add(ImportDiagnostics.ResultPatternMatchedNothing(pattern, directory));
        }

        // §4.2.1. The root is visited like any directory below it, so passing `.xping` without a
        // sessions/ still never reads its files.
        private void Walk(int index, DirectoryInfo directory)
        {
            if (string.Equals(directory.Name, ResultFileSystem.GitDirectoryName, StringComparison.Ordinal))
                return;

            if (string.Equals(directory.Name, ResultFileSystem.StoreDirectoryName, StringComparison.Ordinal))
            {
                string sessions = Path.Combine(directory.FullName, "sessions");
                if (Directory.Exists(sessions))
                    Stores.Add(sessions);

                SelectCaptures(Path.Combine(directory.FullName, CaptureGroups.FolderName));
                return;
            }

            if (CaptureGroups.IsCaptureFolder(directory))
            {
                SelectCaptures(directory.FullName);
                return;
            }

            if (CaptureGroups.IsGroup(directory.FullName))
            {
                string group = Path.TrimEndingDirectorySeparator(directory.FullName);
                if (_groupsRead.Add(group) && CaptureGroups.Read(group, Diagnostics) is { IsEmpty: false } read)
                    _groups[group] = read;
                return;
            }

            foreach (FileSystemInfo entry in ResultFileSystem.List(directory))
            {
                if (entry is DirectoryInfo child)
                {
                    if (ResultFileSystem.MayEnter(child))
                        Walk(index, child);
                }
                else if (entry is FileInfo file)
                {
                    Add(file.FullName, index, o => o.Walk = true);
                }
            }
        }

        private void Add(string path, int index, Action<Origins> mark)
        {
            if (!Found.TryGetValue(path, out Origins? origins))
                Found[path] = origins = new Origins();

            mark(origins);
            if (!origins.Literal)
                origins.Patterns.Add(index);
        }
    }
}
