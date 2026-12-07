// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;
using Xping.Session.Identity;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// The fingerprint attribute classes one file declares (Spec 042 §7.2): the classes
/// <c>[TestFingerprint("…")]</c> compiles against, and the same-named ones it wouldn't.
/// </summary>
internal static class FingerprintAttributeClasses
{
    private const string AttributeSuffix = "Attribute";

    private static readonly string[] AttributeBases = ["Attribute", "System.Attribute", "global::System.Attribute"];

    private static readonly string[] StringTypes = ["string", "String", "System.String", "global::System.String"];

    /// <summary>Finds the classes.</summary>
    /// <param name="text">The file's text.</param>
    /// <param name="cancellationToken">Cancels the parse.</param>
    /// <returns>Every top-level class whose name passes <c>IsMatch</c>, in source order.</returns>
    public static IReadOnlyList<AttributeClass> Find(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);

        ParsedSource parsed = CSharpParser.Parse(text, cancellationToken);
        ConditionalRegions regions = ConditionalRegions.Of(parsed.First, cancellationToken);

        // A class under #if is in one tree only; one in both has the same position in each.
        SortedDictionary<int, Part> parts = [];
        foreach (SyntaxTree tree in parsed.Trees)
        {
            foreach (ClassDeclarationSyntax type in tree.GetRoot(cancellationToken).DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<ClassDeclarationSyntax>())
            {
                if (FingerprintAttributes.IsMatch(type.Identifier.ValueText) && !parts.ContainsKey(type.Identifier.SpanStart))
                    parts[type.Identifier.SpanStart] = Read(type, regions);
            }
        }

        // The parts of a partial class are judged together: the base and the constructor may sit in
        // any of them.
        Dictionary<(string?, string), bool> accepted = [];
        foreach (IGrouping<(string?, string), Part> group in parts.Values.GroupBy(p => (p.Namespace, p.Name)))
        {
            List<Part> all = [.. group];
            bool partial = all.TrueForAll(p => p.Partial);
            accepted[group.Key] = !parsed.HasErrors
                && (partial || all.Count == 1)
                && all.TrueForAll(p => p.Shape && !p.UnderIf && p.Base != false && p.Usage)
                && all.Exists(p => p.Base == true)
                && all.Exists(p => p.Constructor);
        }

        return [.. parts.Values.Select(p => new AttributeClass(p.Namespace, p.Name, accepted[(p.Namespace, p.Name)]))];
    }

    /// <summary>The name <c>[…("…")]</c> is written with: the class name without a trailing <c>Attribute</c>.</summary>
    /// <param name="name">The class name.</param>
    /// <returns>The attribute name.</returns>
    public static string AttributeName(string name) =>
        name.Length > AttributeSuffix.Length && name.EndsWith(AttributeSuffix, StringComparison.Ordinal)
            ? name[..^AttributeSuffix.Length]
            : name;

    private static Part Read(ClassDeclarationSyntax type, ConditionalRegions regions)
    {
        List<string> namespaces = [.. type.Ancestors()
            .OfType<BaseNamespaceDeclarationSyntax>()
            .Reverse()
            .Select(n => Compact(n.Name.ToString()))];

        bool shape = type.TypeParameterList is null
            && !type.Modifiers.Any(m => m.IsKind(SyntaxKind.AbstractKeyword) || m.IsKind(SyntaxKind.StaticKeyword) || m.IsKind(SyntaxKind.FileKeyword));

        // A part without a base list says nothing about the base; one with a base list must name Attribute first.
        bool? baseIsAttribute = type.BaseList?.Types.FirstOrDefault() is { } first
            ? Array.IndexOf(AttributeBases, Compact(first.Type.ToString())) >= 0
            : null;

        return new Part(
            namespaces.Count == 0 ? null : string.Join('.', namespaces),
            type.Identifier.ValueText,
            type.Modifiers.Any(SyntaxKind.PartialKeyword),
            shape,
            regions.Contains(type.SpanStart),
            baseIsAttribute,
            type.Members.OfType<ConstructorDeclarationSyntax>().Any(IsStringConstructor),
            UsageAllowsMethods(type));
    }

    // Callable from a test's attribute: not private, not protected (protected internal is), one string.
    private static bool IsStringConstructor(ConstructorDeclarationSyntax constructor)
    {
        SyntaxTokenList modifiers = constructor.Modifiers;
        bool accessible = modifiers.Any(SyntaxKind.PublicKeyword) || modifiers.Any(SyntaxKind.InternalKeyword);
        if (!accessible || modifiers.Any(SyntaxKind.StaticKeyword) || modifiers.Any(SyntaxKind.PrivateKeyword))
            return false;
        if (constructor.ParameterList.Parameters is not [{ Modifiers.Count: 0, Type: { } type }])
            return false;

        string written = Compact(type.ToString());
        if (written.EndsWith('?'))
            written = written[..^1];
        return Array.IndexOf(StringTypes, written) >= 0;
    }

    // No AttributeUsage, or one whose first argument names Method or All (CS0592 otherwise).
    private static bool UsageAllowsMethods(ClassDeclarationSyntax type)
    {
        foreach (AttributeSyntax usage in type.AttributeLists
            .SelectMany(l => l.Attributes)
            .Where(a => TestAttributes.SimpleNameOf(a.Name) is "AttributeUsage" or "AttributeUsageAttribute"))
        {
            if (usage.ArgumentList?.Arguments.FirstOrDefault() is not { } first
                || !first.Expression.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>().Any(n => n.Identifier.ValueText is "Method" or "All"))
            {
                return false;
            }
        }

        return true;
    }

    private static string Compact(string text) => string.Concat(text.Where(c => !char.IsWhiteSpace(c)));

    private sealed record Part(
        string? Namespace,
        string Name,
        bool Partial,
        bool Shape,
        bool UnderIf,
        bool? Base,
        bool Constructor,
        bool Usage);
}
