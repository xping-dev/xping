// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Session.Models;
using Xping.Session.Models.Executions;
using Xping.Session.Serialization;

namespace Xping.Session.Tests.Identity;

/// <summary>
/// The sessions the SDK wrote for the identity sample sources (Spec 061 §10, §12) against
/// <c>cases.json</c>: each execution is the case the reports describe.
/// </summary>
public sealed class SdkFixtureTests
{
    // xUnit v2 hands the SDK no arguments for a theory row it could not pre-enumerate, which is a row
    // whose data isn't serializable; the SDK then labels the display name's case honestly (Spec 061 §4).
    private static readonly string[] XunitV2RowsWithoutArguments =
    [
        "Acme.Shop.Tests.ParamTests.Customers",
        "Acme.Shop.Tests.ParamTests.Guids",
    ];

    private static readonly Lazy<IReadOnlyDictionary<string, TestSession>> Sessions = new(() =>
        IdentitySamples.SdkFiles.Keys.ToDictionary(
            f => f,
            f => SessionDocument.Read(File.ReadAllText(Path.Combine(IdentitySamples.Directory, f))).Session,
            StringComparer.Ordinal));

    [Fact]
    public void EverySdkFileIsListedAndEveryExecutionIsClaimedOnce()
    {
        string[] onDisk =
        [
            .. Directory.GetFiles(IdentitySamples.Directory, "sdk.json", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(IdentitySamples.Directory, f).Replace('\\', '/')),
        ];
        Assert.Equal(onDisk.Order(StringComparer.Ordinal), IdentitySamples.SdkFiles.Keys.Order(StringComparer.Ordinal));

        foreach ((string file, TestSession session) in Sessions.Value)
        {
            HashSet<SdkReport> claimed = [.. SdkReports().Where(r => r.Report.File == file).Select(r => r.Report)];
            Assert.All(session.Executions, e => Assert.Contains(Name(file, e.Identity), claimed));

            // Rows that share a name are a method whose cases were demoted (Spec 002 §7): only then may
            // one name stand for more than one execution.
            Assert.All(
                session.Executions.GroupBy(e => Name(file, e.Identity)).Where(g => g.Count() > 1).SelectMany(g => g),
                e => Assert.Null(e.Identity.CaseId));
        }
    }

    [Fact]
    public void EverySdkReportGivesItsCasesNameAndRunClass()
    {
        Assert.All(SdkReports(), pair =>
        {
            (IdentityCase identityCase, SdkReport report) = pair;
            Assert.True(Sessions.Value.ContainsKey(report.File), $"{identityCase}: {report.File} is not in sdkFiles");

            TestIdentity[] named = [.. Sessions.Value[report.File].Executions.Select(e => e.Identity).Where(i => Name(report.File, i) == report)];
            string runName = identityCase.Expected.RunName;

            Assert.NotEmpty(named);
            Assert.All(named, identity =>
            {
                Assert.Equal(identityCase.Expected.FullyQualifiedName, identity.FullyQualifiedName);
                Assert.Equal(runName[..runName.LastIndexOf('.')], identity.ConcreteClass ?? identity.FullyQualifiedName[..identity.FullyQualifiedName.LastIndexOf('.')]);
            });
        });
    }

    [Fact]
    public void SdkSessionsUseProducerCaseIdsOnly()
    {
        foreach ((string file, TestSession session) in Sessions.Value)
        {
            Assert.All(session.Executions.Select(e => e.Identity).Where(i => i.CaseId is not null), identity =>
            {
                bool rowWithoutArguments = file == "xunit-v2/sdk.json" && XunitV2RowsWithoutArguments.Contains(identity.FullyQualifiedName);
                Assert.Equal(rowWithoutArguments ? CaseIdSource.DisplayName : CaseIdSource.Producer, identity.CaseIdSource);
            });
        }
    }

    private static SdkReport Name(string file, TestIdentity identity) =>
        new(file, identity.FullyQualifiedName, identity.ConcreteClass, identity.CaseId);

    private static IEnumerable<(IdentityCase Case, SdkReport Report)> SdkReports() =>
        IdentitySamples.Cases.SelectMany(c => (c.SdkReports ?? []).Select(r => (c, r)));
}
