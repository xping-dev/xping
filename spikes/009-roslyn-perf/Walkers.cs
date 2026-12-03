// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Xping.Session.Identity;

namespace Xping.Spikes.RoslynPerf;

/// <summary>A test method found at L1.</summary>
/// <param name="Fqn">The Spec 002 name.</param>
/// <param name="Framework">xunit, nunit or mstest, from the test attribute.</param>
/// <param name="DataRows">Inline data rows on the method.</param>
/// <param name="Position">Start of the method's identifier token: the same method in two trees of one text.</param>
/// <param name="Fingerprint">The <c>[TestFingerprint]</c> literal, if any.</param>
/// <param name="Node">The declaration.</param>
/// <param name="BySuffix">Found only by the suffix rule (<c>[DatabaseTheory]</c>: a custom subclass of a test attribute).</param>
internal sealed record TestMethod(string Fqn, string Framework, int DataRows, int Position, string? Fingerprint, MethodDeclarationSyntax Node, bool BySuffix);

/// <summary>The work levels of Spec 009 §5.1.</summary>
internal static class Walkers
{
    /// <summary>L0's parse options: latest language, no doc comments, the given symbols.</summary>
    public static CSharpParseOptions Options(IEnumerable<string>? symbols = null) =>
        new(LanguageVersion.Latest, DocumentationMode.None, SourceCodeKind.Regular, symbols);

    public static readonly CSharpParseOptions NoSymbols = Options();

    /// <summary>L0: parse.</summary>
    public static SyntaxTree Parse(string text, CSharpParseOptions? options = null) =>
        CSharpSyntaxTree.ParseText(text, options ?? NoSymbols);

    /// <summary>L1: the test methods, with names and fingerprints. Never walks method bodies.</summary>
    public static List<TestMethod> FindTests(SyntaxTree tree)
    {
        List<TestMethod> tests = [];
        CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot();
        string? fileFramework = null;

        foreach (SyntaxNode node in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax))
        {
            if (node is not MethodDeclarationSyntax method || method.AttributeLists.Count == 0)
                continue;

            string? framework = null;
            string? testAttribute = null;
            string? suffix = null;
            int rows = 0;
            string? fingerprint = null;
            foreach (AttributeSyntax attribute in method.AttributeLists.SelectMany(l => l.Attributes))
            {
                string written = attribute.Name.ToString();
                string name = Names.AttributeName(written);
                if (framework is null && Names.TestAttributes.TryGetValue(name, out string? f))
                {
                    framework = f;
                    testAttribute = name;
                }
                else if (framework is null && suffix is null)
                {
                    suffix = Names.FrameworkBySuffix(name);
                }
                if (Names.DataRows.Contains(name))
                    rows++;
                if (FingerprintAttributes.IsMatch(written)
                    && attribute.ArgumentList?.Arguments.FirstOrDefault()?.Expression is LiteralExpressionSyntax literal)
                    fingerprint = literal.Token.ValueText;
            }

            bool bySuffix = framework is null && suffix is not null;
            framework ??= suffix;
            if (framework is null)
                continue;

            // NUnit has [Theory] too: the file's usings decide.
            if (testAttribute == "Theory")
            {
                fileFramework ??= root.Usings.Any(u => u.Name?.ToString() == "NUnit.Framework") ? "nunit" : "xunit";
                framework = fileFramework;
            }

            tests.Add(new TestMethod(Fqn(method), framework, rows, method.Identifier.SpanStart, fingerprint, method, bySuffix));
        }

        return tests;
    }

    /// <summary>The Spec 002 name, built by <see cref="TestNames.Build"/>.</summary>
    public static string Fqn(MethodDeclarationSyntax method)
    {
        List<string> namespaces = [];
        List<ContainingType> types = [];
        for (SyntaxNode? n = method.Parent; n is not null; n = n.Parent)
        {
            switch (n)
            {
                case TypeDeclarationSyntax type:
                    types.Add(new ContainingType(type.Identifier.ValueText, type.TypeParameterList?.Parameters.Count ?? 0));
                    break;
                case BaseNamespaceDeclarationSyntax ns:
                    namespaces.Add(ns.Name.ToString());
                    break;
            }
        }

        namespaces.Reverse();
        types.Reverse();
        return types.Count == 0 ? method.Identifier.ValueText : TestNames.Build(namespaces, types, method.Identifier.ValueText);
    }

    /// <summary>L2: every invocation, attribute and object creation in the test, matched by name; literal arguments collected.</summary>
    /// <returns>Matches plus literal arguments, so the work can't be optimized away.</returns>
    public static int WalkFacts(TestMethod test)
    {
        int found = 0;
        foreach (SyntaxNode node in test.Node.DescendantNodes())
        {
            string? name = node switch
            {
                InvocationExpressionSyntax invocation => InvokedName(invocation.Expression),
                AttributeSyntax attribute => Names.AttributeName(attribute.Name.ToString()),
                BaseObjectCreationExpressionSyntax creation => creation is ObjectCreationExpressionSyntax o ? SimpleName(o.Type) : null,
                _ => null,
            };
            if (name is null || !Names.L2.Contains(name))
                continue;

            found++;
            ArgumentListSyntax? args = node switch
            {
                InvocationExpressionSyntax i => i.ArgumentList,
                BaseObjectCreationExpressionSyntax c => c.ArgumentList,
                _ => null,
            };
            if (args is not null)
                found += args.Arguments.Count(a => a.Expression is LiteralExpressionSyntax);
            else if (node is AttributeSyntax { ArgumentList: { } attributeArgs })
                found += attributeArgs.Arguments.Count(a => a.Expression is LiteralExpressionSyntax);
        }

        return found;
    }

    /// <summary>Production file walk: the types it declares (Spec 018's class-under-test flag).</summary>
    public static List<string> DeclaredTypes(SyntaxTree tree) =>
        [.. tree.GetRoot()
            .DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax)
            .Select(n => n switch
            {
                BaseTypeDeclarationSyntax t => t.Identifier.ValueText,
                DelegateDeclarationSyntax d => d.Identifier.ValueText,
                _ => null,
            })
            .OfType<string>()];

    /// <summary>The last name of an invoked expression: <c>a.B.C&lt;T&gt;(…)</c> → <c>C</c>.</summary>
    public static string? InvokedName(ExpressionSyntax expression) => expression switch
    {
        MemberAccessExpressionSyntax m => m.Name.Identifier.ValueText,
        MemberBindingExpressionSyntax b => b.Name.Identifier.ValueText,
        SimpleNameSyntax s => s.Identifier.ValueText,
        _ => null,
    };

    public static string? SimpleName(TypeSyntax type) => type switch
    {
        QualifiedNameSyntax q => q.Right.Identifier.ValueText,
        AliasQualifiedNameSyntax a => a.Name.Identifier.ValueText,
        SimpleNameSyntax s => s.Identifier.ValueText,
        _ => null,
    };
}
