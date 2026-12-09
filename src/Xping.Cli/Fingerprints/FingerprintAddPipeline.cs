// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Runtime.ExceptionServices;
using Microsoft.Extensions.Logging;
using Xping.Cli.Commands;
using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Core.Changes;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;

namespace Xping.Cli.Fingerprints;

/// <summary>What <c>fingerprint add</c> was asked to do (Spec 042 §3).</summary>
/// <param name="Paths">The paths as typed, relative to the current directory; empty for the whole repository.</param>
/// <param name="Attribute"><c>--attribute</c>: add the attribute class where a project has none.</param>
/// <param name="DryRun"><c>--dry-run</c>: run every stage, write nothing.</param>
/// <param name="Check"><c>--check</c>: write nothing; list missing and duplicate fingerprints (§8).</param>
internal sealed record FingerprintAddRequest(IReadOnlyList<string> Paths, bool Attribute, bool DryRun, bool Check);

/// <summary>
/// <c>xping fingerprint add</c> (Spec 042 §4): repository, config, test files, projects, plan, values,
/// apply and verify, write, report. The first stage that ends in an error stops it.
/// </summary>
internal sealed partial class FingerprintAddPipeline
{
    private readonly CliContext _context;
    private readonly FingerprintServices _services;
    private readonly GitRunner _git;

