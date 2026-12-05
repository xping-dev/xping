// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using System.Text.Json;
using Xping.Core;
using Xping.Core.Diagnostics;
using Xping.Core.Findings;
using Xping.Core.Results;
using Xping.Core.Rules;
using Xping.Reporters.Sarif;
using Xping.Reporters.Tests.Json;
using Xping.Session.Models.Executions;
using static Xping.Reporters.Tests.Sarif.SarifFixtures;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Sarif;

/// <summary>The SARIF log (Spec 037 §4–§9).</summary>
public sealed class SarifLogTests
{
    private const char Replacement = (char)0xFFFD;

    // ---- Rules (§5.1) ----

    [Fact]
    public void TheRulesAreTheCatalogInOrder()
    {
        JsonElement[] rules = Rules(Result([]));

        Assert.Equal(RuleCatalog.All.Count, rules.Length);
        for (int i = 0; i < rules.Length; i++)
        {
            RuleDescriptor descriptor = RuleCatalog.All[i];
            Assert.Equal(descriptor.Id, rules[i].GetProperty("id").GetString());
            Assert.Equal(descriptor.Slug, rules[i].GetProperty("name").GetString());
            Assert.Equal(descriptor.Title, rules[i].GetProperty("shortDescription").GetProperty("text").GetString());
            Assert.Equal(descriptor.Summary, rules[i].GetProperty("fullDescription").GetProperty("text").GetString());
            Assert.StartsWith(descriptor.Summary + " Suppress with ", rules[i].GetProperty("help").GetProperty("text").GetString(), StringComparison.Ordinal);
            Assert.Equal(RuleCatalog.HelpUri(descriptor).AbsoluteUri, rules[i].GetProperty("helpUri").GetString());

            string tag = Assert.Single(rules[i].GetProperty("properties").GetProperty("tags").EnumerateArray()).GetString()!;
            string category = descriptor.Category.ToString();
            Assert.Equal(char.ToLowerInvariant(category[0]) + category[1..], tag);

            string level = descriptor.DefaultLevel switch
            {
                PolicyLevel.Block => "error",
                PolicyLevel.Warn => "warning",
                _ => "note",
            };
            Assert.Equal(level, rules[i].GetProperty("defaultConfiguration").GetProperty("level").GetString());
        }
    }

