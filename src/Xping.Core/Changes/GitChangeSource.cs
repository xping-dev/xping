// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Git;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Changes;

/// <summary>Builds the change set from git (Spec 011 §4, §5, §7, §8).</summary>
public sealed class GitChangeSource
{
    /// <summary>The most deepening rounds, base resolution and §8's walk together (§4.3).</summary>
    public const int MaxDeepenRounds = 3;

    /// <summary>The largest blob whose text is loaded, in bytes (§7.3).</summary>
    public const long MaxBlobSize = 1024 * 1024;

    /// <summary>The most files with text in analyzed languages (§7.3). Provisional.</summary>
    public const int FileCap = 500;

    /// <summary>The most commits listed (§8).</summary>
    public const int MaxCommits = 250;

    private const string LogFormat =
        "--format=%ae%x00%ce%x00%(trailers:key=Co-authored-by,valueonly,unfold,separator=%x1f)%x00%B";

    // §4.3: depths counted from B and H, bounded by rounds so a checkout always gives the same
    // answer. --depth, not --deepen: Azure Repos refuses --deepen (Spec 048 §16).
    private static readonly int[] Depths = [100, 500, 2100];

    private readonly GitRunner _git;

    /// <summary>Initializes a new instance.</summary>
    /// <param name="git">The runner every call goes through.</param>
    public GitChangeSource(GitRunner git)
    {
        ArgumentNullException.ThrowIfNull(git);
        _git = git;
    }

    /// <summary>
    /// Finds the base B, the merge base M and the head H (§4), deepening a shallow CI clone when
    /// needed, and checks HEAD against the provider (§4.4).
    /// </summary>
    /// <param name="request">The request.</param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <returns>The range; null when no diff is expected and there is no base input (§3).</returns>
    /// <exception cref="ChangeSetException">XPD024: the base can't be found, or git failed.</exception>
    public ChangeRange? Resolve(ChangeRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        Repo repo = new(_git, request.RepoRoot, NoLazyFetch(request), cancellationToken);
        bool fetch = request.AllowFetch && request.Mode == ChangeMode.Commits;

        string head = ResolveHead(repo, request.Head);
        List<string> parents = repo.Parents(head);
        List<Diagnostic> diagnostics = [];
        CheckHead(request, head, parents, diagnostics);

        BaseSource? source = BaseSelection.Choose(request, head, parents);
        if (source is null)
        {
            return request.DiffExpected
                ? throw Fail("This is a pull request or merge-queue run, but nothing names its base: no --base, no provider "
                    + "merge commit at HEAD, and no diff base from the CI provider. Pass --base <ref>.")
                : null;
        }

        (string baseSha, string? baseRef) = source.Value switch
        {
            BaseSource.FirstParent => (FirstParentOf(repo, head, parents, fetch), null),
            BaseSource.Explicit => (ExplicitBase(repo, request.ExplicitBase!, fetch), request.ExplicitBase),
            BaseSource.ProviderMergeCommit => (EnsureCommit(repo, parents[0], "the first parent of the provider's merge commit", fetch), null),
            BaseSource.DiffBaseSha => (DiffBaseSha(repo, request.DiffBaseSha!, fetch), null),
            BaseSource.DiffBaseRef => (DiffBaseRef(repo, request.DiffBaseRef!, fetch), "origin/" + request.DiffBaseRef),
            BaseSource.OriginDefault => OriginDefault(repo),
            _ => throw new InvalidOperationException($"Unknown base source {source.Value}."),
        };

        int rounds = 0;
        string mergeBase = source == BaseSource.FirstParent
            ? baseSha
            : FindMergeBase(repo, baseSha, head, fetch, ref rounds);

        if (source == BaseSource.ProviderMergeCommit && fetch)
            DeepenToPullRequestFork(repo, parents, head, ref rounds);

        return new ChangeRange(baseSha, mergeBase, head, request.Mode, source.Value, baseRef, rounds, diagnostics);
    }

