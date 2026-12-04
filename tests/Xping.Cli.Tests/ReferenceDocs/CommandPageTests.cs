// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.CommandLine;

namespace Xping.Cli.Tests.ReferenceDocs;

// Spec 046 §6: commands.md from the command tree.
public sealed class CommandPageTests
{
    private static string Page => CommandPage.Render().Content;

    [Fact]
    public void EveryCommandAndOptionIsListed()
    {
        RootCommand root = CommandPage.BuildTree();
        string page = Page;

        foreach ((Command command, string heading) in Commands(root, "xping"))
        {
            Assert.Contains($"\n## {heading}\n", page, StringComparison.Ordinal);
            foreach (Option option in command.Options.Where(o => !o.Hidden && !CommandPage.IsGlobal(o)))
                Assert.Contains($"| `{option.Name}`", Section(page, heading), StringComparison.Ordinal);
        }
    }

    [Fact]
    public void CommandsAreDepthFirstInDeclarationOrder()
    {
        string[] headings = [.. Page.Split('\n').Where(line => line.StartsWith("## xping ", StringComparison.Ordinal)).Select(line => line[3..])];

        Assert.Equal([.. Commands(CommandPage.BuildTree(), "xping").Select(c => c.Heading)], headings);
        Assert.Equal("xping check", headings[0]);
        Assert.Equal("xping skills install", headings[^1]);
    }

    [Fact]
    public void HiddenOptionsAreLeftOut()
    {
        RootCommand root = CommandPage.BuildTree();
        Command check = root.Subcommands.Single(c => c.Name == "check");
        check.Options.Add(new Option<bool>("--secret-switch") { Hidden = true, Description = "Hidden." });
        check.Subcommands.Add(new Command("ghost", "Hidden.") { Hidden = true });

        string page = CommandPage.Render(root).Content;

        Assert.DoesNotContain("--secret-switch", page, StringComparison.Ordinal);
        Assert.DoesNotContain("ghost", page, StringComparison.Ordinal);
    }

    [Fact]
    public void GlobalOptionsAreListedOnce()
    {
        string page = Page;

        Assert.Single(Occurrences(page, "| `--verbose` |"));
        Assert.Single(Occurrences(page, "| `--help`, `-h`, `-?` |"));
        Assert.Single(Occurrences(page, "| `--version` |"));
        Assert.Contains("| `--help`, `-h`, `-?` | Show help and usage information. |", page, StringComparison.Ordinal);
        Assert.DoesNotContain("`/h`", page, StringComparison.Ordinal);
        Assert.Contains("| `--verbose` | Write diagnostics to standard error. |", page, StringComparison.Ordinal);
    }

    [Fact]
    public void AllowedValuesComeFromTheOption()
    {
        string check = Section(Page, "xping check");

        // In the order GetCompletions gives them: System.CommandLine sorts completions.
        Assert.Contains("| `--format` | `json`, `sarif`, `text` | `text` | Output format. |", check, StringComparison.Ordinal);
        Assert.Contains("| `--provider` | `auto`, `azure-devops`, `github`, `gitlab`, `none` | `auto` |", check, StringComparison.Ordinal);
        Assert.Contains("| `--local` | | |", check, StringComparison.Ordinal);
        Assert.Contains("| `--base` | `<value>` | |", check, StringComparison.Ordinal);
    }

    [Fact]
    public void ArgumentsGetTheirOwnTable()
    {
        string add = Section(Page, "xping fingerprint add");

        Assert.Contains("xping fingerprint add [<paths>...]", add, StringComparison.Ordinal);
        Assert.Contains("| `<paths>` | zero or more |", add, StringComparison.Ordinal);
    }

    [Fact]
    public void ACommandWithSubcommandsLinksThem() =>
        Assert.Contains("| [xping fingerprint add](#xping-fingerprint-add) |", Section(Page, "xping fingerprint"), StringComparison.Ordinal);

    private static IEnumerable<(Command Command, string Heading)> Commands(Command parent, string path)
    {
        foreach (Command command in parent.Subcommands.Where(c => !c.Hidden))
        {
            string heading = path + " " + command.Name;
            yield return (command, heading);
            foreach ((Command, string) sub in Commands(command, heading))
                yield return sub;
        }
    }

    private static string Section(string page, string heading)
    {
        int start = page.IndexOf($"\n## {heading}\n", StringComparison.Ordinal);
        Assert.True(start >= 0, $"No section {heading}.");
        int end = page.IndexOf("\n## ", start + 1, StringComparison.Ordinal);
        return page[start..(end < 0 ? page.Length : end)];
    }

    private static IEnumerable<int> Occurrences(string text, string value)
    {
        for (int i = text.IndexOf(value, StringComparison.Ordinal); i >= 0; i = text.IndexOf(value, i + 1, StringComparison.Ordinal))
            yield return i;
    }
}
