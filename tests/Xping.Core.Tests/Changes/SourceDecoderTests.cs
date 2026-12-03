// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Changes;
using Xping.Core.Facts;

namespace Xping.Core.Tests.Changes;

public sealed class SourceDecoderTests
{
    [Fact]
    public void BomsPickTheEncoding()
    {
        Assert.Equal("class Ä {}", SourceDecoder.Decode([0xEF, 0xBB, 0xBF, .. Encoding.UTF8.GetBytes("class Ä {}")]).Text);
        Assert.Equal("class Ä {}", SourceDecoder.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("class Ä {}")]).Text);
        Assert.Equal("class Ä {}", SourceDecoder.Decode([0xFE, 0xFF, .. Encoding.BigEndianUnicode.GetBytes("class Ä {}")]).Text);
    }

    [Fact]
    public void ANulByteIsBinary()
    {
        Assert.Equal(ContentOmitted.Binary, SourceDecoder.Decode([0x41, 0x00, 0x42]).Omitted);
        Assert.Null(SourceDecoder.Decode([0x41, 0x00, 0x42]).Text);

        // Git looks at the first 8 000 bytes only.
        byte[] lateNul = [.. Enumerable.Repeat((byte)'a', SourceDecoder.BinaryProbeLength), 0x00];
        Assert.Null(SourceDecoder.Decode(lateNul).Omitted);
    }

    [Fact]
    public void AUtf16FileIsNotBinary()
    {
        LoadedSide side = SourceDecoder.Decode([0xFF, 0xFE, .. Encoding.Unicode.GetBytes("a\r\nb")]);

        Assert.Null(side.Omitted);
        Assert.Equal("a\nb", side.Text);
    }

    [Fact]
    public void CrlfBecomesLfAndKeepsLines()
    {
        string text = SourceDecoder.Decode(Encoding.UTF8.GetBytes("a\r\n  b\r\nc\rd\n")).Text!;

        Assert.Equal("a\n  b\nc\rd\n", text);
        Assert.Equal(["a", "  b", "c\rd", ""], text.Split('\n'));
    }

    [Fact]
    public void InvalidUtf8IsReplaced() =>
        Assert.Equal("a�b", SourceDecoder.Decode([0x61, 0xC3, 0x62]).Text);

    [Fact]
    public void AnEmptyBlobIsEmptyText() =>
        Assert.Equal(string.Empty, SourceDecoder.Decode([]).Text);
}
