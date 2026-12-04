// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// Lists the classes, structs, records and interfaces a C# production file declares (Spec 018 §5.2).
/// </summary>
public sealed class CSharpDeclaredTypeReader : IDeclaredTypeReader
{
    /// <inheritdoc/>
    public IReadOnlyList<string> Languages { get; } = ["csharp"];

    /// <inheritdoc/>
    public IReadOnlyList<string> Read(string text, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(text);
        cancellationToken.ThrowIfCancellationRequested();

        // Syntax errors don't stop the read: only names matter, not where they sit (§5.2).
        ParsedSource parsed = CSharpParser.Parse(text, cancellationToken);
        SortedSet<string> names = new(StringComparer.Ordinal);
        foreach (SyntaxTree tree in parsed.Trees)
        {
            foreach (TypeDeclarationSyntax type in tree.GetRoot(cancellationToken).DescendantNodes().OfType<TypeDeclarationSyntax>())
            {
                if (!IsClassLike(type))
                    continue;

                // The identifier carries no type parameters, so Repository<T> is already Repository.
                // A recovered declaration can have a missing identifier, which names nothing.
                string name = type.Identifier.ValueText;
                if (name.Length > 0)
                    names.Add(name);
            }
        }

        return [.. names];
    }

    // Enums and delegates aren't TypeDeclarationSyntax; this also keeps out any newer kind (such as
    // extension blocks) that isn't a class under test.
    private static bool IsClassLike(TypeDeclarationSyntax type) => type.Kind() is
        SyntaxKind.ClassDeclaration or
        SyntaxKind.StructDeclaration or
        SyntaxKind.RecordDeclaration or
        SyntaxKind.RecordStructDeclaration or
        SyntaxKind.InterfaceDeclaration;
}
