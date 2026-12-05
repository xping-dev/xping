// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Reporters.Text;
using static Xping.Reporters.Tests.Text.TextFixtures;

namespace Xping.Reporters.Tests.Text;

/// <summary>
/// D7's character classes, each under each charset.
/// </summary>
public sealed class TerminalTextTests
{
    /// <summary>
    /// The characters D7 replaces in every charset: one per class boundary, and the Cf characters a
    /// list of code points missed (Amendment 2D).
    /// </summary>
    public static TheoryData<string, string> AlwaysUnsafe() => new()
    {
        { "\u0000", "NUL" },
        { "\t", "tab" },
        { "\n", "line feed" },
        { "\r", "carriage return" },
        { "\u001b", "ESC" },
        { "\u001f", "last C0" },
        { "\u007f", "DEL" },
        { "\u0080", "first C1" },
        { "\u009b", "CSI" },
        { "\u009f", "last C1" },
        { "\u2028", "line separator" },
        { "\u2029", "paragraph separator" },
        { "\u200e", "LRM" },
        { "\u200f", "RLM" },
        { "\u061c", "ALM" },
        { "\u202a", "LRE" },
        { "\u202e", "RLO" },
        { "\u2066", "LRI" },
        { "\u2069", "PDI" },
        { "\u200b", "zero-width space" },
        { "\u200d", "zero-width joiner" },
        { "\u2060", "word joiner" },
        { "\u2064", "invisible plus" },
        { "\ufeff", "BOM" },
        { "\u00ad", "soft hyphen" },
        { "\u0600", "Arabic number sign" },
        { "\u180e", "Mongolian vowel separator" },
        { "\u206a", "inhibit symmetric swapping" },
        { "\u206f", "nominal digit shapes" },
        { "\ufff9", "interlinear annotation anchor" },
        { "\ufffb", "interlinear annotation terminator" },
        { "\U000E0001", "language tag" },
        { "\U000E0041", "tag capital A" },
        { "\U000E007F", "cancel tag" }
    };

    /// <summary>Characters next to an unsafe range that every charset but ASCII keeps.</summary>
    public static TheoryData<string, string> PrintableNonAscii() => new()
    {
        { "\u00a0", "first after C1" },
        { "\u00e9", "\u00e9" },
        { "\u200a", "hair space, before the zero-width range" },
        { "\u2027", "hyphenation point, before the separators" },
        { "\u2065", "unassigned, between the operators and the isolates" },
        { "\u2070", "superscript zero, after the format block" },
        { "\u2192", "an arrow the glyphs use" }
    };

    [Theory]
    [MemberData(nameof(AlwaysUnsafe))]
    public void AnAlwaysUnsafeCharacterIsReplacedInEveryCharset(string character, string name)
    {
        foreach (TerminalCharset charset in Enum.GetValues<TerminalCharset>())
            Assert.True("a?b" == TerminalText.Printable($"a{character}b", charset), $"{name} under {charset}");
    }

    [Theory]
    [MemberData(nameof(PrintableNonAscii))]
    public void APrintableNonAsciiCharacterIsKeptExceptUnderAscii(string character, string name)
    {
        Assert.True($"a{character}b" == TerminalText.Printable($"a{character}b", TerminalCharset.Unicode), name);
        Assert.True($"a{character}b" == TerminalText.Printable($"a{character}b", TerminalCharset.Command), name);
        Assert.True("a?b" == TerminalText.Printable($"a{character}b", TerminalCharset.Ascii), name);
    }

    [Fact]
    public void PrintableAsciiIsKeptAsTheSameInstance()
    {
        string text = new([.. Enumerable.Range(0x20, 0x7f - 0x20).Select(c => (char)c)]);

        foreach (TerminalCharset charset in Enum.GetValues<TerminalCharset>())
            Assert.Same(text, TerminalText.Printable(text, charset));
    }

    [Fact]
    public void AnAstralRuneIsOneQuestionMarkUnderAscii()
    {
        // U+1F600: two UTF-16 units, one rune, one replacement. The value never grows wider.
        Assert.Equal("a?b", TerminalText.Printable("a\U0001F600b", TerminalCharset.Ascii));
    }

