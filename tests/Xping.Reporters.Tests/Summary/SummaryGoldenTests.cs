// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;
using Xping.Core.Results;
using Xping.Reporters.Comment;
using Xping.Reporters.Summary;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Text;
using Xping.Session.Models.Runs;

namespace Xping.Reporters.Tests.Summary;

/// <summary>The summary, Code Quality and log section twins of the check result goldens (Spec 036 §11).</summary>
public sealed class SummaryGoldenTests
{
    private const string AzureDevOps = "azure-devops";

    private static readonly string[] AzureDevOpsTwins = ["problem2-hollowed", "hostile-claim"];

    private static readonly (CiProvider Provider, string Name)[] LogProviders =
        [(CiProvider.GitHub, "github"), (CiProvider.GitLab, "gitlab"), (CiProvider.AzureDevOps, AzureDevOps)];

    /// <summary>The time at the start and the end of the log section goldens.</summary>
    public static DateTimeOffset LogTime { get; } = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>Every golden a CI run writes a summary for: <c>mode: ci</c>, <c>future-*</c> aside.</summary>
    public static IEnumerable<string> SummaryNames =>
        CheckResultSamples.All.Where(pair => pair.Value.Mode == CheckMode.Ci).Select(pair => pair.Key).Order(StringComparer.Ordinal);

    /// <summary>Every summary golden whose outcome isn't <c>error</c>.</summary>
    public static IEnumerable<string> CodeQualityNames =>
        SummaryNames.Where(name => CheckResultSamples.All[name].Outcome != CheckOutcome.Error);

    public static TheoryData<string> Summaries() => [.. SummaryNames];

    public static TheoryData<string> AzureDevOpsSummaries() => [.. AzureDevOpsTwins];

    public static TheoryData<string> CodeQualityReports() => [.. CodeQualityNames];

    public static TheoryData<string> CommentGoldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    public static TheoryData<string> LogGoldens() => [.. LogProviders.Select(provider => provider.Name)];

    [Theory]
    [MemberData(nameof(Summaries))]
    public void EachGoldenHasItsSummaryTwin(string name) =>
        Assert.Equal(Read(SummaryPathOf(name, null)), SummaryReport.Render(CheckResultSamples.All[name], CiProvider.GitHub));

    [Theory]
    [MemberData(nameof(AzureDevOpsSummaries))]
    public void EachAzureDevOpsSummaryTwinMatches(string name) =>
        Assert.Equal(Read(SummaryPathOf(name, AzureDevOps)), SummaryReport.Render(CheckResultSamples.All[name], CiProvider.AzureDevOps));

    [Theory]
    [MemberData(nameof(CommentGoldens))]
    public void TheCommentGoldensDoNotChange(string name) =>
        Assert.Equal(
            Read(Path.Combine(CheckResultSamples.Directory, name + ".comment.md")),
            CommentReport.Render(CheckResultSamples.All[name], CiProvider.GitHub).Markdown);

    [Theory]
    [MemberData(nameof(CodeQualityReports))]
    public void EachGoldenHasItsCodeQualityTwin(string name) =>
        Assert.Equal(Read(CodeQualityPathOf(name)), CodeQuality(CheckResultSamples.All[name]));

    [Theory]
    [MemberData(nameof(LogGoldens))]
    public void EachProviderHasItsLogGolden(string provider) =>
        Assert.Equal(Read(LogPathOf(provider)), Log(LogProviders.Single(p => p.Name == provider).Provider));

    [Fact]
    public void EveryTwinHasAGolden()
    {
        string[] summaries = [.. Twins("*.summary.md", ".summary.md")];
        Assert.Equal(
            SummaryNames.Concat(AzureDevOpsTwins.Select(name => name + "." + AzureDevOps)).Order(StringComparer.Ordinal),
            summaries);

        Assert.Equal(CodeQualityNames, Twins("*.codequality.json", ".codequality.json"));
        Assert.Equal(
            LogProviders.Select(provider => "problem2-hollowed." + provider.Name).Order(StringComparer.Ordinal),
            Twins("*.log.txt", ".log.txt"));
    }

    // Run by hand after a change to the layout or a golden; review the diff line by line.
    [Fact(Explicit = true)]
    public void RegenerateSummaryGoldens()
    {
        foreach (string name in SummaryNames)
            File.WriteAllBytes(SummaryPathOf(name, null), Utf8(SummaryReport.Render(CheckResultSamples.All[name], CiProvider.GitHub)));
        foreach (string name in AzureDevOpsTwins)
            File.WriteAllBytes(SummaryPathOf(name, AzureDevOps), Utf8(SummaryReport.Render(CheckResultSamples.All[name], CiProvider.AzureDevOps)));
        foreach (string name in CodeQualityNames)
            File.WriteAllBytes(CodeQualityPathOf(name), Utf8(CodeQuality(CheckResultSamples.All[name])));
        foreach ((CiProvider provider, string name) in LogProviders)
            File.WriteAllBytes(LogPathOf(name), Utf8(Log(provider)));
    }

    public static string CodeQuality(CheckResult result)
    {
        using var stream = new MemoryStream();
        CodeQualityReport.Write(result, stream);
        return Encoding.UTF8.GetString(stream.ToArray());
    }

    private static string Log(CiProvider provider)
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);
        global::Xping.Reporters.Summary.LogSection.Write(CheckResultSamples.All["problem2-hollowed"], provider, writer, ReportGlyphs.Unicode, new FixedTime(LogTime));
        return writer.ToString();
    }

    private static IEnumerable<string> Twins(string pattern, string suffix) =>
        Directory.GetFiles(CheckResultSamples.Directory, pattern)
            .Select(path => Path.GetFileName(path)[..^suffix.Length])
            .Order(StringComparer.Ordinal);

    private static string Read(string path) => File.ReadAllText(path, Encoding.UTF8);

    private static byte[] Utf8(string text) => new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(text);

    private static string SummaryPathOf(string name, string? provider) =>
        Path.Combine(CheckResultSamples.Directory, name + (provider is null ? string.Empty : "." + provider) + ".summary.md");

    private static string CodeQualityPathOf(string name) => Path.Combine(CheckResultSamples.Directory, name + ".codequality.json");

    private static string LogPathOf(string provider) => Path.Combine(CheckResultSamples.Directory, "problem2-hollowed." + provider + ".log.txt");
}

/// <summary>A clock that reads the given times in turn, then stays at the last.</summary>
internal sealed class FixedTime(params DateTimeOffset[] times) : TimeProvider
{
    private int _next;

    public override DateTimeOffset GetUtcNow() => times[Math.Min(_next++, times.Length - 1)];
}
