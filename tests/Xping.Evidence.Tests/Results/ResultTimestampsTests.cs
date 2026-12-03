// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Evidence.Results;

namespace Xping.Evidence.Tests.Results;

/// <summary>Offset-required timestamps (Spec 020 §8, §11).</summary>
public sealed class ResultTimestampsTests
{
    [Theory]
    [InlineData("2026-11-30T09:15:02Z", "2026-11-30T09:15:02.0000000Z")]
    [InlineData("2026-11-30T10:15:02+01:00", "2026-11-30T09:15:02.0000000Z")]
    [InlineData("2026-11-30T09:15:02.123456+00:00", "2026-11-30T09:15:02.1234560Z")]
    [InlineData("2026-11-30T04:15:02.5-05:00", "2026-11-30T09:15:02.5000000Z")]
    [InlineData(" 2026-11-30T09:15:02Z ", "2026-11-30T09:15:02.0000000Z")]
    public void ATimestampWithAnOffsetIsReadAsUtc(string text, string utc)
    {
        DateTime? parsed = ResultTimestamps.Parse(text);

        Assert.Equal(DateTimeKind.Utc, parsed!.Value.Kind);
        Assert.Equal(utc, parsed.Value.ToString("O", System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("2026-11-30T09:15:02")]
    [InlineData("2026-11-30T09:15:02.123")]
    [InlineData("2026-11-30 09:15:02Z")]
    [InlineData("2026-11-30T09:15:02+0100")]
    [InlineData("30/11/2026 09:15:02 +01:00")]
    [InlineData("2026-13-30T09:15:02Z")]
    [InlineData("yesterday")]
    public void ATimestampWithoutAnOffsetIsAbsent(string? text) => Assert.Null(ResultTimestamps.Parse(text));
}
