// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Config;
using Xping.Core.Diagnostics;
using Xping.Core.Rules;

namespace Xping.Cli.Tests.ReferenceDocs;

/// <summary><c>rules/index.md</c> and one <c>rules/xpNNN.md</c> per rule (Spec 046 §4).</summary>
internal static class RulePages
{
    /// <summary>The reason in every suppression example.</summary>
    public const string ExampleReason = "requirement changed, see #123";

    /// <summary>The test in a <c>test</c> suppression example.</summary>
    public const string ExampleTest = "Shop.Tests.CheckoutTests.AppliesDiscount";

    /// <summary>The file in a <c>path</c> suppression example.</summary>
    public const string ExamplePath = ".github/workflows/ci.yml";

    private static readonly Dictionary<RuleInput, string> InputNames = new()
    {
        [RuleInput.TestChanges] = "test changes",
        [RuleInput.ChangedFiles] = "changed files",
        [RuleInput.Results] = "test results",
        [RuleInput.Baselines] = "history",
        [RuleInput.PullRequestText] = "pull request title, description and commit messages",
        [RuleInput.FingerprintSearch] = "fingerprints across the repository",
    };

    private static readonly Dictionary<RuleCategory, string> CategoryLines = new()
    {
        [RuleCategory.Weakening] = "Changes that make a test check less or run less.",
        [RuleCategory.Triage] = "Verdicts on failing tests: flaky or real.",
        [RuleCategory.Fingerprint] = "Test identity, which history is keyed by.",
        [RuleCategory.Review] = "Changes a person should look at, not weakenings.",
        [RuleCategory.Pipeline] = "Weakening outside test code: CI, test config and build files.",
    };

    public static IEnumerable<GeneratedPage> Render() =>
        [Index(RuleCatalog.All), .. RuleCatalog.All.Select(Page)];

    /// <summary>The page's file name: the ID in lowercase (§4.1).</summary>
    public static string FileName(RuleDescriptor rule) =>
#pragma warning disable CA1308 // A file name, and the docs URL's last segment (RuleCatalog.HelpUri); not a comparison.
        rule.Id.ToLowerInvariant() + ".md";
#pragma warning restore CA1308

    public static string Level(PolicyLevel level) => ConfigValues.Name(level);

    public static string Category(RuleCategory category) => ConfigValues.Name(category);

    /// <summary>The default level as the pages show it; a locked rule says config can't change it.</summary>
    public static string DefaultLevel(RuleDescriptor rule, bool longForm) =>
        !rule.LevelLocked ? Level(rule.DefaultLevel)
        : longForm ? $"{Level(rule.DefaultLevel)} (locked: .xping.yml can't change it)"
        : $"{Level(rule.DefaultLevel)} (locked)";

    public static GeneratedPage Index(IReadOnlyList<RuleDescriptor> rules)
    {
        string levels = string.Join(", ", Enum.GetValues<PolicyLevel>().Select(level => Markdown.Code(Level(level))));
        List<string> blocks =
        [
            "# Rules",
            "Each rule reports one kind of weakened test, or one thing a reviewer should look at. "
                + "A rule's ID, such as `XP001`, is its only stable key: configuration, suppressions and output all use it, "
                + "and an ID is never reused. Names and titles may change. "
                + $"Each rule has a default level; set your own in [`.xping.yml`](../config.md) ({levels}).",
        ];

        foreach (RuleCategory category in Enum.GetValues<RuleCategory>())
        {
            RuleDescriptor[] inCategory = [.. rules.Where(rule => rule.Category == category).OrderBy(rule => rule.Id, StringComparer.Ordinal)];
            if (inCategory.Length == 0)
                continue;
            if (!CategoryLines.TryGetValue(category, out string? line))
                throw new InvalidOperationException($"Category {category} has no line in the rule index.");

            string name = Category(category);
            blocks.Add("## " + char.ToUpperInvariant(name[0]) + name[1..]);
            blocks.Add(line);
            blocks.Add(Markdown.Table(
                ["Rule", "Title", "Default"],
                inCategory.Select(rule => (IReadOnlyList<string>)
                    [$"[{rule.Id}]({FileName(rule)})", Markdown.Escape(rule.Title), DefaultLevel(rule, longForm: false)])));
        }

        return ReferenceDocs.Page("rules/index.md", blocks);
    }

