// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.Json.Nodes;
using Json.Schema;
using Xping.Core.Diagnostics;
using Xping.Session.Models;
using Xping.Session.Serialization;
using Xping.Testing;

namespace Xping.Evidence.Tests.JUnit;

/// <summary>Every JUnit fixture against its expected session (Spec 020 §13, §14).</summary>
public sealed class JUnitGoldenTests
{
    // The xUnit v2 console names its suites after test collections, so its report is read with the
    // non-.NET rules (Spec 020 §10). The excerpt stays for the name and case parsers (Spec 002).
    private static readonly string[] NotReadAsDotNet = ["xunit-v2/xunit-junit.xml"];

    private static readonly Lazy<JsonSchema> Schema = new(() =>
        JsonSchema.FromText(File.ReadAllText(RepositoryPaths.Combine("schema", "session.schema.json"))));

    public static TheoryData<string> Reports() => [.. JUnitSamples.Reports()];

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task EveryJUnitSampleImportsToItsExpectedSession(string report)
    {
        TestSession session = await JUnitSamples.SessionAsync(report);

        Assert.Equal(
            await File.ReadAllTextAsync(JUnitSamples.ExpectedOf(report), TestContext.Current.CancellationToken),
            SessionDocument.Write(session, indented: true) + "\n");
    }

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task EveryExpectedJUnitSessionMatchesTheSchema(string report)
    {
        string json = await File.ReadAllTextAsync(JUnitSamples.ExpectedOf(report), TestContext.Current.CancellationToken);
        using JsonDocument document = JsonDocument.Parse(json);

        EvaluationResults results = Schema.Value.Evaluate(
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
    public void EveryReportHasAnExpectedSession() =>
        Assert.All(JUnitSamples.Reports(), report => Assert.True(File.Exists(JUnitSamples.ExpectedOf(report)), report));

    [Theory]
    [MemberData(nameof(Reports))]
    public async Task ImportingTheSameFileTwiceGivesTheSameSession(string report)
    {
        ImportResult first = await JUnitSamples.ImportAsync(report);
        ImportResult second = await JUnitSamples.ImportAsync(report);

        Assert.Equal(SessionDocument.Write(first.Sessions[0]), SessionDocument.Write(second.Sessions[0]));
        Assert.Equal(first.Diagnostics, second.Diagnostics);
    }

    public static TheoryData<string> IdentityReports() =>
    [
        .. Identity.Reports().Keys
            .Where(f => f.EndsWith(".xml", StringComparison.Ordinal) && !NotReadAsDotNet.Contains(f))
            .Order(StringComparer.Ordinal),
    ];

    [Theory]
    [MemberData(nameof(IdentityReports))]
    public async Task EveryIdentityReportGivesItsCasesJsonNames(string report)
    {
        string path = RepositoryPaths.Combine("samples", "identity", report);
        ImportResult result = await JUnitSamples.Importer.ImportAsync(path, JUnitSamples.Context(), TestContext.Current.CancellationToken);
        TestSession session = Assert.Single(result.Sessions);

        // A method the run demoted (a case cut short, or two cases printed alike) has no case IDs
        // left in this file; Spec 002 §7 tests the demotion itself.
        HashSet<string> demoted =
        [
            .. result.Diagnostics.Where(d => d.Code == DiagnosticCodes.CaseIdUnsafe).Select(d => d.Message[..d.Message.IndexOf(": ", StringComparison.Ordinal)]),
        ];

        int checkedCases = 0;
        foreach ((Identity.Case identityCase, Identity.Group group) in Identity.Groups(report))
        {
            IReadOnlyList<Session.Models.Executions.TestExecution> executions = JUnitSamples.Named(session, group.DisplayName);
            Assert.True(executions.Count > 0, $"{identityCase.Name}: no execution named {group.DisplayName}");

            // JunitXml.TestLogger's display name alone doesn't name the class (DerivedA and DerivedB
            // both print InheritedTest), so one of the executions so named must be this case.
            string? caseId = identityCase.Expected.Unsafe is null && !demoted.Contains(identityCase.Expected.RunName)
                ? identityCase.Expected.CaseId
                : null;
            Assert.Contains(
                (identityCase.Expected.RunName, caseId),
                executions.Select(e => (e.Identity.FullyQualifiedName, e.Identity.CaseId)));
            checkedCases++;
        }

        Assert.True(checkedCases > 0);
    }

    // The parts of samples/identity/cases.json this test reads.
    private static class Identity
    {
        private static readonly Lazy<JsonNode> Table = new(() =>
            JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("samples", "identity", "cases.json")))!);

        public static IReadOnlyDictionary<string, JsonNode?> Reports() =>
            Table.Value["reports"]!.AsObject().ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);

        public static IEnumerable<(Case Case, Group Group)> Groups(string report)
        {
            foreach (JsonNode? node in Table.Value["cases"]!.AsArray())
            {
                JsonNode expected = node!["expected"]!;
                Case identityCase = new(
                    node["name"]!.GetValue<string>(),
                    new Expected(
                        expected["runName"]!.GetValue<string>(),
                        expected["caseId"]?.GetValue<string>(),
                        expected["unsafe"]?.GetValue<string>()));

                foreach (JsonNode? group in node["reports"]!.AsArray())
                {
                    if (group!["files"]!.AsArray().Any(f => f!.GetValue<string>() == report))
                        yield return (identityCase, new Group(group["displayName"]!.GetValue<string>()));
                }
            }
        }

        public sealed record Case(string Name, Expected Expected);

        public sealed record Expected(string RunName, string? CaseId, string? Unsafe);

        public sealed record Group(string DisplayName);
    }
}