    /// <summary>A file's text at a commit (Spec 005 §10).</summary>
    /// <param name="repoRoot">The repo root.</param>
    /// <param name="commitSha">The commit.</param>
    /// <param name="path">A repo-relative path.</param>
    /// <param name="allowFetch">
    /// CI <c>Commits</c> mode: a partial clone may fetch the blob lazily from <c>origin</c> (§9).
    /// Otherwise <c>GIT_NO_LAZY_FETCH</c> is set and a missing blob gets the refetch hint.
    /// </param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <returns>The text, CRLF read as LF; null when the commit has no such file.</returns>
    /// <exception cref="ChangeSetException">The commit itself is missing, or git failed.</exception>
    public string? ReadFile(string repoRoot, string commitSha, string path, bool allowFetch, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(repoRoot);
        ArgumentException.ThrowIfNullOrEmpty(commitSha);
        ArgumentNullException.ThrowIfNull(path);
        if (!RepoPaths.IsRepoRelative(path))
            return null;

        Repo repo = new(_git, repoRoot, noLazyFetch: !allowFetch, cancellationToken);
        string commit = repo.ResolveCommit(commitSha)
            ?? throw Fail($"Commit {PathText.Escape(commitSha)} is not in this clone, so {PathText.Escape(path)} can't be read at it.");

        // Literal pathspecs, so a path with glob characters names only itself.
        GitResult tree = repo.Run(
            ["ls-tree", "-z", "--full-tree", commit, "--", path],
            new GitRunOptions { Environment = new Dictionary<string, string>(StringComparer.Ordinal) { ["GIT_LITERAL_PATHSPECS"] = "1" } });
        if (!tree.Succeeded)
            throw Fail($"git ls-tree failed at {commit}: {tree.Error.Trim()}");

        foreach (string entry in tree.OutputText.Split('\0', StringSplitOptions.RemoveEmptyEntries))
        {
            // <mode> SP <type> SP <id> TAB <path>
            int tab = entry.IndexOf('\t', StringComparison.Ordinal);
            if (tab < 0 || !string.Equals(entry[(tab + 1)..], path, StringComparison.Ordinal))
                continue;
            string[] fields = entry[..tab].Split(' ');
            if (fields.Length != 3 || fields[1] != "blob" || fields[0] is "120000")
                return null;

            byte[] bytes = repo.ReadBlobs([fields[2]], AllowFetchHint(repo, allowFetch))[fields[2]];
            LoadedSide side = SourceDecoder.Decode(bytes);

            // A file with a NUL byte is still handed over as text, so a reader reports it as broken
            // rather than as absent.
            return side.Text ?? Encoding.UTF8.GetString(bytes).Replace("\r\n", "\n", StringComparison.Ordinal);
        }

        return null;
    }

    /// <summary>
    /// Lists the changed files with their text (§5, §7) and the commits (§8) for a range from
    /// <see cref="Resolve"/>.
    /// </summary>
    /// <param name="request">The request <see cref="Resolve"/> was given.</param>
    /// <param name="range">The range.</param>
    /// <param name="options">The base side's classification options (§6.3).</param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <returns>The change set.</returns>
    /// <exception cref="ChangeSetException">XPD024: git failed, or a blob can't be read.</exception>
    public ChangeSet Load(ChangeRequest request, ChangeRange range, ClassificationOptions options, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(range);
        ArgumentNullException.ThrowIfNull(options);

        bool workingTree = range.Mode == ChangeMode.WorkingTree;
        Repo repo = new(_git, request.RepoRoot, NoLazyFetch(request), cancellationToken);

        // WorkingTree drops <H>: M against the working tree. Porcelain diff would refresh and write
        // the index on stat-only changes; Xping never writes the repo (§5, Spec 039).
        List<string> arguments =
        [
            "diff", "--raw", "-z", "--no-abbrev", "--no-ext-diff", "--no-textconv", "--no-color",
            "--ignore-submodules=all", "--find-renames=50%", "-l1000", range.MergeBaseSha,
        ];
        if (!workingTree)
            arguments.Add(range.HeadSha);
        arguments.Add("--");
        GitResult diff = repo.Run(
            arguments,
            workingTree ? new GitRunOptions { Config = [new("diff.autoRefreshIndex", "false")] } : null);
        if (!diff.Succeeded)
            throw Fail($"git diff {range.MergeBaseSha} {(workingTree ? "(working tree)" : range.HeadSha)} failed: {diff.Error.Trim()}");

        ChangePlan plan = ChangePlanner.Plan(RawDiffParser.Parse(diff.Output.Span), options);
        HashSet<string> untracked = new(StringComparer.Ordinal);
        if (workingTree)
        {
            List<RawPath> others = ListUntracked(repo);
            untracked.UnionWith(others.Select(p => p.Text).OfType<string>());
            plan = ChangePlanner.AddUntracked(plan, others, options, range.HeadSha.Length);
            plan = plan with { Files = HeadsNotInTheRepo(repo, plan.Files) };
        }

        Dictionary<PlannedFile, ContentOmitted> wholeFile = WholeFileOmissions(plan.Files, options, out List<string> cappedProduction);
        IReadOnlyList<ChangedFile> files = LoadFiles(repo, plan.Files, wholeFile, request.AllowFetch);
        bool hasUncommitted = workingTree && HasUncommitted(repo, files, untracked);

        (IReadOnlyList<CommitInfo> commits, bool complete) = ReadCommits(repo, range);

        List<Diagnostic> diagnostics = [.. range.Diagnostics];
        if (ChangePlanner.SkippedDiagnostic(plan.UnusablePaths, cappedProduction) is { } skipped)
            diagnostics.Add(skipped);

        // git says so on stderr, read under LC_ALL=C (§5).
        if (diff.Error.Contains("rename detection was skipped", StringComparison.Ordinal))
        {
            diagnostics.Add(DiagnosticCodes.Create(
                DiagnosticCodes.RenameDetectionSkipped,
                "git skipped rename detection: the change has too many added and deleted files. Renamed files are read as deleted and added."));
        }

        return new ChangeSet(range, files, commits, complete, diagnostics, hasUncommitted);
    }