    public static GeneratedPage Page(RuleDescriptor rule)
    {
        List<string> blocks =
        [
            $"# {rule.Id}: {Markdown.Escape(rule.Title)}",
            Markdown.Escape(rule.Summary),
            Markdown.Table(
                ["", ""],
                [
                    ["ID", Markdown.CodeCell(rule.Id)],
                    ["Name", Markdown.CodeCell(rule.Slug)],
                    ["Category", Category(rule.Category)],
                    ["Default level", DefaultLevel(rule, longForm: true)],
                    ["Reads", Reads(rule)],
                ]),
        ];

        for (int i = 0; i < RuleGuides.Headings.Count; i++)
        {
            blocks.Add("## " + RuleGuides.Headings[i]);
            blocks.Add(RuleGuides.Section(rule.Id, (RuleGuideSection)i));
        }

        blocks.Add("## Configure");
        blocks.AddRange(Configure(rule));
        blocks.Add("## Suppress");
        blocks.AddRange(Suppress(rule));
        return ReferenceDocs.Page("rules/" + FileName(rule), blocks);
    }

    /// <summary>Required inputs, then <c>optional:</c> and the rest, in descriptor order.</summary>
    public static string Reads(RuleDescriptor rule)
    {
        string[] required = [.. rule.Inputs.Where(input => input.Required).Select(input => InputName(input.Input))];
        string[] optional = [.. rule.Inputs.Where(input => !input.Required).Select(input => InputName(input.Input))];
        string text = string.Join(", ", required);
        if (optional.Length > 0)
            text += (text.Length > 0 ? "; " : string.Empty) + "optional: " + string.Join(", ", optional);
        return text;
    }

    /// <summary>The <c>policy.rules</c> snippet of an unlocked rule (§4.2).</summary>
    public static string ConfigureYaml(RuleDescriptor rule) =>
        $"policy:\n  rules:\n    {rule.Id}: {Level(PolicyLevel.Block)}";

    /// <summary>The inline suppression comment (§4.2). C# only: the one analyzed language in v1.</summary>
    public static string InlineComment(RuleDescriptor rule) => $"// xping:ignore {rule.Id}: {ExampleReason}";

    /// <summary>The <c>suppressions</c> snippet, keyed by the rule's suggested key (§4.2).</summary>
    public static string SuppressionYaml(RuleDescriptor rule)
    {
        string target = rule.SuggestedSuppressionKey switch
        {
            SuppressionTargetKind.Test => "test: " + ExampleTest,
            SuppressionTargetKind.Path => "path: " + ExamplePath,
            _ => throw new InvalidOperationException($"{rule.Id} suggests {rule.SuggestedSuppressionKey}, which has no example."),
        };

        // Quoted: " #" would start a YAML comment.
        return $"suppressions:\n  - rules: [{rule.Id}]\n    {target}\n    reason: \"{ExampleReason}\"";
    }

    private static IEnumerable<string> Configure(RuleDescriptor rule)
    {
        if (rule.LevelLocked)
        {
            yield return $"Always {Markdown.Code(Level(rule.DefaultLevel))}. "
                + $"Naming {rule.Id} or its category in `policy` or `overrides` is an error ({DiagnosticCodes.ConfigInvalid}).";
            yield break;
        }

        string levels = string.Join(", ", Enum.GetValues<PolicyLevel>().Select(level => Markdown.Code(Level(level))));
        yield return $"Set its level in [`.xping.yml`](../config.md) ({levels}). Add to an existing file:";
        yield return "```yaml\n" + ConfigureYaml(rule) + "\n```";
        yield return $"Or for its whole category, with {Markdown.Code("policy.categories." + Category(rule.Category))}. "
            + "`overrides` sets it per path.";
    }

    private static IEnumerable<string> Suppress(RuleDescriptor rule)
    {
        if (rule.InlineSuppressible)
        {
            yield return "On the test, with a reason:";
            yield return "```csharp\n" + InlineComment(rule) + "\n```";
            yield return "Or in `.xping.yml`:";
        }
        else
        {
            // TODO(spec): name the diagnostic, "(it gives XPD032)", once Spec 019 phase 2 adds it to DiagnosticCodes.
            yield return "An `xping:ignore` comment can't reach this rule's findings. Suppress them in `.xping.yml`:";
        }

        yield return "```yaml\n" + SuppressionYaml(rule) + "\n```";
        yield return "A `test` entry applies from the pull request that adds it, unless the test was deleted; "
            + "a `path` entry (a file pattern) applies only once merged. "
            + "A suppressed finding stays in the report, and one added in the change is shown to the reviewer.";
    }

    private static string InputName(RuleInput input) =>
        InputNames.TryGetValue(input, out string? name)
            ? name
            : throw new InvalidOperationException($"Rule input {input} has no name on the rule pages.");
}
