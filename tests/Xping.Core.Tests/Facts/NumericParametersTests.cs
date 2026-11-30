// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Tests.Facts;

public sealed class NumericParametersTests
{
    [Theory]
    [InlineData(ParameterRole.Tolerance, 0.001, 0.5, ParameterDirection.Looser, 500.0)]
    [InlineData(ParameterRole.Tolerance, 0.5, 0.25, ParameterDirection.Tighter, 0.5)]
    [InlineData(ParameterRole.MaxCount, 2, 6, ParameterDirection.Looser, 3.0)]
    [InlineData(ParameterRole.MinCount, 4, 2, ParameterDirection.Looser, 2.0)]
    [InlineData(ParameterRole.MinCount, 2, 4, ParameterDirection.Tighter, 0.5)]
    [InlineData(ParameterRole.Precision, 4, 2, ParameterDirection.Looser, 100.0)]
    [InlineData(ParameterRole.Precision, 2, 3, ParameterDirection.Tighter, 0.1)]
    [InlineData(ParameterRole.LowerBound, 100, 0, ParameterDirection.Looser, null)]
    [InlineData(ParameterRole.LowerBound, 0, 1, ParameterDirection.Tighter, null)]
    [InlineData(ParameterRole.UpperBound, 10, 1000, ParameterDirection.Looser, null)]
    [InlineData(ParameterRole.UpperBound, 10, 5, ParameterDirection.Tighter, null)]
    [InlineData(ParameterRole.ExactCount, 2, 3, ParameterDirection.Changed, null)]
    public void DirectionFollowsTheRole(ParameterRole role, double oldValue, double newValue, ParameterDirection direction, double? ratio)
    {
        ParameterComparison comparison = NumericParameters.Compare(role, oldValue, newValue);

        Assert.Equal(direction, comparison.Direction);
        if (ratio is null)
            Assert.Null(comparison.Ratio);
        else
            Assert.Equal(ratio.Value, comparison.Ratio!.Value, 9);
    }

    [Theory]
    [InlineData(ParameterRole.Tolerance)]
    [InlineData(ParameterRole.MinCount)]
    [InlineData(ParameterRole.ExactCount)]
    [InlineData(ParameterRole.LowerBound)]
    public void AnUnchangedValueIsSameEvenAtZero(ParameterRole role) =>
        Assert.Equal(new ParameterComparison(ParameterDirection.Same, 1), NumericParameters.Compare(role, 0, 0));

    [Fact]
    public void ALoosenedZeroToleranceHasNoRatio()
    {
        Assert.Equal(new ParameterComparison(ParameterDirection.Looser, null), NumericParameters.Compare(ParameterRole.Tolerance, 0, 0.5));
        Assert.Equal(new ParameterComparison(ParameterDirection.Looser, null), NumericParameters.Compare(ParameterRole.MinCount, 1, 0));
    }

    [Fact]
    public void BoundsHaveADirectionButNoRatio()
    {
        Assert.Equal(new ParameterComparison(ParameterDirection.Looser, null), NumericParameters.Compare(ParameterRole.LowerBound, 100, 0));
        Assert.Equal(new ParameterComparison(ParameterDirection.Looser, null), NumericParameters.Compare(ParameterRole.UpperBound, -5, 0));
    }

    [Fact]
    public void AChangedExactCountIsChangedNotLooser()
    {
        Assert.Equal(new ParameterComparison(ParameterDirection.Changed, null), NumericParameters.Compare(ParameterRole.ExactCount, 2, 1));
        Assert.Equal(new ParameterComparison(ParameterDirection.Changed, null), NumericParameters.Compare(ParameterRole.ExactCount, 1, 5));
    }
}