    [Fact]
    public void TheHelpMarkdownIsTheGuidesWhyAndHowToFix()
    {
        JsonElement rule = Rules(Result([]))[0];
        string markdown = rule.GetProperty("help").GetProperty("markdown").GetString()!;

        Assert.Contains(RuleGuides.Section(RuleIds.AssertionRemoved, RuleGuideSection.WhyItMatters), markdown, StringComparison.Ordinal);
        Assert.Contains(RuleGuides.Section(RuleIds.AssertionRemoved, RuleGuideSection.HowToFix), markdown, StringComparison.Ordinal);
        Assert.DoesNotContain(RuleGuides.Section(RuleIds.AssertionRemoved, RuleGuideSection.Examples), markdown, StringComparison.Ordinal);
        Assert.EndsWith("(`test` for a test, `path` for a file).", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void AnUnknownRuleIsAppended()
    {
        CheckResult result = Result(
        [
            Finding("XP999", PolicyLevel.Warn, FactsTest("A"), [OnHead("tests/A.cs")]),
            Finding("XP998", PolicyLevel.Warn, FactsTest("B"), [OnHead("tests/B.cs")]),
            Finding("XP999", PolicyLevel.Warn, FactsTest("C"), [OnHead("tests/C.cs")]),
        ]);

        JsonElement[] rules = Rules(result);

        Assert.Equal(RuleCatalog.All.Count + 2, rules.Length);
        JsonElement unknown = rules[RuleCatalog.All.Count];
        Assert.Equal("XP999", unknown.GetProperty("id").GetString());
        Assert.Equal("slug", unknown.GetProperty("name").GetString());
        Assert.Equal("Some future rule", unknown.GetProperty("shortDescription").GetProperty("text").GetString());
        Assert.Equal("Some future rule", unknown.GetProperty("fullDescription").GetProperty("text").GetString());
        Assert.StartsWith("Suppress with an `xping:ignore XP999: <reason>` comment", unknown.GetProperty("help").GetProperty("text").GetString(), StringComparison.Ordinal);
        Assert.False(unknown.GetProperty("help").TryGetProperty("markdown", out _));
        Assert.False(unknown.TryGetProperty("helpUri", out _));
        Assert.Equal("XP998", rules[^1].GetProperty("id").GetString());
        Assert.Equal(
            [RuleCatalog.All.Count, RuleCatalog.All.Count + 1, RuleCatalog.All.Count],
            Results(result).Select(r => r.GetProperty("ruleIndex").GetInt32()));
    }

    [Fact]
    public void RuleIndexPointsAtTheRule()
    {
        foreach (string name in SarifGoldenTests.Names)
        {
            CheckResult result = CheckResultSamples.All[name];
            JsonElement run = Run(result);
            if (!run.TryGetProperty("results", out JsonElement results))
                continue;

            JsonElement rules = run.GetProperty("tool").GetProperty("driver").GetProperty("rules");
            foreach (JsonElement item in results.EnumerateArray())
            {
                Assert.Equal(
                    item.GetProperty("ruleId").GetString(),
                    rules[item.GetProperty("ruleIndex").GetInt32()].GetProperty("id").GetString());
            }
        }
    }

    [Fact]
    public void Xp005AndXp010HelpOffersOnlyConfig()
    {
        JsonElement[] rules = Rules(Result([]));

        foreach (JsonElement rule in rules)
        {
            string id = rule.GetProperty("id").GetString()!;
            string help = rule.GetProperty("help").GetProperty("text").GetString()!;
            switch (id)
            {
                case RuleIds.FailureTriage:
                    Assert.EndsWith(" Suppress with a `suppressions` entry in .xping.yml (`test`).", help, StringComparison.Ordinal);
                    break;
                case RuleIds.PipelineWeakened:
                    Assert.EndsWith(" Suppress with a `suppressions` entry in .xping.yml (`path`).", help, StringComparison.Ordinal);
                    break;
                default:
                    Assert.EndsWith(
                        $" Suppress with an `xping:ignore {id}: <reason>` comment on the test while it exists, or a `suppressions` entry in .xping.yml (`test` for a test, `path` for a file).",
                        help,
                        StringComparison.Ordinal);
                    break;
            }

            Assert.Equal(id is RuleIds.FailureTriage or RuleIds.PipelineWeakened, !help.Contains("xping:ignore", StringComparison.Ordinal));
        }
    }

    // ---- Results (§6) ----

    [Theory]
    [InlineData(PolicyLevel.Block, "error")]
    [InlineData(PolicyLevel.Warn, "warning")]
    [InlineData(PolicyLevel.Info, "note")]
    public void LevelFollowsThePolicyLevel(PolicyLevel level, string expected)
    {
        CheckResult result = Result([Finding(RuleIds.AssertionRemoved, level, FactsTest("T"), [OnHead("tests/T.cs")])]);

        Assert.Equal(expected, Assert.Single(Results(result)).GetProperty("level").GetString());
    }

    [Fact]
    public void ASuppressedFindingIsANote()
    {
        CheckResult result = Result(
            [],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Block, FactsTest("T"), [OnHead("tests/T.cs")], suppression: Inline())]);

        Assert.Equal("note", Assert.Single(Results(result)).GetProperty("level").GetString());
    }

