// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.Json;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// The test attribute table (Spec 012 §4.2), read from the embedded <c>TestAttributes.json</c> so it
/// can be reviewed and extended as data. Names are attribute names (§2): no qualifier, no
/// <c>Attribute</c> suffix, ordinal.
/// </summary>
internal static class TestAttributes
{
    /// <summary>The framework whose table makes NUnit's and xUnit's <c>Theory</c> ambiguous (§4.3).</summary>
    public const string NUnit = "nunit";

    /// <summary>The framework a bare <c>Theory</c> is read as without an NUnit signal (§4.3).</summary>
    public const string XUnit = "xunit";

    private const string Theory = "Theory";

    private static readonly Table Data = Load();

    /// <summary>The frameworks, in table order.</summary>
    public static IReadOnlyList<Framework> Frameworks => Data.Frameworks;

    /// <summary>The frameworks whose test attributes include <paramref name="attributeName"/>, in table order.</summary>
    /// <param name="attributeName">An attribute name (§2).</param>
    /// <returns>Empty when it doesn't make a method a test.</returns>
    public static IReadOnlyList<Framework> FrameworksOf(string attributeName) =>
        [.. Data.Frameworks.Where(f => f.Tests.Contains(attributeName))];

    /// <summary>Whether the name is an NUnit-only attribute that tells a file is NUnit (§4.3).</summary>
    /// <param name="attributeName">An attribute name (§2).</param>
    /// <returns>True for <c>TestFixture</c>, <c>SetUp</c>, <c>Values</c> and the rest of the list.</returns>
    public static bool IsNUnitSignal(string attributeName) => Data.NUnitSignals.Contains(attributeName);

    /// <summary>Whether <paramref name="attributeName"/> is the one name two frameworks share.</summary>
    /// <param name="attributeName">An attribute name (§2).</param>
    /// <returns>True for <c>Theory</c>.</returns>
    public static bool IsShared(string attributeName) => string.Equals(attributeName, Theory, StringComparison.Ordinal);

    /// <summary>
    /// The attribute name (§2): the name as written without <c>global::</c> or any alias, namespace
    /// or type qualifier, type arguments, or a trailing <c>Attribute</c>. A verbatim <c>@</c> is dropped.
    /// </summary>
    /// <param name="name">The attribute's name syntax.</param>
    /// <returns>The attribute name.</returns>
    public static string NameOf(NameSyntax name)
    {
        string simple = Rightmost(name).Identifier.ValueText;
        return simple.Length > Suffix.Length && simple.EndsWith(Suffix, StringComparison.Ordinal)
            ? simple[..^Suffix.Length]
            : simple;
    }

    /// <summary>The written name's identifier, before the suffix is dropped: what <c>FingerprintAttributes.IsMatch</c> reads.</summary>
    /// <param name="name">The attribute's name syntax.</param>
    /// <returns>The rightmost identifier.</returns>
    public static string SimpleNameOf(NameSyntax name) => Rightmost(name).Identifier.ValueText;

    /// <summary>The qualifier segments written before the attribute's own name (<c>NUnit</c>, <c>Framework</c>).</summary>
    /// <param name="name">The attribute's name syntax.</param>
    /// <returns>The segments, outermost first; empty for an unqualified name.</returns>
    public static IReadOnlyList<string> QualifierOf(NameSyntax name)
    {
        List<string> segments = [];
        NameSyntax? qualifier = (name as QualifiedNameSyntax)?.Left;
        while (qualifier is not null)
        {
            switch (qualifier)
            {
                case QualifiedNameSyntax q:
                    segments.Insert(0, Rightmost(q.Right).Identifier.ValueText);
                    qualifier = q.Left;
                    break;
                case AliasQualifiedNameSyntax a:
                    segments.Insert(0, a.Name.Identifier.ValueText);
                    qualifier = null;
                    break;
                case SimpleNameSyntax s:
                    segments.Insert(0, s.Identifier.ValueText);
                    qualifier = null;
                    break;
                default:
                    qualifier = null;
                    break;
            }
        }

        return segments;
    }

    private const string Suffix = "Attribute";

    private static SimpleNameSyntax Rightmost(NameSyntax name) => name switch
    {
        QualifiedNameSyntax q => q.Right,
        AliasQualifiedNameSyntax a => a.Name,
        SimpleNameSyntax s => s,
        _ => throw new ArgumentOutOfRangeException(nameof(name), name.Kind(), "Not a name."),
    };

    private static Table Load()
    {
        using Stream stream = typeof(TestAttributes).Assembly.GetManifestResourceStream("Xping.Analyzers.CSharp.TestAttributes.json")
            ?? throw new InvalidOperationException("TestAttributes.json is not embedded.");
        using JsonDocument document = JsonDocument.Parse(stream);
        JsonElement root = document.RootElement;

        List<Framework> frameworks = [];
        foreach (JsonElement f in root.GetProperty("frameworks").EnumerateArray())
        {
            frameworks.Add(new Framework(
                f.GetProperty("name").GetString()!,
                Names(f.GetProperty("tests")),
                Names(f.GetProperty("classMarkers")),
                f.GetProperty("classMarkerRequired").GetBoolean()));
        }

        return new Table(frameworks, Names(root.GetProperty("nunitSignals")));
    }

    private static HashSet<string> Names(JsonElement array) =>
        new(array.EnumerateArray().Select(e => e.GetString()!), StringComparer.Ordinal);

    private sealed record Table(IReadOnlyList<Framework> Frameworks, HashSet<string> NUnitSignals);
}

/// <summary>One row of the test attribute table (Spec 012 §4.2).</summary>
/// <param name="Name">The framework, as in <c>testFacts.framework</c>.</param>
/// <param name="Tests">The attribute names that make a method a test.</param>
/// <param name="ClassMarkers">The attribute names that mark a test class.</param>
/// <param name="ClassMarkerRequired">Whether a test runs only on a class with a marker (MSTest, §7.2).</param>
internal sealed record Framework(
    string Name,
    IReadOnlySet<string> Tests,
    IReadOnlySet<string> ClassMarkers,
    bool ClassMarkerRequired);
