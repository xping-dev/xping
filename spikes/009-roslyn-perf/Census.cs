// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Spikes.RoslynPerf;

/// <summary>The repo's global usings, read from <c>.cs</c> files only (csproj <c>&lt;Using&gt;</c> items are not C#).</summary>
/// <param name="Namespaces">Namespaces imported with <c>global using</c>.</param>
/// <param name="Statics">Types imported with <c>global using static</c>.</param>
internal sealed record GlobalUsings(HashSet<string> Namespaces, HashSet<string> Statics);

/// <summary>Where a library's namespace comes from, for one test (C2). Worse is larger.</summary>
internal enum Visibility
{
    File,
    Alias,
    Global,
    Invisible,
}

/// <summary>What the census found in one test file.</summary>
internal sealed class FileCensus
{
    public required string Path { get; init; }
    public int TestMethods { get; set; }
    public int DataRows { get; set; }
    public int Fingerprinted { get; set; }
    public Dictionary<string, int> Frameworks { get; } = new(StringComparer.Ordinal);

    /// <summary>Attributes on methods that aren't tests: shows a test attribute the table misses.</summary>
    public Dictionary<string, int> OtherMethodAttributes { get; } = new(StringComparer.Ordinal);
    public HashSet<string> Libraries { get; } = new(StringComparer.Ordinal);

    // C1
    public int C1Resolvable { get; set; }
    public int C1Unresolved { get; set; }

    // C2, per test: the worst visibility among the libraries it uses.
    public int C2Alias { get; set; }
    public int C2Global { get; set; }
    public int C2Invisible { get; set; }
    public Dictionary<string, int> C2InvisibleByLibrary { get; } = new(StringComparer.Ordinal);

    // C4
    public int TimeoutSites { get; set; }
    public int TimeoutLiteral { get; set; }
    public int TimeoutSameFile { get; set; }
    public int TimeoutUnresolved { get; set; }
    public int C4Methods { get; set; }

    // C6 and §8
    public bool HasIf { get; set; }
    public int UnionMethods { get; set; }
    public Dictionary<ConditionKind, int> InactiveP1 { get; } = [];
    public Dictionary<ConditionKind, int> LostP4 { get; } = [];
    public int UnderOtherSymbol { get; set; }
    public bool AllSymbolsTreeFails { get; set; }
    public int Errors { get; set; }
    public double P1Ms { get; set; }
    public double P4ExtraMs { get; set; }
}

/// <summary>Spec 009 §7: C1, C2, C4 and C6 for one test file.</summary>
internal static class Census
{
    private static readonly Dictionary<string, string[]> LibraryNamespaces = new(StringComparer.Ordinal)
    {
        ["xunit"] = ["Xunit"],
        ["nunit"] = ["NUnit.Framework"],
        ["mstest"] = ["Microsoft.VisualStudio.TestTools.UnitTesting"],
        ["fluentassertions"] = ["FluentAssertions", "AwesomeAssertions"],
        ["shouldly"] = ["Shouldly"],
        ["moq"] = ["Moq"],
        ["nsubstitute"] = ["NSubstitute"],
    };

    public static FileCensus Run(string path, string text, GlobalUsings globals)
    {
        FileCensus result = new() { Path = path };

        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        SyntaxTree none = Walkers.Parse(text);
        List<TestMethod> tests = Walkers.FindTests(none);
        result.P1Ms = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;
        result.Errors = none.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error);

        List<TestMethod> union = [.. tests];
        result.HasIf = Preprocessor.HasConditionals(none);
        if (result.HasIf)
            Conditionals(result, none, text, tests, union);
        result.UnionMethods = union.Count;