    /// <summary>The arguments of every fetch (§4.1): no tags, no submodules, no FETCH_HEAD, depth only on a shallow clone.</summary>
    /// <param name="shallow">Whether the repo is shallow.</param>
    /// <param name="depth">The depth to fetch to, from the commits fetched; null: depth 1.</param>
    /// <param name="refspecs">What to fetch from <c>origin</c>.</param>
    /// <returns>The arguments.</returns>
    internal static IReadOnlyList<string> FetchArguments(bool shallow, int? depth, IReadOnlyList<string> refspecs)
    {
        List<string> arguments = ["fetch", "--no-tags", "--no-recurse-submodules", "--no-write-fetch-head"];

        // A full clone on a persistent agent must never turn shallow.
        if (shallow)
            arguments.Add(string.Create(CultureInfo.InvariantCulture, $"--depth={depth ?? 1}"));
        arguments.Add("origin");
        arguments.AddRange(refspecs);
        return arguments;
    }

    // Outside CI Commits mode a partial clone never fetches a blob (§9).
    private static bool NoLazyFetch(ChangeRequest request) => !(request.AllowFetch && request.Mode == ChangeMode.Commits);

    private static string ResolveHead(Repo repo, string? head)
    {
        string name = head ?? "HEAD";
        GitResult result = repo.Run(["rev-parse", "--verify", "--quiet", "--end-of-options", name + "^{commit}"]);
        if (result.Succeeded && result.FirstLine.Length > 0)
            return result.FirstLine;
        if (result.Error.Contains("not a git repository", StringComparison.Ordinal))
            throw Fail($"{PathText.Escape(repo.Root)} is not a git repository. Run xping in the repository's checkout.");
        if (result.ExitCode is not (0 or 1))
            throw Fail($"git rev-parse failed: {result.Error.Trim()}");
        return head is null
            ? throw Fail("There is no commit at HEAD: the repository has no commits yet.")
            : throw Fail($"The head {PathText.Escape(head)} is not a commit.");
    }

    // §4.4: HEAD wins for the diff either way.
    private static void CheckHead(ChangeRequest request, string head, IReadOnlyList<string> parents, List<Diagnostic> diagnostics)
    {
        if (request.Head is not null || request.Mode != ChangeMode.Commits)
            return;

        string? prHead = request.PullRequestHeadSha;
        if (request.ProviderCommitSha is { Length: > 0 } provider)
        {
            // A workflow that checks out the PR head on purpose is common and not worth a warning.
            if (!SameSha(head, provider) && !SameSha(head, prHead))
            {
                diagnostics.Add(DiagnosticCodes.Create(
                    DiagnosticCodes.HeadMismatch,
                    $"HEAD is {head}, but the CI provider says it checked out {PathText.Escape(provider)}. HEAD is what gets checked."));
            }

            return;
        }

        if (request.DiffExpected && prHead is { Length: > 0 }
            && !SameSha(head, prHead) && !parents.Any(p => SameSha(p, prHead)))
        {
            diagnostics.Add(DiagnosticCodes.Create(
                DiagnosticCodes.HeadMismatch,
                $"HEAD is {head}, which is neither the pull request's head {PathText.Escape(prHead)} nor a merge with it as a parent: "
                + "the job most likely checked out the base branch, so the diff would be empty. Check out the pull request's head. "
                + "HEAD is what gets checked."));
        }
    }

    private static bool SameSha(string a, string? b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);

    private static string FirstParentOf(Repo repo, string head, List<string> parents, bool fetch) =>
        parents.Count == 0
            ? throw Fail($"HEAD {head} has no parent, so there is no first parent to compare it with.")
            : EnsureCommit(repo, parents[0], "the first parent of HEAD", fetch);

    private static string ExplicitBase(Repo repo, string value, bool fetch)
    {
        string? sha = repo.ResolveCommit(value);

        // Only a full SHA is fetched: a ref name (origin/main, a tag) must resolve locally.
        if (sha is null && fetch && IsFullSha(value))
        {
            Fetch(repo, depth: null, [value]);
            sha = repo.ResolveCommit(value);
        }

        return sha ?? throw Fail(
            $"--base {PathText.Escape(value)} is not a commit in this clone"
            + (fetch && IsFullSha(value) ? ", even after fetching it from origin" : string.Empty)
            + ". Pass a branch, tag or SHA this checkout has.");
    }

