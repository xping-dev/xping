// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json.Nodes;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Core.Tests.Findings;
using Xping.Testing;

namespace Xping.Core.Tests.Results;

public sealed class CheckResultsTests
{
    private const string Root = "/home/runner/work/orders/orders";
    private const string Home = "/home/runner";

    private static readonly PolicySummary Policy = new(Authorship.Human, AppliedPolicy.Base, []);
    private static readonly ProducerInfo Producer = ProducerInfo.Xping("0.4.0+abc1234");

    [Fact]
    public void BuildTakesSlugTitleAndCategoryFromTheCatalog()
    {
        Finding finding = FindingSamples.FileFinding(RuleIds.PipelineWeakened, ".github/workflows/ci.yml");

        ReportedFinding reported = Build([new ResolvedFinding(finding, PolicyLevel.Warn)]).Findings.Single();

        RuleDescriptor descriptor = RuleCatalog.Find(RuleIds.PipelineWeakened)!;
        Assert.Equal(descriptor.Slug, reported.Slug);
        Assert.Equal(descriptor.Title, reported.Title);
        Assert.Equal(descriptor.Category, reported.Category);
        Assert.Equal(finding.Id.Value, reported.Id);
        Assert.Equal(PolicyLevel.Warn, reported.Level);
        Assert.Equal(new ReportedFileSubject(".github/workflows/ci.yml"), reported.Subject);
        Assert.Equal(DetectionConfidence.High, reported.Confidence);
    }

    [Fact]
    public void BuildRefusesAnUnknownRuleId()
    {
        Finding finding = FindingSamples.FileFinding("XP099", "ci.yml");

        Assert.Throws<ArgumentException>(() => Build([new ResolvedFinding(finding, PolicyLevel.Warn)]));
    }

    [Fact]
    public void BuildRefusesAFindingAtOff()
    {
        Finding finding = FindingSamples.FileFinding(RuleIds.PipelineWeakened, "ci.yml");

        Assert.Throws<ArgumentException>(() => Build([new ResolvedFinding(finding, PolicyLevel.Off)]));
    }

    [Fact]
    public void BuildRefusesAPolicyWithoutAuthorshipOrAppliedPolicy()
    {
        PolicySummary noAuthorship = new(null, AppliedPolicy.Base, []);
        PolicySummary noApplied = new(Authorship.Human, null, []);

        foreach (PolicySummary policy in new[] { noAuthorship, noApplied })
        {
            Assert.Throws<ArgumentException>(() => CheckResults.Build(
                CheckMode.Ci, CheckInputs.Empty, policy, [], [], null, Producer, MessageScrubber.PatternsOnly));
        }
    }

    [Fact]
    public void BuildRefusesASuppressionWithoutASource()
    {
        Finding finding = FindingSamples.FileFinding(RuleIds.PipelineWeakened, "ci.yml");
        var suppression = new ReportedSuppression(null, [RuleIds.PipelineWeakened], "Why.", "ci.yml", 1);

        Assert.Throws<ArgumentException>(() => Build([new ResolvedFinding(finding, PolicyLevel.Warn, suppression)]));
    }

