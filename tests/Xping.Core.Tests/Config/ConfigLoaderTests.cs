// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Rules;
using static Xping.Core.Tests.Config.ConfigTestHelpers;

namespace Xping.Core.Tests.Config;

public sealed class ConfigLoaderTests
{
    private const string Version = "schemaVersion: \"1.0\"\n";

    [Fact]
    public void AMissingFileGivesTheDefaults()
    {
        string missing = System.IO.Path.Combine(System.IO.Path.GetTempPath(), Guid.NewGuid().ToString("N"), ".xping.yml");

        ConfigLoadResult result = ConfigLoader.Read(missing);

        Assert.Same(XpingConfig.Default, result.Config);
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [InlineData("")]
    [InlineData("# only a comment\n\n# and another\n")]
    public void AnEmptyOrCommentOnlyFileIsInvalid(string text)
    {
        Diagnostic error = SingleError(text);

        Assert.Equal(DiagnosticCodes.ConfigInvalid, error.Code);
        Assert.StartsWith("schemaVersion is missing", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void TextOver256KiBOfUtf8IsRefused()
    {
        // 'é' is two bytes in UTF-8: fewer characters than the limit, more bytes.
        string text = Version + "# " + new string('é', 140_000) + "\n";
        Assert.True(text.Length < ConfigLoader.MaxBytes);

        Diagnostic error = SingleError(text);

        Assert.Contains("262,144", error.Message, StringComparison.Ordinal);
        Assert.Equal(1, error.Line);
    }

    [Fact]
    public void TextOfExactly256KiBIsRead()
    {
        string head = Version + "# ";
        string text = head + new string('x', ConfigLoader.MaxBytes - head.Length - 1) + "\n";
        Assert.Equal(ConfigLoader.MaxBytes, Encoding.UTF8.GetByteCount(text));

        Valid(text);
    }

    [Fact]
    public void DeepNestingIsRefusedNotCrashed()
    {
        Diagnostic flow = SingleError(new string('[', 200_000));

        Assert.Contains("nested deeper than 16 levels", flow.Message, StringComparison.Ordinal);
        Assert.Equal((1, 17), (flow.Line, flow.Column));

        var block = new StringBuilder();
        for (int depth = 0; Encoding.UTF8.GetByteCount(block.ToString()) < ConfigLoader.MaxBytes - 2000; depth++)
            block.Append(' ', depth * 2).Append("a:\n");

        Diagnostic mapping = SingleError(block.ToString());

        Assert.Contains("nested deeper than 16 levels", mapping.Message, StringComparison.Ordinal);
        Assert.Equal((17, 33), (mapping.Line, mapping.Column));
    }

    [Fact]
    public void AComplexKeyIsAnError()
    {
        Diagnostic error = SingleError(Version + "policy:\n  ? {a: b}\n  : warn\n");

        Assert.Contains("a key must be a plain or quoted string", error.Message, StringComparison.Ordinal);
        Assert.Equal((3, 5), (error.Line, error.Column));
    }

    [Fact]
    public void AFileWithoutSchemaVersionIsInvalid()
    {
        Diagnostic error = SingleError("policy:\n  default: warn\n");

        Assert.StartsWith("schemaVersion is missing", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("2.0")]
    [InlineData("10.3")]
    public void ANewerMajorIsRefused(string version)
    {
        ConfigLoadResult result = Parse($"schemaVersion: \"{version}\"\nunknown: 1\n");

        Assert.Null(result.Config);
        Diagnostic error = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.SchemaVersionUnsupported, error.Code);
        Assert.Contains($"'{version}'", error.Message, StringComparison.Ordinal);
        Assert.Contains("1.x", error.Message, StringComparison.Ordinal);
        Assert.Equal((1, 16), (error.Line, error.Column));
    }

    [Fact]
    public void AnOlderMajorIsRefused()
    {
        Diagnostic error = SingleError("schemaVersion: \"0.1\"\n");

        Assert.Equal(DiagnosticCodes.SchemaVersionUnsupported, error.Code);
        Assert.Contains("'0.1'", error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownKeyIsAnErrorWithASuggestion()
    {
        List<Diagnostic> errors = Errors(Version + "polcy:\n  default: warn\nhistory:\n  windw: 10\n  zzz: 1\n");

        Assert.Equal(
            [
                "unknown key 'polcy' at the root; did you mean 'policy'?",
                "unknown key 'windw' in history; did you mean 'window'?",
                "unknown key 'zzz' in history",
            ],
            errors.Select(e => e.Message));
        Assert.Equal((2, 1), (errors[0].Line, errors[0].Column));
    }

    [Fact]
    public void AnUnknownKeyInANewerMinorIsIgnoredWithAWarning()
    {
        ConfigLoadResult result = Parse("schemaVersion: \"1.2\"\npolicy:\n  default: block\n  escalate: true\nnewThing: {a: 1}\n");

        Assert.NotNull(result.Config);
        Assert.Equal(PolicyLevel.Block, result.Config.Policy.Base.Default);
        Assert.Equal("1.2", result.Config.SchemaVersion);
        Assert.Equal(
            [(DiagnosticCodes.ConfigKeyIgnored, DiagnosticSeverity.Warning, 4, 3), (DiagnosticCodes.ConfigKeyIgnored, DiagnosticSeverity.Warning, 5, 1)],
            result.Diagnostics.Select(d => (d.Code, d.Severity, d.Line!.Value, d.Column!.Value)));
        Assert.All(result.Diagnostics, d => Assert.Contains("written for a newer Xping", d.Message, StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("policy:\n  default: critical\n", "'critical' is not a level")]
    [InlineData("policy:\n  categories:\n    security: block\n", "'security' is not a category")]
    [InlineData("history:\n  window: 5\n", "history.window is 5")]
    public void AnUnknownLevelIsAnErrorEvenInANewerMinor(string body, string message)
    {
        Diagnostic error = SingleError("schemaVersion: \"1.9\"\n" + body);

        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OffNoAndYesStayStrings()
    {
        XpingConfig config = Valid(Version + """
            policy:
              default: off
              rules: {XP001: off}
            suppressions:
              - rules: [XP001]
                test: yes
                reason: no
              - rules: [XP002]
                test: "on"
                reason: true
            history:
              ref: off
            """);

        Assert.Equal(PolicyLevel.Off, config.Policy.Base.Default);
        Assert.Equal(PolicyLevel.Off, config.Policy.Base.Rules["XP001"]);
        Assert.Equal(new TestTarget("yes"), config.Suppressions[0].Target);
        Assert.Equal("no", config.Suppressions[0].Reason);
        Assert.Equal("true", config.Suppressions[1].Reason);
        Assert.Equal("off", config.History.Ref);
    }

    [Fact]
    public void AQuotedNumberIsNotAnInteger()
    {
        Diagnostic error = SingleError(Version + "history:\n  window: \"100\"\n");

        Assert.Equal("history.window must be a whole number, not the quoted string '100'", error.Message);
    }

    [Fact]
    public void APlainNumberIsAStringWhereAStringIsExpected()
    {
        XpingConfig config = Valid(Version + """
            suppressions:
              - rules: [XP003]
                test: 7
                reason: 412
            history:
              ref: 0100
              window: 0100
            """);

        Assert.Equal("412", config.Suppressions[0].Reason);
        Assert.Equal(new TestTarget("7"), config.Suppressions[0].Target);
        Assert.Equal("0100", config.History.Ref);
        Assert.Equal(100, config.History.Window);
    }

    [Theory]
    [InlineData("policy:\n", "policy has no value")]
    [InlineData("results: ~\n", "results has no value")]
    [InlineData("history:\n  ref: null\n", "history.ref has no value")]
    [InlineData("capture:\n  rerunCommand:\n", "capture.rerunCommand has no value")]
    public void AnEmptyValueIsAnError(string body, string message) =>
        Assert.Equal(message, SingleError(Version + body).Message);

    [Theory]
    [InlineData("99999999999")]
    [InlineData("-99999999999")]
    [InlineData("2147483648")]
    public void AnOverflowingIntegerIsARangeError(string value)
    {
        Diagnostic error = SingleError(Version + $"history:\n  retainDays: {value}\n");

        Assert.Equal($"history.retainDays is {value}; use a number from 1 to 3650", error.Message);
        Assert.Equal((3, 15), (error.Line, error.Column));
    }

    [Fact]
    public void DuplicateKeysAreAnError()
    {
        List<Diagnostic> errors = Errors(Version + "policy:\n  default: warn\n  default: block\nschemaVersion: \"1.0\"\n");

        Assert.Equal(
            [("duplicate key 'default'", 4, 3), ("duplicate key 'schemaVersion'", 5, 1)],
            errors.Select(e => (e.Message, e.Line!.Value, e.Column!.Value)));
    }

    [Fact]
    public void AnchorsAliasesAndTagsAreRefused()
    {
        string text = """
            schemaVersion: "1.0"
            policy:
              rules: &levels
                XP001: block
            unknownKey: 1
            overrides:
              - paths: [legacy/**]
                policy:
                  default: !!str info
            """;

        List<Diagnostic> errors = Errors(text);

        // Found before the tree is built: the unknown key on line 5 isn't reported.
        Assert.Equal(
            [(3, 10, "anchors ('&name') aren't supported; write the value out"), (9, 16, "explicit tags such as '!!str' aren't supported")],
            errors.Select(e => (e.Line!.Value, e.Column!.Value, e.Message)));

        Diagnostic alias = SingleError(Version + "policy: {default: warn}\nanalysis: *x\n");
        Assert.StartsWith("aliases", alias.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void ASecondDocumentIsRefused()
    {
        Diagnostic error = SingleError(Version + "---\nschemaVersion: \"1.0\"\n");

        Assert.Contains("second YAML document", error.Message, StringComparison.Ordinal);
        Assert.Equal(2, error.Line);
    }

    [Theory]
    [InlineData("policy:\n  agents: {}\n", "policy.agents sets nothing")]
    [InlineData("policy:\n  agents: {rules: {}}\n", "policy.agents sets nothing")]
    [InlineData("overrides:\n  - paths: [a/**]\n    policy: {categories: {}}\n", "overrides[0].policy sets nothing")]
    public void AnEmptyAgentsOrOverridePolicyIsAnError(string body, string message) =>
        Assert.StartsWith(message, SingleError(Version + body).Message, StringComparison.Ordinal);

    [Fact]
    public void AnEmptyMappingOrListEqualToTheDefaultIsAllowed()
    {
        XpingConfig config = Valid(Version + "results: []\nsuppressions: []\noverrides: []\npolicy:\n  categories: {}\n  rules: {}\n");

        Assert.Empty(config.Results);
        Assert.Empty(config.Policy.Base.Categories);
        Assert.Null(config.Policy.Agents);
    }

    [Fact]
    public void TheMessageCarriesNoLocation()
    {
        Diagnostic error = SingleError("schemaVersion: \"1.0\"\n\npolicy:\n  default: warm\n");

        Assert.Equal(".xping.yml", error.File);
        Assert.Equal(4, error.Line);
        Assert.Equal(12, error.Column);
        Assert.Equal("'warm' is not a level; use off, info, warn or block", error.Message);
    }

    [Theory]
    [InlineData("    test: A.B\n")]
    [InlineData("    test: A.B\n    reason: \"\"\n")]
    [InlineData("    test: A.B\n    reason: \"  \t \"\n")]
    public void ASuppressionWithoutAReasonIsAnError(string rest) =>
        Assert.Equal("suppression has no reason", SingleError(Version + "suppressions:\n  - rules: [XP001]\n" + rest).Message);

    [Fact]
    public void AReasonOver500CharactersIsAnError() =>
        Assert.Equal(
            "suppressions[0].reason is longer than 500 characters",
            SingleError(Version + $"suppressions:\n  - rules: [XP001]\n    test: A.B\n    reason: {new string('r', 501)}\n").Message);

    [Theory]
    [InlineData("    test: A.B\n    path: a/**\n", "suppression has both 'test' and 'path'; give exactly one")]
    [InlineData("", "suppression has neither 'test' nor 'path'; give exactly one")]
    public void ASuppressionNeedsExactlyOneOfTestOrPath(string target, string message) =>
        Assert.Equal(message, SingleError(Version + "suppressions:\n  - rules: [XP001]\n    reason: r\n" + target).Message);

    [Fact]
    public void SuppressionsKeepTheirTargetAndLine()
    {
        XpingConfig config = Valid(Version + """
            suppressions:
              - rules: [XP003, XP001]
                test: fp:abc
                reason: moved
              - rules: [XP010]
                path: .github/workflows/*.yml
                reason: nightly
            """);

        Assert.Equal(["XP003", "XP001"], config.Suppressions[0].Rules);
        Assert.Equal(new TestTarget("fp:abc"), config.Suppressions[0].Target);
        Assert.Equal(3, config.Suppressions[0].Line);
        PathTarget path = Assert.IsType<PathTarget>(config.Suppressions[1].Target);
        Assert.Equal(".github/workflows/*.yml", path.Pattern.Pattern);
        Assert.Equal(6, config.Suppressions[1].Line);
    }

    [Theory]
    [InlineData("tests")]
    [InlineData("production")]
    [InlineData("snapshots")]
    public void AnEmptyAnalysisListIsAnError(string key) =>
        Assert.Equal(
            $"analysis.{key} is empty; list at least one path pattern",
            SingleError(Version + $"analysis:\n  {key}: []\n").Message);

    [Fact]
    public void APresentSnapshotsListReplacesTheDefault()
    {
        XpingConfig set = Valid(Version + "analysis:\n  snapshots: [\"**/*.approved.txt\"]\n");
        XpingConfig unset = Valid(Version + "analysis:\n  tests: [\"tests/**\"]\n");

        Assert.Equal(["**/*.approved.txt"], set.Analysis.Snapshots.Select(g => g.Pattern));
        Assert.Null(set.Analysis.Tests);
        Assert.Equal(AnalysisConfig.DefaultSnapshotPatterns, unset.Analysis.Snapshots.Select(g => g.Pattern));
        Assert.Equal(["tests/**"], unset.Analysis.Tests!.Select(g => g.Pattern));
        Assert.Null(unset.Analysis.Production);
    }

    [Theory]
    [InlineData("policy:\n  rules:\n    XP099: block\n", 4, 5)]
    [InlineData("policy:\n  agents:\n    rules: {XP099: block}\n", 4, 13)]
    [InlineData("overrides:\n  - paths: [a/**]\n    policy:\n      rules: {XP099: off}\n", 5, 15)]
    [InlineData("suppressions:\n  - rules: [XP001, XP099]\n    test: A.B\n    reason: r\n", 3, 20)]
    public void AnUnknownRuleIdIsAnError(string body, int line, int column)
    {
        Diagnostic error = SingleError(Version + body);

        Assert.Equal("'XP099' is not a rule this Xping knows; the rules are XP001 to XP010", error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
    }

    // .NET Regex's '$' also matches before a final '\n', so the schema alone would let these through.
    [Theory]
    [InlineData("policy:\n  rules:\n    \"XP001\\n\": block\n", 4, 5)]
    [InlineData("suppressions:\n  - rules: [\"XP001\\n\"]\n    test: A.B\n    reason: r\n", 3, 13)]
    public void ARuleIdWithATrailingNewlineIsAnError(string body, int line, int column)
    {
        Diagnostic error = SingleError(Version + body);

        Assert.Equal("'XP001\\n' is not a rule ID; write XP and three digits, such as XP001", error.Message);
        Assert.Equal((line, column), (error.Line, error.Column));
    }

    [Theory]
    [InlineData("schemaVersion: \"2.0\\n\"\n")]
    [InlineData("schemaVersion: \"1.0\\n\"\n")]
    [InlineData("schemaVersion: |\n  2.0\n")]
    public void ASchemaVersionWithATrailingNewlineIsAnError(string text)
    {
        ConfigLoadResult result = ConfigLoader.Parse(text, ".xping.yml");

        Assert.Null(result.Config);
        Diagnostic error = Assert.Single(result.Diagnostics);
        Assert.Equal(DiagnosticCodes.ConfigInvalid, error.Code);
        Assert.EndsWith("' is not a schema version; write \"major.minor\", such as \"1.0\"", error.Message, StringComparison.Ordinal);
        Assert.Equal((1, 16), (error.Line, error.Column));
    }

    [Theory]
    [InlineData("HEAD")]
    [InlineData("FETCH_HEAD")]
    [InlineData("refs/xping/history")]
    [InlineData("a..b")]
    [InlineData("x.lock")]
    [InlineData("a/.b")]
    [InlineData("a//b")]
    [InlineData("a@{b")]
    [InlineData("@")]
    [InlineData("-x")]
    [InlineData("a.")]
    [InlineData("/a")]
    [InlineData("a b")]
    [InlineData("a\tb")]
    [InlineData("a~b")]
    [InlineData("a:b")]
    public void AHistoryRefMustBeAShortBranchName(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string quoted = "\"" + name.Replace("\t", "\\t", StringComparison.Ordinal) + "\"";

        Diagnostic error = SingleError(Version + $"history:\n  ref: {quoted}\n");

        Assert.StartsWith($"history.ref '{name}' is not a valid branch name: ", error.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("xping-history")]
    [InlineData("team/xping/history")]
    [InlineData("HEADS")]
    [InlineData("my-HEAD")]
    [InlineData("v1.0")]
    public void AValidHistoryRefIsKept(string name) =>
        Assert.Equal(name, Valid(Version + $"history:\n  ref: {name}\n").History.Ref);

    [Fact]
    public void AllErrorsAreReportedInLineOrder()
    {
        string text = """
            schemaVersion: "1.0"
            suppressions:
              - rules: [XP001]
                test: A.B
            policy:
              default: warm
              rules: {XP099: block}
            history:
              window: 1
              ref: HEAD
            overrides:
              - paths: ["/abs"]
                policy: {default: info}
            polcy: {}
            """;

        List<Diagnostic> errors = Errors(text);

        Assert.Equal([3, 6, 7, 9, 10, 12, 14], errors.Select(e => e.Line!.Value));
        Assert.All(errors, e => Assert.Equal(DiagnosticCodes.ConfigInvalid, e.Code));
    }

    [Fact]
    public void ErrorsStopAtTwentyWithACount()
    {
        var text = new StringBuilder(Version);
        for (int i = 0; i < 25; i++)
            text.Append("unknown").Append(i).Append(": 1\n");

        ConfigLoadResult result = Parse(text.ToString());

        Assert.Equal(21, result.Diagnostics.Count);
        Assert.Equal(Enumerable.Range(2, 20), result.Diagnostics.Take(20).Select(d => d.Line!.Value));
        Diagnostic count = result.Diagnostics[^1];
        Assert.Equal("and 5 more errors", count.Message);
        Assert.Equal(DiagnosticSeverity.Error, count.Severity);
    }

    [Fact]
    public void TheFullConfigBindsEveryKey()
    {
        XpingConfig config = ConfigLoader.Read(System.IO.Path.Combine(SamplesDirectory, "full.xping.yml")).Config!;

        Assert.Equal("1.0", config.SchemaVersion);
        Assert.Equal(PolicyLevel.Warn, config.Policy.Base.Default);
        Assert.Equal(PolicyLevel.Info, config.Policy.Base.Categories[RuleCategory.Fingerprint]);
        Assert.Equal(PolicyLevel.Block, config.Policy.Base.Rules["XP004"]);
        Assert.Equal(PolicyLevel.Block, config.Policy.Agents!.Default);
        PolicyOverride legacy = Assert.Single(config.Overrides);
        Assert.Equal(["legacy/**"], legacy.Paths.Select(p => p.Pattern));
        Assert.Equal(PolicyLevel.Info, legacy.Policy.Default);
        Assert.Equal(2, config.Suppressions.Count);
        Assert.Equal(["**/TestResults/*.trx"], config.Results.Select(p => p.Pattern));
        Assert.Equal(new HistoryConfig("xping-history", 90, 100, FailureMessages.None), config.History);
        Assert.Equal(["src/**"], config.Analysis.Production!.Select(p => p.Pattern));
        Assert.Equal("npm test -- -t {name}", config.Capture.RerunCommand);
    }

    [Fact]
    public void ABomIsAccepted() =>
        Valid("\uFEFF" + Version);

    [Fact]
    public void InvalidUtf8IsAnError()
    {
        string directory = Directory.CreateTempSubdirectory("xping-config-").FullName;
        try
        {
            string file = System.IO.Path.Combine(directory, ".xping.yml");
            File.WriteAllBytes(file, [.. Encoding.UTF8.GetBytes(Version + "# "), 0xC3, 0x28, (byte)'\n']);

            ConfigLoadResult result = ConfigLoader.Read(file);

            Assert.Null(result.Config);
            Assert.Equal("the file is not valid UTF-8", Assert.Single(result.Diagnostics).Message);
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}