    private static string DiffBaseSha(Repo repo, string sha, bool fetch) =>
        IsFullSha(sha)
            ? EnsureCommit(repo, sha, "the CI provider's diff base", fetch)
            : throw Fail($"The CI provider's diff base {PathText.Escape(sha)} is not a full commit SHA. Pass --base <ref>.");

    private static string DiffBaseRef(Repo repo, string branch, bool fetch)
    {
        string local = "refs/remotes/origin/" + branch;
        if (!repo.Run(["check-ref-format", "refs/heads/" + branch]).Succeeded)
            throw Fail($"The CI provider's target branch {PathText.Escape(branch)} is not a valid branch name. Pass --base <ref>.");

        string? sha = repo.ResolveCommit(local);
        if (sha is null && fetch)
        {
            Fetch(repo, depth: null, [$"+refs/heads/{branch}:{local}"]);
            sha = repo.ResolveCommit(local);
        }

        return sha ?? throw Fail(
            $"The target branch origin/{PathText.Escape(branch)} is not in this clone"
            + (fetch ? ", even after fetching it from origin" : string.Empty)
            + ". Fetch it, or pass --base <ref>.");
    }

    // §4.1 rule 5: the remote's default branch, not the branch's upstream, which hides pushed commits (Q21).
    private static (string Sha, string? Ref) OriginDefault(Repo repo)
    {
        const string OriginHead = "refs/remotes/origin/HEAD";
        string sha = repo.ResolveCommit(OriginHead) ?? throw Fail(
            "There is no origin/HEAD in this clone, so the default branch to compare with is unknown. "
            + "Run git remote set-head origin --auto, or pass --base <ref>.");

        GitResult target = repo.Run(["symbolic-ref", "--quiet", "--short", OriginHead]);
        return (sha, target.Succeeded && target.FirstLine.Length > 0 ? target.FirstLine : "origin/HEAD");
    }

    // B from rules 0, 2 and 3 may be missing from a shallow CI checkout: fetched once (§4.1).
    private static string EnsureCommit(Repo repo, string sha, string what, bool fetch)
    {
        if (repo.ResolveCommit(sha) is { } present)
            return present;
        if (fetch)
        {
            Fetch(repo, depth: null, [sha]);
            if (repo.ResolveCommit(sha) is { } fetched)
                return fetched;
        }

        throw Fail(
            $"The base commit {PathText.Escape(sha)} ({what}) is not in this clone"
            + (fetch ? ", even after fetching it from origin" : string.Empty)
            + $". {DepthHint}");
    }

    private static string FindMergeBase(Repo repo, string baseSha, string head, bool fetch, ref int rounds)
    {
        while (true)
        {
            GitResult result = repo.Run(["merge-base", baseSha, head]);
            if (result.Succeeded && result.FirstLine.Length > 0)
                return result.FirstLine;
            if (result.ExitCode != 1)
                throw Fail($"git merge-base {baseSha} {head} failed: {result.Error.Trim()}");

            if (!repo.IsShallow())
                throw Fail($"The base {baseSha} and HEAD {head} share no history: there is no merge base. Pass --base with a commit on the same history.");
            if (!fetch)
            {
                throw Fail($"The merge base of {baseSha} and {head} is beyond this shallow clone's history, and this mode never fetches. "
                    + "Fetch more history (git fetch --unshallow) and run again.");
            }

            if (rounds == MaxDeepenRounds)
            {
                throw Fail($"No merge base of {baseSha} and {head} after deepening the shallow clone {MaxDeepenRounds} times "
                    + string.Create(CultureInfo.InvariantCulture, $"(to {Depths[^1]} commits). ")
                    + DepthHint);
            }

            Fetch(repo, Depths[rounds], [baseSha, head]);
            rounds++;
        }
    }

    // §8: under rule 2 the walk down H^2 must reach the fork point, or git log lists target
    // commits as the PR's. A failure here loses only the commits, never the diff.
    private static void DeepenToPullRequestFork(Repo repo, List<string> parents, string head, ref int rounds)
    {
        while (rounds < MaxDeepenRounds && !repo.Run(["merge-base", parents[0], parents[1]]).Succeeded && repo.IsShallow())
        {
            try
            {
                Fetch(repo, Depths[rounds], [parents[0], head]);
            }
            catch (ChangeSetException)
            {
                return;
            }

            rounds++;
        }
    }

    private static void Fetch(Repo repo, int? depth, IReadOnlyList<string> refspecs)
    {
        GitResult result = repo.Run(
            FetchArguments(repo.IsShallow(), depth, refspecs),
            new GitRunOptions { Timeout = GitRunner.FetchTimeout });
        if (result.Succeeded)
            return;

        string message = $"git fetch from origin failed: {result.Error.Trim()}";
        if (IsAuthFailure(result.Error))
        {
            message += " The checkout's credentials may be gone: keep them (persist-credentials: true on GitHub, "
                + "persistCredentials: true on Azure DevOps), or check out with more history.";
        }

        throw Fail(message);
    }

