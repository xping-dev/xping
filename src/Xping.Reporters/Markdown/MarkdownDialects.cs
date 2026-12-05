// SPDX-License-Identifier: MIT
// Copyright (c) Xping
//
// Adapted from xping-dev/dashboard@f250a6e src/Core/Xping.Application/Core/Services/PullRequestReports/Rendering
// (relicensed under MIT; see docs/specs/migration-plan.md, Q1).

using Xping.Session.Models.Runs;

namespace Xping.Reporters.Markdown;

/// <summary>The emoji a Markdown report uses, mirroring <see cref="Text.ReportGlyphs"/> (Spec 034 §8).</summary>
internal enum ReportEmoji
{
    Pass,
    Fail,
    Warning,
    Info,
    Suppressed,
}

/// <summary>
/// A provider's Markdown. The report decides what to say; the dialect decides the syntax. Every
/// argument is already inert Markdown (<see cref="MarkdownText"/>) or the report's own words.
/// </summary>
internal interface IMarkdownDialect
{
    /// <summary>Gets the provider that renders this dialect.</summary>
    CiProvider Provider { get; }

    /// <summary>A collapsible block: <see cref="DetailsOpen"/>, the body, <see cref="DetailsClose"/>, blank lines between.</summary>
    string Details(string summary, string body);

    /// <summary>Opens a collapsible block. The summary holds only the report's own words and counts.</summary>
    string DetailsOpen(string summary);

    /// <summary>Closes what <see cref="DetailsOpen"/> opened.</summary>
    string DetailsClose();

    /// <summary>A hard line break inside a paragraph, with the newline after it.</summary>
    string LineBreak();

    /// <summary>Bold text.</summary>
    string Bold(string text);

    /// <summary>Small print, as <c>&lt;sub&gt;</c>.</summary>
    string Small(string text);

    /// <summary>An emoji, as Unicode.</summary>
    string Emoji(ReportEmoji emoji);
}

/// <summary>
/// GitHub-flavoured Markdown: <c>&lt;details&gt;</c> and <c>&lt;sub&gt;</c>. GitHub and GitLab render it
/// alike; a provider that differs overrides it.
/// </summary>
internal class GfmMarkdownDialect(CiProvider provider) : IMarkdownDialect
{
    public CiProvider Provider { get; } = provider;

    public string Details(string summary, string body) => $"{DetailsOpen(summary)}\n\n{body}\n\n{DetailsClose()}";

    public string DetailsOpen(string summary) => $"<details><summary>{summary}</summary>";

    public string DetailsClose() => "</details>";

    public virtual string LineBreak() => "<br>\n";

    public string Bold(string text) => $"**{text}**";

    public string Small(string text) => $"<sub>{text}</sub>";

    public string Emoji(ReportEmoji emoji) => emoji switch
    {
        ReportEmoji.Pass => "✅",
        ReportEmoji.Fail => "❌",
        ReportEmoji.Warning => "⚠️",
        ReportEmoji.Info => "ℹ️",
        ReportEmoji.Suppressed => "🔕",
        _ => throw new ArgumentOutOfRangeException(nameof(emoji), emoji, null),
    };
}

/// <summary>
/// Azure Repos Markdown: GFM, except that a newline is already a hard break, so a <c>&lt;br&gt;</c>
/// would add an empty line.
/// </summary>
internal sealed class AzureDevOpsMarkdownDialect() : GfmMarkdownDialect(CiProvider.AzureDevOps)
{
    public override string LineBreak() => "\n";
}

/// <summary>Picks each provider's dialect (Spec 035 §11).</summary>
internal static class MarkdownDialects
{
    private static readonly GfmMarkdownDialect GitHub = new(CiProvider.GitHub);
    private static readonly GfmMarkdownDialect GitLab = new(CiProvider.GitLab);
    private static readonly AzureDevOpsMarkdownDialect AzureDevOps = new();

    /// <summary>The dialect <paramref name="provider"/> renders.</summary>
    public static IMarkdownDialect For(CiProvider provider) => provider switch
    {
        CiProvider.GitHub => GitHub,
        CiProvider.GitLab => GitLab,
        CiProvider.AzureDevOps => AzureDevOps,
        _ => throw new ArgumentOutOfRangeException(nameof(provider), provider, null),
    };
}
