// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Results;
using Xping.Session.Models;

namespace Xping.Evidence.JUnit;

/// <summary>
/// Reads one JUnit XML file into one session (Spec 020). Any writer: JunitXml.TestLogger, xUnit's
/// own reporters, Surefire, Gradle, pytest, jest-junit and others.
/// </summary>
/// <remarks>
/// Pure and deterministic: no environment variables, no clock, no network. Errors are diagnostics;
/// exceptions are only for bugs and cancellation. Malformed XML anywhere gives XPD002 and no
/// session, since the part not read could be any test.
/// </remarks>
public sealed class JUnitImporter : IEvidenceImporter
{
    private const string Roots = "testsuites or testsuite";

    private readonly SessionProducer _producer;

    /// <summary>Creates the importer.</summary>
    /// <param name="producerVersion">
    /// The Xping version, written to <c>producer.version</c>. Tests pass a fixed one so expected
    /// sessions don't change with every build.
    /// </param>
    public JUnitImporter(string producerVersion)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(producerVersion);

        _producer = new SessionProducer(SessionProducer.ImportJunit, producerVersion);
    }

    /// <inheritdoc/>
    public EvidenceFormat Format => EvidenceFormat.JUnit;

    /// <inheritdoc/>
    /// <remarks>
    /// <see langword="true"/> when the first element is <c>testsuites</c> or <c>testsuite</c>; the
    /// path and extension are not used.
    /// </remarks>
    public bool CanRead(string path, ReadOnlyMemory<byte> head) => ResultXml.RootElement(head) is JUnitReader.Testsuites or JUnitReader.Testsuite;

    /// <inheritdoc/>
    public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(context);

        return ResultImport.RunAsync(
            path,
            context,
            _producer,
            (stream, session, diagnostics, token) => JUnitReader.Read(path, stream, context, session, diagnostics, token) is { } root
                ? ImportDiagnostics.WrongRoot(path, Roots, root)
                : null,
            cancellationToken);
    }
}
