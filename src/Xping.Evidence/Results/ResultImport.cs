// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Models.Builders;

namespace Xping.Evidence.Results;

/// <summary>
/// Reads the format-specific part of one result file into a session builder.
/// </summary>
/// <param name="stream">The file's bytes.</param>
/// <param name="session">The builder, with producer, id and state already set.</param>
/// <param name="diagnostics">Where to add XPD004s, in file order.</param>
/// <param name="cancellationToken">Cancels the read.</param>
/// <returns>
/// <see langword="null"/> when the file was read; otherwise the error that makes it give no session
/// (a root this importer doesn't read).
/// </returns>
internal delegate Diagnostic? ResultFormatReader(
    Stream stream, TestSessionBuilder session, List<Diagnostic> diagnostics, CancellationToken cancellationToken);

/// <summary>
/// The frame every XML result importer shares (Spec 020 §11): read the bytes once, derive the
/// session id from them, build and stamp the session, add XPD006 and XPD005, and map input
/// exceptions to diagnostics.
/// </summary>
internal static class ResultImport
{
    /// <summary>Imports one file as one session.</summary>
    /// <param name="path">The file.</param>
    /// <param name="context">The import context.</param>
    /// <param name="producer">The session's producer.</param>
    /// <param name="read">The format-specific part.</param>
    /// <param name="cancellationToken">Cancels the import.</param>
    /// <returns>One session and the diagnostics, or no session and the error.</returns>
    public static async Task<ImportResult> RunAsync(
        string path,
        ImportContext context,
        SessionProducer producer,
        ResultFormatReader read,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);
        ArgumentNullException.ThrowIfNull(read);

        try
        {
            // Read once: the same bytes feed the session id and the reader.
            byte[] bytes = await File.ReadAllBytesAsync(path, cancellationToken).ConfigureAwait(false);

            TestSessionBuilder session = new TestSessionBuilder()
                .WithProducer(producer)
                .WithSessionId(SessionIds.Derive(bytes, 0, context))
                .WithState(TestSessionState.Complete);

            List<Diagnostic> diagnostics = [];
            using (var stream = new MemoryStream(bytes, writable: false))
            {
                if (read(stream, session, diagnostics, cancellationToken) is { } error)
                    return ImportResult.Failed(error);
            }

            TestSession built = SessionStamping.Stamp(session.Build(), context);
            diagnostics.AddRange(ImportDiagnostics.CaseIdUnsafe(path, session.IdentityNotes));
            if (ImportDiagnostics.TestsWithoutFingerprint(path, [built]) is { } unfingerprinted)
                diagnostics.Add(unfingerprinted);

            return new ImportResult([built], diagnostics);
        }
        catch (Exception e) when (ImportDiagnostics.FromException(path, e) is { } diagnostic)
        {
            return ImportResult.Failed(diagnostic);
        }
    }
}