    private static bool IsAuthFailure(string error) =>
        AuthFailureMarkers.Any(marker => error.Contains(marker, StringComparison.OrdinalIgnoreCase));

    // What git and the common hosts print, under LC_ALL=C, when the checkout's credentials are gone.
    private static readonly string[] AuthFailureMarkers =
    [
        "Authentication failed", "could not read Username", "could not read Password", "terminal prompts disabled",
        "Permission denied", "correct access rights", "returned error: 401", "returned error: 403", "HTTP Basic: Access denied",
    ];

    private const string DepthHint =
        "Check out with more history: fetch-depth: 0 on GitHub, GIT_DEPTH: 0 on GitLab, fetchDepth: 0 on Azure DevOps.";

    private static bool IsFullSha(string value) =>
        value.Length is 40 or 64 && value.All(char.IsAsciiHexDigit);

    // §7.1 and §7.3: which files get no text at all, and why.
    private static Dictionary<PlannedFile, ContentOmitted> WholeFileOmissions(
        IReadOnlyList<PlannedFile> files, ClassificationOptions options, out List<string> cappedProduction)
    {
        Dictionary<PlannedFile, ContentOmitted> omitted = new(ReferenceEqualityComparer.Instance);
        List<PlannedFile> tests = [];
        List<PlannedFile> production = [];
        foreach (PlannedFile file in files)
        {
            bool analyzed = options.AnalyzedLanguages.Contains(file.Language);
            switch (file.Role)
            {
                case FileRole.Test when analyzed:
                    tests.Add(file);
                    break;
                case FileRole.Production when analyzed:
                    production.Add(file);
                    break;
                case FileRole.Pipeline or FileRole.TestConfig or FileRole.Build:
                    break;
                case FileRole.Snapshot when file.Path.EndsWith(".snap", StringComparison.Ordinal):
                    break;
                default:
                    omitted[file] = ContentOmitted.NotNeeded;
                    break;
            }
        }

        // Tests with a base side first: added files can't carry a weakening on their own, so many
        // generated new tests can't push a weakened one past the cap. Files are already by path.
        IEnumerable<PlannedFile> order = tests.Where(f => f.Status != FileChangeStatus.Added)
            .Concat(tests.Where(f => f.Status == FileChangeStatus.Added))
            .Concat(production);
        cappedProduction = [];
        foreach (PlannedFile file in order.Skip(FileCap))
        {
            omitted[file] = ContentOmitted.FileCap;
            if (file.Role == FileRole.Production)
                cappedProduction.Add(file.Path);
        }

        return omitted;
    }

    private static List<ChangedFile> LoadFiles(
        Repo repo, IReadOnlyList<PlannedFile> files, Dictionary<PlannedFile, ContentOmitted> wholeFile, bool allowFetch)
    {
        // §5: a head read from disk is a symlink (lstat), or gone since the diff ran → read as absent.
        Dictionary<PlannedFile, FileInfo> disk = new(ReferenceEqualityComparer.Instance);
        List<PlannedFile> planned = new(files.Count);
        foreach (PlannedFile file in files)
        {
            if (!file.NewFromWorkingTree)
            {
                planned.Add(file);
                continue;
            }

            if (WorkingTreeFile(repo.Root, file.Path) is { } info)
            {
                disk[file] = info;
                planned.Add(file);
            }
            else if (ChangePlanner.WithoutHead(file) is { } rest)
            {
                if (wholeFile.TryGetValue(file, out ContentOmitted reason))
                    wholeFile[rest] = reason;
                planned.Add(rest);
            }
        }

        List<string> ids = [.. planned
            .Where(f => !wholeFile.ContainsKey(f))
            .SelectMany(f => new[] { f.OldBlobId, disk.ContainsKey(f) ? null : f.NewBlobId })
            .OfType<string>()
            .Distinct(StringComparer.Ordinal)];

        string hint = AllowFetchHint(repo, allowFetch);
        Dictionary<string, long> sizes = repo.BlobSizes(ids, hint);
        Dictionary<string, byte[]> blobs = repo.ReadBlobs([.. ids.Where(id => sizes[id] <= MaxBlobSize)], hint);

        // The id each disk head with a base side would get if added (§5): stat-dirty files and
        // SameContent compare by it.
        Dictionary<PlannedFile, string> hashed = HashWorkingTree(repo, [.. planned.Where(f => disk.ContainsKey(f) && f.OldBlobId is not null)]);

        List<ChangedFile> changed = new(planned.Count);
        foreach (PlannedFile file in planned)
        {
            ContentOmitted? whole = wholeFile.TryGetValue(file, out ContentOmitted reason) ? reason : null;
            LoadedSide? Side(string? id) =>
                id is null ? null
                : whole is { } r ? LoadedSide.Without(r)
                : sizes[id] > MaxBlobSize ? LoadedSide.Without(ContentOmitted.TooLarge)
                : SourceDecoder.Decode(blobs[id]);

            LoadedSide? head = disk.TryGetValue(file, out FileInfo? info)
                ? whole is { } w ? LoadedSide.Without(w)
                : info.Length > MaxBlobSize ? LoadedSide.Without(ContentOmitted.TooLarge)
                : SourceDecoder.Decode(ReadWorkingTreeFile(info, file.Path))
                : Side(file.NewBlobId);

            if (ChangePlanner.Complete(file, Side(file.OldBlobId), head, hashed.GetValueOrDefault(file)) is { } done)
                changed.Add(done);
        }

        changed.Sort((a, b) => string.CompareOrdinal(a.File.Path, b.File.Path));
        return changed;
    }

