// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Cli.Rules;
using Xping.Core.Rules;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests.Check;

/// <summary><c>check</c> composes the study's code and lists every rule (Spec 038 §12.2, Spec 027 §12, Spec 018 §4).</summary>
public sealed class CheckCompositionTests
{
    // TODO(spec 085, spec 086): XP009 and XP010 move into CheckRules.All as they land; the list is then empty.
    private static readonly string[] NotBuilt = [RuleIds.ExpectationChanged, RuleIds.PipelineWeakened];

    private static string Source(string relative) => File.ReadAllText(RepositoryPaths.Combine("src", "Xping.Cli", relative));

    [Fact]
    public void ThePipelineIsCheckOwn()
    {
        foreach (string file in new[] { Path.Combine("Check", "CheckPipeline.cs"), Path.Combine("Commands", "AnalyzeCommand.cs"), Path.Combine("Record", "ChangeStage.cs") })
        {
            string text = Source(file);
            Assert.Contains("DiffPipeline", text, StringComparison.Ordinal);
            Assert.Contains("CheckEvaluation.Evaluate(", text, StringComparison.Ordinal);
        }

        // Only CheckEvaluation runs the list, so check and analyze can't run different rules.
        string root = RepositoryPaths.Combine("src", "Xping.Cli");
        string[] users =
        [
            .. Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
                .Where(path => !path.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
                .Where(path => File.ReadAllText(path).Contains("CheckRules.All", StringComparison.Ordinal))
                .Select(path => Path.GetRelativePath(root, path).Replace('\\', '/'))
                .Order(StringComparer.Ordinal),
        ];
        Assert.Equal(["Analysis/CheckEvaluation.cs"], users);
    }

    [Fact]
    public void EveryCatalogRuleIsListed()
    {
        string[] listed = [.. CheckRules.All.Select(rule => rule.Descriptor.Id)];

        Assert.Equal(
            RuleCatalog.All.Select(rule => rule.Id).Except(NotBuilt, StringComparer.Ordinal),
            listed);
        Assert.Empty(NotBuilt.Intersect(listed, StringComparer.Ordinal));
    }
}
