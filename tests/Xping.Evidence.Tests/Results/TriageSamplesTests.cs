// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Runs;
using Xping.Evidence.JUnit;
using Xping.Evidence.Results;
using Xping.Evidence.Sessions;
using Xping.Evidence.Tests.JUnit;
using Xping.Evidence.Tests.Sessions;
using Xping.Evidence.Trx;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.Results;

/// <summary>
/// The XP005 result fixtures (Spec 032 §13.1) through the real <see cref="ResultReader"/>: each TRX
/// and JUnit report gives the session stored beside it, which <c>Xping.Core.Tests</c> assembles and
/// triages.
/// </summary>
public sealed class TriageSamplesTests
{
    private static readonly string Folder = RepositoryPaths.Combine("samples", "triage");

    private static readonly ResultReader Reader = new(
        [SessionSamples.Importer, new TrxImporter("0.0.0-test"), new JUnitImporter("0.0.0-test")],
        new SessionStoreReader(SessionSamples.Importer));

    public static TheoryData<string> Reports() =>
    [
        .. Directory.EnumerateFiles(Folder, "*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".trx", StringComparison.Ordinal) || f.EndsWith(".xml", StringComparison.Ordinal))
            .Select(f => Path.GetRelativePath(Folder, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task EveryTriageReportReadsToItsStoredSession(string report)
    {
        ArgumentNullException.ThrowIfNull(report);
        RunInput input = Assert.Single(await ReadAsync(report));

        Assert.Equal(
            await File.ReadAllTextAsync(Expected(report), TestContext.Current.CancellationToken),
            SessionDocument.Write(input.Session, indented: true) + "\n");
    }

    /// <summary>Writes each report's session beside it. Run by hand after changing a report, and review the diff.</summary>
    [Fact(Explicit = true)]
    public async Task RegenerateTriageSessions()
    {
        foreach (string report in Reports())
        {
            RunInput input = Assert.Single(await ReadAsync(report));
            await File.WriteAllTextAsync(
                Expected(report),
                SessionDocument.Write(input.Session, indented: true) + "\n",
                TestContext.Current.CancellationToken);
        }
    }

    private static string Expected(string report) =>
        Path.Combine(Folder, report[..report.LastIndexOf('.')] + ".session.json");

    private static async Task<IReadOnlyList<RunInput>> ReadAsync(string report)
    {
        CancellationToken ct = TestContext.Current.CancellationToken;
        ResultListing listing = await Reader.ListAsync(
            new ResultPatterns([report], Folder, FromCommandLine: false), Folder, null, null, ct);
        ResultRead read = await Reader.ImportAsync(listing, JUnitSamples.Context(repositoryRoot: JUnitSamples.RepositoryRoot), ct);
        Assert.False(read.HasErrors, string.Join("; ", read.Diagnostics.Select(d => d.Message)));
        return read.Inputs;
    }
}
