// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Reporters.Markdown;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Tests.Markdown;

/// <summary><see cref="MarkdownText"/> and the dialects (Spec 035 §7, §11).</summary>
public sealed class MarkdownTextTests
{
    // Built from code points so no editor or tool turns them into something else.
    private static readonly string J = ((char)0x2060).ToString();
    private static readonly string R = ((char)0xFFFD).ToString();

    // In the expected values, ^ stands for the word joiner.
    [Theory]
    [InlineData("<b>&", "&lt;b&gt;&amp;^")]
    [InlineData("@team", "@^team")]
    [InlineData("#12", "\\#^12")]
    [InlineData("GH-12", "GH\\-^12")]
    [InlineData("!12", "\\!^12")]
    [InlineData("$x$", "\\$^x\\$^")]
    [InlineData("~l %m", "\\~^l %^m")]
    [InlineData("https://e.x", "https:^//e\\.^x")]
    [InlineData("[x](y) *a* _b_ ===", "\\[x\\]\\(y\\) \\*a\\* \\_b\\_ \\=\\=\\=")]
    [InlineData("a\\b|c{d}+", "a\\\\b\\|c\\{d\\}\\+")]
    public void EscapeLeavesNothingLive(string text, string expected)
    {
        ArgumentNullException.ThrowIfNull(expected);
        Assert.Equal(expected.Replace("^", J, StringComparison.Ordinal), MarkdownText.Escape(text));
    }

    [Fact]
    public void ControlsBecomeTheReplacementCharacter()
    {
        string text = string.Concat(
            "a\nb", ((char)0x1B).ToString(), "c", ((char)0x202E).ToString(), "d", ((char)0x2028).ToString(), "e", ((char)0x200D).ToString(), "f", ((char)0xD800).ToString());

        Assert.Equal($"a{R}b{R}c{R}d{R}e{R}f{R}", MarkdownText.Escape(text));
        Assert.Equal($"`a{R}b`", MarkdownText.Code("a\nb"));
        Assert.Equal($"a{R}b", MarkdownText.Inline("a" + ((char)0x2029).ToString() + "b"));
    }

    [Fact]
    public void InlineKeepsCodeAndEscapesTheRest()
    {
        Assert.Equal($"Uses `@team <b>` now\\.{J}", MarkdownText.Inline("Uses `@team <b>` now."));
        Assert.Equal("``a`b``", MarkdownText.Inline("`` a`b ``"));
        Assert.Equal("` `", MarkdownText.Inline("` `"));
    }

    [Fact]
    public void CodeFencesEveryBacktickRun() =>
        Assert.Equal("``` `a``b ```", MarkdownText.Code("`a``b"));

    [Fact]
    public void GitLabRendersLikeGitHubAndAzureDevOpsBreaksWithANewline()
    {
        IMarkdownDialect github = MarkdownDialects.For(CiProvider.GitHub);
        IMarkdownDialect gitlab = MarkdownDialects.For(CiProvider.GitLab);
        IMarkdownDialect azure = MarkdownDialects.For(CiProvider.AzureDevOps);

        Assert.Equal("<br>\n", github.LineBreak());
        Assert.Equal(github.LineBreak(), gitlab.LineBreak());
        Assert.Equal("\n", azure.LineBreak());
        Assert.Equal("<details><summary>Show 2</summary>\n\nx\n\n</details>", azure.Details("Show 2", "x"));
        Assert.Equal(CiProvider.AzureDevOps, azure.Provider);
    }

    [Fact]
    public void EmojiMirrorTheTextGlyphs()
    {
        IMarkdownDialect dialect = MarkdownDialects.For(CiProvider.GitHub);

        Assert.Equal(
            ["✅", "❌", "⚠️", "ℹ️", "🔕"],
            Enum.GetValues<ReportEmoji>().Select(dialect.Emoji));
    }
}