    // Against the working tree git may print the id a disk file would get, not one in the repo: rename
    // detection hashes the files it compares. Such a head is read from disk like an all-zero one.
    private static List<PlannedFile> HeadsNotInTheRepo(Repo repo, IReadOnlyList<PlannedFile> files)
    {
        List<string> heads = [.. files
            .Where(f => f.NewBlobId is not null && !f.NewFromWorkingTree)
            .Select(f => f.NewBlobId!)
            .Distinct(StringComparer.Ordinal)];
        HashSet<string> missing = repo.MissingBlobs(heads);
        return [.. files.Select(f => f.NewBlobId is { } id && missing.Contains(id) ? f with { NewBlobId = new string('0', id.Length) } : f)];
    }

    // `git ls-files --others --exclude-standard`: untracked and not ignored (§5).
    private static List<RawPath> ListUntracked(Repo repo)
    {
        GitResult result = repo.Run(["ls-files", "--others", "--exclude-standard", "-z", "--full-name", "--", ":/"]);
        if (!result.Succeeded)
            throw Fail($"git ls-files --others failed: {result.Error.Trim()}");

        List<RawPath> paths = [];
        ReadOnlySpan<byte> output = result.Output.Span;
        while (!output.IsEmpty)
        {
            int nul = output.IndexOf((byte)0);
            ReadOnlySpan<byte> path = nul < 0 ? output : output[..nul];
            output = nul < 0 ? [] : output[(nul + 1)..];

            // A nested repository is listed as its folder: not a file.
            if (!path.IsEmpty && path[^1] != (byte)'/')
                paths.Add(RawPath.FromBytes(path));
        }

        return paths;
    }

    // The regular file at a repo path, or null when it or a folder on the way is a symlink (so a link
    // out of the repo is never followed), or it is missing or not a file.
    private static FileInfo? WorkingTreeFile(string root, string path)
    {
        string current = root;
        string[] segments = path.Split('/');
        for (int i = 0; i < segments.Length; i++)
        {
            current = Path.Combine(current, segments[i]);
            FileSystemInfo entry = i == segments.Length - 1 ? new FileInfo(current) : new DirectoryInfo(current);
            if (!entry.Exists || entry.LinkTarget is not null)
                return null;
        }

        return new FileInfo(current);
    }

    private static byte[] ReadWorkingTreeFile(FileInfo info, string path)
    {
        try
        {
            return File.ReadAllBytes(info.FullName);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            throw new ChangeSetException($"The working-tree file {PathText.Escape(path)} can't be read: {ex.Message}", ex);
        }
    }

