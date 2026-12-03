// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Results;
using Xping.Session.Models;

namespace Xping.Evidence.Trx;

/// <summary>
/// Reads one TRX file into one session (Spec 021): VSTest's TRX logger and Microsoft.Testing.Platform's
/// TRX report, from any .NET test framework.
/// </summary>
/// <remarks>
/// Pure and deterministic: no environment variables, no clock, no network. Errors are diagnostics;
/// exceptions are only for bugs and cancellation. Malformed XML anywhere gives XPD002 and no
/// session, since the part not read could be any test.
/// </remarks>
public sealed class TrxImporter : IEvidenceImporter
{
    private readonly SessionProducer _producer;

    /// <summary>Creates the importer.</summary>
    /// <param name="producerVersion">
    /// The Xping version, written to <c>producer.version</c>. Tests pass a fixed one so expected
    /// sessions don't change with every build.
    /// </param>
    public TrxImporter(string producerVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(producerVersion);

        _producer = new SessionProducer(SessionProducer.ImportTrx, producerVersion);
    }

    /// <inheritdoc/>
    public EvidenceFormat Format => EvidenceFormat.Trx;

    /// <inheritdoc/>
    /// <remarks>
    /// <see langword="true"/> when the first element is <c>TestRun</c>, in any namespace; the path
    /// and extension are not used.
    /// </remarks>
    public bool CanRead(string path, ReadOnlyMemory<byte> head) => ResultXml.RootElement(head) == TrxReader.TestRun;

    /// <inheritdoc/>
    public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return ResultImport.RunAsync(
            path,
            context,
            _producer,
            (stream, session, diagnostics, token) => TrxReader.Read(path, stream, context, session, diagnostics, token) is { } root
                ? ImportDiagnostics.WrongRoot(path, TrxReader.TestRun, root)
                : null,
            cancellationToken);
    }
}
