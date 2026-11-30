// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class InlineSuppressionsTests
{
    [Theory]
    [InlineData("// xping:ignore XP001: requirement changed, see #123")]
    [InlineData("# xping:ignore XP001: requirement changed, see #123")]
    [InlineData("-- xping:ignore XP001: requirement changed, see #123")]
    [InlineData("   //xping:ignore   XP001 :  requirement changed, see #123  ")]
    public void ASuppressionCommentIsReadInEveryCommentStyle(string comment)
    {
        InlineSuppression? suppression = InlineSuppressions.Parse(comment);

        Assert.NotNull(suppression);
        Assert.Equal(["XP001"], suppression.Rules);
        Assert.Equal("requirement changed, see #123", suppression.Reason);
    }

    [Theory]
    [InlineData("// xping:ignore XP001, XP002: moved to the integration suite")]
    [InlineData("// xping:ignore XP001,XP002: moved to the integration suite")]
    [InlineData("// xping:ignore XP001 ,  XP002: moved to the integration suite")]
    public void ASuppressionCanNameSeveralRules(string comment)
    {
        InlineSuppression? suppression = InlineSuppressions.Parse(comment);

        Assert.Equal(["XP001", "XP002"], suppression!.Rules);
        Assert.Equal("moved to the integration suite", suppression.Reason);
    }

    [Theory]
    [InlineData("// xping:ignore XP001")]
    [InlineData("// xping:ignore XP001:")]
    [InlineData("// xping:ignore XP001:   ")]
    public void ASuppressionWithoutAReasonIsReadWithoutOne(string comment)
    {
        InlineSuppression? suppression = InlineSuppressions.Parse(comment);

        Assert.Equal(["XP001"], suppression!.Rules);
        Assert.Null(suppression.Reason);
    }

    [Theory]
    [InlineData("// xping-ignore XP001: reason")]
    [InlineData("// Xping:Ignore XP001: reason")]
    public void XpingDashIgnoreIsNotASuppression(string comment) => Assert.Null(InlineSuppressions.Parse(comment));

    [Theory]
    [InlineData("/* xping:ignore XP001: reason */")]
    [InlineData("/** xping:ignore XP001: reason */")]
    public void ABlockCommentIsNotASuppression(string comment) => Assert.Null(InlineSuppressions.Parse(comment));

    [Theory]
    [InlineData(null)]
    [InlineData("// xping:ignore")]
    [InlineData("// xping:ignore: reason")]
    [InlineData("// xping:ignore XP1: reason")]
    [InlineData("// xping:ignore all: reason")]
    [InlineData("// xping:ignoreXP001: reason")]
    [InlineData("// see xping:ignore XP001: reason")]
    [InlineData("xping:ignore XP001: reason")]
    public void OtherTextIsNotASuppression(string? comment) => Assert.Null(InlineSuppressions.Parse(comment));
}