        CompilationUnitSyntax root = (CompilationUnitSyntax)none.GetRoot();
        HashSet<int> testPositions = [.. tests.Select(t => t.Position)];
        foreach (MethodDeclarationSyntax m in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax or TypeDeclarationSyntax).OfType<MethodDeclarationSyntax>())
        {
            if (testPositions.Contains(m.Identifier.SpanStart))
                continue;
            foreach (AttributeSyntax a in m.AttributeLists.SelectMany(l => l.Attributes))
            {
                string name = Names.AttributeName(a.Name.ToString());
                result.OtherMethodAttributes[name] = result.OtherMethodAttributes.GetValueOrDefault(name) + 1;
            }
        }

        FileScope scope = FileScope.Of(root, globals);
        foreach (TestMethod test in tests)
        {
            result.TestMethods++;
            result.DataRows += test.DataRows;
            if (test.Fingerprint is not null)
                result.Fingerprinted++;
            result.Frameworks[test.Framework] = result.Frameworks.GetValueOrDefault(test.Framework) + 1;
            Method(result, test, scope);
        }

        return result;
    }

    private static void Conditionals(FileCensus result, SyntaxTree none, string text, List<TestMethod> tests, List<TestMethod> union)
    {
        HashSet<string> named = Preprocessor.NamedSymbols(none);
        long t0 = System.Diagnostics.Stopwatch.GetTimestamp();
        SyntaxTree all = Walkers.Parse(text, Walkers.Options(named));
        List<TestMethod> allTests = Walkers.FindTests(all);
        result.P4ExtraMs = System.Diagnostics.Stopwatch.GetElapsedTime(t0).TotalMilliseconds;

        result.AllSymbolsTreeFails = result.Errors == 0 && all.GetDiagnostics().Any(d => d.Severity == DiagnosticSeverity.Error);

        List<Region> regions = Preprocessor.Regions(none);
        HashSet<int> seen = [.. tests.Select(t => t.Position)];
        foreach (TestMethod t in allTests.Where(t => seen.Add(t.Position)))
        {
            union.Add(t);
            ConditionKind kind = Preprocessor.Kind(Preprocessor.SymbolsAt(regions, t.Position));
            result.InactiveP1[kind] = result.InactiveP1.GetValueOrDefault(kind) + 1;
        }

        foreach (int position in Preprocessor.LostTestPositions(none, all))
        {
            ConditionKind kind = Preprocessor.Kind(Preprocessor.SymbolsAt(regions, position));
            result.LostP4[kind] = result.LostP4.GetValueOrDefault(kind) + 1;
        }

        result.UnderOtherSymbol = union.Count(t => Preprocessor.Kind(Preprocessor.SymbolsAt(regions, t.Position)) == ConditionKind.Other);
    }

    private static void Method(FileCensus result, TestMethod test, FileScope scope)
    {
        bool c1Resolvable = false;
        bool c1Unresolved = false;
        Visibility worst = Visibility.File;
        string? worstLibrary = null;
        bool c4 = false;

        void Uses(string library)
        {
            result.Libraries.Add(library);
            Visibility v = scope.VisibilityOf(LibraryNamespaces[library]);
            if (v > worst)
            {
                worst = v;
                worstLibrary = library;
            }
        }

        foreach (SyntaxNode node in test.Node.DescendantNodes())
        {
            switch (node)
            {
                case InvocationExpressionSyntax invocation:
                    {
                        string? name = Walkers.InvokedName(invocation.Expression);
                        if (name is null)
                            break;

                        // C1: a bare assertion name. Resolvable when a using static is visible, unless the file declares a method of that name.
                        if (invocation.Expression is SimpleNameSyntax && Names.Assertions.Contains(name) && !scope.DeclaredMethods.Contains(name))
                        {
                            if (scope.HasAssertionUsingStatic)
                                c1Resolvable = true;
                            else
                                c1Unresolved = true;
                        }

                        if (Library(invocation, name, test.Framework) is { } library)
                            Uses(library);

                        if (Timeout(invocation, name) is { } value)
                            c4 |= Classify(result, value, scope);
                        break;
                    }

                case ObjectCreationExpressionSyntax creation when Walkers.SimpleName(creation.Type) == "Mock":
                    Uses("moq");
                    break;

                case AttributeArgumentSyntax { NameEquals.Name.Identifier.ValueText: "Timeout" } named:
                    c4 |= Classify(result, named.Expression, scope);
                    break;

                case AttributeSyntax attribute when Names.AttributeName(attribute.Name.ToString()) is "Timeout" or "CancelAfter" or "MaxTime"
                    && attribute.ArgumentList?.Arguments.FirstOrDefault() is { NameEquals: null } first:
                    c4 |= Classify(result, first.Expression, scope);
                    break;
            }
        }

        if (c1Resolvable)
            result.C1Resolvable++;
        if (c1Unresolved)
            result.C1Unresolved++;
        switch (worst)
        {
            case Visibility.Alias:
                result.C2Alias++;
                break;
            case Visibility.Global:
                result.C2Global++;
                break;
            case Visibility.Invisible:
                result.C2Invisible++;
                result.C2InvisibleByLibrary[worstLibrary!] = result.C2InvisibleByLibrary.GetValueOrDefault(worstLibrary!) + 1;
                break;
        }

        if (c4)
            result.C4Methods++;
    }

    /// <summary>Which library a call belongs to, by syntax alone.</summary>
    private static string? Library(InvocationExpressionSyntax invocation, string name, string framework)
    {
        string? receiver = invocation.Expression is MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax r } ? r.Identifier.ValueText : null;
        return receiver switch
        {
            "Assert" => framework,
            "ClassicAssert" or "Is" or "Has" or "Does" or "Throws" when framework == "nunit" => "nunit",
            "StringAssert" or "CollectionAssert" => framework,
            "Mock" or "It" => "moq",
            "Substitute" or "Arg" => "nsubstitute",
            _ => name switch
            {
                "Should" when invocation.ArgumentList.Arguments.Count == 0 && invocation.Expression is MemberAccessExpressionSyntax => "fluentassertions",
                "Received" or "DidNotReceive" or "ReceivedWithAnyArgs" or "DidNotReceiveWithAnyArgs" => "nsubstitute",
                _ when name.StartsWith("Should", StringComparison.Ordinal) && name.Length > 6 && invocation.Expression is MemberAccessExpressionSyntax => "shouldly",
                _ => null,
            },
        };
    }

    /// <summary>The timeout value of a call that takes one, or null when the call isn't a timeout site.</summary>
    private static ExpressionSyntax? Timeout(InvocationExpressionSyntax invocation, string name)
    {
        if (name is not ("WaitAsync" or "TimeoutAfter" or "DefaultTimeout" or "OrTimeout" or "CancelAfter" or "Wait" or "WaitOne"))
            return null;

        SeparatedSyntaxList<ArgumentSyntax> args = invocation.ArgumentList.Arguments;
        if (args.Count == 0)
        {
            // .DefaultTimeout() and .OrTimeout() use a value defined elsewhere; Wait() has no timeout.
            return name is "DefaultTimeout" or "OrTimeout" ? invocation : null;
        }

        ExpressionSyntax first = args[0].Expression;
        string written = first.ToString();
        bool token = written.Contains("token", StringComparison.OrdinalIgnoreCase) || written is "ct" or "cts.Token" || first is DefaultExpressionSyntax;
        return token ? null : first;
    }

    /// <summary>Counts one timeout site; true when its value is unresolved.</summary>
    private static bool Classify(FileCensus result, ExpressionSyntax value, FileScope scope)
    {
        result.TimeoutSites++;
        switch (Resolve(value, scope))
        {
            case 0:
                result.TimeoutLiteral++;
                return false;
            case 1:
                result.TimeoutSameFile++;
                return false;
            default:
                result.TimeoutUnresolved++;
                return true;
        }
    }

    /// <summary>0 literal, 1 same-file constant, 2 unresolved.</summary>
    private static int Resolve(ExpressionSyntax value, FileScope scope, int depth = 0)
    {
        if (depth > 8)
            return 2;

        switch (value)
        {
            case LiteralExpressionSyntax:
                return 0;
            case PrefixUnaryExpressionSyntax { Operand: LiteralExpressionSyntax }:
                return 0;
            case ParenthesizedExpressionSyntax p:
                return Resolve(p.Expression, scope, depth + 1);
            case CastExpressionSyntax c:
                return Resolve(c.Expression, scope, depth + 1);
            case BinaryExpressionSyntax b:
                return Math.Max(Resolve(b.Left, scope, depth + 1), Resolve(b.Right, scope, depth + 1));
            case MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "Timeout" or "TimeSpan" or "int" }, Name.Identifier.ValueText: "Infinite" or "InfiniteTimeSpan" or "MaxValue" or "Zero" }:
                return 0;
            case InvocationExpressionSyntax { Expression: MemberAccessExpressionSyntax { Expression: IdentifierNameSyntax { Identifier.ValueText: "TimeSpan" } } } call when call.ArgumentList.Arguments.Count > 0:
                return call.ArgumentList.Arguments.Max(a => Resolve(a.Expression, scope, depth + 1));
            case ObjectCreationExpressionSyntax { ArgumentList: { Arguments.Count: > 0 } args } creation when Walkers.SimpleName(creation.Type) == "TimeSpan":
                return args.Arguments.Max(a => Resolve(a.Expression, scope, depth + 1));
            case IdentifierNameSyntax id when scope.Constants.TryGetValue(id.Identifier.ValueText, out ExpressionSyntax? init):
                return init is null || Resolve(init, scope, depth + 1) < 2 ? 1 : 2;
            case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or IdentifierNameSyntax, Name: IdentifierNameSyntax n } when scope.Constants.ContainsKey(n.Identifier.ValueText):
                return Resolve(n, scope, depth + 1);
            default:
                return 2;
        }
    }
}

