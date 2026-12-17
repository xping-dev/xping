// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Cli.Analysis;
using Xping.Cli.Check;
using Xping.Cli.Fingerprints;
using Xping.Cli.History;
using Xping.Cli.Hosting;
using Xping.Core.Git;
using Xping.Reporters.Text;

namespace Xping.Cli;

/// <summary>
/// Where commands write, the workspace they run in, how <c>--format</c> reports, and the CI provider
/// they run on. Tests pass their own.
/// </summary>
internal sealed record CliContext(
    TextWriter Output,
    TextWriter Error,
    IWorkspace Workspace,
    IReporterFactory Reporters,
    TimeProvider Time,
    ProviderContextSource Providers)
{
    /// <summary>The analyzers the diff pipeline runs (Spec 027 §13).</summary>
    public AnalyzerSet Analyzers { get; init; } = CheckAnalyzers.Set;

    /// <summary>The importers and identity scanners <c>check</c> reads results with (Spec 038 §4.4).</summary>
    public ResultServices Results { get; init; } = ResultServices.Default;

    /// <summary>Opens history for <c>check</c> (Spec 038 §4.5, §9); a test passes a store over a local bare repository.</summary>
    public IHistoryStoreFactory History { get; init; } = new HistoryStores(new GitRunner(), TimeProvider.System);

    /// <summary>The glyphs a text report on stdout uses; the job-log section uses them too (Spec 036 §7).</summary>
    public ReportGlyphs OutputGlyphs { get; init; } = ReportGlyphs.Unicode;

    /// <summary>The writers and value generator <c>fingerprint add</c> runs (Spec 042 §12.2).</summary>
    public FingerprintServices Fingerprints { get; init; } = FingerprintServices.Default;

    /// <summary>The verbose log: stderr with <c>--verbose</c>, silent otherwise.</summary>
    public ILogger Log { get; init; } = NullLogger.Instance;

    /// <summary>The processes, signals and clock <c>capture</c> runs with (Spec 080 §12).</summary>
    public Capture.CaptureServices Capture { get; init; } = Xping.Cli.Capture.CaptureServices.Default;

    /// <summary>Ctrl+C handling of the process; null in process (tests).</summary>
    public CancelKeyHandler? CancelKeys { get; init; }

    /// <summary>The diagnostics already on stderr, so each is printed once (Spec 034 §3).</summary>
    public PrintedDiagnostics Printed { get; } = new();
}