    /// <param name="context">Where to write, the workspace, and the writers.</param>
    /// <param name="git">Runs git.</param>
    public FingerprintAddPipeline(CliContext context, GitRunner git)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(git);
        _context = context;
        _services = context.Fingerprints;
        _git = git;
    }

    /// <summary>Runs the command.</summary>
    /// <param name="request">The options.</param>
    /// <param name="cancellationToken">Stops between stages and between files; files written stay whole.</param>
    /// <returns>The exit code (Spec 042 §10.1). Throws only <see cref="OperationCanceledException"/>.</returns>
    public Task<int> RunAsync(FingerprintAddRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        return Task.Run(() => Run(request, cancellationToken), cancellationToken);
    }

    private int Run(FingerprintAddRequest request, CancellationToken cancellationToken)
    {
        try
        {
            return RunStages(request, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
#pragma warning disable CA1031 // §10.1: any other failure, a git failure included, is XPD018 and exit 70, not a crash.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            Report(DiagnosticCodes.Create(
                DiagnosticCodes.InternalError,
                $"internal error: {ex.GetType().FullName}: {Redaction.Scrub(ex.Message)}"));
            return ExitCodes.InternalError;
        }
    }

    private int RunStages(FingerprintAddRequest request, CancellationToken cancellationToken)
    {
        // §4.1
        string? root;
        try
        {
            root = _context.Workspace.FindRepoRoot();
        }
        catch (WorkspaceException ex)
        {
            Report(DiagnosticCodes.Create(DiagnosticCodes.WorkspaceUnavailable, $"cannot locate the git repository: {ex.Message}"));
            return ExitCodes.InputError;
        }

        if (root is null)
        {
            Report(DiagnosticCodes.Create(
                DiagnosticCodes.WorkspaceUnavailable,
                "not a git repository: `xping fingerprint add` lists test files with git, so every change shows in `git diff`. Run it inside the repository."));
            return ExitCodes.InputError;
        }

        // §3: given paths lie inside the repository, compared as real paths.
        StringComparison comparison = RepoPaths.IgnoresCase(root) ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
        List<GivenPath> given = [];
        foreach (string path in request.Paths)
        {
            if (RepoPaths.Place(root, _context.Workspace.CurrentDirectory, path, comparison) is not { } placed)
            {
                DiagnosticPrinter.WriteLine(_context.Error, $"xping: {Redaction.Scrub(path)} lies outside the repository.");
                return ExitCodes.UsageError;
            }

            given.Add(placed);
        }

        // §4.2
        string? configRoot = null;
        RepoConfigLoad load = RepoConfig.Load(_context, ref configRoot);
        RepoConfig.WriteDiagnostics(_context, load.Diagnostics);
        if (load.Config is null)
            return ExitCodes.InputError;

        HashSet<string> languages = new(_services.Writers.SelectMany(w => w.Languages), StringComparer.Ordinal);
        ClassificationOptions classification = new(load.Config.Config.Analysis, languages);

        // §4.3
        cancellationToken.ThrowIfCancellationRequested();
        TestFileListing listing = TestFiles.List(_git, root, classification, languages, cancellationToken);
        Scope scope = Select(listing, given, comparison);
        List<SourceFileState> files = Load(root, scope.Files, scope.Skipped, cancellationToken);

        // §8.2: with paths, --check still reads every other test file, so a copy outside them counts.
        // Only their values are used: they need no project attribute, and their skips aren't reported.
        List<SourceFileState> others = request.Check && given.Count > 0
            ? Load(root, [.. listing.Files.Select(f => f.Path).Except(scope.Files, StringComparer.Ordinal)], [], cancellationToken)
            : [];

        // §4.4
        Dictionary<Project, AttributeClass?> attributes = ResolveAttributes(
            root, files, request.Attribute, out ProjectMap map, out List<NewClassFile> classFiles, cancellationToken);
        foreach (SourceFileState file in files)
        {
            file.Project = map.ProjectOf(file.Path);
            file.ProjectAttribute = file.Project is null ? null : attributes.GetValueOrDefault(file.Project);
        }

        // §4.5: in parallel; pure.
        Plan([.. files, .. others], cancellationToken);

        if (request.Check)
            return Check(scope, files, others);

        // §4.6: drawn after planning, in path order, then in each plan's order.
        foreach (SourceFileState file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
            file.Values = [.. Enumerable.Range(0, file.Plan!.ValuesNeeded).Select(_ => _services.Generator.NewFingerprint())];

        // §4.7: every new text is verified before any file is written.
        if (ApplyAndVerify(files, classFiles, cancellationToken) is { } failure)
        {
            Report(failure);
            return ExitCodes.InternalError;
        }

        ReportIncomplete(scope.Skipped, files);
        foreach (SourceFileState file in files.Where(f => f.Blocked is not null && f.HasTestsToMark))
            Report(FileNotRewritten(file));

        // §4.8
        int exitCode = request.DryRun ? ExitCodes.Success : Write(root, files, classFiles, cancellationToken);

        // §4.9
        FingerprintAddOutcome outcome = Outcome(request.DryRun, files, classFiles, scope);
        FingerprintReport.Write(_context.Output, outcome);
        LogMarked(files, request.DryRun);
        return exitCode;
    }

    // §8: missing in scope, duplicates over every file read; exit 3 when there are any.
    private int Check(Scope scope, IReadOnlyList<SourceFileState> files, IReadOnlyList<SourceFileState> others)
    {
        ReportIncomplete(scope.Skipped, files);

        HashSet<string> inScope = new(files.Select(f => f.Path), StringComparer.Ordinal);
        FingerprintCheckOutcome outcome = new(
            files.Sum(f => f.Plan!.Tests.Count),
            FingerprintCheck.Missing(files.Select(f => f.Plan!)),
            FingerprintCheck.Duplicates([.. files.Select(f => f.Plan!), .. others.Select(f => f.Plan!)], inScope.Contains),
            files.Count(f => f.Plan!.Status == FilePlanStatus.Generated),
            scope.NotTestFiles,
            scope.EmptyDirectories);
        FingerprintReport.WriteCheck(_context.Output, outcome);
        return outcome.Failed ? ExitCodes.FingerprintCheckFailed : ExitCodes.Success;
    }

    // §4.3, paths: a file is kept when it is a given file or under a given directory.
    private static Scope Select(TestFileListing listing, List<GivenPath> given, StringComparison comparison)
    {
        bool InScope(string path) => given.Count == 0 || given.Any(g => g.Covers(path, comparison));

        List<string> allTests = [.. listing.Files.Select(f => f.Path), .. listing.Skipped.Values.SelectMany(p => p)];
        return new Scope(
            [.. listing.Files.Where(f => InScope(f.Path)).Select(f => f.Path)],
            listing.Skipped.ToDictionary(s => s.Key, s => new List<string>(s.Value.Where(InScope))),
            [.. given.Where(g => !g.IsDirectory && !allTests.Exists(p => g.Covers(p, comparison))).Select(g => g.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)],
            [.. given.Where(g => g.IsDirectory && !allTests.Exists(p => g.Covers(p, comparison))).Select(g => g.Path.Length == 0 ? "." : g.Path).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)]);
    }

    // §4.3: each file read again as bytes; TestFiles.List decoded it to LF.
    private List<SourceFileState> Load(
        string root, IReadOnlyList<string> paths, Dictionary<TestFileSkip, List<string>> skipped, CancellationToken cancellationToken)
    {
        List<SourceFileState> files = [];
        foreach (string path in paths)
        {
            cancellationToken.ThrowIfCancellationRequested();
            IFingerprintWriter writer = _services.Writers.First(w => w.Languages.Contains(FileClassifier.LanguageOf(path), StringComparer.Ordinal));
            string full = Path.Combine(root, path);
            byte[] bytes;
            bool readOnly;
            try
            {
                bytes = File.ReadAllBytes(full);
                readOnly = IsReadOnly(full);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Gone or locked since it was listed: skipped as TestFiles would have.
                AddSkipped(skipped, TestFileSkip.Missing, path);
                continue;
            }

            SourceText source = SourceText.Decode(bytes);
            files.Add(new SourceFileState(path, source, writer)
            {
                Blocked = source.Encoding is null ? NotAddedReason.Encoding : readOnly ? NotAddedReason.ReadOnly : null,
            });
        }

        return files;
    }

    // §4.4, §7.2, §7.3: each project's attribute; with --attribute, the class files to add.
    private Dictionary<Project, AttributeClass?> ResolveAttributes(
        string root,
        IReadOnlyList<SourceFileState> files,
        bool addClass,
        out ProjectMap map,
        out List<NewClassFile> classFiles,
        CancellationToken cancellationToken)
    {
        map = new ProjectMap(root);
        classFiles = [];
        List<string> noProject = [];
        HashSet<Project> projects = [];
        foreach (SourceFileState file in files)
        {
            if (map.ProjectOf(file.Path) is { } project)
                projects.Add(project);
            else
                noProject.Add(file.Path);
        }

        IFingerprintWriter? csharp = _services.Writers.FirstOrDefault(w => w.Languages.Contains("csharp", StringComparer.Ordinal));
        IReadOnlyDictionary<Project, ProjectDeclarations> declarations = csharp is null
            ? new Dictionary<Project, ProjectDeclarations>()
            : ProjectAttributes.Find(_git, root, projects, map, csharp, cancellationToken);

        Dictionary<Project, AttributeClass?> attributes = [];
        foreach (Project project in projects.OrderBy(p => p.File, StringComparer.Ordinal))
        {
            ProjectDeclarations declared = declarations.GetValueOrDefault(project) ?? new ProjectDeclarations([], XpingTypeDeclared: false);
            attributes[project] = declared.Attribute;
            if (declared.Accepted.Count > 1)
            {
                string names = string.Join(", ", declared.Accepted.Select(c => c.Namespace is null ? c.Name : c.Namespace + "." + c.Name));
                Report(AttributeUnavailable(project.File, AttributeUnavailableReason.Several, $"it declares more than one fingerprint attribute class ({names}), so it has none. Keep one"));
                continue;
            }

            if (!addClass || declared.Accepted.Count == 1)
                continue;

            string projectFile = Path.Combine(root, project.File);
            if (AttributeClassFile.Check(projectFile, declared.XpingTypeDeclared) is { } reason)
            {
                Report(AttributeUnavailable(project.File, reason, Why(reason)));
                continue;
            }

            string path = project.Directory.Length == 0 ? AttributeClassFile.FileName : project.Directory + "/" + AttributeClassFile.FileName;
            classFiles.Add(new NewClassFile(path, AttributeClassFile.Bytes(AttributeClassFile.LineEndOf(File.ReadAllBytes(projectFile)))));
            attributes[project] = AttributeClassFile.Class;
        }

        if (addClass && noProject.Count > 0)
        {
            noProject.Sort(StringComparer.Ordinal);
            string listed = string.Join(", ", noProject.Take(5)) + (noProject.Count > 5 ? ", …" : string.Empty);
            Report(AttributeUnavailable(
                null,
                AttributeUnavailableReason.NoProject,
                $"{noProject.Count} test {(noProject.Count == 1 ? "file belongs" : "files belong")} to no single C# project: {listed}"));
        }

        classFiles.Sort((a, b) => string.CompareOrdinal(a.Path, b.Path));
        return attributes;
    }

    private static string Why(AttributeUnavailableReason reason) => reason switch
    {
        AttributeUnavailableReason.NotSdkStyle => "it isn't an SDK-style project, so it compiles only the files it lists",
        AttributeUnavailableReason.NoDefaultCompileItems => "it turns off default compile items, so a new file wouldn't compile",
        AttributeUnavailableReason.TypeExists => $"{AttributeClassFile.FileName} or another Xping.TestFingerprintAttribute already exists in it and isn't a fingerprint attribute",
        _ => throw new ArgumentOutOfRangeException(nameof(reason), reason, null),
    };

    private static Diagnostic AttributeUnavailable(string? projectFile, AttributeUnavailableReason reason, string why) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.FingerprintAttributeUnavailable,
            $"no fingerprint attribute ({AttributeClassFile.Name(reason)}): {why}; its tests get comment markers.",
            projectFile);

    private static void Plan(List<SourceFileState> files, CancellationToken cancellationToken)
    {
        try
        {
            Parallel.ForEach(
                files,
                new ParallelOptions { CancellationToken = cancellationToken },
                file => file.Plan = file.Writer.Plan(file.Path, file.Source.Text, file.ProjectAttribute, cancellationToken));
        }
        catch (AggregateException ex) when (ex.InnerExceptions.Count == 1)
        {
            ExceptionDispatchInfo.Capture(ex.InnerExceptions[0]).Throw();
            throw;
        }
    }

    // §4.7, §11.3. Returns the failure, or null when every new text checks out.
    private static Diagnostic? ApplyAndVerify(
        IReadOnlyList<SourceFileState> files, IReadOnlyList<NewClassFile> classFiles, CancellationToken cancellationToken)
    {
        foreach (SourceFileState file in files)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FingerprintPlan plan = file.Plan!;
            if (!file.HasTestsToMark || file.Blocked is not null)
                continue;

            string text = file.Writer.Apply(plan, file.Values);
            // The file has tests to mark, so an unchanged text means they'd silently get nothing.
            if (ReferenceEquals(text, plan.Text) || text == plan.Text)
                return VerificationFailed(file.Path, "the new text is the same as the old, though it has tests to mark");

            FingerprintPlan again = file.Writer.Plan(file.Path, text, file.ProjectAttribute, cancellationToken);
            if (Verify(plan, file.Values, again) is { } problem)
                return VerificationFailed(file.Path, problem);

            file.NewBytes = SourceText.Encode(text, file.Source.Encoding!);
            file.Replanned = again;
        }

        IFingerprintWriter? csharp = files.Select(f => f.Writer).FirstOrDefault(w => w.Languages.Contains("csharp", StringComparer.Ordinal));
        foreach (NewClassFile classFile in classFiles)
        {
            if (csharp is null)
                break;
            IReadOnlyList<AttributeClass> found = csharp.FindAttributeClasses(
                classFile.Path, SourceText.Decode(classFile.Bytes).Text, cancellationToken);
            if (found.Count != 1 || found[0] != AttributeClassFile.Class)
                return VerificationFailed(classFile.Path, "the attribute class file doesn't declare exactly Xping.TestFingerprintAttribute");
        }

        return null;
    }

    private static Diagnostic VerificationFailed(string path, string problem) =>
        DiagnosticCodes.Create(
            DiagnosticCodes.InternalError,
            $"internal error: the new text failed verification ({problem}). Nothing was written. Please report it.",
            path);

    // §11.3: the same tests, each value where it was written, nothing else changed, nothing left to add.
    private static string? Verify(FingerprintPlan before, IReadOnlyList<string> values, FingerprintPlan after)
    {
        if (after.Status != FilePlanStatus.Planned)
            return "the new text doesn't parse";
        if (after.Tests.Count != before.Tests.Count)
            return $"{before.Tests.Count} tests before, {after.Tests.Count} after";

        for (int i = 0; i < before.Tests.Count; i++)
        {
            PlannedTest old = before.Tests[i];
            PlannedTest now = after.Tests[i];
            if (old.Name != now.Name)
                return $"test {i + 1} was {old.Name}, is now {now.Name}";

            string? expected = old.Action switch
            {
                TestAction.Add or TestAction.FillLiteral => values[old.ValueIndex!.Value],
                TestAction.CopyFromTwin => old.TwinValue,
                _ => null,
            };
            if (expected is not null && now.Fingerprint != expected)
                return $"{old.Name} should have the fingerprint {expected}, has {now.Fingerprint ?? "none"}";
            if (expected is null && (now.Action != old.Action || now.Fingerprint != old.Fingerprint))
                return $"{old.Name} changed from {old.Action} to {now.Action}";
        }

        return after.ValuesNeeded != 0 || after.Tests.Any(t => IsMarked(t.Action))
            ? "a second run would add more"
            : null;
    }

    // §4.8, §11.2: class files first, then source files, one at a time in path order.
    private int Write(string root, IReadOnlyList<SourceFileState> files, IReadOnlyList<NewClassFile> classFiles, CancellationToken cancellationToken)
    {
        _services.BeforeWrite?.Invoke();
        foreach (NewClassFile classFile in classFiles)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                // CreateNew: an existing file is never replaced.
                using FileStream stream = new(Path.Combine(root, classFile.Path), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                stream.Write(classFile.Bytes);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // A [TestFingerprint] without its class breaks the build: no source file is written.
                Report(DiagnosticCodes.Create(
                    DiagnosticCodes.OutputUnwritable,
                    $"can't write the attribute class: {Redaction.Scrub(ex.Message)}. No test file was changed.",
                    classFile.Path));
                return ExitCodes.InputError;
            }

            classFile.Written = true;
        }

        foreach (SourceFileState file in files.Where(f => f.NewBytes is not null).OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                if (!WriteAtomically(Path.Combine(root, file.Path), file.Source.Bytes, file.NewBytes!))
                {
                    file.Blocked = NotAddedReason.Changed;
                    Report(FileNotRewritten(file));
                    continue;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Files written before it stay; the report lists them.
                Report(DiagnosticCodes.Create(
                    DiagnosticCodes.OutputUnwritable, $"can't be written: {Redaction.Scrub(ex.Message)}", file.Path));
                return ExitCodes.InputError;
            }

            file.Written = true;
            _services.AfterWrite?.Invoke(file.Path);
        }

        return ExitCodes.Success;
    }

    // A temporary file in the same directory, moved over the original: a crash leaves the old file
    // or the new one. False when the file changed on disk since it was read.
    private static bool WriteAtomically(string path, byte[] planned, byte[] bytes)
    {
        string temp = Path.Combine(
            Path.GetDirectoryName(path)!, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".xping-tmp");
        bool moved = false;
        try
        {
            using (FileStream stream = new(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
            }

            // A file deleted since it was read is a change (§11.2), so the mode is read under the
            // same guard: on Unix it is the first touch of the original.
            byte[] current;
            try
            {
                if (!OperatingSystem.IsWindows())
                    File.SetUnixFileMode(temp, File.GetUnixFileMode(path));
                current = File.ReadAllBytes(path);
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
            {
                return false;
            }

            if (!current.AsSpan().SequenceEqual(planned))
                return false;

            File.Move(temp, path, overwrite: true);
            moved = true;
            return true;
        }
        finally
        {
            if (!moved)
                TryDelete(temp);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // A temporary file left behind is harmless; the original is whole.
        }
    }

    // §4.3: the file's own permission for the running user; replacing it by rename needs only the
    // directory's, so a file the user can't write would otherwise be replaced and change owner. On
    // Unix the mode bits alone don't say whose they are (owner, group, other, ACLs), so ask the
    // kernel: open it for writing, without truncating, and close it again.
    private static bool IsReadOnly(string path)
    {
        if (OperatingSystem.IsWindows())
            return File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly);

        try
        {
            using FileStream probe = new(path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    private void ReportIncomplete(Dictionary<TestFileSkip, List<string>> skipped, IReadOnlyList<SourceFileState> files)
    {
        Dictionary<TestFileSkip, IReadOnlyList<string>> nonEmpty = skipped
            .Where(s => s.Value.Count > 0)
            .ToDictionary(s => s.Key, s => (IReadOnlyList<string>)[.. s.Value.Order(StringComparer.Ordinal)]);
        List<string> unparsed = [.. files.Where(f => f.Plan!.Status == FilePlanStatus.Unparsed).Select(f => f.Path)];
        if (TestFiles.IncompleteDiagnostic(nonEmpty, unparsed) is { } diagnostic)
            Report(diagnostic);
    }

    private static Diagnostic FileNotRewritten(SourceFileState file)
    {
        string why = file.Blocked switch
        {
            NotAddedReason.Encoding => "its text doesn't encode back to the same bytes (encoding)",
            NotAddedReason.ReadOnly => "the file is read-only (readOnly)",
            NotAddedReason.Changed => "it changed on disk after it was read (changed)",
            _ => throw new InvalidOperationException("The file isn't blocked."),
        };
        int count = file.Plan!.Tests.Count(t => IsMarked(t.Action));
        return DiagnosticCodes.Create(
            DiagnosticCodes.FileNotRewritten,
            $"left unchanged: {why}; {count} {(count == 1 ? "test" : "tests")} to mark not added.",
            file.Path);
    }

    private static FingerprintAddOutcome Outcome(
        bool dryRun, IReadOnlyList<SourceFileState> files, IReadOnlyList<NewClassFile> classFiles, Scope scope)
    {
        List<MarkedFile> marked = [];
        List<NotAddedTest> notAdded = [];
        foreach (SourceFileState file in files.OrderBy(f => f.Path, StringComparer.Ordinal))
        {
            FingerprintPlan plan = file.Plan!;
            bool changes = Changes(file, dryRun);
            IReadOnlyList<PlannedTest> lines = changes ? file.Replanned!.Tests : plan.Tests;
            for (int i = 0; i < plan.Tests.Count; i++)
            {
                PlannedTest test = plan.Tests[i];
                NotAddedReason? reason = test.Action switch
                {
                    TestAction.NotLiteral => NotAddedReason.NotLiteral,
                    TestAction.Conflict => NotAddedReason.Conflict,
                    TestAction.NoPlace => NotAddedReason.NoPlace,
                    TestAction.TwinsDisagree => NotAddedReason.TwinsDisagree,
                    // Not blocked yet unchanged: a write error stopped the run before this file (§11.2).
                    _ when IsMarked(test.Action) && !changes => file.Blocked ?? NotAddedReason.WriteFailed,
                    _ => null,
                };
                if (reason is { } why)
                    notAdded.Add(new NotAddedTest(file.Path, lines[i].Span.Line, test.Name, why));
            }

            if (changes)
            {
                List<PlannedTest> written = [.. plan.Tests.Where(t => IsMarked(t.Action))];
                int comments = written.Count(t => t.Marker == MarkerKind.Comment);
                marked.Add(new MarkedFile(file.Path, written.Count - comments, comments));
            }
        }

        return new FingerprintAddOutcome(
            dryRun,
            marked,
            [.. classFiles.Where(c => dryRun || c.Written).Select(c => c.Path)],
            [.. notAdded
                .OrderBy(t => t.Path, StringComparer.Ordinal)
                .ThenBy(t => t.Line)
                .ThenBy(t => t.Name, StringComparer.Ordinal)],
            files.Count(f => f.Plan!.Status == FilePlanStatus.Generated),
            scope.NotTestFiles,
            scope.EmptyDirectories);
    }

    // Whether the file got (or, in a dry run, would get) its new text. Not when a write error,
    // a class file's included, stopped the run before it (§11.2).
    private static bool Changes(SourceFileState file, bool dryRun) =>
        file.NewBytes is not null && file.Blocked is null && (dryRun || file.Written);

    // §9.1: --verbose adds one line per marked test.
    private void LogMarked(IReadOnlyList<SourceFileState> files, bool dryRun)
    {
        if (!_context.Log.IsEnabled(LogLevel.Information))
            return;

        foreach (SourceFileState file in files.Where(f => Changes(f, dryRun)))
        {
            for (int i = 0; i < file.Plan!.Tests.Count; i++)
            {
                if (IsMarked(file.Plan.Tests[i].Action))
                {
                    // Computed first: CA1873 flags a computed [LoggerMessage] argument even behind IsEnabled.
                    string location = $"{file.Path}:{file.Replanned!.Tests[i].Span.Line}";
                    LogMarkedTest(_context.Log, location, file.Plan.Tests[i].Name);
                }
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Marked {Location} {Name}")]
    private static partial void LogMarkedTest(ILogger logger, string location, string name);

    private static bool IsMarked(TestAction action) =>
        action is TestAction.Add or TestAction.FillLiteral or TestAction.CopyFromTwin;

    private static void AddSkipped(Dictionary<TestFileSkip, List<string>> skipped, TestFileSkip reason, string path)
    {
        if (!skipped.TryGetValue(reason, out List<string>? list))
            skipped[reason] = list = [];
        list.Add(path);
    }

    private void Report(Diagnostic diagnostic)
    {
        DiagnosticPrinter.Write(_context.Error, diagnostic);
        _context.Printed.Add(diagnostic);
    }

    /// <summary>The files in scope (§4.3) and what the paths matched.</summary>
    private sealed record Scope(
        IReadOnlyList<string> Files,
        Dictionary<TestFileSkip, List<string>> Skipped,
        IReadOnlyList<string> NotTestFiles,
        IReadOnlyList<string> EmptyDirectories);

    /// <summary>An attribute class file to add (§7.3).</summary>
    private sealed record NewClassFile(string Path, byte[] Bytes)
    {
        public bool Written { get; set; }
    }

    /// <summary>One test file as it goes through the stages.</summary>
    private sealed class SourceFileState(string path, SourceText source, IFingerprintWriter writer)
    {
        public string Path { get; } = path;

        public SourceText Source { get; } = source;

        public IFingerprintWriter Writer { get; } = writer;

        public Project? Project { get; set; }

        public AttributeClass? ProjectAttribute { get; set; }

        public FingerprintPlan? Plan { get; set; }

        public IReadOnlyList<string> Values { get; set; } = [];

        /// <summary>Gets or sets why the file isn't written: encoding, read-only, or changed on disk.</summary>
        public NotAddedReason? Blocked { get; set; }

        /// <summary>Gets or sets the new bytes; null when the file doesn't change.</summary>
        public byte[]? NewBytes { get; set; }

        /// <summary>Gets or sets the plan of the new text (§11.3), for the report's lines.</summary>
        public FingerprintPlan? Replanned { get; set; }

        public bool Written { get; set; }

        public bool HasTestsToMark => Plan!.Tests.Any(t => IsMarked(t.Action));
    }
}
