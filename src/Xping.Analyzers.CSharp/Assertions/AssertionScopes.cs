// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// Where the names of an assertion's syntax are looked up, and the helper substitution of Spec 013
/// §12.2: a helper's parameters replaced by the call's arguments, so its facts are written in the
/// caller's terms. Substituted arguments carry an annotation, so their names are looked up in the
/// caller; a parameter that can't be mapped becomes a placeholder that leaves out every fact that
/// mentions it.
/// </summary>
internal sealed class AssertionScopes
{
    private const string FromCallerKind = "xping.assertions.caller";
    private const string UnmappedKind = "xping.assertions.unmapped";
    private const string OriginalSpanKind = "xping.assertions.span";
    private const string NameSpanKind = "xping.assertions.name";

    private readonly LocalScope _own;
    private readonly LocalScope? _caller;
    private readonly IReadOnlyDictionary<string, ExpressionSyntax?>? _arguments;

    /// <summary>The scope of a test's own assertions.</summary>
    /// <param name="own">The test's locals.</param>
    public AssertionScopes(LocalScope own)
    {
        _own = own;
    }

    /// <summary>The scope of a followed helper's assertions.</summary>
    /// <param name="own">The helper's locals.</param>
    /// <param name="caller">The caller's locals.</param>
    /// <param name="arguments">Each helper parameter's argument; null for one that can't be mapped.</param>
    public AssertionScopes(LocalScope own, LocalScope caller, IReadOnlyDictionary<string, ExpressionSyntax?> arguments)
    {
        _own = own;
        _caller = caller;
        _arguments = arguments;
    }

    /// <summary>The locals of the method the syntax is written in.</summary>
    public LocalScope Own => _own;

    /// <summary>Whether the syntax is, or contains, a parameter that couldn't be mapped.</summary>
    /// <param name="node">The syntax.</param>
    /// <returns>True when a fact that mentions it must be left out.</returns>
    public static bool IsUnmapped(SyntaxNode node) =>
        node.DescendantNodesAndSelf().Any(n => n.HasAnnotations(UnmappedKind));

    /// <summary>
    /// The span a creation or invocation of a substituted argument has in the caller's tree, so a
    /// detached copy can still be matched to the construction it is.
    /// </summary>
    /// <param name="node">The creation or invocation.</param>
    /// <returns>Its span in the caller; null for syntax that isn't a substituted argument's.</returns>
    public static TextSpan? OriginalSpan(SyntaxNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return SpanOf(node, OriginalSpanKind);
    }

    /// <summary>
    /// The span a name (<c>N</c>, <c>T.N</c>) had in the tree before substitution detached it, so it
    /// can still be looked up where it was written (Spec 014 §8.5). An argument's name gives its
    /// span in the caller.
    /// </summary>
    /// <param name="node">The name.</param>
    /// <returns>Its original span; null for syntax substitution didn't touch, or can't vouch for.</returns>
    public static TextSpan? OriginalNameSpan(SyntaxNode node)
    {
        ArgumentNullException.ThrowIfNull(node);
        return SpanOf(node, NameSpanKind);
    }

    private static TextSpan? SpanOf(SyntaxNode node, string kind)
    {
        if (node.GetAnnotations(kind).FirstOrDefault()?.Data is not { } data)
            return null;

        int colon = data.IndexOf(':', StringComparison.Ordinal);
        return new TextSpan(
            int.Parse(data.AsSpan(0, colon), NumberStyles.None, CultureInfo.InvariantCulture),
            int.Parse(data.AsSpan(colon + 1), NumberStyles.None, CultureInfo.InvariantCulture));
    }

    /// <summary>
    /// A receiver that gives no subject (a fluent link after <c>.Which</c>, §6.5): bound like a
    /// subject, it leaves out every fact that mentions it, as an unmapped parameter does. Its name
    /// can't be written in C#, so no helper parameter substitutes it.
    /// </summary>
    /// <returns>The placeholder.</returns>
    public static ExpressionSyntax NoSubject() =>
        SyntaxFactory.IdentifierName(SyntaxFactory.Identifier("<no subject>")).WithAdditionalAnnotations(new SyntaxAnnotation(UnmappedKind));

    /// <summary>The scope a name is looked up in: the caller's for a substituted argument.</summary>
    /// <param name="node">The name.</param>
    /// <returns>The scope.</returns>
    public LocalScope ScopeOf(SyntaxNode node) =>
        _caller is not null && node.AncestorsAndSelf().Any(n => n.HasAnnotations(FromCallerKind)) ? _caller : _own;