/// <summary>What one file can see: its usings, the repo's global usings, its methods and constants.</summary>
internal sealed class FileScope
{
    private readonly HashSet<string> _usings = new(StringComparer.Ordinal);
    private readonly HashSet<string> _aliasTargets = new(StringComparer.Ordinal);
    private readonly List<string> _namespaces = [];
    private GlobalUsings _globals = new([], []);

    public HashSet<string> DeclaredMethods { get; } = new(StringComparer.Ordinal);

    /// <summary>Const fields and locals, and static readonly fields, with their initializers (null when there is none).</summary>
    public Dictionary<string, ExpressionSyntax?> Constants { get; } = new(StringComparer.Ordinal);

    public bool HasAssertionUsingStatic { get; private set; }

    public static FileScope Of(CompilationUnitSyntax root, GlobalUsings globals)
    {
        FileScope scope = new() { _globals = globals };
        foreach (UsingDirectiveSyntax u in root.DescendantNodes(n => n is CompilationUnitSyntax or BaseNamespaceDeclarationSyntax).OfType<UsingDirectiveSyntax>())
        {
            string target = u.NamespaceOrType.ToString();
            if (u.Alias is not null)
                scope._aliasTargets.Add(target);
            else if (!u.StaticKeyword.IsKind(SyntaxKind.None))
                scope.HasAssertionUsingStatic |= IsAssertionType(target);
            else
                scope._usings.Add(target);
        }

        scope.HasAssertionUsingStatic |= globals.Statics.Any(IsAssertionType);

        foreach (SyntaxNode node in root.DescendantNodes())
        {
            switch (node)
            {
                case BaseNamespaceDeclarationSyntax ns:
                    scope._namespaces.Add(ns.Name.ToString());
                    break;
                case MethodDeclarationSyntax m:
                    scope.DeclaredMethods.Add(m.Identifier.ValueText);
                    break;
                case LocalFunctionStatementSyntax f:
                    scope.DeclaredMethods.Add(f.Identifier.ValueText);
                    break;
                case FieldDeclarationSyntax field when field.Modifiers.Any(SyntaxKind.ConstKeyword)
                    || (field.Modifiers.Any(SyntaxKind.StaticKeyword) && field.Modifiers.Any(SyntaxKind.ReadOnlyKeyword)):
                    foreach (VariableDeclaratorSyntax v in field.Declaration.Variables)
                        scope.Constants[v.Identifier.ValueText] = v.Initializer?.Value;
                    break;
                case LocalDeclarationStatementSyntax local when local.IsConst:
                    foreach (VariableDeclaratorSyntax v in local.Declaration.Variables)
                        scope.Constants[v.Identifier.ValueText] = v.Initializer?.Value;
                    break;
            }
        }

        return scope;
    }

    public Visibility VisibilityOf(string[] namespaces)
    {
        bool Under(string ns, string candidate) =>
            candidate == ns || candidate.StartsWith(ns + ".", StringComparison.Ordinal);

        if (namespaces.Any(ns => _usings.Contains(ns) || _namespaces.Any(n => Under(ns, n))))
            return Visibility.File;
        if (namespaces.Any(ns => _aliasTargets.Any(t => Under(ns, t))))
            return Visibility.Alias;
        if (namespaces.Any(_globals.Namespaces.Contains))
            return Visibility.Global;
        return Visibility.Invisible;
    }

    private static bool IsAssertionType(string type)
    {
        string simple = type[(type.LastIndexOf('.') + 1)..];
        return simple.EndsWith("Assert", StringComparison.Ordinal) || simple is "Is" or "Has" or "Does" or "Throws" or "AssertionExtensions" or "ShouldBeTestExtensions";
    }
}
