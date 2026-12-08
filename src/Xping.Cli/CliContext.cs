// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Xping.Cli.Analysis;
using Xping.Cli.Check;
using Xping.Cli.Fingerprints;
using Xping.Cli.Hosting;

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

    /// <summary>The writers and value generator <c>fingerprint add</c> runs (Spec 042 §12.2).</summary>
    public FingerprintServices Fingerprints { get; init; } = FingerprintServices.Default;

    /// <summary>The verbose log: stderr with <c>--verbose</c>, silent otherwise.</summary>
    public ILogger Log { get; init; } = NullLogger.Instance;

    /// <summary>The diagnostics already on stderr, so each is printed once (Spec 034 §3).</summary>
    public PrintedDiagnostics Printed { get; } = new();
}