    /// <summary>
    /// The expression with the helper's parameters replaced (§12.2). In a test, the expression
    /// itself. The result may be detached from the source tree: spans come from the original.
    /// </summary>
    /// <param name="expression">An expression from the method's own syntax.</param>
    /// <returns>The expression in the caller's terms.</returns>
    public ExpressionSyntax Substitute(ExpressionSyntax expression)
    {
        if (_arguments is null || _arguments.Count == 0)
            return expression;

        List<IdentifierNameSyntax> names = [.. expression.DescendantNodesAndSelf()
            .OfType<IdentifierNameSyntax>()
            .Where(n => _arguments.ContainsKey(n.Identifier.ValueText) && IsParameterReference(n))];
        if (names.Count == 0)
            return expression;

        // The result is detached, so the names left in it carry where they were written.
        HashSet<SyntaxNode> parameters = [.. names];
        return expression.ReplaceNodes(
            expression.DescendantNodesAndSelf().Where(IsName),
            (original, rewritten) => parameters.Contains(original)
                ? Replacement((IdentifierNameSyntax)original)
                : rewritten.WithAdditionalAnnotations(Written(NameSpanKind, original)));
    }

    private ExpressionSyntax Replacement(IdentifierNameSyntax name)
    {
        if (_arguments![name.Identifier.ValueText] is not { } argument)
            return SyntaxFactory.IdentifierName(name.Identifier.ValueText).WithAdditionalAnnotations(new SyntaxAnnotation(UnmappedKind));

        // The copy is detached from the caller's tree, so a creation or call in it can't be matched
        // to its construction by span: each carries the span it has in the caller. Names do too,
        // unless the helper writes the parameter again: it no longer holds the argument.
        bool names = !_own.IsWritten(name.Identifier.ValueText);
        ExpressionSyntax replaced = argument.ReplaceNodes(
            argument.DescendantNodesAndSelf().Where(n => n is BaseObjectCreationExpressionSyntax or InvocationExpressionSyntax || (names && IsName(n))),
            (original, rewritten) => rewritten.WithAdditionalAnnotations(Written(IsName(original) ? NameSpanKind : OriginalSpanKind, original)));
        replaced = replaced.WithoutTrivia();

        // Each name is marked, not only the argument: a rewrite of the syntax around a name (a
        // root dropping `this.`) keeps the name's own annotations but not its old ancestors'.
        replaced = replaced.ReplaceNodes(
            replaced.DescendantNodesAndSelf().OfType<IdentifierNameSyntax>(),
            (_, rewritten) => rewritten.WithAdditionalAnnotations(new SyntaxAnnotation(FromCallerKind)));

        // Parenthesized where precedence needs it: a whole argument, or a primary expression, never does.
        if (!IsPrimary(replaced) && name.Parent is not ArgumentSyntax and not EqualsValueClauseSyntax and not ArrowExpressionClauseSyntax)
            replaced = SyntaxFactory.ParenthesizedExpression(replaced);

        return replaced.WithAdditionalAnnotations(new SyntaxAnnotation(FromCallerKind));
    }

    private static bool IsName(SyntaxNode node) => node is IdentifierNameSyntax or MemberAccessExpressionSyntax;

    private static SyntaxAnnotation Written(string kind, SyntaxNode original) =>
        new(kind, string.Create(CultureInfo.InvariantCulture, $"{original.SpanStart}:{original.Span.Length}"));

    // Spec 012 §8.2's rule: not after `.` (a member), not a named-argument label, not an
    // initializer's member.
    private static bool IsParameterReference(IdentifierNameSyntax name)
    {
        if (name.Parent is MemberAccessExpressionSyntax access && access.Name == name)
            return false;
        if (name.Parent is MemberBindingExpressionSyntax)
            return false;
        if (name.Parent is NameColonSyntax)
            return false;
        return name.Parent is not AssignmentExpressionSyntax { Parent: InitializerExpressionSyntax } assignment || assignment.Left != name;
    }

    private static bool IsPrimary(ExpressionSyntax expression) => expression is IdentifierNameSyntax
        or GenericNameSyntax
        or MemberAccessExpressionSyntax
        or InvocationExpressionSyntax
        or ElementAccessExpressionSyntax
        or LiteralExpressionSyntax
        or ParenthesizedExpressionSyntax
        or ThisExpressionSyntax
        or BaseExpressionSyntax
        or TypeOfExpressionSyntax
        or DefaultExpressionSyntax
        or InterpolatedStringExpressionSyntax
        or ObjectCreationExpressionSyntax
        or ImplicitObjectCreationExpressionSyntax
        or ConditionalAccessExpressionSyntax;
}