    [Fact]
    public void AnAstralRuneIsKeptWholeOutsideAscii()
    {
        Assert.Equal("a\U0001F600b", TerminalText.Printable("a\U0001F600b", TerminalCharset.Unicode));
        Assert.Equal("a\U0001F600b", TerminalText.Printable("a\U0001F600b", TerminalCharset.Command));
    }

    // A fact, not a theory: a lone surrogate does not survive the runner's serialisation of
    // theory data intact.
    [Fact]
    public void ALoneSurrogateIsOneQuestionMarkInEveryCharset()
    {
        (string Text, string Expected)[] cases = [("a\ud83db", "a?b"), ("a\ude00b", "a?b"), ("\ud83d", "?")];

        foreach (TerminalCharset charset in Enum.GetValues<TerminalCharset>())
        {
            foreach ((string text, string expected) in cases)
                Assert.Equal(expected, TerminalText.Printable(text, charset));
        }
    }

    // ---- Log commands (Spec 036 §8) ----

    [Theory]
    [InlineData("##vso[task.setvariable variable=X]1", "##vso?task.setvariable variable=X]1")]
    [InlineData("name ##vso[task.complete result=Failed]x", "name ##vso?task.complete result=Failed]x")]
    [InlineData("##VSO[task.complete]", "##VSO?task.complete]")]
    [InlineData("##[group]x", "##?group]x")]
    [InlineData("a ##[endgroup] b ##[error]c", "a ##?endgroup] b ##?error]c")]
    [InlineData("###[x]", "###?x]")]
    [InlineData("#[x] ## x vso[ #vso[", "#[x] ## x vso[ #vso[")]
    public void PrintableBreaksLogCommands(string text, string expected)
    {
        ArgumentNullException.ThrowIfNull(text);
        foreach (TerminalCharset charset in Enum.GetValues<TerminalCharset>())
        {
            string printed = TerminalText.Printable(text, charset);
            Assert.Equal(expected, printed);
            Assert.Equal(text.Length, printed.Length);
        }
    }

    [Fact]
    public void ACommandBehindARemovedCharacterIsStillBroken()
    {
        // The rules run on the cleaned text: a removed control can't hide the bracket from them.
        Assert.Equal("?##vso?x]", TerminalText.Printable(Esc + "##vso[x]", TerminalCharset.Unicode));
    }

    [Theory]
    [InlineData("::error::x", "?:error::x")]
    [InlineData("  ::stop-commands::t", "  ?:stop-commands::t")]
    [InlineData(" ::error::x", " ?:error::x")]
    [InlineData("　::error file=x::forged", "　?:error file=x::forged")]
    [InlineData("Foo::Bar", "Foo::Bar")]
    [InlineData("global::System", "global::System")]
    [InlineData(":x::y", ":x::y")]
    public void PrintableBreaksALeadingDoubleColon(string text, string expected)
    {
        ArgumentNullException.ThrowIfNull(text);
        Assert.Equal(expected, TerminalText.Printable(text, TerminalCharset.Unicode));
        Assert.Equal(expected, TerminalText.Printable(text, TerminalCharset.Command));

        string ascii = TerminalText.Printable(text, TerminalCharset.Ascii);
        Assert.Equal(text.Length, ascii.Length);
        Assert.False(ascii.TrimStart().StartsWith("::", StringComparison.Ordinal));
    }

    [Fact]
    public void ValuesWithoutACommandAreKeptAsTheSameInstance()
    {
        foreach (string text in new[] { "Foo::Bar", "#[x] ##", "## [x]", "a :: b" })
            Assert.Same(text, TerminalText.Printable(text, TerminalCharset.Command));
    }

    [Fact]
    public void EachUnsafeRuneIsReplacedWhereItStands()
    {
        Assert.Equal(
            "Refund?[31m?Caf??Total",
            TerminalText.Printable("Refund\u001b[31m\nCaf\u00e9\u202eTotal", TerminalCharset.Ascii));
        Assert.Equal(
            "Refund?[31m?Caf\u00e9?Total",
            TerminalText.Printable("Refund\u001b[31m\nCaf\u00e9\u202eTotal", TerminalCharset.Unicode));
    }
}
