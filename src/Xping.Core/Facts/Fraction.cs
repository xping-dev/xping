// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Facts;

/// <summary>
/// An exact non-negative ratio of two integers (Spec 017 §2). Scores are compared as fractions so a
/// score exactly at a threshold never flips, as it can with doubles (<c>0.9 − 0.8 &lt; 0.1</c>).
/// </summary>
internal readonly struct Fraction : IComparable<Fraction>, IEquatable<Fraction>
{
    /// <summary>Creates a fraction; <paramref name="denominator"/> must be positive.</summary>
    public Fraction(long numerator, long denominator)
    {
        if (denominator <= 0)
            throw new ArgumentOutOfRangeException(nameof(denominator), denominator, "The denominator must be positive.");
        Numerator = numerator;
        _denominator = denominator;
    }

    private readonly long _denominator;

    public static Fraction Zero { get; } = new(0, 1);

    public long Numerator { get; }

    // A default(Fraction) has denominator 0; read it as 0/1.
    public long Denominator => _denominator == 0 ? 1 : _denominator;

    public double Value => (double)Numerator / Denominator;

    public bool IsZero => Numerator == 0;

    public static bool operator ==(Fraction left, Fraction right) => left.Equals(right);

    public static bool operator !=(Fraction left, Fraction right) => !left.Equals(right);

    public static bool operator <(Fraction left, Fraction right) => left.CompareTo(right) < 0;

    public static bool operator <=(Fraction left, Fraction right) => left.CompareTo(right) <= 0;

    public static bool operator >(Fraction left, Fraction right) => left.CompareTo(right) > 0;

    public static bool operator >=(Fraction left, Fraction right) => left.CompareTo(right) >= 0;

    /// <summary>
    /// Whether this fraction is at least <paramref name="lead"/> more than <paramref name="other"/>:
    /// <c>this − other ≥ lead</c>, cross-multiplied so nothing is rounded.
    /// </summary>
    public bool LeadsBy(Fraction other, Fraction lead)
    {
        // (a/b − c/d) ≥ e/f  ⇔  (a·d − c·b)·f ≥ e·b·d, all denominators positive.
        long difference = (Numerator * other.Denominator) - (other.Numerator * Denominator);
        return difference * lead.Denominator >= lead.Numerator * Denominator * other.Denominator;
    }

    public int CompareTo(Fraction other) =>
        (Numerator * other.Denominator).CompareTo(other.Numerator * Denominator);

    public bool Equals(Fraction other) => CompareTo(other) == 0;

    public override bool Equals(object? obj) => obj is Fraction other && Equals(other);

    public override int GetHashCode()
    {
        long divisor = Gcd(Math.Abs(Numerator), Denominator);
        return HashCode.Combine(Numerator / divisor, Denominator / divisor);
    }

    public override string ToString() => $"{Numerator}/{Denominator}";

    private static long Gcd(long a, long b)
    {
        while (b != 0)
            (a, b) = (b, a % b);
        return a == 0 ? 1 : a;
    }
}
