// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text.RegularExpressions;
using Xping.Core.Config;
using Xping.Core.Diagnostics;
using static Xping.Core.Tests.Config.ConfigTestHelpers;

namespace Xping.Core.Tests.Config;

public sealed partial class ConfigSamplesTests
{
    public static TheoryData<string> ValidSamples() => Samples("valid");

    public static TheoryData<string> InvalidSamples() => Samples("invalid");

    [Fact]
    public void TheFullSampleIsValid()
    {
        ConfigLoadResult result = ConfigLoader.Read(Path.Combine(SamplesDirectory, "full.xping.yml"));

        Assert.True(result.Config is not null, Describe(result));
        Assert.Empty(result.Diagnostics);
    }

    [Theory]
    [MemberData(nameof(ValidSamples))]
    public void EveryValidSampleLoads(string file)
    {
        ConfigLoadResult result = ConfigLoader.Read(Path.Combine(SamplesDirectory, "valid", file));

        Assert.True(result.Config is not null, Describe(result));
        Assert.DoesNotContain(result.Diagnostics, d => d.Severity == DiagnosticSeverity.Error);
    }

    [Theory]
    [MemberData(nameof(InvalidSamples))]
    public void EveryInvalidSampleFailsWhereItSays(string file)
    {
        string path = Path.Combine(SamplesDirectory, "invalid", file);
        Match expect = ExpectLine().Match(File.ReadLines(path).First());
        Assert.True(expect.Success, $"{file}: the first line must be '# expect: <line>:<column> <message>'");

        ConfigLoadResult result = ConfigLoader.Read(path);

        Assert.Null(result.Config);
        Diagnostic first = result.Diagnostics.First(d => d.Severity == DiagnosticSeverity.Error);
        Assert.True(
            first.Line == int.Parse(expect.Groups["line"].Value, CultureInfo.InvariantCulture)
                && first.Column == int.Parse(expect.Groups["column"].Value, CultureInfo.InvariantCulture)
                && first.Message.Contains(expect.Groups["message"].Value, StringComparison.Ordinal),
            Describe(result));
    }

    [Fact]
    public void NoSampleIsNamedLikeTheRootFile() =>
        Assert.Empty(ConfigLocation.IgnoredFiles(
            Directory.EnumerateFiles(SamplesDirectory, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(SamplesDirectory, f).Replace('\\', '/'))));

    private static TheoryData<string> Samples(string folder)
    {
        var data = new TheoryData<string>();
        foreach (string file in Directory.GetFiles(Path.Combine(SamplesDirectory, folder), "*.xping.yml").Order(StringComparer.Ordinal))
            data.Add(Path.GetFileName(file));
        return data;
    }

    [GeneratedRegex(@"^# expect: (?<line>\d+):(?<column>\d+) (?<message>.+)$")]
    private static partial Regex ExpectLine();
}
