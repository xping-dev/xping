// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;
using Xping.Session.Identity;
using Xping.Session.Tests.Identity;

namespace Xping.Analyzers.CSharp.Tests;

/// <summary>
/// The acceptance test (Spec 012 §11.1): the scan's names agree with every real report Spec 002
/// captured in <c>samples/identity/</c>.
/// </summary>
public sealed class IdentityFixtureScanTests
{
    public static TheoryData<string> SourceSets { get; } = ["xunit", "nunit4", "mstest4"];

    [Theory]
    [MemberData(nameof(SourceSets))]
    public void EveryFixtureCaseGetsItsDeclaringNameFromTheScan(string sourceSet)
    {
        IdentityScan scan = ScanSourceSet(sourceSet);
        ILookup<string, IdentityScanEntry> byRunName = scan.Entries.ToLookup(e => TestNames.Open(e.RunName), StringComparer.Ordinal);
        HashSet<string> declaredMethods = [.. scan.Entries.Select(e => e.RunName[(e.RunName.LastIndexOf('.') + 1)..])];

        int checkedRecords = 0;
        foreach ((IdentityCase identityCase, ReportRecord record) in IdentitySamples.Claim().Claimed.Where(c => c.Case.Framework == sourceSet))
        {
            ResultName name = TestNames.FromResult(record.ClassName, record.MethodName, record.Escaping);
            if (!name.MethodRecovered)
                continue;

            string open = TestNames.Open(name.RunName);
            string method = open[(open.LastIndexOf('.') + 1)..];
            if (!declaredMethods.Contains(method))
            {
                // A recovered name that names no method (NUnit's TestName = "{m}_qty{a}") joins nothing.
                Assert.False(byRunName.Contains(open), $"{identityCase} / {record}: {open} names no method but has an entry");
                continue;
            }

            Assert.True(
                byRunName[open].Any(e => e.Entry.DeclaringFullyQualifiedName == identityCase.Expected.FullyQualifiedName),
                $"{identityCase} / {record}: no entry for {open} declared as {identityCase.Expected.FullyQualifiedName}; "
                    + $"entries: {string.Join(", ", byRunName[open].Select(e => e.Entry.DeclaringFullyQualifiedName))}");
            checkedRecords++;
        }

        Assert.True(checkedRecords > 0, $"{sourceSet}: no record was checked");
        Assert.Empty(scan.Unparsed);
    }

    [Theory]
    [MemberData(nameof(SourceSets))]
    public void OverloadsGiveOneRunNameTwoEntries(string sourceSet)
    {
        IdentityScan scan = ScanSourceSet(sourceSet);
        FingerprintLookup lookup = FingerprintLookup.From(scan.Entries.Select(e => (e.RunName, e.Entry)));

        Assert.Equal(2, scan.Entries.Count(e => e.RunName == "Acme.Shop.Tests.PlainTests.Overloaded"));
        Assert.Null(lookup.Find("Acme.Shop.Tests.PlainTests.Overloaded", hasCaseId: false));
        Assert.Null(lookup.Find("Acme.Shop.Tests.PlainTests.Overloaded", hasCaseId: true));
    }

    [Fact]
    public void TheV3OnlyTestUnderAnIfIsFound()
    {
        // samples/identity/xunit/src/Params.cs declares DecimalFromString under #if XUNITV3 (P4, §3.2).
        IdentityScan scan = ScanSourceSet("xunit");

        Assert.Contains(scan.Entries, e => e.RunName.EndsWith(".DecimalFromString", StringComparison.Ordinal));
    }

    internal static IdentityScan ScanSourceSet(string sourceSet)
    {
        string root = IdentitySamples.Directory;
        List<SourceFile> files = [.. Directory.GetFiles(Path.Combine(root, sourceSet, "src"), "*.cs")
            .Append(Path.Combine(root, "Common.cs"))
            .Select(f => new SourceFile(Path.GetRelativePath(root, f).Replace('\\', '/'), File.ReadAllText(f)))];
        return new CSharpIdentityScanner().Scan(files, TestContext.Current.CancellationToken);
    }
}
