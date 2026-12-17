// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Check;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Core.Results;
using Xping.Core.Rules.Inputs;
using Xping.Core.Runs;
using Xping.Evidence;
using Xping.Evidence.Results;
using Xping.Session.Identity;
using Xping.Session.Models.Environments;
using Xping.Session.Models.Runs;

namespace Xping.Cli.Pipeline;

/// <summary>
/// The result stage <c>check</c> and <c>record</c> share (Spec 038 §4.4, Spec 040 §4.5): list, scan
/// when JUnit or TRX is listed, import, assemble.
/// </summary>
/// <param name="cli">The importers and scanners.</param>
/// <param name="git">Lists the test files for the identity scan.</param>
internal sealed class ResultStage(CliContext cli, GitRunner git)
{
    private readonly ResultReader _reader = cli.Results.Reader(git);

    /// <summary>The reader, for a caller that filters the listing itself (<c>capture</c>, Spec 080 §4.3).</summary>
    public ResultReader Reader => _reader;

    /// <summary>The identity scan alone (Spec 012 §9), for a caller that imports several listings with one lookup.</summary>
    /// <param name="request">The repository and the classification.</param>
    /// <param name="diagnostics">Gets XPD027.</param>
    /// <param name="cancellationToken">Cancels the scan.</param>
    /// <returns>The lookup.</returns>
    public FingerprintLookup Scan(ResultRequest request, ICollection<Diagnostic> diagnostics, CancellationToken cancellationToken) =>
        ScanIdentities(request, diagnostics, cancellationToken);

    /// <summary>Reads the results.</summary>
    /// <param name="request">What to read and how to stamp it.</param>
    /// <param name="clock">Times the import and the scan.</param>
    /// <param name="diagnostics">
    /// Gets every diagnostic as it is found (listing, scan, import, assembly), so an exception later
    /// still leaves the earlier ones with the caller.
    /// </param>
    /// <param name="cancellationToken">Cancels the work.</param>
    /// <returns>The read, and the assembled run when there were sessions and no error.</returns>
    public async Task<ResultStageResult> RunAsync(
        ResultRequest request, StageClock clock, ICollection<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(clock);
        ArgumentNullException.ThrowIfNull(diagnostics);

        ResultListing listing = await clock.RunAsync(
                CheckStages.Import,
                () => _reader.ListAsync(request.Patterns, request.StartDirectory, request.ExplicitStore, request.Run, cancellationToken))
            .ConfigureAwait(false);
        AddAll(diagnostics, listing.Diagnostics);

        // Spec 012 §9.1: only JUnit and TRX carry no fingerprints. After a listing error the exit is
        // 2 whatever the keys are, so the scan is skipped; the import still runs for its diagnostics.
        FingerprintLookup? lookup = null;
        if (listing.HasJUnitOrTrx && !listing.Diagnostics.Any(diagnostic => diagnostic.Severity == DiagnosticSeverity.Error))
            lookup = clock.Run(CheckStages.Analysis, () => ScanIdentities(request, diagnostics, cancellationToken));

        ImportContext import = new(
            request.Run, request.Environment, request.RepoRoot, cli.Time, lookup, request.EnvOverride);
        ResultRead read = await clock.RunAsync(CheckStages.Import, () => _reader.ImportAsync(listing, import, cancellationToken))
            .ConfigureAwait(false);

        // ResultRead.Diagnostics start with the listing's, already added.
        AddAll(diagnostics, read.Diagnostics.Skip(listing.Diagnostics.Count));
        if (read.HasErrors)
            return new ResultStageResult(read, null, Failed: true);

        if (read.Inputs.Count == 0)
            return new ResultStageResult(read, null, Failed: false);

        RunAssembly assembly = clock.Run(CheckStages.Import, () => RunAssembler.Assemble(read.Inputs));
        AddAll(diagnostics, assembly.Diagnostics);
        return new ResultStageResult(read, assembly.Run, Failed: false);
    }

    // Spec 012 §9: every test file of the working tree, each scanner over its languages. A throw is a
    // bug; the expected problems are XPD027.
    private FingerprintLookup ScanIdentities(
        ResultRequest request, ICollection<Diagnostic> diagnostics, CancellationToken cancellationToken)
    {
        IReadOnlyList<IIdentityScanner> scanners = cli.Results.Scanners;
        HashSet<string> languages = new(scanners.SelectMany(scanner => scanner.Languages), StringComparer.Ordinal);
        TestFileListing files = TestFiles.List(git, request.RepoRoot, request.Classification, languages, cancellationToken);

        List<IdentityScanEntry> entries = [];
        List<string> unparsed = [];
        foreach (IIdentityScanner scanner in scanners)
        {
            SourceFile[] own = [.. files.Files.Where(file => scanner.Languages.Contains(FileClassifier.LanguageOf(file.Path), StringComparer.Ordinal))];
            if (own.Length == 0)
                continue;

            IdentityScan scan = scanner.Scan(own, cancellationToken);
            entries.AddRange(scan.Entries);
            unparsed.AddRange(scan.Unparsed);
        }

        if (TestFiles.IncompleteDiagnostic(files.Skipped, unparsed) is { } incomplete)
            diagnostics.Add(incomplete);

        return FingerprintLookup.From(entries.Select(entry => (entry.RunName, entry.Entry)));
    }

    private static void AddAll(ICollection<Diagnostic> target, IEnumerable<Diagnostic> items)
    {
        foreach (Diagnostic item in items)
            target.Add(item);
    }
}

/// <summary>What <see cref="ResultStage"/> reads and how it stamps it.</summary>
/// <param name="Patterns">
/// From <c>ConfigPrecedence.Results</c>: config globs from the repo root, <c>--results</c> from the
/// current directory (Spec 005 §9).
/// </param>
/// <param name="StartDirectory">Where the session store is looked for.</param>
/// <param name="ExplicitStore">The named store, when there is one.</param>
/// <param name="Run">The provider's run block (<c>ProviderStamping.Run</c>); null outside CI.</param>
/// <param name="Environment">The job's environment (<c>ProviderStamping.Environment</c>), without <c>--env</c>.</param>
/// <param name="EnvOverride"><c>--env</c>.</param>
/// <param name="RepoRoot">The repository's folder.</param>
/// <param name="Classification">How test files are told apart, for the identity scan.</param>
internal sealed record ResultRequest(
    ResultPatterns Patterns,
    string StartDirectory,
    string? ExplicitStore,
    RunContext? Run,
    SessionEnvironment Environment,
    string? EnvOverride,
    string RepoRoot,
    ClassificationOptions Classification);

/// <summary>What <see cref="ResultStage"/> read.</summary>
/// <param name="Read">The files read and the sessions.</param>
/// <param name="Run">The assembled run; null without sessions or after an error.</param>
/// <param name="Failed">Whether an error makes the exit 2 (FU-001-0003).</param>
internal sealed record ResultStageResult(ResultRead Read, TestRun? Run, bool Failed);