    [Fact]
    public void FindingsComeBeforeSuppressedFindings()
    {
        CheckResult result = Result(
            [Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("B"), [OnHead("tests/T.cs")])],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("A"), [OnHead("tests/T.cs")], suppression: Inline())]);

        JsonElement[] results = Results(result);

        Assert.False(results[0].TryGetProperty("suppressions", out _));
        Assert.True(results[1].TryGetProperty("suppressions", out _));
    }

    [Fact]
    public void TheFingerprintIsTheFindingId()
    {
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];
        ReportedFinding[] located = [.. result.Findings.Concat(result.Suppressed).Where(f => f.Locations.Count > 0)];

        JsonElement[] results = Results(result);

        Assert.Equal(located.Length, results.Length);
        for (int i = 0; i < located.Length; i++)
        {
            JsonElement fingerprints = results[i].GetProperty("partialFingerprints");
            Assert.Equal(located[i].Id, fingerprints.GetProperty("primaryLocationLineHash").GetString());
            Assert.Equal(located[i].Id, fingerprints.GetProperty("xpingFindingId/v1").GetString());
        }
    }

    [Fact]
    public void ARerunGivesTheSameBytes()
    {
        CheckResult result = CheckResultSamples.All["problem1-timeout"];
        CheckResult rerun = result with { Timing = new CheckTiming(DateTimeOffset.UnixEpoch.AddDays(1), 5_000, [new StageTiming("rules", 5_000)]) };

        Assert.Equal(Bytes(result), Bytes(rerun));
    }

    // ---- Locations (§6.3) ----

    [Fact]
    public void ThePrimaryRegionIsOneLine()
    {
        JsonElement region = Region(Results(Mixed())[0].GetProperty("locations")[0]);

        Assert.Equal("""{"startLine":12,"startColumn":26}""", Compact(region));
    }

    [Fact]
    public void ARelatedSpanIsWrittenAsIs()
    {
        JsonElement related = Results(Mixed())[0].GetProperty("relatedLocations")[0];

        Assert.Equal("""{"startLine":20,"startColumn":5,"endLine":22,"endColumn":9}""", Compact(Region(related)));
    }

    [Fact]
    public void AWholeLineSpanEndsOnItsOwnLine()
    {
        FindingLocation session = FindingLocation.FromSession(new SourceLocation { File = "tests/T.cs", Line = 7 })!;
        CheckResult result = Result([Finding(RuleIds.FailureTriage, PolicyLevel.Info, FactsTest("T"), [OnHead("tests/T.cs"), session])]);

        JsonElement related = Assert.Single(Results(result)).GetProperty("relatedLocations")[0];

        Assert.Equal("""{"startLine":7,"startColumn":1,"endLine":7}""", Compact(Region(related)));
    }

    [Fact]
    public void ASpanlessLocationIsLine1()
    {
        CheckResult result = Result([Finding(RuleIds.PipelineWeakened, PolicyLevel.Warn, new ReportedFileSubject("ci.yml"), [new FindingLocation("ci.yml", LocationSide.Head)])]);

        JsonElement location = Assert.Single(Results(result)).GetProperty("locations")[0];

        Assert.Equal("""{"startLine":1}""", Compact(Region(location)));
        Assert.Equal("ci.yml", Uri(location));
    }

    [Fact]
    public void ABaseLocationPointsAtTheHeadPathLine1()
    {
        CheckResult result = Result(
        [
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("A"), [OnBase("tests/Old.cs", line: 30, headPath: "tests/New.cs")]),
            Finding(RuleIds.TestSkipped, PolicyLevel.Warn, FactsTest("B"), [new FindingLocation("tests/Gone.cs", LocationSide.Base)]),
        ]);

        JsonElement[] results = Results(result);
        JsonElement renamed = results[0].GetProperty("locations")[0];
        JsonElement spanless = results[1].GetProperty("locations")[0];

        Assert.Equal("tests/New.cs", Uri(renamed));
        Assert.Equal("""{"startLine":1}""", Compact(Region(renamed)));
        Assert.Equal("On base at line 30.", renamed.GetProperty("message").GetProperty("text").GetString());
        Assert.Equal("tests/Gone.cs", Uri(spanless));
        Assert.Equal("""{"startLine":1}""", Compact(Region(spanless)));
        Assert.False(spanless.TryGetProperty("message", out _));
    }

    [Fact]
    public void OtherLocationsAreRelated()
    {
        JsonElement result = Results(Mixed())[0];

        Assert.Single(result.GetProperty("locations").EnumerateArray());
        JsonElement[] related = [.. result.GetProperty("relatedLocations").EnumerateArray()];
        Assert.Equal([1, 2, 3], related.Select(location => location.GetProperty("id").GetInt32()));
        Assert.Equal("tests/New.cs", Uri(related[2]));
        Assert.Equal("""{"startLine":1}""", Compact(Region(related[2])));

        Assert.False(Results(Mixed())[1].TryGetProperty("relatedLocations", out _));
    }

    [Fact]
    public void AFindingWithoutALocationIsLeftOut()
    {
        ReportedFinding located = Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("A", "key:A"), [OnHead("tests/A.cs")]);
        ReportedFinding unlocated = Finding(RuleIds.FailureTriage, PolicyLevel.Info, ResultsTest("B", "key:B"));

        Assert.Equal(
            [located.Id],
            Results(Result([unlocated, located])).Select(r => r.GetProperty("partialFingerprints").GetProperty("xpingFindingId/v1").GetString()));
    }

    [Theory]
    [InlineData("tests/My Tests/#1.cs", "tests/My%20Tests/%231.cs")]
    [InlineData("tests/100%.cs", "tests/100%25.cs")]
    [InlineData("tests/a?b.cs", "tests/a%3Fb.cs")]
    [InlineData("tests/Prüfung.cs", "tests/Pr%C3%BCfung.cs")]
    [InlineData("ab:c/T.cs", "ab%3Ac/T.cs")]
    [InlineData("tests/a@b.cs", "tests/a%40b.cs")]
    [InlineData("tests/a(1)+b,c;d=e!$&'*.cs", "tests/a(1)+b,c;d=e!$&'*.cs")]
    [InlineData("tests/A-Z_a~z.0.cs", "tests/A-Z_a~z.0.cs")]
    public void PathsArePercentEncoded(string path, string encoded)
    {
        Assert.Equal(encoded, SarifUris.Encode(path));

        CheckResult result = Result([Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("T"), [OnHead(path)])]);
        Assert.Equal(encoded, Uri(Assert.Single(Results(result)).GetProperty("locations")[0]));
    }

    // ---- Suppressions (§6.5) ----

    [Fact]
    public void InlineSuppressionsAreInSource()
    {
        JsonElement suppression = Suppression(Inline());

        Assert.Equal("inSource", suppression.GetProperty("kind").GetString());
        Assert.Equal("accepted", suppression.GetProperty("status").GetString());
        Assert.Equal("rewritten in #412", suppression.GetProperty("justification").GetString());
        JsonElement location = suppression.GetProperty("location");
        Assert.Equal("tests/T.cs", Uri(location));
        Assert.Equal("""{"startLine":85}""", Compact(Region(location)));
    }

    [Fact]
    public void ConfigSuppressionsAreExternal()
    {
        JsonElement suppression = Suppression(Config());

        Assert.Equal("external", suppression.GetProperty("kind").GetString());
        Assert.Equal(".xping.yml", Uri(suppression.GetProperty("location")));
        Assert.Equal("""{"startLine":12}""", Compact(Region(suppression.GetProperty("location"))));

        Assert.Equal("external", Suppression(Config() with { Source = null }).GetProperty("kind").GetString());
    }

    [Fact]
    public void ASuppressionAddedInThisChangeIsUnderReview()
    {
        Assert.Equal("underReview", Suppression(Inline(added: true)).GetProperty("status").GetString());
        Assert.Equal("underReview", Suppression(Config(added: true)).GetProperty("status").GetString());
        Assert.Equal("accepted", Suppression(Inline(added: null)).GetProperty("status").GetString());
    }

    [Fact]
    public void AJustificationKeepsItsBrackets()
    {
        JsonElement suppression = Suppression(Inline(reason: "see [#412](x) {0} \\ done"));

        Assert.Equal("see [#412](x) {0} \\ done", suppression.GetProperty("justification").GetString());
    }

    // ---- Text safety (§7) ----

    [Fact]
    public void TheHostileClaimIsInert()
    {
        byte[] bytes = Bytes(CheckResultSamples.All["hostile-claim"]);
        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement result = Assert.Single(document.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray());
        string text = MessageText(result);
        string markdown = MessageMarkdown(result);

        Assert.Contains(@"\[x\](http://evil.example)", text, StringComparison.Ordinal);
        Assert.Contains("<script>", text, StringComparison.Ordinal);
        Assert.Contains("@team", text, StringComparison.Ordinal);
        Assert.Contains("**bold**", text, StringComparison.Ordinal);
        Assert.Contains("`", text, StringComparison.Ordinal);
        AssertBracketsEscaped(text);
        AssertPrintable(text);

        // One code span holds the quoted claim; nothing live outside it.
        string outside = OutsideCodeSpans(markdown);
        Assert.DoesNotContain("<script", outside, StringComparison.Ordinal);
        Assert.DoesNotContain("](", outside, StringComparison.Ordinal);
        Assert.DoesNotContain("@t", outside, StringComparison.Ordinal);
        Assert.Contains("<script>", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void PlainTextEscapesBrackets()
    {
        CheckResult result = Result(
            [Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("[x](1)"), [OnHead("tests/T.cs")], message: @"Test [x](1) removed; path a\b.")],
            diagnostics: [DiagnosticCodes.Create(DiagnosticCodes.TestsWithoutFingerprint, "Test [x](1) has no fingerprint.")]);

        Assert.Equal(@"Test \[x\](1) removed; path a\\b.", MessageText(Assert.Single(Results(result))));
        Assert.Equal(
            @"XPD005 Test \[x\](1) has no fingerprint.",
            Assert.Single(Notifications(result)).GetProperty("message").GetProperty("text").GetString());
    }

    [Fact]
    public void PlainFieldsReplaceControls()
    {
        string hostile = "a" + Esc + "b" + Rlo + "c" + LineSeparator + "d";
        string clean = "a" + Replacement + "b" + Replacement + "c" + Replacement + "d";
        CheckResult result = Result(
            [],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("T"), [OnHead("tests/T.cs")], message: hostile, suppression: Inline(reason: hostile))],
            diagnostics: [DiagnosticCodes.Create(DiagnosticCodes.TestsWithoutFingerprint, hostile)]);

        JsonElement item = Assert.Single(Results(result));
        Assert.Equal(clean, MessageText(item));
        Assert.Equal(clean, item.GetProperty("suppressions")[0].GetProperty("justification").GetString());
        Assert.Equal("XPD005 " + clean, Assert.Single(Notifications(result)).GetProperty("message").GetProperty("text").GetString());
        Assert.DoesNotContain(Esc, MessageMarkdown(item), StringComparison.Ordinal);
    }

    [Fact]
    public void NoLogCommandInTheBytes()
    {
        const string name = "##vso[task.setvariable variable=X]true";
        CheckResult result = Result(
            [Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest(name), [OnHead("tests/T.cs")], message: $"Assertion removed from `{name}`.")]);

        byte[] bytes = Bytes(result);

        Assert.DoesNotContain("##", Encoding.UTF8.GetString(bytes), StringComparison.Ordinal);
        using JsonDocument document = JsonDocument.Parse(bytes);
        JsonElement item = Assert.Single(document.RootElement.GetProperty("runs")[0].GetProperty("results").EnumerateArray());
        Assert.Equal(@"Assertion removed from `##vso\[task.setvariable variable=X\]true`.", MessageText(item));
    }

    [Fact]
    public void BracesAreDoubledInMessages()
    {
        const string name = "Theory(x: {0})";
        CheckResult result = Result(
            [],
            suppressed:
            [
                Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest(name), [OnHead("tests/T.cs")], message: $"Assertion removed from `{name}`.", suppression: Inline(reason: "keeps {0}")),
            ]);

        JsonElement item = Assert.Single(Results(result));

        Assert.Contains("{{0}}", MessageText(item), StringComparison.Ordinal);
        Assert.Contains("`Theory(x: {{0}})`", MessageMarkdown(item), StringComparison.Ordinal);
        Assert.Equal("keeps {0}", item.GetProperty("suppressions")[0].GetProperty("justification").GetString());
    }

    [Fact]
    public void TheMarkdownListsTheEvidence()
    {
        JsonElement item = Results(Mixed())[0];

        Assert.Equal("Something changed\\.⁠\n\n- One\\.⁠\n- Two\\.⁠", MessageMarkdown(item));
        Assert.Equal("Something changed\\.⁠", MessageMarkdown(Results(Mixed())[1]));
    }

    // ---- Invocation (§8) ----

    [Fact]
    public void AnErrorLogHasNoResults()
    {
        CheckResult result = CheckResultSamples.All["error-config"];
        Assert.Equal(CheckOutcome.Error, result.Outcome);

        JsonElement run = Run(result);

        Assert.False(run.TryGetProperty("results", out _));
        Assert.False(run.GetProperty("invocations")[0].GetProperty("executionSuccessful").GetBoolean());
        Assert.NotEmpty(Notifications(result));
    }

    [Fact]
    public void DiagnosticsAreNotifications()
    {
        CheckResult result = CheckResults.Error(
            ExitCodes.InputError,
            CheckMode.Ci,
            CheckInputs.Empty,
            [
                DiagnosticCodes.Create(DiagnosticCodes.ConfigInvalid, "unknown key 'polcy'", ".xping.yml", 3, 3),
                DiagnosticCodes.Create(DiagnosticCodes.BaseConfigUnusable, "bad value", "4f1c2a9:.xping.yml", 7),
                DiagnosticCodes.Create(DiagnosticCodes.FileNotAnalyzed, "too large", "tests/Big.cs"),
                DiagnosticCodes.Create(DiagnosticCodes.TestsWithoutFingerprint, "3 tests have no fingerprint."),
            ],
            null,
            ProducerInfo.Xping("0.0.0"),
            MessageScrubber.PatternsOnly);

        JsonElement[] notifications = Notifications(result);

        // In the result's diagnostic order, as the JSON writes them.
        Assert.Equal(
            result.Diagnostics.Order(DiagnosticOrder.Comparer).Select(d => d.Code),
            notifications.Select(n => n.GetProperty("message").GetProperty("text").GetString()![..6]));
        Assert.Equal(
            new[]
            {
                ("error", "XPD009 .xping.yml:3:3: unknown key 'polcy'"),
                ("warning", "XPD012 4f1c2a9:.xping.yml:7: bad value"),
                ("warning", "XPD008 tests/Big.cs: too large"),
                ("note", "XPD005 3 tests have no fingerprint."),
            }.Order(),
            notifications
                .Select(n => (n.GetProperty("level").GetString()!, n.GetProperty("message").GetProperty("text").GetString()!))
                .Order());
        Assert.All(notifications, n =>
        {
            Assert.False(n.TryGetProperty("descriptor", out _));
            Assert.False(n.TryGetProperty("locations", out _));
        });
    }

    [Fact]
    public void NoDiagnosticsNoNotifications()
    {
        JsonElement invocation = Run(Result([])).GetProperty("invocations")[0];

        Assert.True(invocation.GetProperty("executionSuccessful").GetBoolean());
        Assert.False(invocation.TryGetProperty("toolExecutionNotifications", out _));
    }

    [Fact]
    public void ABlockedRunIsSuccessful()
    {
        CheckResult result = CheckResultSamples.All["problem2-hollowed"];
        Assert.Equal(CheckOutcome.Block, result.Outcome);

        Assert.True(Run(result).GetProperty("invocations")[0].GetProperty("executionSuccessful").GetBoolean());
    }

    [Fact]
    public void TheLogHoldsNoRunnerPath()
    {
        JsonElement baseId = Run(Result([])).GetProperty("originalUriBaseIds").GetProperty("SRCROOT");

        Assert.False(baseId.TryGetProperty("uri", out _));
        Assert.Equal("utf16CodeUnits", Run(Result([])).GetProperty("columnKind").GetString());
    }

    private static JsonElement Suppression(ReportedSuppression suppression)
    {
        CheckResult result = Result(
            [],
            suppressed: [Finding(RuleIds.AssertionRemoved, PolicyLevel.Warn, FactsTest("T"), [OnHead("tests/T.cs")], suppression: suppression)]);
        return Assert.Single(Assert.Single(Results(result)).GetProperty("suppressions").EnumerateArray());
    }

    private static string Compact(JsonElement element) => JsonSerializer.Serialize(element);

    private static void AssertBracketsEscaped(string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            if (text[i] is '[' or ']')
                Assert.True(EscapedAt(text, i), $"Unescaped '{text[i]}' at {i} in {text}");
        }
    }

    // Preceded by an odd number of backslashes.
    private static bool EscapedAt(string text, int index)
    {
        int slashes = 0;
        for (int i = index - 1; i >= 0 && text[i] == '\\'; i--)
            slashes++;
        return slashes % 2 == 1;
    }

    private static void AssertPrintable(string text)
    {
        foreach (char c in text)
        {
            Assert.False(
                char.GetUnicodeCategory(c) is UnicodeCategory.Control or UnicodeCategory.Format
                    or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator,
                $"U+{(int)c:X4} in {text}");
        }
    }

    // A span opens with a run of backticks and closes at the next run of the same length.
    private static string OutsideCodeSpans(string markdown)
    {
        StringBuilder outside = new();
        int open = 0;
        int i = 0;
        while (i < markdown.Length)
        {
            if (markdown[i] != '`')
            {
                if (open == 0)
                    outside.Append(markdown[i]);
                i++;
                continue;
            }

            int run = 0;
            while (i < markdown.Length && markdown[i] == '`')
            {
                run++;
                i++;
            }

            if (open == 0)
                open = run;
            else if (run == open)
                open = 0;
        }

        return outside.ToString();
    }
}
