// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rules.PipelineWeakened;

namespace Xping.Core.Tests.Rules.PipelineWeakened;

/// <summary>Spec 086 §5.3: the test commands of a script.</summary>
public sealed class TestCommandsTests
{
    [Theory]
    [InlineData("dotnet test \\\n  -c Release \\\n  --no-build")]
    [InlineData("dotnet test `\n  -c Release `\n  --no-build")]
    [InlineData("dotnet test ^\n  -c Release ^\n  --no-build")]
    public void ContinuationLinesJoin(string script) =>
        Assert.Equal("dotnet test -c Release --no-build", Assert.Single(Read(script)).Text);

    [Fact]
    public void AJoinedCommandKeepsItsLine()
    {
        IReadOnlyList<TestCommand> commands = Read("echo a && \\\n  dotnet test\npytest");

        Assert.Equal([("dotnet test", 3), ("pytest", 4)], commands.Select(c => (c.Text, c.Line)));
    }

    [Fact]
    public void CommentLinesAreSkipped() => Assert.Equal(["pytest"], Read("# dotnet test\n  # npm test\npytest").Select(c => c.Text));

    [Theory]
    [InlineData("dotnet test  # add --filter Category!=Slow if this gets slow")]
    [InlineData("dotnet test # was: dotnet test || true")]
    [InlineData("dotnet test;# npm test")]
    public void ATrailingCommentIsSkipped(string script) => Assert.Equal("dotnet test", Assert.Single(Read(script)).Text);

    [Theory]
    [InlineData("dotnet test a#b", "a#b")]
    [InlineData("dotnet test '# a'", "# a")]
    [InlineData("dotnet test ${{ '# a' }}", "${{ '# a' }}")]
    public void AHashInsideAWordIsNotAComment(string script, string argument) =>
        Assert.Equal([argument], Assert.Single(Read(script)).Arguments);

    [Fact]
    public void ACommentJoinsNothing() =>
        Assert.Equal(
            [("dotnet test -c Release", 2), ("npm test", 4), ("pytest", 5)],
            Read("dotnet test \\\n  -c Release # a \\\nnpm test # b \\\npytest").Select(c => (c.Text, c.Line)));

    [Fact]
    public void SegmentsSplitOnOperators() =>
        Assert.Equal(
            ["dotnet test", "npm test", "pytest", "go test ./...", "jest"],
            Read("dotnet test && npm test || pytest; go test ./... | jest").Select(c => c.Text));

    [Theory]
    [InlineData("dotnet test --filter \"A|B\" -c Release", "A|B")]
    [InlineData("dotnet test --filter 'A && B' -c Release", "A && B")]
    [InlineData("dotnet test --filter ${{ inputs.a || 'x' }} -c Release", "${{ inputs.a || 'x' }}")]
    public void QuotedOperatorsDontSplit(string script, string filter) =>
        Assert.Equal(["--filter", filter, "-c", "Release"], Assert.Single(Read(script)).Arguments);

    [Fact]
    public void AnEscapedQuoteOpensNothing()
    {
        TestCommand command = Assert.Single(Read("dotnet test /p:Threshold=\\\"80,70\\\" --filter A || true"));

        Assert.Equal("dotnet test /p:Threshold=\\\"80,70\\\" --filter A", command.Text);
        Assert.Equal(["/p:Threshold=\"80,70\"", "--filter", "A"], command.Arguments);
    }

    [Fact]
    public void AQuoteAfterAnEscapedBackslashStillGroups() =>
        Assert.Equal([@"C:\\a || b", "-c"], Assert.Single(Read("dotnet test C:\\\\\"a || b\" -c")).Arguments);

    [Fact]
    public void AQuoteAfterAnEscapedBackslashInsideQuotesCloses()
    {
        TestCommand command = Assert.Single(Read("dotnet test -o \"C:\\\\out\\\\\" || true"));

        Assert.Equal("dotnet test -o \"C:\\\\out\\\\\"", command.Text);
        Assert.Equal(["-o", @"C:\\out\\"], command.Arguments);
    }

    [Theory]
    [InlineData("CI=true DOTNET_NOLOGO=1 dotnet test")]
    [InlineData("time dotnet test")]
    [InlineData("sudo env A=b dotnet test")]
    [InlineData("exec dotnet test")]
    public void EnvPrefixesAreSkipped(string script) => Assert.Equal("dotnet test", Assert.Single(Read(script)).Text);

    [Theory]
    [InlineData("./tools/dotnet test", "dotnet")]
    [InlineData("C:/x/vstest.console.exe a.dll", "vstest")]
    [InlineData("\"C:\\Program Files\\x\\vstest.console.exe\" a.dll", "vstest")]
    [InlineData("./mvnw test", "maven")]
    [InlineData("./gradlew check", "gradle")]
    public void ProgramsMatchByLastPathSegment(string script, string runner) => Assert.Equal(runner, Assert.Single(Read(script)).Runner);

    [Theory]
    [InlineData("dotnet test", "dotnet")]
    [InlineData("dotnet.exe vstest a.dll", "dotnet")]
    [InlineData("vstest.console a.dll", "vstest")]
    [InlineData("pytest -x", "pytest")]
    [InlineData("py.test", "pytest")]
    [InlineData("python -m pytest", "pytest")]
    [InlineData("python3 -m pytest", "pytest")]
    [InlineData("npm test", "node")]
    [InlineData("npm t", "node")]
    [InlineData("npm run test", "node")]
    [InlineData("yarn test", "node")]
    [InlineData("yarn run test", "node")]
    [InlineData("pnpm test", "node")]
    [InlineData("pnpm run test", "node")]
    [InlineData("npx jest", "node")]
    [InlineData("vitest run", "node")]
    [InlineData("mvn -B verify", "maven")]
    [InlineData("gradle build", "gradle")]
    [InlineData("go test ./...", "go")]
    [InlineData("xping check", "xping")]
    [InlineData("xping.exe check", "xping")]
    public void EveryRunnerIsKnown(string script, string runner) => Assert.Equal(runner, Assert.Single(Read(script)).Runner);

    [Theory]
    [InlineData("xping capture -- dotnet test -c Release")]
    [InlineData("xping capture --output out -- sudo dotnet test -c Release")]
    public void CaptureIsTransparent(string script)
    {
        TestCommand command = Assert.Single(Read(script));

        Assert.Equal(("dotnet", "dotnet test -c Release"), (command.Runner, command.Text));
    }

    [Fact]
    public void ACaptureWithoutACommandIsNotAGate() => Assert.Empty(Read("xping capture --help"));

    [Theory]
    [InlineData("mvn clean")]
    [InlineData("gradle assemble -x test")]
    [InlineData("mvn")]
    public void MavenNeedsATestGoal(string script) => Assert.Empty(Read(script));

    [Theory]
    [InlineData("make test")]
    [InlineData("./run-tests.sh")]
    [InlineData("dotnet build")]
    [InlineData("npm run test:unit")]
    [InlineData("echo dotnet test")]
    [InlineData("dotnet")]
    public void AnUnknownRunnerIsNotAGate(string script) => Assert.Empty(Read(script));

    private static TestCommand[] Read(string script)
    {
        ArgumentNullException.ThrowIfNull(script);

        // The script's first line is the file's second.
        string text = "run: |\n" + string.Concat(script.Split('\n').Select(l => "  " + l + "\n"));
        YamlScalar scalar = (YamlScalar)PipelineYaml.Read(text).Root!["run"]!;
        return [.. TestCommands.Read(scalar).SelectMany(l => l.Segments).Select(s => s.Test).OfType<TestCommand>()];
    }
}
