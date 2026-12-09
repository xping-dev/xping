// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Providers;

namespace Xping.Cli.Pipeline;

/// <summary>
/// Who may write history (Spec 040 §5, Spec 041 §5): one gate for <c>record</c>, <c>compact</c> and
/// <c>history repair</c>. Runs before the config read, so a write step in a PR job stops on the first line.
/// </summary>
internal static class WriteGate
{
    /// <summary>Whether this run may write history.</summary>
    /// <param name="context">The context, completed with <see cref="ContextNeeds.DefaultBranch"/>; null when there is none.</param>
    /// <param name="providerNone">Whether <c>--provider none</c> turned CI off.</param>
    /// <param name="command">The write command the refusal names.</param>
    /// <returns>Null when it may write; else the XPD056 for the reason.</returns>
    public static Diagnostic? Check(ProviderContext? context, bool providerNone, string command)
    {
        if (context is null)
            return WriteRefusals.NoContext(providerNone, command);
        return context.Capabilities.HistoryWrite is { IsAvailable: false, Reason: var reason }
            ? WriteRefusals.For(reason, context, command)
            : null;
    }
}
