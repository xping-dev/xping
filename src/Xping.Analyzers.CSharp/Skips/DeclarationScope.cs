// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Session.Identity;

namespace Xping.Analyzers.CSharp.Skips;

/// <summary>
/// The namespaces and containing types at a position in a file (Spec 015 §10.1): what names a
/// declaration read from a comment or a compiled-out region, as if it were written there.
/// </summary>
/// <param name="Namespaces">The full namespace, split at <c>.</c>.</param>
/// <param name="Types">The containing types, outermost first.</param>
/// <param name="InClass">Whether the innermost containing type is a class (Spec 012 §4.1).</param>
internal sealed record DeclarationScope(IReadOnlyList<string> Namespaces, IReadOnlyList<ContainingType> Types, bool InClass)
{
    /// <summary>The scope at a position of a tree.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="position">A position between members.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>The scope.</returns>
    public static DeclarationScope At(SyntaxTree tree, int position, CancellationToken cancellationToken)
    {
        List<string> namespaces = [];
        List<ContainingType> types = [];
        bool inClass = false;
        SyntaxList<MemberDeclarationSyntax> members = ((CompilationUnitSyntax)tree.GetRoot(cancellationToken)).Members;
        while (Containing(members, position) is { } member)
        {
            switch (member)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    if (TypeName.From(ns.Name) is { Global: false } name)
                        namespaces.AddRange(name.Segments);
                    members = ns.Members;
                    break;
                case TypeDeclarationSyntax type:
                    types.Add(new ContainingType(type.Identifier.ValueText, type.TypeParameterList?.Parameters.Count ?? 0));
                    inClass = IsClass(type);
                    members = type.Members;
                    break;
            }
        }

        return new DeclarationScope(namespaces, types, inClass);
    }

    /// <summary>This scope with a namespace a fragment declares around its members (§10.2).</summary>
    /// <param name="segments">The namespace's segments; empty for none.</param>
    /// <returns>The scope.</returns>
    public DeclarationScope WithNamespace(IReadOnlyList<string> segments) =>
        segments.Count == 0 ? this : this with { Namespaces = [.. Namespaces, .. segments] };

    /// <summary>
    /// The test methods (Spec 012 §4.2) of a member parsed at this scope, the member itself or those
    /// of the classes it declares, with their declaring names (Spec 012 §5).
    /// </summary>
    /// <param name="member">The member.</param>
    /// <param name="into">Receives each test method and its name.</param>
    public void Tests(MemberDeclarationSyntax member, List<(MethodDeclarationSyntax Method, string Name)> into)
    {
        switch (member)
        {
            case MethodDeclarationSyntax method when InClass && CSharpTestDiscovery.FrameworkOf(method, nunitSignal: false) is not null:
                into.Add((method, TestNames.Build(Namespaces, Types, method.Identifier.ValueText)));
                break;
            case TypeDeclarationSyntax type:
                {
                    DeclarationScope inner = new(
                        Namespaces,
                        [.. Types, new ContainingType(type.Identifier.ValueText, type.TypeParameterList?.Parameters.Count ?? 0)],
                        IsClass(type));
                    foreach (MemberDeclarationSyntax nested in type.Members)
                        inner.Tests(nested, into);
                    break;
                }

            case BaseNamespaceDeclarationSyntax ns when TypeName.From(ns.Name) is { Global: false } name:
                {
                    DeclarationScope inner = WithNamespace(name.Segments);
                    foreach (MemberDeclarationSyntax nested in ns.Members)
                        inner.Tests(nested, into);
                    break;
                }
        }
    }

    /// <summary>Whether a type declaration is a class: a <c>class</c> or a <c>record</c> that isn't a struct.</summary>
    /// <param name="type">The type.</param>
    /// <returns>True for a class.</returns>
    public static bool IsClass(TypeDeclarationSyntax type) =>
        type is ClassDeclarationSyntax
        || (type is RecordDeclarationSyntax record && !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword));

    private static MemberDeclarationSyntax? Containing(SyntaxList<MemberDeclarationSyntax> members, int position)
    {
        foreach (MemberDeclarationSyntax member in members)
        {
            switch (member)
            {
                // A file-scoped namespace holds everything after it, trailing comments included.
                case FileScopedNamespaceDeclarationSyntax f when position >= f.SemicolonToken.Span.End:
                case NamespaceDeclarationSyntax n when Inside(n.OpenBraceToken, n.CloseBraceToken, position):
                case TypeDeclarationSyntax t when Inside(t.OpenBraceToken, t.CloseBraceToken, position):
                    return member;
            }
        }

        return null;
    }

    private static bool Inside(SyntaxToken open, SyntaxToken close, int position) =>
        open.IsKind(SyntaxKind.OpenBraceToken) && !open.IsMissing
        && position >= open.Span.End
        && (close.IsMissing || position <= close.SpanStart);
}

/// <summary>Maps positions of a declaration's syntax to the file's lines and columns (Spec 015 §11).</summary>
internal sealed class DeclarationMap
{
    private readonly Func<int, LinePosition> _position;
    private readonly IReadOnlyDictionary<int, int>? _commentColumns;

    /// <summary>Initializes a new instance of the <see cref="DeclarationMap"/> class.</summary>
    /// <param name="position">Maps a position of the declaration's syntax to the file's 0-based line and column.</param>
    /// <param name="commentColumns">For a <c>//</c> run: the 0-based column of each line's <c>//</c>, by 0-based file line.</param>
    public DeclarationMap(Func<int, LinePosition> position, IReadOnlyDictionary<int, int>? commentColumns = null)
    {
        _position = position;
        _commentColumns = commentColumns;
    }

    /// <summary>The map of a node in a file's own tree.</summary>
    /// <param name="tree">The tree.</param>
    /// <returns>The map.</returns>
    public static DeclarationMap Of(SyntaxTree tree) =>
        new(p => tree.GetLineSpan(new TextSpan(p, 0)).StartLinePosition);

    /// <summary>The file position of a syntax position.</summary>
    /// <param name="position">A position in the declaration's syntax.</param>
    /// <returns>The 0-based line and column.</returns>
    public LinePosition Position(int position) => _position(position);

    /// <summary>The column of the <c>//</c> a line lost (§11); null when it lost none.</summary>
    /// <param name="line">A 0-based file line.</param>
    /// <returns>The 0-based column, or null.</returns>
    public int? CommentColumn(int line) =>
        _commentColumns is not null && _commentColumns.TryGetValue(line, out int column) ? column : null;
}
