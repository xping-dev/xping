// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Results;
using Xping.Reporters.Json;
using Xping.Reporters.Tests.Json;
using Xping.Reporters.Text;

namespace Xping.Reporters.Tests.Text;

/// <summary>Every check result golden has a text twin, written by the text reporter (Spec 034 §9).</summary>
public sealed class TextGoldenTests
{
    private const string AsciiTwin = "problem2-hollowed.ascii";

    public static TheoryData<string> Goldens() => [.. CheckResultSamples.All.Keys.Order(StringComparer.Ordinal)];

    [Theory]
    [MemberData(nameof(Goldens))]
    public void EachGoldenHasItsTextTwin(string name)
    {
        byte[] expected = File.ReadAllBytes(TextPathOf(name));

        byte[] written = Write(CheckResultSamples.All[name], ReportGlyphs.Unicode);

        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(written));
        Assert.Equal(expected, written);
    }

    [Fact]
    public void TheAsciiTwinUsesOnlyAscii()
    {
        byte[] expected = File.ReadAllBytes(TextPathOf(AsciiTwin));

        byte[] written = Write(CheckResultSamples.All["problem2-hollowed"], ReportGlyphs.Ascii);

        Assert.Equal(Encoding.UTF8.GetString(expected), Encoding.UTF8.GetString(written));
        Assert.All(written, b => Assert.True(b < 0x80));
    }

    [Fact]
    public void EveryTextTwinHasAGolden()
    {
        string[] twins =
        [
            .. Directory.GetFiles(CheckResultSamples.Directory, "*.txt")
                .Select(Path.GetFileNameWithoutExtension)
                .Where(name => name != AsciiTwin && !name!.EndsWith(".log", StringComparison.Ordinal))
                .Order(StringComparer.Ordinal)!,
        ];

        Assert.Equal(CheckResultSamples.All.Keys.Order(StringComparer.Ordinal), twins);
    }

    // Run by hand after a change to the layout or a golden; review the diff line by line. The JSON
    // goldens are Spec 007's: a change there shows up as a diff too.
    [Fact(Explicit = true)]
    public void RegenerateGoldens()
    {
        foreach ((string name, CheckResult result) in CheckResultSamples.All)
        {
            using (FileStream json = File.Create(CheckResultSamples.PathOf(name)))
                CheckResultJson.Write(result, json);
            File.WriteAllBytes(TextPathOf(name), Write(result, ReportGlyphs.Unicode));
        }

        File.WriteAllBytes(TextPathOf(AsciiTwin), Write(CheckResultSamples.All["problem2-hollowed"], ReportGlyphs.Ascii));
    }

    private static string TextPathOf(string name) => Path.Combine(CheckResultSamples.Directory, name + ".txt");

    // The stdout form, as TextReporter writes it: diagnostics counted.
    private static byte[] Write(CheckResult result, ReportGlyphs glyphs) =>
        new UTF8Encoding(encoderShouldEmitUTF8Identifier: false).GetBytes(TextFixtures.Render(result, glyphs, DiagnosticsForm.Count));
}
