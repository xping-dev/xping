// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Xml.Linq;
using Json.Schema;
using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.Trx;

/// <summary>Every TRX fixture against its expected session (Spec 021 §13, §14).</summary>
public sealed class TrxGoldenTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("xping-trx-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    public static TheoryData<string> Reports() => [.. TrxSamples.Reports()];

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task EveryTrxSampleImportsToItsExpectedSession(string report)
    {
        TestSession session = await TrxSamples.SessionAsync(report);

        Assert.Equal(
            await File.ReadAllTextAsync(TrxSamples.ExpectedOf(report), TestContext.Current.CancellationToken),
            SessionDocument.Write(session, indented: true) + "\n");
    }

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task EveryExpectedTrxSessionMatchesTheSchema(string report)
    {
        string json = await File.ReadAllTextAsync(TrxSamples.ExpectedOf(report), TestContext.Current.CancellationToken);
        using JsonDocument document = JsonDocument.Parse(json);

        EvaluationResults results = SessionSchemaFile.Schema.Evaluate(
            document.RootElement,
            new EvaluationOptions { OutputFormat = OutputFormat.List, RequireFormatValidation = true });

        Assert.True(
            results.IsValid,
            string.Join(
                Environment.NewLine,
                (results.Details ?? []).Where(d => d.Errors is { Count: > 0 })
                    .SelectMany(d => d.Errors!.Select(e => $"{d.InstanceLocation}: {e.Value}"))));
    }

    [Fact]
    public void EveryTrxReportHasAnExpectedSession() =>
        Assert.All(TrxSamples.Reports(), report => Assert.True(File.Exists(TrxSamples.ExpectedOf(report)), report));

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task ImportingTheSameTrxTwiceGivesTheSameSession(string report)
    {
        ImportResult first = await TrxSamples.ImportAsync(report);
        ImportResult second = await TrxSamples.ImportAsync(report);

        Assert.Equal(SessionDocument.Write(first.Sessions[0]), SessionDocument.Write(second.Sessions[0]));
        Assert.Equal(first.Diagnostics, second.Diagnostics);
    }

    public static TheoryData<string> WithJUnit() => [.. TrxSamples.WithJUnit()];

    [Theory]
    [MemberData(nameof(WithJUnit))]
    public async Task TrxAndJUnitOfOneRunGiveTheSameKeys(string report)
    {
        TestSession trx = await TrxSamples.SessionAsync(report);
        ImportResult junit = await JUnit.JUnitSamples.Importer.ImportAsync(
            TrxSamples.PathOf(TrxSamples.JUnitOf(report)), TrxSamples.Context(report), TestContext.Current.CancellationToken);

        // Not the target: JunitXml.TestLogger writes none (Spec 020 §17). VSTest writes MSTest's
        // folded rows as top-level results, as the logger does, so there is no parent to leave out.
        Assert.Equal(
            Keys(trx).Order(StringComparer.Ordinal),
            Keys(Assert.Single(junit.Sessions)).Order(StringComparer.Ordinal));

        static IEnumerable<string> Keys(TestSession session) =>
            session.Executions.Select(e => e.Identity.Key + " " + e.Identity.Assembly).Distinct();
    }

    [Theory]
    [InlineData("xunit-v3")]
    [InlineData("nunit4")]
    [InlineData("mstest4")]
    public async Task VSTestAndMTPOfOneSuiteGiveTheSameKeys(string framework)
    {
        // The MTP capture's first attempt ran every test. Not the assembly: each host's capture is
        // its own project.
        TestSession vstest = await TrxSamples.SessionAsync($"vstest-{framework}/cart.trx");
        TestSession mtp = await TrxSamples.SessionAsync($"mtp-{framework}/retry-1.trx");

        Assert.Equal(Keys(vstest), Keys(mtp));

        static IEnumerable<string> Keys(TestSession session) =>
            session.Executions.Select(e => e.Identity.Key).Distinct().Order(StringComparer.Ordinal);
    }

    public static TheoryData<string> IdentityReports() =>
    [
        .. Identity.Reports().Where(f => f.EndsWith(".trx", StringComparison.Ordinal)).Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(IdentityReports))]
    public async Task EveryIdentityTrxGivesItsCasesJsonNames(string report)
    {
        string path = Path.Combine(_directory, Path.GetFileName(report));
        await File.WriteAllTextAsync(path, WithDefinitions(RepositoryPaths.Combine("samples", "identity", report)), TestContext.Current.CancellationToken);

        ImportResult result = await TrxSamples.Importer.ImportAsync(path, TrxSamples.Context(), TestContext.Current.CancellationToken);
        TestSession session = Assert.Single(result.Sessions);
        Assert.DoesNotContain(result.Diagnostics, d => d.Code == DiagnosticCodes.ExecutionSkipped);

        // A method the run demoted has no case IDs left in this file; Spec 002 §7 tests the demotion.
        HashSet<string> demoted =
        [
            .. result.Diagnostics.Where(d => d.Code == DiagnosticCodes.CaseIdUnsafe).Select(d => d.Message[..d.Message.IndexOf(": ", StringComparison.Ordinal)]),
        ];

        int checkedCases = 0;
        foreach ((Identity.Case identityCase, string displayName) in Identity.Groups(report))
        {
            IReadOnlyList<Session.Models.Executions.TestExecution> executions = TrxSamples.Named(session, displayName);
            Assert.True(executions.Count > 0, $"{identityCase.Name}: no execution named {displayName}");

            string? caseId = identityCase.Unsafe is null && !demoted.Contains(identityCase.RunName) ? identityCase.CaseId : null;
            Assert.Contains((identityCase.RunName, caseId), executions.Select(e => (e.Identity.FullyQualifiedName, e.Identity.CaseId)));
            checkedCases++;
        }

        Assert.True(checkedCases > 0);
    }

    // The excerpts keep each TestMethod inside its result (Spec 021 §13): give each result a testId,
    // an outcome and a definition holding its TestMethod.
    private static string WithDefinitions(string excerpt)
    {
        XDocument document = XDocument.Load(excerpt);
        XNamespace ns = document.Root!.Name.Namespace;
        XElement definitions = new(ns + "TestDefinitions");
        int i = 0;
        foreach (XElement result in document.Descendants(ns + "UnitTestResult").ToList())
        {
            string id = $"00000000-0000-4000-8000-{i++:x12}";
            XElement method = result.Element(ns + "TestMethod")!;
            method.Remove();
            result.SetAttributeValue("testId", id);
            result.SetAttributeValue("outcome", "Passed");
            definitions.Add(new XElement(ns + "UnitTest", new XAttribute("id", id), method));
        }

        document.Root.Add(definitions);
        return document.ToString();
    }

    // The parts of samples/identity/cases.json this test reads.
    private static class Identity
    {
        private static readonly Lazy<JsonNode> Table = new(() =>
            JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("samples", "identity", "cases.json")))!);

        public static IEnumerable<string> Reports() => Table.Value["reports"]!.AsObject().Select(p => p.Key);

        public static IEnumerable<(Case Case, string DisplayName)> Groups(string report)
        {
            foreach (JsonNode? node in Table.Value["cases"]!.AsArray())
            {
                JsonNode expected = node!["expected"]!;
                Case identityCase = new(
                    node["name"]!.GetValue<string>(),
                    expected["runName"]!.GetValue<string>(),
                    expected["caseId"]?.GetValue<string>(),
                    expected["unsafe"]?.GetValue<string>());

                foreach (JsonNode? group in node["reports"]!.AsArray())
                {
                    if (group!["files"]!.AsArray().Any(f => f!.GetValue<string>() == report))
                        yield return (identityCase, group["displayName"]!.GetValue<string>());
                }
            }
        }

        public sealed record Case(string Name, string RunName, string? CaseId, string? Unsafe);
    }
}
