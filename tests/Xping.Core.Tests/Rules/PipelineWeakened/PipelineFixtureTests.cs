// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Xping.Core.Changes;
using Xping.Core.Config;
using Xping.Core.Facts;
using Xping.Core.Findings;
using Xping.Core.Rules.Inputs;
using Xping.Testing;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §11: the <c>samples/pipelines</c> cases, each also through the harness checks.</summary>
public sealed class PipelineFixtureTests
{
    private const string Suffix = ".fixture";

    // Relaxed, so a message's backticks and quotes read as they are.
    private static readonly JsonSerializerOptions Indented = new() { WriteIndented = true, NewLine = "\n", Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private static readonly string Root = RepositoryPaths.Combine("samples", "pipelines");

    public static TheoryData<string> Cases { get; } =
        [.. Directory.GetDirectories(Root).Select(d => Path.GetFileName(d)!).Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Cases))]
    public void ACaseGivesExactlyItsFindings(string name) =>
        Assert.Equal(
            File.ReadAllText(Path.Combine(Root, name, "expected.json")).ReplaceLineEndings("\n"),
            Actual(name));

    [Fact]
    public void EveryProviderHasEveryPipelineKind()
    {
        // A GitLab file has no trigger XP010 reads (§5.6).
        string[] kinds =
        [
            "failureAllowed", "exitCodeMasked", "testStepDisabled", "testStepRemoved", "testFilterAdded", "testFilterChanged",
            "testsSkipped", "failuresIgnored", "coverageThresholdLowered", "pipelineUnreadable",
        ];
        HashSet<(string, string)> found =
        [
            .. Cases.SelectMany(c => Xp010.Run(Files(c.Data))).Select(f => (f.PrimaryLocation!.Path, f.Evidence[0].Kind)),
        ];

        Assert.All(kinds, kind => Assert.All([Xp010.Workflow, Xp010.GitLabCi, Xp010.AzurePipelines], path => Assert.Contains((path, kind), found)));
        Assert.Contains((Xp010.Workflow, "prTriggerRemoved"), found);
        Assert.Contains((Xp010.AzurePipelines, "prTriggerRemoved"), found);
    }

    [Fact(Explicit = true)]
    public void RegeneratePipelineFixtures()
    {
        foreach (string name in Cases.Select(c => c.Data))
            File.WriteAllText(Path.Combine(Root, name, "expected.json"), Actual(name));
    }

    private static string Actual(string name)
    {
        JsonArray findings = [];
        foreach (Finding finding in Xp010.Run(Files(name)))
        {
            FindingLocation location = finding.PrimaryLocation!;
            findings.Add((JsonNode)new JsonObject
            {
                ["kind"] = finding.Evidence[0].Kind,
                ["path"] = location.Path,
                ["side"] = location.Side == LocationSide.Head ? "head" : "base",
                ["line"] = location.Span?.Line,
                ["message"] = finding.Message,
            });
        }

        return findings.ToJsonString(Indented) + "\n";
    }

    private static ChangedFile[] Files(string name)
    {
        SortedDictionary<string, string> old = Tree(Path.Combine(Root, name, "base"));
        SortedDictionary<string, string> @new = Tree(Path.Combine(Root, name, "head"));
        ClassificationOptions options = new(AnalysisConfig.Default, new HashSet<string>(StringComparer.Ordinal) { "csharp" });

        // As git reports them: a file only on base and one only on head with its text are a rename.
        Dictionary<string, string> renames = new(StringComparer.Ordinal);
        foreach ((string path, string text) in @new.Where(f => !old.ContainsKey(f.Key)))
        {
            string? from = old.FirstOrDefault(f => !@new.ContainsKey(f.Key) && string.Equals(f.Value, text, StringComparison.Ordinal)).Key;
            if (from is not null)
                renames[path] = from;
        }

        List<ChangedFile> files = [];
        foreach (string path in old.Keys.Union(@new.Keys, StringComparer.Ordinal).Except(renames.Values, StringComparer.Ordinal))
        {
            string? oldPath = renames.GetValueOrDefault(path);
            string? oldText = old.GetValueOrDefault(oldPath ?? path);
            string? newText = @new.GetValueOrDefault(path);
            if (oldPath is null && string.Equals(oldText, newText, StringComparison.Ordinal))
                continue;

            FileChangeStatus status = oldPath is not null ? FileChangeStatus.Renamed
                : oldText is null ? FileChangeStatus.Added
                : newText is null ? FileChangeStatus.Deleted
                : FileChangeStatus.Modified;
            files.Add(new ChangedFile(
                new SourceFilePair(path, oldPath, status, FileClassifier.LanguageOf(path), oldText, newText, SameContent: oldPath is not null),
                FileClassifier.Classify(path, oldPath, options)));
        }

        return [.. files];
    }

    private static SortedDictionary<string, string> Tree(string folder)
    {
        SortedDictionary<string, string> files = new(StringComparer.Ordinal);
        if (!Directory.Exists(folder))
            return files;

        foreach (string file in Directory.EnumerateFiles(folder, "*" + Suffix, new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = 0 }))
        {
            string path = Path.GetRelativePath(folder, file).Replace('\\', '/');
            files[path[..^Suffix.Length]] = File.ReadAllText(file);
        }

        return files;
    }
}