    // One `git hash-object --stdin-paths` call (§5): the path's filters apply as for `git add`, and
    // nothing is written (no -w).
    private static Dictionary<PlannedFile, string> HashWorkingTree(Repo repo, List<PlannedFile> files)
    {
        Dictionary<PlannedFile, string> ids = new(ReferenceEqualityComparer.Instance);

        // --stdin-paths reads one path per line, so a path with a line break can't be named; its id
        // stays unknown and the file is kept.
        List<PlannedFile> named = [.. files.Where(f => f.Path.IndexOfAny(['\n', '\r']) < 0)];
        if (named.Count == 0)
            return ids;

        byte[] input = Encoding.UTF8.GetBytes(string.Concat(named.Select(f => f.Path + "\n")));
        GitResult result = repo.Run(["hash-object", "--stdin-paths"], new GitRunOptions { Input = input });
        if (!result.Succeeded)
            throw Fail($"git hash-object failed: {result.Error.Trim()}");

        string[] lines = result.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length != named.Count)
            throw Fail("git hash-object printed a different number of ids than paths it was given.");
        for (int i = 0; i < named.Count; i++)
            ids[named[i]] = lines[i];
        return ids;
    }

    // Spec 039 §4.3: an untracked test in the change set, or a path in it that `git status` lists as
    // changed in the index or the working tree. git status refreshes stat data in memory only
    // (GIT_OPTIONAL_LOCKS=0), so a stat-dirty file isn't listed.
    private static bool HasUncommitted(Repo repo, IReadOnlyList<ChangedFile> files, HashSet<string> untracked)
    {
        if (files.Any(f => untracked.Contains(f.File.Path)))
            return true;
        if (files.Count == 0)
            return false;

        GitResult status = repo.Run(["status", "--porcelain=v2", "-z", "--untracked-files=no", "--ignore-submodules=all"]);
        if (!status.Succeeded)
            throw Fail($"git status failed: {status.Error.Trim()}");

        HashSet<string> changed = StatusPaths(status.Output.Span);
        return files.Any(f => changed.Contains(f.File.Path) || (f.File.OldPath is { } old && changed.Contains(old)));
    }

    /// <summary>The paths <c>git status --porcelain=v2 -z</c> lists: both paths of a rename.</summary>
    /// <param name="output">git's standard output.</param>
    /// <returns>The paths that are valid UTF-8.</returns>
    internal static HashSet<string> StatusPaths(ReadOnlySpan<byte> output)
    {
        HashSet<string> paths = new(StringComparer.Ordinal);
        bool origPathNext = false;
        while (!output.IsEmpty)
        {
            int nul = output.IndexOf((byte)0);
            ReadOnlySpan<byte> record = nul < 0 ? output : output[..nul];
            output = nul < 0 ? [] : output[(nul + 1)..];

            if (origPathNext)
            {
                origPathNext = false;
                AddPath(record);
                continue;
            }

            // Fields before the path: 1 → 8, 2 → 9 (then the original path as its own record), u → 10.
            int fields = record.IsEmpty ? 0 : record[0] switch { (byte)'1' => 8, (byte)'2' => 9, (byte)'u' => 10, _ => 0 };
            if (fields == 0)
                continue;
            int start = 0;
            for (int i = 0; i < fields && start >= 0; i++)
            {
                int space = record[start..].IndexOf((byte)' ');
                start = space < 0 ? -1 : start + space + 1;
            }

            if (start < 0)
                continue;
            AddPath(record[start..]);
            origPathNext = record[0] == (byte)'2';
        }

        return paths;

        void AddPath(ReadOnlySpan<byte> bytes)
        {
            if (RawPath.FromBytes(bytes).Text is { } text)
                paths.Add(text);
        }
    }

    // A partial clone outside CI never fetches a blob (§9); the hint says how to get them.
    private static string AllowFetchHint(Repo repo, bool allowFetch) =>
        !allowFetch && repo.Run(["config", "--get", "extensions.partialClone"]).Succeeded
            ? " This is a partial clone: fetch the missing objects with git fetch --refetch --no-filter origin."
            : string.Empty;

    private static (IReadOnlyList<CommitInfo> Commits, bool Complete) ReadCommits(Repo repo, ChangeRange range)
    {
        string from = range.MergeBaseSha;
        string to = range.HeadSha;
        if (range.Source == BaseSource.ProviderMergeCommit)
        {
            // The PR's own commits: H^1..H^2. Without their fork point the walk would list target
            // commits as the PR's, so then there are none (§8).
            List<string> parents = repo.Parents(range.HeadSha);
            // TODO(spec): §8's verbose log line for this case; Xping.Core has no logger yet (Spec 038 wires one).
            if (parents.Count != 2 || !repo.Run(["merge-base", parents[0], parents[1]]).Succeeded)
                return ([], false);
            (from, to) = (parents[0], parents[1]);
        }

        string span = $"{from}..{to}";
        GitResult log = repo.Run(
        [
            "log", "--first-parent", "--no-merges", "-n", MaxCommits.ToString(CultureInfo.InvariantCulture),
            "--reverse", "-z", LogFormat, span, "--",
        ]);
        if (!log.Succeeded)
            throw Fail($"git log {span} failed: {log.Error.Trim()}");
        IReadOnlyList<CommitInfo> commits = CommitLog.Parse(log.Output.Span)
            ?? throw Fail($"git log {span} printed output that isn't one record per commit.");

        return (commits, WalkIsComplete(repo, span, range.MergeBaseSha));
    }

    // §8: complete only when the oldest commit's first parent is an ancestor of M. A parent missing
    // at the shallow boundary fails the check.
    private static bool WalkIsComplete(Repo repo, string span, string mergeBase)
    {
        GitResult list = repo.Run(["rev-list", "--first-parent", span, "--"]);
        if (!list.Succeeded)
            return false;
        string? oldest = list.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault();
        if (oldest is null)
            return false;

        List<string> parents = repo.Parents(oldest);
        return parents.Count > 0 && repo.Run(["merge-base", "--is-ancestor", parents[0], mergeBase]).Succeeded;
    }

    private static ChangeSetException Fail(string message) => new(message);

    // One repo and one cancellation token: every call goes through GitRunner with them.
    private sealed class Repo(GitRunner git, string root, bool noLazyFetch, CancellationToken cancellationToken)
    {
        public string Root => root;

        public GitResult Run(IReadOnlyList<string> arguments, GitRunOptions? options = null)
        {
            options = (options ?? new GitRunOptions()) with { NoLazyFetch = noLazyFetch };
            try
            {
                return git.Run(root, arguments, options, cancellationToken);
            }
            catch (GitException ex)
            {
                throw new ChangeSetException(ex.Message, ex);
            }
        }

        public string? ResolveCommit(string rev)
        {
            GitResult result = Run(["rev-parse", "--verify", "--quiet", "--end-of-options", rev + "^{commit}"]);
            return result.Succeeded && result.FirstLine.Length > 0 ? result.FirstLine : null;
        }

        public bool IsShallow()
        {
            GitResult result = Run(["rev-parse", "--is-shallow-repository"]);
            return result.Succeeded && result.FirstLine == "true";
        }

        // From the raw commit, which lists parents even past a shallow boundary (§4.2).
        public List<string> Parents(string commit)
        {
            GitResult result = Run(["cat-file", "commit", commit]);
            if (!result.Succeeded)
                throw Fail($"git cat-file commit {commit} failed: {result.Error.Trim()}");

            List<string> parents = [];
            foreach (string line in result.OutputText.Split('\n'))
            {
                if (line.Length == 0)
                    break;
                if (line.StartsWith("parent ", StringComparison.Ordinal))
                    parents.Add(line["parent ".Length..].Trim());
            }

            return parents;
        }

        // §7.3: sizes before anything is read.
        public Dictionary<string, long> BlobSizes(List<string> ids, string hint)
        {
            Dictionary<string, long> sizes = BatchCheck(ids);
            foreach (string id in ids)
            {
                if (!sizes.ContainsKey(id))
                    throw Fail($"The blob {id} can't be read from this clone.{hint}");
            }

            return sizes;
        }

        // The ids this repo has no blob for.
        public HashSet<string> MissingBlobs(List<string> ids)
        {
            Dictionary<string, long> sizes = BatchCheck(ids);
            return [.. ids.Where(id => !sizes.ContainsKey(id))];
        }

        private Dictionary<string, long> BatchCheck(List<string> ids)
        {
            Dictionary<string, long> sizes = new(StringComparer.Ordinal);
            if (ids.Count == 0)
                return sizes;

            GitResult result = Run(["cat-file", "--batch-check"], new GitRunOptions { Input = Lines(ids) });
            if (!result.Succeeded)
                throw Fail($"git cat-file --batch-check failed: {result.Error.Trim()}");

            foreach (string line in result.OutputText.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            {
                // <id> <type> <size>, or <id> missing
                string[] fields = line.Split(' ');
                if (fields.Length == 3 && fields[1] == "blob" && long.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out long size))
                    sizes[fields[0]] = size;
            }

            return sizes;
        }

        // §7.4: one cat-file --batch process, by blob id, never by path.
        public Dictionary<string, byte[]> ReadBlobs(List<string> ids, string hint)
        {
            Dictionary<string, byte[]> blobs = new(StringComparer.Ordinal);
            if (ids.Count == 0)
                return blobs;

            GitResult result = Run(["cat-file", "--batch"], new GitRunOptions { Input = Lines(ids) });
            if (!result.Succeeded)
                throw Fail($"git cat-file --batch failed: {result.Error.Trim()}");

            ReadOnlySpan<byte> output = result.Output.Span;
            while (!output.IsEmpty)
            {
                int end = output.IndexOf((byte)'\n');
                if (end < 0)
                    break;
                string[] header = Encoding.ASCII.GetString(output[..end]).Split(' ');
                output = output[(end + 1)..];
                if (header.Length != 3 || !int.TryParse(header[2], NumberStyles.None, CultureInfo.InvariantCulture, out int size)
                    || size > output.Length)
                {
                    // <id> missing: no content follows.
                    continue;
                }

                blobs[header[0]] = output[..size].ToArray();
                output = output[Math.Min(size + 1, output.Length)..];
            }

            foreach (string id in ids)
            {
                if (!blobs.ContainsKey(id))
                    throw Fail($"The blob {id} can't be read from this clone.{hint}");
            }

            return blobs;
        }

        private static byte[] Lines(IEnumerable<string> ids) => Encoding.ASCII.GetBytes(string.Concat(ids.Select(id => id + "\n")));
    }
}
