// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// The <c>#if</c> … <c>#endif</c> regions of a file, nested ones included: code in one may compile in
/// one target only (Spec 042 §6.2, §7.2).
/// </summary>
internal sealed class ConditionalRegions
{
    private readonly List<(int Start, int End)> _regions;

    private ConditionalRegions(List<(int Start, int End)> regions) => _regions = regions;

    /// <summary>The regions of a tree; its directives are the same in either P4 tree.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="cancellationToken">Cancels the walk.</param>
    /// <returns>The regions.</returns>
    public static ConditionalRegions Of(SyntaxTree tree, CancellationToken cancellationToken)
    {
        List<(int Start, int End)> regions = [];
        Stack<int> open = new();
        foreach (DirectiveTriviaSyntax directive in CSharpParser.Directives(tree, cancellationToken))
        {
            switch (directive)
            {
                case IfDirectiveTriviaSyntax:
                    open.Push(directive.SpanStart);
                    break;
                case EndIfDirectiveTriviaSyntax when open.Count > 0:
                    regions.Add((open.Pop(), directive.Span.End));
                    break;
            }
        }

        // An #if without its #endif runs to the end of the file.
        int end = tree.Length;
        while (open.Count > 0)
            regions.Add((open.Pop(), end));

        return new ConditionalRegions(regions);
    }

    /// <summary>Whether a position lies in some region.</summary>
    /// <param name="position">A position in the file.</param>
    /// <returns>True when it does.</returns>
    public bool Contains(int position) => _regions.Exists(r => position >= r.Start && position < r.End);
}
