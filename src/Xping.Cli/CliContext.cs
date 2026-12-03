// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Cli.Reporting;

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
    ProviderContextSource Providers);
