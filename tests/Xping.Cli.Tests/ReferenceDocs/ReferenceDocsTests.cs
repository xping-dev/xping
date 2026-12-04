// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.RegularExpressions;

namespace Xping.Cli.Tests.ReferenceDocs;

// Spec 046 §7, §10: the checked-in pages match the generator, byte for byte.
public sealed partial class ReferenceDocsTests
{
    private const string RegenerateCommand =
        "dotnet test --project tests/Xping.Cli.Tests -- --filter-method \"*.RegenerateReferenceDocs\" --explicit only";

    [Fact]
    public void TheReferenceDocsAreCurrent()
    {
        string[] stale =
        [
            .. ReferenceDocs.Render()
                .Where(page => ReadOrNull(page.Path) != page.Content)
                .Select(page => page.Path),
        ];

        Assert.True(stale.Length == 0,
            $"Stale reference pages under docs/reference/: {string.Join(", ", stale)}. Regenerate them with:\n{RegenerateCommand}");
    }

    [Fact]
    public void NoGeneratedPageIsLeftOver()
    {
        HashSet<string> rendered = [.. ReferenceDocs.Render().Select(page => page.Path)];

        string[] leftover = [.. ReferenceDocs.MarkedFiles().Where(path => !rendered.Contains(path))];

        Assert.True(leftover.Length == 0,
            $"Generated pages the generator no longer renders: {string.Join(", ", leftover)}. Delete them with:\n{RegenerateCommand}");
    }

    [Fact(Explicit = true)]
    public void RegenerateReferenceDocs() => ReferenceDocs.Write();

    [Fact]
    public void EveryPageStartsWithTheMarkerAndEndsWithOneNewline() =>
        Assert.All(ReferenceDocs.Render(), page =>
        {
            Assert.StartsWith(ReferenceDocs.Marker + "\n", page.Content, StringComparison.Ordinal);
            Assert.EndsWith("\n", page.Content, StringComparison.Ordinal);
            Assert.False(page.Content.EndsWith("\n\n", StringComparison.Ordinal), page.Path);
            Assert.DoesNotContain('\r', page.Content);
            Assert.Single(Markdown.LinesOutsideFences(page.Content), line => line.StartsWith("# ", StringComparison.Ordinal));
        });

    [Theory]
    [InlineData("de-DE")]
    [InlineData("tr-TR")]
    public void RenderingIsTheSameUnderAnyCulture(string name)
    {
        IReadOnlyList<GeneratedPage> invariant = ReferenceDocs.Render();
        CultureInfo culture = CultureInfo.CurrentCulture, uiCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(name);
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(name);

            Assert.Equal(invariant, ReferenceDocs.Render());
        }
        finally
        {
            CultureInfo.CurrentCulture = culture;
            CultureInfo.CurrentUICulture = uiCulture;
        }
    }

    [Fact]
    public void PlainTextIsEscaped()
    {
        Assert.Equal(
            @"A test: fp:\<value\>, \*\* any, a\\b, x \| y, a \_b\_ \[c\] \`d\` &amp; e.",
            Markdown.Escape(@"A test: fp:<value>, ** any, a\b, x | y, a _b_ [c] `d` & e."));
        Assert.Equal(@"\# not a heading", Markdown.Escape("# not a heading"));
        Assert.Equal(@"\- not a list", Markdown.Escape("- not a list"));
        Assert.Equal("`policy.rules.<rule ID>`", Markdown.Code("policy.rules.<rule ID>"));
        Assert.Equal("`` a`b ``", Markdown.Code("a`b"));
        Assert.Equal(@"`a \| b`", Markdown.CodeCell("a | b"));
    }

    [Fact]
    public void EveryRelativeLinkResolves()
    {
        IReadOnlyList<GeneratedPage> pages = ReferenceDocs.Render();
        HashSet<string> rendered = [.. pages.Select(page => page.Path)];

        Assert.All(pages, page =>
        {
            string folder = Path.GetDirectoryName(page.Path)!.Replace('\\', '/');
            foreach (Match link in LinkTarget().Matches(WithoutCode(page.Content)))
            {
                string url = link.Groups["url"].Value;
                if (url.StartsWith("https://", StringComparison.Ordinal))
                {
                    Assert.StartsWith("https://docs.xping.io/", url, StringComparison.Ordinal);
                    continue;
                }

                Assert.DoesNotContain("://", url, StringComparison.Ordinal);
                string[] parts = url.Split('#', 2);
                string target = parts[0].Length == 0
                    ? page.Path
                    : Path.GetRelativePath(".", Path.Combine(folder, parts[0])).Replace('\\', '/');

                Assert.True(
                    rendered.Contains(target) || File.Exists(Path.Combine(ReferenceDocs.ReferenceRoot, target)),
                    $"{page.Path} links {url}, which names no file under docs/reference/.");
                if (parts.Length == 2)
                {
                    string content = pages.FirstOrDefault(p => p.Path == target)?.Content
                        ?? File.ReadAllText(Path.Combine(ReferenceDocs.ReferenceRoot, target));
                    Assert.Contains(Markdown.LinesOutsideFences(content), line => line.StartsWith('#') && Markdown.Anchor(line.TrimStart('#').Trim()) == parts[1]);
                }
            }
        });
    }

    private static string? ReadOrNull(string path)
    {
        string file = Path.Combine(ReferenceDocs.ReferenceRoot, path);
        return File.Exists(file) ? File.ReadAllText(file) : null;
    }

    // Links inside fenced blocks and code spans are text, not links.
    private static string WithoutCode(string markdown) =>
        InlineCode().Replace(FencedBlock().Replace(markdown, string.Empty), string.Empty);

    [GeneratedRegex(@"\]\((?<url>[^)\s]+)\)|<(?<url>https?://[^>]+)>")]
    private static partial Regex LinkTarget();

    [GeneratedRegex(@"(?ms)^(```|~~~).*?^\1\s*$")]
    private static partial Regex FencedBlock();

    [GeneratedRegex(@"`[^`\n]*`")]
    private static partial Regex InlineCode();
}
