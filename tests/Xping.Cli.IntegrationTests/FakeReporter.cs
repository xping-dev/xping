// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Core.Diagnostics;
using Xping.Core.Results;
using Xping.Reporters;

namespace Xping.Cli.IntegrationTests;

/// <summary>
/// Stands in for every <c>--format</c> reporter (Spec 007 §11): records each result it is given and
/// the format and <c>--output</c> it was built for. Writes nothing.
/// </summary>
internal sealed class FakeReporter : IReporter, IReporterFactory
{
    private readonly List<CheckResult> _results = [];

    public string Name => "fake";

    /// <summary>Gets every result reported, in order.</summary>
    public IReadOnlyList<CheckResult> Results => _results;

    /// <summary>Gets the format the CLI asked for; null when it asked for none.</summary>
    public ReportFormat? Format { get; private set; }

    /// <summary>Gets the <c>--output</c> path the CLI passed.</summary>
    public string? OutputPath { get; private set; }

    /// <summary>Gets or sets what <see cref="ReportAsync"/> throws after recording the result; null to succeed.</summary>
    public Exception? Failure { get; set; }

    public IReporter Create(ReportFormat format, string? outputPath, MessageScrubber scrubber)
    {
        Format = format;
        OutputPath = outputPath;
        return this;
    }

    public ReportDestination Destination(string? outputPath) =>
        throw new InvalidOperationException("The fake reporter stands in for check's reporters only.");

    public Task<IReadOnlyList<Diagnostic>> ReportAsync(CheckResult result, CancellationToken cancellationToken)
    {
        _results.Add(result);
        return Failure is null ? Task.FromResult<IReadOnlyList<Diagnostic>>([]) : Task.FromException<IReadOnlyList<Diagnostic>>(Failure);
    }
}
