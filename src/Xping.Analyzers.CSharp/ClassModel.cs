// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// One class or record class declaration, reduced to what inheritance needs (Spec 012 §7.1), or
/// another type declaration that only stops a base lookup (<see cref="IsNonClass"/>). Partial
/// parts are separate models here; <see cref="ClassResolver"/> merges them.
/// </summary>
internal sealed class ClassModel
{
    /// <summary>The file it is declared in.</summary>
    public required string Path { get; init; }

    /// <summary>The position of its identifier, which tells two declarations apart.</summary>
    public required int Position { get; init; }

    /// <summary>The name as <c>TestNames.BuildType</c> writes it: <c>Acme.Tests.Outer+Inner`1</c>.</summary>
    public required string FullName { get; init; }

    /// <summary>The lookup key: namespace and type segments joined by <c>.</c>, generic ones as <c>Name`n</c>.</summary>
    public required string Key { get; init; }

    /// <summary>The keys of the types it is nested in, outermost first.</summary>
    public required IReadOnlyList<string> ContainingTypeKeys { get; init; }

    /// <summary>The namespace declarations around it, outermost first.</summary>
    public required IReadOnlyList<NamespaceScope> Namespaces { get; init; }

    /// <summary>The file's top-level <c>using</c> directives (not <c>global using</c>).</summary>
    public required UsingScope FileUsings { get; init; }

    /// <summary>Whether it is declared <c>abstract</c>.</summary>
    public required bool IsAbstract { get; init; }

    /// <summary>Whether it is declared <c>partial</c>.</summary>
    public required bool IsPartial { get; init; }

    /// <summary>The attribute names (§2) on this part.</summary>
    public required IReadOnlySet<string> Attributes { get; init; }

    /// <summary>The first base list entry, when it is a name: the only one that can be a class.</summary>
    public required TypeName? Base { get; init; }

    /// <summary>The names of the methods this part declares, tests or not, in either tree.</summary>
    public required IReadOnlySet<string> MethodNames { get; init; }

    /// <summary>
    /// Declared in a file with syntax errors (§7.3): it can make a lookup ambiguous but is never a
    /// base and never runs a test.
    /// </summary>
    public bool IsBlocker { get; init; }

    /// <summary>
    /// An interface, struct, enum or delegate (§7.3): C# binds a base name to it where it is found,
    /// so it stops the lookup there, but it is never a base and never runs a test.
    /// </summary>
    public bool IsNonClass { get; init; }
}

/// <summary>A name as written in a base list or a <c>using</c> directive, split into lookup segments.</summary>
/// <param name="Global">Whether it starts with <c>global::</c>.</param>
/// <param name="Segments">The segments, generic ones as <c>Name`n</c>; type arguments are not kept.</param>
internal sealed record TypeName(bool Global, IReadOnlyList<string> Segments)
{
    /// <summary>The segments joined by <c>.</c>.</summary>
    public string Key => string.Join('.', Segments);

    /// <summary>Reads a name; null when the type isn't a plain name (<c>object</c>, a tuple, an array).</summary>
    /// <param name="type">The type syntax.</param>
    /// <returns>The name, or null.</returns>
    public static TypeName? From(TypeSyntax type)
    {
        List<string> segments = [];
        bool global = false;
        return Collect(type, segments, ref global) ? new TypeName(global, segments) : null;
    }

    /// <summary>The lookup segment of a simple name: <c>Name</c>, or <c>Name`n</c> for a generic one.</summary>
    /// <param name="name">The identifier's value.</param>
    /// <param name="arity">The number of type parameters or arguments.</param>
    /// <returns>The segment.</returns>
    public static string Segment(string name, int arity) =>
        arity == 0 ? name : name + "`" + arity.ToString(System.Globalization.CultureInfo.InvariantCulture);

    private static bool Collect(TypeSyntax type, List<string> segments, ref bool global)
    {
        switch (type)
        {
            case QualifiedNameSyntax q:
                return Collect(q.Left, segments, ref global) && Collect(q.Right, segments, ref global);
            case AliasQualifiedNameSyntax a:
                if (a.Alias.Identifier.IsKind(SyntaxKind.GlobalKeyword))
                    global = true;
                else
                    segments.Add(a.Alias.Identifier.ValueText);
                return Collect(a.Name, segments, ref global);
            case GenericNameSyntax g:
                segments.Add(Segment(g.Identifier.ValueText, g.TypeArgumentList.Arguments.Count));
                return true;
            case IdentifierNameSyntax i:
                segments.Add(i.Identifier.ValueText);
                return true;
            default:
                return false;
        }
    }
}

/// <summary>One namespace declaration (Spec 012 §7.3 step 2).</summary>
/// <param name="Segments">The full namespace, split at <c>.</c>.</param>
/// <param name="ParentLength">How many of <paramref name="Segments"/> the enclosing declarations already named.</param>
/// <param name="Usings">The <c>using</c> directives written in this declaration.</param>
internal sealed record NamespaceScope(IReadOnlyList<string> Segments, int ParentLength, UsingScope Usings);

/// <summary>The <c>using</c> directives of one scope.</summary>
/// <param name="Aliases">Alias name to target, for aliases whose target is a name.</param>
/// <param name="Namespaces">The <c>using</c> namespaces as written, in source order.</param>
internal sealed record UsingScope(IReadOnlyDictionary<string, TypeName> Aliases, IReadOnlyList<TypeName> Namespaces)
{
    /// <summary>No directives.</summary>
    public static UsingScope Empty { get; } = new(new Dictionary<string, TypeName>(StringComparer.Ordinal), []);
}
