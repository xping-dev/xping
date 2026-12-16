// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Analyzers.CSharp;
using Xping.Core.Facts;
using Xping.Core.Git;
using Xping.Evidence;
using Xping.Evidence.JUnit;
using Xping.Evidence.Results;
using Xping.Evidence.Sessions;
using Xping.Evidence.Trx;

namespace Xping.Cli.Check;

/// <summary>
/// What <c>check</c> reads results with (Spec 038 §4.4, §9): the importers and the identity
/// scanners. Always <see cref="Default"/>; a seam so a test can add an importer or scanner that
/// fails in ways the real ones don't.
/// </summary>
/// <param name="Importers">Tried in this order by <c>CanRead</c>: session, TRX, JUnit (Spec 023 §4.3).</param>
/// <param name="Scanners">The identity scanners (Spec 012 §9).</param>
internal sealed record ResultServices(IReadOnlyList<IEvidenceImporter> Importers, IReadOnlyList<IIdentityScanner> Scanners)
{
    private static readonly SessionImporter Sessions = new();

    /// <summary>The CLI's importers and the C# scanner.</summary>
    public static ResultServices Default { get; } = new(
        [Sessions, new TrxImporter(XpingApp.Version), new JUnitImporter(XpingApp.Version)],
        [new CSharpIdentityScanner()]);

    /// <summary>A reader over <see cref="Importers"/>, with the session store reader.</summary>
    /// <param name="git">Runs git for the capture groups' commits (Spec 080 §6.2); the default runner without one.</param>
    /// <returns>The reader.</returns>
    public ResultReader Reader(GitRunner? git = null) =>
        new(Importers, new SessionStoreReader(Importers.OfType<SessionImporter>().FirstOrDefault() ?? Sessions), git);
}
