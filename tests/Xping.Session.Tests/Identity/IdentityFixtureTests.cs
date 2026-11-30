// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using System.Text.RegularExpressions;
using Xping.Session.Identity;
using Xping.Session.Models;
using Xping.Session.Models.Builders;

namespace Xping.Session.Tests.Identity;

/// <summary>The name and case ID rules (Spec 002 §4, §5) against real reports (§10).</summary>
public sealed class IdentityFixtureTests
{
    [Fact]
    public void EveryFixtureReportAppearsInItsFile()
    {
        var (claimed, missing, unclaimed) = IdentitySamples.Claim();

        Assert.Empty(missing);
        Assert.Empty(unclaimed);
        Assert.NotEmpty(claimed);
        Assert.All(IdentitySamples.Files.Keys, file => Assert.Contains(claimed, c => c.Record.File == file));
    }

    [Fact]
    public void EveryFixtureCaseIsDeclaredWhereItSays()
    {
        Assert.All(IdentitySamples.Cases, identityCase =>
        {
            string[] lines = File.ReadAllLines(Path.Combine(IdentitySamples.Directory, identityCase.Source.File));
            string method = identityCase.Expected.FullyQualifiedName[(identityCase.Expected.FullyQualifiedName.LastIndexOf('.') + 1)..];

            Assert.Matches(@"\bvoid " + method + @"\b", lines[identityCase.Source.Line - 1]);
        });
    }

    [Fact]
    public void TheNameBuilderGivesEveryFixtureCaseItsNameFromSource()
    {
        Assert.All(IdentitySamples.Cases, identityCase =>
        {
            var (namespaces, types, method) = DeclarationAt(
                File.ReadAllLines(Path.Combine(IdentitySamples.Directory, identityCase.Source.File)), identityCase.Source.Line);

            Assert.True(
                identityCase.Expected.FullyQualifiedName == TestNames.Build(namespaces, types, method),
                $"{identityCase}: source gives {TestNames.Build(namespaces, types, method)}, expected {identityCase.Expected.FullyQualifiedName}");
        });
    }

    // The fixture sources are plain enough to read by line: declarations, braces and one-line
    // string literals. That keeps this test independent of the Roslyn reader (Spec 012).
    private static (List<string> Namespaces, List<ContainingType> Types, string Method) DeclarationAt(string[] lines, int line)
    {
        List<(string? Namespace, ContainingType? Type)> scopes = [];
        (string? Namespace, ContainingType? Type) pending = default;
        string? fileScoped = null;
        for (int i = 0; i < line - 1; i++)
        {
            string code = Regex.Replace(lines[i].Split("//")[0], @"""(?:[^""\\]|\\.)*""", "\"\"");
            Match ns = Regex.Match(code, @"^\s*namespace\s+([\w.]+)\s*(;)?");
            Match type = Regex.Match(code, @"\b(?:class|struct|record|interface)\s+(\w+)(?:<([^>]*)>)?");
            if (ns.Success && ns.Groups[2].Success)
                fileScoped = ns.Groups[1].Value;
            else if (ns.Success)
                pending = (ns.Groups[1].Value, null);
            else if (type.Success)
                pending = (null, new ContainingType(type.Groups[1].Value, type.Groups[2].Success ? type.Groups[2].Value.Split(',').Length : 0));

            foreach (char c in code)
            {
                if (c == '{')
                {
                    scopes.Add(pending);
                    pending = default;
                }
                else if (c == '}')
                {
                    scopes.RemoveAt(scopes.Count - 1);
                }
            }
        }

        List<string> namespaces = [.. scopes.Select(s => s.Namespace).OfType<string>()];
        if (fileScoped is not null)
            namespaces.Insert(0, fileScoped);
        string method = Regex.Match(lines[line - 1], @"\bvoid\s+(\w+)").Groups[1].Value;
        return (namespaces, [.. scopes.Select(s => s.Type).OfType<ContainingType>()], method);
    }

    [Fact]
    public void EveryReportOfOneTestGivesTheSameRunName()
    {
        Assert.All(IdentitySamples.Claim().Claimed, pair =>
        {
            ResultName name = TestNames.FromResult(pair.Record.ClassName, pair.Record.MethodName, pair.Record.Escaping);

            Assert.True(
                pair.Case.Expected.RunName == name.RunName,
                $"{pair.Case} / {pair.Record}: run name {name.RunName}, expected {pair.Case.Expected.RunName}");
            Assert.Equal(!pair.Case.Expected.RunName.Contains(' ', StringComparison.Ordinal), name.MethodRecovered);
        });
    }

    [Fact]
    public void EveryReportOfOneCaseGivesTheSameCaseId()
    {
        Assert.All(IdentitySamples.Claim().Claimed, pair =>
        {
            CaseIdResult result = CaseIds.FromDisplayName(pair.Record.DisplayName, pair.Record.Escaping);

            Assert.True(
                pair.Case.Expected.CaseId == result.CaseId,
                $"{pair.Case} / {pair.Record}: case ID {result.CaseId ?? "(none)"}, expected {pair.Case.Expected.CaseId ?? "(none)"}");
            Assert.Equal(pair.Case.Expected.Unsafe, result.Unsafe is { } reason ? JsonNamingPolicy.CamelCase.ConvertName(reason.ToString()) : null);
        });
    }

