// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Hosting;
using Xping.Core;
using Xping.Providers;

namespace Xping.Cli.Commands;

/// <summary>The first step of every command with <c>--provider</c> (Spec 008 §8).</summary>
/// <remarks>
/// First, so the job's tokens are registered with <see cref="Redaction"/> before the command
/// writes anything else.
/// </remarks>
internal static class ProviderStep
{
    /// <summary>Detects the provider and writes its diagnostics (XPD019, XPD020) to standard error.</summary>
    /// <param name="context">The CLI context.</param>
    /// <param name="choice">The <c>--provider</c> value.</param>
    /// <param name="resolution">What was found.</param>
    /// <returns>Null to go on; <see cref="ExitCodes.InputError"/> when several providers are active (XPD019).</returns>
    public static int? TryResolve(CliContext context, ProviderChoice choice, out ProviderResolution resolution)
    {
        resolution = context.Providers.Resolve(choice);
        RepoConfig.WriteDiagnostics(context, resolution.Diagnostics);
        return resolution.IsAmbiguous ? ExitCodes.InputError : null;
    }
}
