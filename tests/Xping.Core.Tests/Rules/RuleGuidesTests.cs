// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;
using Xping.Core.Rules;

namespace Xping.Core.Tests.Rules;

// Spec 046 §3.4: one guide per rule, with the five fixed sections.
public sealed partial class RuleGuidesTests
{
    private const string Valid = """
        ## What it finds

        Finds.

        ## Why it matters

        Matters.

        ## Examples

        ### One

        ```csharp
        Old();
        ```

        > Message.

        ## Not flagged

        Nothing.

        ## How to fix

        Fix it.
        """;

    public static TheoryData<string> RuleIdList => [.. RuleCatalog.All.Select(rule => rule.Id)];

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void EveryRuleHasAGuideWithTheFixedSections(string ruleId) =>
        Assert.All(Enum.GetValues<RuleGuideSection>(), section =>
        {
            string text = RuleGuides.Section(ruleId, section);
            Assert.False(string.IsNullOrWhiteSpace(text), $"{ruleId} {section} is empty.");
            Assert.Equal(text.Trim(), text);
            Assert.DoesNotContain('\r', text);
        });

    [Fact]
    public void EveryGuideIsARule() =>
        Assert.Equal(RuleCatalog.All.Select(rule => rule.Id), RuleGuides.RuleIds);

    [Fact]
    public void ARuleWithoutAGuideThrows() =>
        Assert.Throws<ArgumentException>(() => RuleGuides.Section("XP999", RuleGuideSection.Examples));

    [Fact]
    public void AValidGuideSplitsIntoItsSections()
    {
        IReadOnlyList<string> sections = RuleGuides.Parse("XP001", Valid);

        Assert.Equal(["Finds.", "Matters.", "### One\n\n```csharp\nOld();\n```\n\n> Message.", "Nothing.", "Fix it."], sections);
    }

    [Fact]
    public void CarriageReturnsBecomeLineFeeds()
    {
        IReadOnlyList<string> sections = RuleGuides.Parse("XP001", Valid.Replace("\n", "\r\n", StringComparison.Ordinal));

        Assert.Equal(RuleGuides.Parse("XP001", Valid), sections);
    }

    [Fact]
    public void AGuideWithAMissingSectionThrows()
    {
        string guide = Valid.Replace("## Not flagged\n\nNothing.\n\n", string.Empty, StringComparison.Ordinal);

        InvalidDataException e = Assert.Throws<InvalidDataException>(() => RuleGuides.Parse("XP001", guide));
        Assert.Contains("XP001", e.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void AGuideWithAnExtraSectionThrows() =>
        Assert.Throws<InvalidDataException>(() => RuleGuides.Parse("XP001", Valid + "\n\n## See also\n\nMore."));

    [Fact]
    public void AGuideWithSectionsOutOfOrderThrows()
    {
        string guide = Valid
            .Replace("## What it finds", "## TEMP", StringComparison.Ordinal)
            .Replace("## Why it matters", "## What it finds", StringComparison.Ordinal)
            .Replace("## TEMP", "## Why it matters", StringComparison.Ordinal);

        Assert.Throws<InvalidDataException>(() => RuleGuides.Parse("XP001", guide));
    }

    [Fact]
    public void TextBeforeTheFirstSectionThrows() =>
        Assert.Throws<InvalidDataException>(() => RuleGuides.Parse("XP001", "Intro.\n\n" + Valid));

    [Fact]
    public void ALevelOneHeadingThrows() =>
        Assert.Throws<InvalidDataException>(() => RuleGuides.Parse("XP001", "# XP001\n\n" + Valid));

    [Fact]
    public void AnUnclosedFenceThrows() =>
        Assert.Throws<InvalidDataException>(() => RuleGuides.Parse("XP001", Valid + "\n\n```text\nopen"));

    [Theory]
    [InlineData("```yaml\n## not a section\n```")]
    [InlineData("~~~~\n## not a section\n~~~\n## still not\n~~~~")]
    [InlineData("````markdown\n```\n## not a section\n```\n````")]
    public void AHeadingInsideAFenceIsNotASection(string fenced)
    {
        string guide = Valid.Replace("Nothing.", fenced, StringComparison.Ordinal);

        Assert.Equal(fenced, RuleGuides.Parse("XP001", guide)[(int)RuleGuideSection.NotFlagged]);
    }

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void GuideLinksAreAbsolute(string ruleId)
    {
        string guide = string.Join("\n", Enum.GetValues<RuleGuideSection>().Select(s => RuleGuides.Section(ruleId, s)));

        Assert.All(LinkTarget().Matches(guide), link => Assert.StartsWith(
            "https://docs.xping.io/", link.Groups["url"].Value, StringComparison.Ordinal));
        Assert.DoesNotMatch(@"(?m)^\[[^\]]+\]:", guide);
    }

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void EachExampleHasCodeAndAMessage(string ruleId)
    {
        List<List<string>> examples = Examples(RuleGuides.Section(ruleId, RuleGuideSection.Examples));

        Assert.NotEmpty(examples);
        Assert.All(examples, lines =>
        {
            string title = lines[0];
            Assert.Contains(lines, line => FenceWithLanguage().IsMatch(line));
            Assert.True(lines.Any(line => line.StartsWith("> ", StringComparison.Ordinal)), $"{ruleId} {title} has no message.");
        });
    }

    [Theory]
    [MemberData(nameof(RuleIdList))]
    public void ExamplesStartWithASubsection(string ruleId) =>
        Assert.StartsWith("### ", RuleGuides.Section(ruleId, RuleGuideSection.Examples), StringComparison.Ordinal);

    // Each "### " outside a fence starts an example; the first line of each list is its heading.
    private static List<List<string>> Examples(string section)
    {
        List<List<string>> examples = [];
        bool inFence = false;
        foreach (string line in section.Split('\n'))
        {
            if (line.StartsWith("```", StringComparison.Ordinal) || line.StartsWith("~~~", StringComparison.Ordinal))
                inFence = !inFence;
            else if (!inFence && line.StartsWith("### ", StringComparison.Ordinal))
                examples.Add([]);

            if (examples.Count > 0)
                examples[^1].Add(line);
        }

        return examples;
    }

    [GeneratedRegex(@"\]\((?<url>[^)\s]+)[^)]*\)|<(?<url>[a-z]+://[^>]+)>")]
    private static partial Regex LinkTarget();

    [GeneratedRegex(@"^(```|~~~)[A-Za-z0-9+#-]+\s*$")]
    private static partial Regex FenceWithLanguage();
}
