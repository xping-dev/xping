// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.PipelineWeakened;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §5.1: the pipeline YAML reader.</summary>
public sealed class PipelineYamlTests
{
    [Fact]
    public void AnchorsAndAliasesResolve()
    {
        YamlMapping root = Root("a: &x { k: v }\nb: *x\nc: &s text\nd: *s\n");

        Assert.Equal("v", ((YamlMapping)root["b"]!).Text("k"));
        Assert.Equal("text", root.Text("d"));
    }

    [Fact]
    public void MergeKeysLetExplicitKeysWin()
    {
        YamlMapping root = Root("a: &a { x: 1, y: 1 }\nb: &b { y: 2, z: 2 }\nc:\n  <<: [*a, *b]\n  x: 3\nd:\n  x: 4\n  <<: *a\n");
        YamlMapping merged = (YamlMapping)root["c"]!;

        Assert.Equal(("3", "1", "2"), (merged.Text("x"), merged.Text("y"), merged.Text("z")));
        Assert.Equal("4", ((YamlMapping)root["d"]!).Text("x"));
        Assert.Null(merged["<<"]);
    }

    [Fact]
    public void AQuotedMergeKeyIsAKey() =>
        Assert.Equal("x", Root("\"<<\": x\n").Text("<<"));

    [Fact]
    public void ADuplicateKeyKeepsTheLastValue() => Assert.Equal("2", Root("a: 1\na: 2\n").Text("a"));

    [Fact]
    public void TagsAreKeptNotResolved()
    {
        YamlMapping root = Root("a: !reference [.x, script]\nb: !!str 1\n");

        Assert.True(root["a"]!.IsReference);
        Assert.IsType<YamlSequence>(root["a"]);
        Assert.False(root["b"]!.IsReference);
        Assert.Equal("1", root.Text("b"));
    }

    [Fact]
    public void AnAliasBombIsUnreadable()
    {
        string text = "a: &a0 [x, x, x, x, x, x, x, x, x, x]\n"
            + string.Concat(Enumerable.Range(1, 6).Select(i => $"a{i}: &a{i} [{string.Join(", ", Enumerable.Repeat($"*a{i - 1}", 10))}]\n"));

        Assert.True(PipelineYaml.Read(text).IsUnreadable);
    }

    [Fact]
    public void ABombOfMergeKeysIsUnreadable()
    {
        string text = "t: &t\n" + string.Concat(Enumerable.Range(0, 1000).Select(i => $"  k{i}: v\n"))
            + string.Concat(Enumerable.Range(0, 100).Select(i => $"j{i}:\n  <<: *t\n"));

        Assert.True(PipelineYaml.Read(text).IsUnreadable);
    }

    [Theory]
    [InlineData(63, false)]
    [InlineData(64, true)]
    [InlineData(200_000, true)]
    public void DeepNestingIsUnreadable(int depth, bool unreadable) =>
        Assert.Equal(unreadable, PipelineYaml.Read("a: " + new string('[', depth) + new string(']', depth)).IsUnreadable);

    [Fact]
    public void DepthCountsThroughAliases()
    {
        string deep = new string('[', 40) + new string(']', 40);

        Assert.True(PipelineYaml.Read($"a: &a {deep}\nb: {new string('[', 40)}*a{new string(']', 40)}\n").IsUnreadable);
    }

    [Theory]
    [InlineData("a: *missing\n")]
    [InlineData("a: &a [*a]\n")]
    [InlineData("a: [\n")]
    [InlineData("a: b: c\n")]
    public void ASyntaxErrorOrAnUnknownAliasIsUnreadable(string text) => Assert.True(PipelineYaml.Read(text).IsUnreadable);

    [Fact]
    public void AnErrorKeepsItsLine() => Assert.Equal(2, PipelineYaml.Read("a: 1\nb: *missing\n").ErrorLine);

    [Fact]
    public void OnlyTheFirstDocumentIsRead()
    {
        YamlMapping root = Root("a: 1\n---\nb: [\n");

        Assert.Equal("a", Assert.Single(root.Entries).Key);
    }

    [Fact]
    public void AGitLabSpecHeaderIsSkipped()
    {
        const string Header = "spec:\n  inputs:\n    x:\n---\n";

        Assert.Equal("jobs", Assert.Single(PipelineYaml.Read(Header + "jobs: 1\n", skipSpecHeader: true).Root!.Entries).Key);
        Assert.Equal("spec", Assert.Single(PipelineYaml.Read(Header + "jobs: 1\n").Root!.Entries).Key);
        Assert.Equal(["spec", "a"], PipelineYaml.Read("spec: 1\na: 2\n---\nb: 3\n", skipSpecHeader: true).Root!.Entries.Select(e => e.Key));
    }

    [Fact]
    public void EveryNodeKeepsItsLine()
    {
        YamlMapping root = Root("a:\n  - x\n  - k:\n      y\n");
        YamlSequence list = (YamlSequence)root["a"]!;

        Assert.Equal((1, 2, 2), (root.Entry("a")!.Line, list.Line, list.Items[0].Line));
        YamlEntry entry = ((YamlMapping)list.Items[1]).Entry("k")!;
        Assert.Equal((3, 4), (entry.Line, entry.Value.Line));
    }

    [Theory]
    [InlineData("run: |\n  one\n\n  two\n", 4)]
    [InlineData("run: >\n  one\n  two\n", 3)]
    [InlineData("run: one\n  two\n", 2)]
    [InlineData("run: \"one\n  two\"\n", 2)]
    [InlineData("run: one two\n", 1)]
    public void AScalarKnowsItsLines(string text, int line)
    {
        YamlScalar scalar = (YamlScalar)Root(text)["run"]!;

        Assert.Equal(line, scalar.LineAt(scalar.Text.IndexOf("two", StringComparison.Ordinal)));
    }

    private static YamlMapping Root(string text)
    {
        PipelineYaml yaml = PipelineYaml.Read(text);
        Assert.False(yaml.IsUnreadable);
        return yaml.Root!;
    }
}
