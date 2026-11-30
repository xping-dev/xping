// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Immutable;
using System.Globalization;

namespace Xping.Core.Findings;

/// <summary>What an <see cref="EvidenceValue"/> holds.</summary>
public enum EvidenceValueKind
{
    /// <summary>A string.</summary>
    Text,

    /// <summary>A 64-bit integer.</summary>
    WholeNumber,

    /// <summary>A finite double.</summary>
    Number,

    /// <summary>A boolean.</summary>
    Boolean,

    /// <summary>A list of scalars of one kind.</summary>
    List,
}

/// <summary>
/// One value in evidence <c>data</c> (Spec 004 §4.4): a string, a 64-bit integer, a finite
/// double, a boolean, or a list of one of those. No nesting, no NaN or infinity: refused at
/// construction.
/// </summary>
public sealed class EvidenceValue : IEquatable<EvidenceValue>
{
    private readonly string? _text;
    private readonly long _wholeNumber;
    private readonly double _number;
    private readonly bool _boolean;
    private readonly ImmutableArray<EvidenceValue> _items;

    private EvidenceValue(
        EvidenceValueKind kind,
        string? text = null,
        long wholeNumber = 0,
        double number = 0,
        bool boolean = false,
        ImmutableArray<EvidenceValue> items = default,
        EvidenceValueKind? itemKind = null)
    {
        Kind = kind;
        _text = text;
        _wholeNumber = wholeNumber;
        _number = number;
        _boolean = boolean;
        _items = items;
        ItemKind = itemKind;
    }

    /// <summary>What the value holds.</summary>
    public EvidenceValueKind Kind { get; }

    /// <summary>For a list, the kind of its items; null for an empty list or a scalar.</summary>
    public EvidenceValueKind? ItemKind { get; }

    /// <summary>The string. Throws unless <see cref="Kind"/> is <see cref="EvidenceValueKind.Text"/>.</summary>
    public string TextValue => Kind == EvidenceValueKind.Text ? _text! : throw WrongKind();

    /// <summary>The integer. Throws unless <see cref="Kind"/> is <see cref="EvidenceValueKind.WholeNumber"/>.</summary>
    public long WholeNumberValue => Kind == EvidenceValueKind.WholeNumber ? _wholeNumber : throw WrongKind();

    /// <summary>The number. Throws unless <see cref="Kind"/> is <see cref="EvidenceValueKind.Number"/>.</summary>
    public double NumberValue => Kind == EvidenceValueKind.Number ? _number : throw WrongKind();

    /// <summary>The boolean. Throws unless <see cref="Kind"/> is <see cref="EvidenceValueKind.Boolean"/>.</summary>
    public bool BooleanValue => Kind == EvidenceValueKind.Boolean ? _boolean : throw WrongKind();

    /// <summary>The items. Throws unless <see cref="Kind"/> is <see cref="EvidenceValueKind.List"/>.</summary>
    public IReadOnlyList<EvidenceValue> Items => Kind == EvidenceValueKind.List ? _items : throw WrongKind();

    /// <summary>A string value.</summary>
    /// <param name="value">The string.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue Of(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return new EvidenceValue(EvidenceValueKind.Text, text: value);
    }

    /// <summary>An integer value.</summary>
    /// <param name="value">The integer.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue Of(long value) => new(EvidenceValueKind.WholeNumber, wholeNumber: value);

    /// <summary>A number value. Refuses NaN and infinity.</summary>
    /// <param name="value">The number.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue Of(double value)
    {
        if (!double.IsFinite(value))
            throw new ArgumentOutOfRangeException(nameof(value), value, "Evidence numbers are finite.");
        return new EvidenceValue(EvidenceValueKind.Number, number: value);
    }

    /// <summary>A boolean value.</summary>
    /// <param name="value">The boolean.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue Of(bool value) => new(EvidenceValueKind.Boolean, boolean: value);

    /// <summary>A list of scalars of one kind. Refuses a nested list or mixed kinds.</summary>
    /// <param name="items">The items, in order.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue List(IEnumerable<EvidenceValue> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        ImmutableArray<EvidenceValue> array = [.. items];
        EvidenceValueKind? itemKind = null;
        foreach (EvidenceValue? item in array)
        {
            if (item is null)
                throw new ArgumentException("An evidence list has no null items.", nameof(items));
            if (item.Kind == EvidenceValueKind.List)
                throw new ArgumentException("Evidence data is flat: a list holds no lists.", nameof(items));
            if (itemKind is not null && itemKind != item.Kind)
                throw new ArgumentException("An evidence list holds values of one kind.", nameof(items));
            itemKind = item.Kind;
        }

        return new EvidenceValue(EvidenceValueKind.List, items: array, itemKind: itemKind);
    }

    /// <summary>A list of strings.</summary>
    /// <param name="items">The strings.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue List(IEnumerable<string> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return List(items.Select(item => Of(item)));
    }

    /// <summary>A list of integers.</summary>
    /// <param name="items">The integers.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue List(IEnumerable<long> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return List(items.Select(item => Of(item)));
    }

    /// <summary>A list of numbers. Refuses NaN and infinity.</summary>
    /// <param name="items">The numbers.</param>
    /// <returns>The value.</returns>
    public static EvidenceValue List(IEnumerable<double> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        return List(items.Select(item => Of(item)));
    }

    /// <inheritdoc />
    public bool Equals(EvidenceValue? other)
    {
        if (other is null || Kind != other.Kind)
            return false;
        return Kind switch
        {
            EvidenceValueKind.Text => string.Equals(_text, other._text, StringComparison.Ordinal),
            EvidenceValueKind.WholeNumber => _wholeNumber == other._wholeNumber,
            EvidenceValueKind.Number => _number.Equals(other._number),
            EvidenceValueKind.Boolean => _boolean == other._boolean,
            _ => _items.SequenceEqual(other._items),
        };
    }

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as EvidenceValue);

    /// <inheritdoc />
    public override int GetHashCode()
    {
        switch (Kind)
        {
            case EvidenceValueKind.Text:
                return HashCode.Combine(Kind, StringComparer.Ordinal.GetHashCode(_text!));
            case EvidenceValueKind.WholeNumber:
                return HashCode.Combine(Kind, _wholeNumber);
            case EvidenceValueKind.Number:
                return HashCode.Combine(Kind, _number);
            case EvidenceValueKind.Boolean:
                return HashCode.Combine(Kind, _boolean);
            default:
                HashCode hash = default;
                hash.Add(Kind);
                foreach (EvidenceValue item in _items)
                    hash.Add(item);
                return hash.ToHashCode();
        }
    }

    /// <inheritdoc />
    public override string ToString() => Kind switch
    {
        EvidenceValueKind.Text => _text!,
        EvidenceValueKind.WholeNumber => _wholeNumber.ToString(CultureInfo.InvariantCulture),
        EvidenceValueKind.Number => _number.ToString("R", CultureInfo.InvariantCulture),
        EvidenceValueKind.Boolean => _boolean ? "true" : "false",
        _ => "[" + string.Join(", ", _items) + "]",
    };

    private InvalidOperationException WrongKind() => new($"The evidence value is a {Kind}.");
}