    [Fact]
    public void BuildSortsFindingsSuppressedAndDiagnostics()
    {
        var suppression = new ReportedSuppression(SuppressionSource.Inline, [RuleIds.PipelineWeakened], "Why.", "ci.yml", 1);
        Finding pipelineB = FindingSamples.FileFinding(RuleIds.PipelineWeakened, "b.yml", Head("b.yml"));
        Finding pipelineA = FindingSamples.FileFinding(RuleIds.PipelineWeakened, "a.yml", Head("a.yml"));
        Finding triage = FindingSamples.ResultsFinding(FindingSamples.Execution("fqn:Shop.Tests.CartTests.AddsItem"));
        Finding suppressedB = FindingSamples.FileFinding(RuleIds.PipelineWeakened, "z.yml", Head("z.yml"));
        Finding suppressedA = FindingSamples.FileFinding(RuleIds.PipelineWeakened, "y.yml", Head("y.yml"));

        CheckResult result = Build(
            [
                new ResolvedFinding(pipelineB, PolicyLevel.Warn),
                new ResolvedFinding(suppressedB, PolicyLevel.Warn, suppression),
                new ResolvedFinding(pipelineA, PolicyLevel.Warn),
                new ResolvedFinding(triage, PolicyLevel.Info),
                new ResolvedFinding(suppressedA, PolicyLevel.Warn, suppression),
            ],
            [
                new Diagnostic("XPD009", DiagnosticSeverity.Error, "second", ".xping.yml", 9, 2),
                new Diagnostic("XPD009", DiagnosticSeverity.Error, "first", ".xping.yml", 3, 7),
                new Diagnostic("XPD009", DiagnosticSeverity.Error, "same line", ".xping.yml", 3, 1),
                new Diagnostic("XPD009", DiagnosticSeverity.Error, "no file"),
                new Diagnostic("XPD005", DiagnosticSeverity.Info, "earlier code", "z.trx"),
            ]);

        Assert.Equal([triage.Id.Value, pipelineA.Id.Value, pipelineB.Id.Value], result.Findings.Select(f => f.Id));
        Assert.Equal([suppressedA.Id.Value, suppressedB.Id.Value], result.Suppressed.Select(f => f.Id));
        Assert.Equal(
            ["earlier code", "no file", "same line", "first", "second"],
            result.Diagnostics.Select(d => d.Message));
    }

    [Fact]
    public void BuildSortsResultFilesByPath()
    {
        CheckInputs inputs = new()
        {
            Results =
            [
                new ResultFileInput("b.trx", ResultFormats.Trx, ResultFileState.Imported),
                new ResultFileInput("a.xml", ResultFormats.JUnit, ResultFileState.Failed),
            ],
        };

        CheckResult result = CheckResults.Build(
            CheckMode.Ci, inputs, Policy, [], [], null, Producer, MessageScrubber.PatternsOnly);

        Assert.Equal(["a.xml", "b.trx"], result.Inputs.Results.Select(r => r.Path));
    }

    [Fact]
    public void AnErrorResultNeedsAnErrorDiagnostic()
    {
        Diagnostic warning = DiagnosticCodes.Create(DiagnosticCodes.ConfigKeyIgnored, "Ignored.");
        Diagnostic error = DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "Bad.", ".xping.yml", 1, 1);

        Assert.Throws<ArgumentException>(() => Error(ExitCodes.InputError, [warning]));
        Assert.Throws<ArgumentException>(() => Error(ExitCodes.InputError, []));

