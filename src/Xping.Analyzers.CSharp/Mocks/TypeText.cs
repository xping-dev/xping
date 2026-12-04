// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Analyzers.CSharp.Assertions;

namespace Xping.Analyzers.CSharp.Mocks;

/// <summary>Spec 016 §2's type text, and the name checks §5.3, §7.2 and §7.3 make on a type.</summary>
internal static class TypeText
{
    /// <summary>
    /// The type as written, each name in it without its namespace, <c>global::</c> or alias
    /// qualifier, generic arguments kept, as normalized text: <c>IDictionary&lt;string,Order&gt;</c>.
    /// </summary>
    /// <param name="type">The type.</param>
    /// <returns>The type text.</returns>
    public static string Of(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => Of(qualified.Right),
        AliasQualifiedNameSyntax alias => Of(alias.Name),
        GenericNameSyntax generic => generic.Identifier.ValueText + "<" + string.Join(",", generic.TypeArgumentList.Arguments.Select(Of)) + ">",
        IdentifierNameSyntax name => name.Identifier.ValueText,
        NullableTypeSyntax nullable => Of(nullable.ElementType) + "?",
        ArrayTypeSyntax array => Of(array.ElementType) + string.Concat(array.RankSpecifiers.Select(SyntaxText.Normalized)),
        _ => SyntaxText.Normalized(type),
    };

    /// <summary>The rightmost simple name of a type (<c>Mock&lt;T&gt;</c> in <c>Moq.Mock&lt;T&gt;</c>), or null.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The simple name.</returns>
    public static SimpleNameSyntax? LastName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax qualified => qualified.Right,
        AliasQualifiedNameSyntax alias => alias.Name,
        SimpleNameSyntax name => name,
        _ => null,
    };

    /// <summary>Whether a type's last name is an interface name: <c>I</c> then an uppercase letter (§7.2).</summary>
    /// <param name="type">The type.</param>
    /// <returns>True when it is.</returns>
    public static bool IsInterfaceName(TypeSyntax type) =>
        LastName(type)?.Identifier.ValueText is { Length: > 1 } name && name[0] == 'I' && char.IsUpper(name[1]);

    /// <summary>Whether the type is written <c>var</c>.</summary>
    /// <param name="type">The type.</param>
    /// <returns>True for <c>var</c>.</returns>
    public static bool IsVar(TypeSyntax type) => type is IdentifierNameSyntax { IsVar: true };

    /// <summary>The type arguments of a generic type's last name; empty when it has none.</summary>
    /// <param name="type">The type.</param>
    /// <returns>The arguments.</returns>
    public static IReadOnlyList<TypeSyntax> Arguments(TypeSyntax type) =>
        LastName(type) is GenericNameSyntax generic ? generic.TypeArgumentList.Arguments : [];
}
