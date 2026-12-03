// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers.Environment;

namespace Xping.Cli.Hosting;

/// <summary>
/// Reads the environment variables of this process.
/// </summary>
/// <remarks>
/// Provider detection (Spec 008) and the <c>XPING_*</c> settings read through this seam, so a test
/// decides the variables instead of inheriting the runner's: Xping's own CI is GitHub Actions.
/// </remarks>
internal sealed class ProcessEnvironment : IEnvironmentVariableProvider
{
    public string? GetVariable(string name) => Environment.GetEnvironmentVariable(name);
}