        CheckResult result = Error(ExitCodes.InputError, [warning, error]);
        Assert.Equal(CheckOutcome.Error, result.Outcome);
        Assert.Equal(ExitCodes.InputError, result.ExitCode);
        Assert.Null(result.Policy);
        Assert.Empty(result.Findings);
        Assert.Empty(result.Suppressed);
    }

    [Theory]
    [InlineData(ExitCodes.Success)]
    [InlineData(ExitCodes.Blocked)]
    [InlineData(ExitCodes.UsageError)]
    [InlineData(ExitCodes.NotImplemented)]
    public void AnErrorResultExitsWith2Or70(int exitCode)
    {
        Diagnostic error = DiagnosticCodes.Create(DiagnosticCodes.InternalError, "Boom.");

        Assert.Throws<ArgumentOutOfRangeException>(() => Error(exitCode, [error]));
        Assert.Equal(ExitCodes.InternalError, Error(ExitCodes.InternalError, [error]).ExitCode);
    }

    [Theory]
    [InlineData(false, Root + "/.xping.yml", ".xping.yml")]
    [InlineData(true, @"C:\a\orders\.xping.yml", ".xping.yml")]
    [InlineData(false, "/tmp/elsewhere/results.trx", "results.trx")]
    [InlineData(false, @"D:\tmp\results.trx", "results.trx")]
    [InlineData(false, "../other/results.trx", "results.trx")]
    [InlineData(false, "./src/A.cs", "src/A.cs")]
    [InlineData(false, Root + "/src/A.cs", "src/A.cs")]
    [InlineData(false, "4f1c2a9e8b7d6c5b4a3f2e1d0c9b8a7f6e5d4c3b:.xping.yml", "4f1c2a9e8b7d6c5b4a3f2e1d0c9b8a7f6e5d4c3b:.xping.yml")]
    [InlineData(false, "src/A.cs", "src/A.cs")]
    public void DiagnosticPathsAreRepoRelative(bool windows, string file, string expected)
    {
        MessageScrubber scrubber = Scrubber(windows);
        Diagnostic diagnostic = DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "Bad.", file, 1, 1);

        CheckResult result = Error(ExitCodes.InputError, [diagnostic], scrubber);

        Assert.Equal(expected, result.Diagnostics.Single().File);
    }

    [Fact]
    public void ResultFilePathsAreRepoRelative()
    {
        var scrubber = new MessageScrubber(Root, Home, SecretScrubber.PatternsOnly);
        CheckInputs inputs = new()
        {
            Results =
            [
                new ResultFileInput(Root + "/artifacts/a.trx", ResultFormats.Trx, ResultFileState.Imported),
                new ResultFileInput("/tmp/b.xml", ResultFormats.JUnit, ResultFileState.Imported),
            ],
        };

        CheckResult result = CheckResults.Build(CheckMode.Ci, inputs, Policy, [], [], null, Producer, scrubber);

        Assert.Equal(["artifacts/a.trx", "b.xml"], result.Inputs.Results.Select(r => r.Path));
    }

    [Theory]
    [InlineData(false, "Can't read " + Root + "/src/A.cs.", "Can't read src/A.cs.")]
    [InlineData(true, @"Can't read C:\a\orders\src\A.cs.", @"Can't read src\A.cs.")]
    [InlineData(true, "Can't read C:/a/orders/src/A.cs.", "Can't read src/A.cs.")]
    [InlineData(false, "Not a repository: " + Root + ".", "Not a repository: ..")]
    [InlineData(false, "Cache in " + Home + "/.nuget/packages.", "Cache in ~/.nuget/packages.")]
    [InlineData(true, @"Cache in C:\Users\runner\.nuget.", @"Cache in ~\.nuget.")]
    [InlineData(false, "Other runner: /home/runner2/x.", "Other runner: /home/runner2/x.")]
    [InlineData(false, "Sibling: " + Root + "-old/x.", "Sibling: ~/work/orders/orders-old/x.")]
    [InlineData(false, "Can't read /backup" + Home + "/notes.txt.", "Can't read /backup" + Home + "/notes.txt.")]
    [InlineData(false, "Can't read /mnt" + Root + "/x.", "Can't read /mnt" + Root + "/x.")]
    [InlineData(false, "Paths: '" + Root + "/a', (" + Home + "/b), x=" + Home + "/c", "Paths: 'a', (~/b), x=~/c")]
    [InlineData(false, "Could not load file://" + Root + "/src/A.xml.", "Could not load file://src/A.xml.")]
    [InlineData(false, "Cache in file://" + Home + "/.nuget.", "Cache in file://~/.nuget.")]
    [InlineData(false, "/" + Root + "/src/A.cs", "/src/A.cs")]
    [InlineData(true, @"Can't read \\?\C:\a\orders\src\A.cs.", @"Can't read \\?\src\A.cs.")]
    public void RunnerPathsAreRemovedFromMessages(bool windows, string message, string expected)
    {
        MessageScrubber scrubber = Scrubber(windows);
        Diagnostic diagnostic = DiagnosticCodes.Create(DiagnosticCodes.InternalError, message);

        CheckResult result = Error(ExitCodes.InternalError, [diagnostic], scrubber);

        Assert.Equal(expected, result.Diagnostics.Single().Message);
    }

    [Theory]
    [InlineData("Can't read " + Root + "/src/Orders.Service.Tests/Integration/OrderCheckoutTests.cs.", "Can't read src/Orders.Service.Tests/Integration/OrderCheckoutTests.cs.")]
    [InlineData("Base commit 0123456789abcdef0123456789abcdef01234567 not found.", "Base commit 0123456789abcdef0123456789abcdef01234567 not found.")]
    [InlineData("Skipped history/runs/2026/0123456789abcdef0123456789abcdef01234567.json.", "Skipped history/runs/2026/0123456789abcdef0123456789abcdef01234567.json.")]
    public void LongPathsAndCommitShasAreNotSecrets(string message, string expected)
    {
        Diagnostic diagnostic = DiagnosticCodes.Create(DiagnosticCodes.InternalError, message);

        CheckResult result = Error(ExitCodes.InternalError, [diagnostic], Scrubber(windows: false));

        Assert.Equal(expected, result.Diagnostics.Single().Message);
    }

    [Fact]
    public void SecretsAreRemovedFromMessages()
    {
        const string secret = "s3cr3t-value-1234";
        var scrubber = new MessageScrubber(Root, Home, new SecretScrubber([secret]));
        Diagnostic error = DiagnosticCodes.Create(
            DiagnosticCodes.InternalError,
            $"InvalidOperationException: key {secret} rejected; Authorization: Bearer abc.def.ghi");

        CheckResult viaError = Error(ExitCodes.InternalError, [error], scrubber);
        CheckResult viaBuild = CheckResults.Build(CheckMode.Ci, CheckInputs.Empty, Policy, [], [error], null, Producer, scrubber);

        foreach (CheckResult result in new[] { viaError, viaBuild })
        {
            string message = result.Diagnostics.Single().Message;
            Assert.Equal("InvalidOperationException: key <secret> rejected; Authorization: <secret>", message);
        }
    }

    [Fact]
    public void OnlyTheGivenSecretsAreScrubbed()
    {
        var scrubber = new MessageScrubber(Root, Home, new SecretScrubber(["known-secret-1"]));
        Diagnostic error = DiagnosticCodes.Create(DiagnosticCodes.InternalError, "known-secret-1 and other-secret-2");

        CheckResult result = Error(ExitCodes.InternalError, [error], scrubber);

        Assert.Equal("<secret> and other-secret-2", result.Diagnostics.Single().Message);
    }

    [Fact]
    public void SchemaVersionInCodeMatchesTheSchemaFile()
    {
        JsonNode schema = JsonNode.Parse(File.ReadAllText(RepositoryPaths.Combine("schema", "check-result.schema.json")))!;

        Assert.Equal(CheckResultSchema.Current, schema["properties"]!["schemaVersion"]!["const"]!.GetValue<string>());
        Assert.Equal(CheckResultSchema.Current, schema["x-xping-version"]!.GetValue<string>());
        Assert.StartsWith($"{CheckResultSchema.CurrentMajor}.", CheckResultSchema.Current, StringComparison.Ordinal);
        Assert.Equal("urn:xping:schema:check-result:v1", schema["$id"]!.GetValue<string>());
    }

    private static FindingLocation Head(string path) => new(path, LocationSide.Head);

    private static MessageScrubber Scrubber(bool windows) => windows
        ? new MessageScrubber(@"C:\a\orders", @"C:\Users\runner", SecretScrubber.PatternsOnly)
        : new MessageScrubber(Root, Home, SecretScrubber.PatternsOnly);

    private static CheckResult Build(IReadOnlyList<ResolvedFinding> findings, IReadOnlyList<Diagnostic>? diagnostics = null) =>
        CheckResults.Build(
            CheckMode.Ci, CheckInputs.Empty, Policy, findings, diagnostics ?? [], null, Producer, MessageScrubber.PatternsOnly);

    private static CheckResult Error(int exitCode, IReadOnlyList<Diagnostic> diagnostics, MessageScrubber? scrubber = null) =>
        CheckResults.Error(
            exitCode, CheckMode.Ci, CheckInputs.Empty, diagnostics, null, Producer, scrubber ?? MessageScrubber.PatternsOnly);
}
