// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Findings;

namespace Xping.Core.Tests.Findings;

public sealed class FindingTextTests
{
    [Fact]
    public void AShortNameIsAPlainCodeSpan() =>
        Assert.Equal("`Shop.Tests.CartTests.AddsItem`", FindingText.Name("Shop.Tests.CartTests.AddsItem"));

    [Fact]
    public void NamesAreCutInTheMiddle()
    {
        string name = "Shop.Tests." + new string('x', 100) + ".AddsItem";

        string span = FindingText.Name(name);
        string content = span[1..^1];

        Assert.Equal(80, content.Length);
        Assert.StartsWith("Shop.Tests.", content, StringComparison.Ordinal);
        Assert.EndsWith(".AddsItem", content, StringComparison.Ordinal);
        Assert.Equal(40, content.IndexOf('…', StringComparison.Ordinal));
    }

    [Fact]
    public void ANameKeepsToOneLine() => Assert.Equal("`A B`", FindingText.Name("A\nB"));

    [Fact]
    public void ANameWithABacktickGetsALongerFence()
    {
        Assert.Equal("``Box`1.Holds``", FindingText.Name("Box`1.Holds"));
        Assert.Equal("``` `a``b ```", FindingText.Name("`a``b"));
        Assert.Equal("`` x` ``", FindingText.Name("x`"));
    }

    [Fact]
    public void ANameThatStartsAndEndsWithASpaceIsPadded() =>
        Assert.Equal("`  a  `", FindingText.Name(" a "));

    [Fact]
    public void AQuoteCollapsesWhitespaceAndControlCharacters()
    {
        Assert.Equal("`skip ci please`", FindingText.Quote("  skip\t\tci\r\n\u0007please \n"));
        Assert.Equal("` `", FindingText.Quote(" \n\t "));
    }

    [Fact]
    public void AQuoteIsCutAt80CodeUnits()
    {
        string content = FindingText.Quote(new string('a', 200))[1..^1];

        Assert.Equal(80, content.Length);
        Assert.EndsWith("…", content, StringComparison.Ordinal);
    }

    [Fact]
    public void AShortSentenceIsUnchanged()
    {
        string sentence = "Timeout raised 8× on `A`.";
        Assert.Same(sentence, FindingText.Sentence(sentence));
    }

    [Fact]
    public void SentencesAreCutAt200CodeUnits()
    {
        string sentence = new string('a', 250);

        string cut = FindingText.Sentence(sentence);

        Assert.Equal(200, cut.Length);
        Assert.EndsWith("…", cut, StringComparison.Ordinal);
        Assert.Equal(200, FindingText.Sentence(new string('a', 200)).Length);
    }

    [Fact]
    public void ACutNeverSplitsASurrogatePair()
    {
        // 198 units, then an emoji (two units) across the 199-unit limit.
        string sentence = new string('a', 198) + "😀" + new string('b', 20);

        string cut = FindingText.Sentence(sentence);

        Assert.Equal(new string('a', 198) + "…", cut);
        Assert.False(char.IsHighSurrogate(cut[^2]));
    }

    [Fact]
    public void ACutNeverSplitsACodeSpan()
    {
        string prefix = new string('a', 180) + " in ";
        string sentence = prefix + FindingText.Name("Shop.Tests.CartTests.AddsItemAndThenSomeMore") + " today.";

        string cut = FindingText.Sentence(sentence);

        Assert.Equal(prefix.TrimEnd() + "…", cut);
        Assert.InRange(cut.Length, 1, 200);
    }

    [Fact]
    public void ACutKeepsACodeSpanThatEndsBeforeTheLimit()
    {
        string sentence = "Renamed " + FindingText.Name("A") + " " + new string('z', 250);

        string cut = FindingText.Sentence(sentence);

        Assert.StartsWith("Renamed `A` zzz", cut, StringComparison.Ordinal);
        Assert.Equal(200, cut.Length);
    }
}