    [Fact]
    public void AGermanXunitOrNunitRunGivesTheSameCaseIdsAsAnEnglishOne()
    {
        // MSTest is left out: its case IDs are per culture (§5.1, §13).
        string[] german = [.. IdentitySamples.Files.Where(f => !f.Key.StartsWith("mstest", StringComparison.Ordinal) && f.Value.Culture == "de-DE").Select(f => f.Key)];
        Assert.Contains(german, f => f.StartsWith("xunit-", StringComparison.Ordinal));
        Assert.Contains(german, f => f.StartsWith("nunit4/", StringComparison.Ordinal) && f.EndsWith(".trx", StringComparison.Ordinal));
        Assert.Contains(german, f => f.StartsWith("nunit4/", StringComparison.Ordinal) && f.EndsWith(".xml", StringComparison.Ordinal));

        // Every German record lands in a case that the same writer's English report also gives,
        // except an argument the culture itself changed ("10.5" parsed as a de-DE decimal is 105).
        var claimed = IdentitySamples.Claim().Claimed;
        Assert.All(claimed.Where(c => german.Contains(c.Record.File)), pair =>
        {
            string english = pair.Record.File.Replace("-de.", ".", StringComparison.Ordinal);
            if (pair.Case.Edge == "cultureConvertedArgument")
                Assert.DoesNotContain(claimed, c => c.Case == pair.Case && c.Record.File == english);
            else
                Assert.Contains(claimed, c => c.Case == pair.Case && c.Record.File == english);
        });

        Assert.Contains(claimed, c => german.Contains(c.Record.File) && c.Record.DisplayName.Contains("c: 3,5", StringComparison.Ordinal));
        Assert.Contains(claimed, c => german.Contains(c.Record.File) && c.Record.DisplayName == "Doubles(10.5d)");
    }

    [Fact]
    public void NoTwoDistinctFixtureCasesShareAKey()
    {
        var claimed = IdentitySamples.Claim().Claimed;
        List<(IdentityCase Case, string File, string Key)> keyed = [];
        List<IdentityNote> notes = [];

        // One session per report file, built as an importer without a fingerprint lookup would.
        foreach (var file in claimed.GroupBy(c => c.Record.File))
        {
            TestSessionBuilder builder = new();
            foreach (var (_, record) in file)
            {
                ResultName name = TestNames.FromResult(record.ClassName, record.MethodName, record.Escaping);
                builder.AddExecution(new TestExecutionBuilder()
                    .WithIdentity(new TestIdentityBuilder()
                        .WithFullyQualifiedName(name.RunName)
                        .WithDisplayName(record.DisplayName)
                        .WithDisplayNameCase(record.DisplayName, record.Escaping)
                        .Build())
                    .Build());
            }

            TestSession session = builder.Build();
            notes.AddRange(builder.IdentityNotes);
            var pairs = file.Zip(session.Executions, (pair, execution) => (pair.Case, File: file.Key, execution.Identity.Key)).ToList();
            keyed.AddRange(pairs);

            // Within one run, cases share a key only where §7 said so: a demoted or indistinct
            // method, which has a note and no case part left.
            Assert.All(pairs.GroupBy(p => p.Key).Where(k => k.Select(p => p.Case).Distinct().Skip(1).Any()), shared =>
            {
                Assert.True(
                    IdentityKeys.MethodKey(shared.Key) == shared.Key && builder.IdentityNotes.Any(n => n.MethodKey == shared.Key),
                    $"{file.Key}: {shared.Key} is shared by {string.Join(", ", shared.Select(p => p.Case).Distinct())} without a note");
            });
        }

        // Across runs of one framework, a case key always means the same case.
        Assert.All(
            keyed.Where(k => IdentityKeys.MethodKey(k.Key) != k.Key).GroupBy(k => (Framework: k.File[..k.File.IndexOf('/', StringComparison.Ordinal)], k.Key)),
            shared => Assert.True(
                shared.Select(p => p.Case).Distinct().Count() == 1,
                $"{shared.Key.Key} is {string.Join(", ", shared.Select(p => p.Case).Distinct())}"));

        // The fixtures hold truncated and type-name-only cases, so §7 has work to do.
        Assert.Contains(keyed, k => IdentityKeys.MethodKey(k.Key) != k.Key);
        Assert.Contains(notes, n => n.Reason == IdentityNoteReason.Truncated);
        Assert.Contains(notes, n => n.Reason == IdentityNoteReason.TypeNameOnly);
    }

    [Fact]
    public void ClosedGenericFixturesAreTwoTestsButOneDeclaration()
    {
        IdentityCase[] fixtures = [.. IdentitySamples.Cases.Where(c => c.Expected.RunName.Contains("GenericFixture<", StringComparison.Ordinal))];

        Assert.Equal(2, fixtures.Select(c => c.Expected.RunName).Distinct().Count());
        Assert.All(fixtures, c => Assert.Equal(c.Expected.FullyQualifiedName, TestNames.Open(c.Expected.RunName)));
        Assert.Single(fixtures.Select(c => c.Expected.FullyQualifiedName).Distinct());
    }
}
