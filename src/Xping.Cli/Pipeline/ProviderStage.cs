// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.Extensions.Logging;
using Xping.Cli.Hosting;
using Xping.Core.Diagnostics;
using Xping.Providers;

namespace Xping.Cli.Pipeline;

/// <summary>
/// The provider stage <c>check</c> and <c>record</c> share (Spec 038 §4.2 steps 1–3, Spec 040 §4.1):
/// detection and reads in one call, the API lookups in another, each with the caller's needs.
/// </summary>
/// <param name="cli">The provider source and the verbose log.</param>
internal sealed partial class ProviderStage(CliContext cli)
{
    /// <summary>
    /// Detection, <c>ReadContext</c> and <c>ReadSecrets</c>; every secret is registered with
    /// <see cref="Redaction"/> before anything is logged. No lookups.
    /// </summary>
    /// <param name="choice">The <c>--provider</c> value.</param>
    /// <returns>What was found; <see cref="ProviderResolution.IsAmbiguous"/> is XPD019, exit 2.</returns>
    public ProviderResolution Read(ProviderChoice choice) => cli.Providers.Resolve(choice);

    /// <summary>
    /// Looks up the fields in <paramref name="needs"/> that are still unknown. Takes the context as it
    /// stands, so a second call keeps what the first filled.
    /// </summary>
    /// <param name="context">The context as read, or as an earlier call returned it.</param>
    /// <param name="api">The provider API.</param>
    /// <param name="needs">The fields the caller uses.</param>
    /// <param name="cancellationToken">Cancels the lookups.</param>
    /// <returns>
    /// The completed context and one XPD021 per field left unknown. An exception is one XPD021
    /// naming its type (Spec 038 §6.2), and the context is returned as given.
    /// </returns>
    public async Task<(ProviderContext Context, IReadOnlyList<Diagnostic> Diagnostics)> CompleteAsync(
        ProviderContext context, IProviderApi api, ContextNeeds needs, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(api);
        try
        {
            return await ProviderContextLookups.CompleteAsync(context, needs, api, cancellationToken).ConfigureAwait(false);
        }
#pragma warning disable CA1031 // A lookup is optional input; any failure leaves the field unknown.
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
#pragma warning restore CA1031
        {
            if (cli.Log.IsEnabled(LogLevel.Information))
            {
                string detail = Redaction.Scrub(ex.ToString());
                LogContained(cli.Log, detail);
            }

            return (context, [DiagnosticCodes.Create(
                DiagnosticCodes.ProviderLookupFailed, $"The provider API lookups failed: {ex.GetType().FullName}.")]);
        }
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "provider lookups failed: {Detail}")]
    private static partial void LogContained(ILogger logger, string detail);
}
