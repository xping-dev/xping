// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;

namespace Xping.Cli;

/// <summary>Where commands write, and the workspace they run in. Tests pass their own.</summary>
internal sealed record CliContext(TextWriter Output, TextWriter Error, IWorkspace Workspace);
