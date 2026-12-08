// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Xml.Linq;
using Xping.Session.Identity;
using Xping.Testing;

namespace Xping.Session.Tests.Identity;

/// <summary>One test result as a report file gives it.</summary>
internal sealed record ReportRecord(string File, string? ClassName, string MethodName, string DisplayName, DisplayNameEscaping Escaping)
{
    public override string ToString() => File + ": " + DisplayName;
}

// The records below are public because only the JSON deserializer creates them, which CA1812
// can't see for internal types.

/// <summary>What <c>cases.json</c> says every report of one case must give.</summary>
public sealed record CaseExpectation(string FullyQualifiedName, string RunName, string? CaseId, string? Unsafe);

/// <summary>Where the case is declared in the fixture source.</summary>
public sealed record CaseSource(string File, int Line);

/// <summary>One group of identical records, in one or more report files.</summary>
public sealed record CaseReports(IReadOnlyList<string> Files, string ClassName, string DisplayName);

/// <summary>One entry of <c>samples/identity/cases.json</c>.</summary>
public sealed record IdentityCase(
    string Name,
    string Framework,
    string? Edge,
    CaseSource Source,
    CaseExpectation Expected,
    IReadOnlyList<CaseReports> Reports,
    IReadOnlyList<SdkReport>? SdkReports)
{
    public override string ToString() => Framework + ": " + Name;
}

/// <summary>
/// One execution of the case in a session the SDK wrote (Spec 061 §10), named as Spec 002 §4.2 names
/// an execution: its declaring name, the class it ran on when that differs, and its case ID.
/// </summary>
public sealed record SdkReport(string File, string FullyQualifiedName, string? ConcreteClass, string? CaseId)
{
    public override string ToString() => File + ": " + (ConcreteClass ?? FullyQualifiedName) + (CaseId is null ? "" : "#" + CaseId);
}

/// <summary>A session file the SDK wrote, listed in <c>cases.json</c>.</summary>
public sealed record SdkFile(string Writer);

/// <summary>A report file listed in <c>cases.json</c>.</summary>
public sealed record ReportFile(string Writer, string Escaping, string Culture);

/// <summary>
/// Reads the identity fixtures (Spec 002 §10): <c>cases.json</c> and the report excerpts it points
/// to, and pairs every record in the reports with the case that claims it.
/// </summary>
internal static class IdentitySamples
{
    public static string Directory { get; } = RepositoryPaths.Combine("samples", "identity");

    private static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web);

    private static readonly Lazy<(IReadOnlyDictionary<string, ReportFile> Files, IReadOnlyDictionary<string, SdkFile> SdkFiles, IReadOnlyList<IdentityCase> Cases)> Table = new(Load);

    public static IReadOnlyDictionary<string, ReportFile> Files => Table.Value.Files;

    public static IReadOnlyList<IdentityCase> Cases => Table.Value.Cases;

    /// <summary>The SDK's session files (Spec 061 §10); never in <see cref="Files"/>, which are reports.</summary>
    public static IReadOnlyDictionary<string, SdkFile> SdkFiles => Table.Value.SdkFiles;

    /// <summary>Every record of one report file, in file order.</summary>
    public static IReadOnlyList<ReportRecord> Records(string file)
    {
        DisplayNameEscaping escaping = Files[file].Escaping == "backslash" ? DisplayNameEscaping.Backslash : DisplayNameEscaping.None;
        XDocument report = XDocument.Load(Path.Combine(Directory, file));

        if (file.EndsWith(".trx", StringComparison.Ordinal))
        {
            return
            [
                .. report.Descendants().Where(e => e.Name.LocalName == "UnitTestResult").Select(result =>
                {
                    XElement method = result.Elements().Single(e => e.Name.LocalName == "TestMethod");
                    return new ReportRecord(
                        file,
                        (string?)method.Attribute("className"),
                        (string)method.Attribute("name")!,
                        (string)result.Attribute("testName")!,
                        escaping);
                }),
            ];
        }

        return
        [
            .. report.Descendants("testcase").Select(testcase =>
            {
                string name = (string)testcase.Attribute("name")!;
                return new ReportRecord(file, (string?)testcase.Attribute("classname"), name, name, escaping);
            }),
        ];
    }

    /// <summary>
    /// Pairs every case with the records it claims, each record claimed once. Records left
    /// unclaimed and claims with no record are returned so a test can fail on them.
    /// </summary>
    public static (IReadOnlyList<(IdentityCase Case, ReportRecord Record)> Claimed, IReadOnlyList<string> Missing, IReadOnlyList<ReportRecord> Unclaimed) Claim()
    {
        Dictionary<string, List<ReportRecord>> unclaimed = Files.Keys.ToDictionary(f => f, f => Records(f).ToList(), StringComparer.Ordinal);
        List<(IdentityCase, ReportRecord)> claimed = [];
        List<string> missing = [];

        foreach (IdentityCase identityCase in Cases)
        {
            foreach (CaseReports group in identityCase.Reports)
            {
                foreach (string file in group.Files)
                {
                    List<ReportRecord> records = unclaimed[file];
                    int index = records.FindIndex(r =>
                        string.Equals(r.ClassName, group.ClassName, StringComparison.Ordinal)
                        && string.Equals(r.DisplayName, group.DisplayName, StringComparison.Ordinal));
                    if (index < 0)
                    {
                        missing.Add($"{identityCase}: {file} has no record {group.ClassName} / {group.DisplayName}");
                        continue;
                    }

                    claimed.Add((identityCase, records[index]));
                    records.RemoveAt(index);
                }
            }
        }

        return (claimed, missing, [.. unclaimed.Values.SelectMany(r => r)]);
    }

    private static (IReadOnlyDictionary<string, ReportFile>, IReadOnlyDictionary<string, SdkFile>, IReadOnlyList<IdentityCase>) Load()
    {
        using JsonDocument document = JsonDocument.Parse(File.ReadAllText(Path.Combine(Directory, "cases.json")));
        JsonElement root = document.RootElement;
        return (
            root.GetProperty("reports").Deserialize<Dictionary<string, ReportFile>>(Options)!,
            root.GetProperty("sdkFiles").Deserialize<Dictionary<string, SdkFile>>(Options)!,
            root.GetProperty("cases").Deserialize<List<IdentityCase>>(Options)!);
    }
}
