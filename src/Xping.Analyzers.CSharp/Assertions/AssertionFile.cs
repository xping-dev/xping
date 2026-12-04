// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace Xping.Analyzers.CSharp.Assertions;

/// <summary>
/// What assertion extraction needs from one tree of one file (Spec 013 §4.4, §12.1): its
/// <c>using</c> directives, and the methods and types declared in it, so a helper is looked up in
/// the tree its test is read from (§3).
/// </summary>
internal sealed class AssertionFile
{
    private readonly Dictionary<int, TypeDeclarationSyntax> _typeAt = [];
    private readonly Dictionary<int, ClassModel> _classAt = [];
    private readonly ClassResolver _resolver;
    private readonly Dictionary<string, List<TypeDeclarationSyntax>> _typesByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<MethodDeclarationSyntax>> _methodsByName = new(StringComparer.Ordinal);
    private readonly Dictionary<string, List<MethodDeclarationSyntax>> _extensionsByName = new(StringComparer.Ordinal);
    private readonly HashSet<string> _declaredNames = new(StringComparer.Ordinal);

    /// <summary>Reads the tree.</summary>
    /// <param name="tree">The tree.</param>
    /// <param name="classes">The file's class models (Spec 012 §7.1).</param>
    /// <param name="resolver">The resolver over those models, for same-file bases.</param>
    public AssertionFile(SyntaxTree tree, IEnumerable<ClassModel> classes, ClassResolver resolver)
    {
        ArgumentNullException.ThrowIfNull(tree);
        ArgumentNullException.ThrowIfNull(classes);
        ArgumentNullException.ThrowIfNull(resolver);

        Tree = tree;
        _resolver = resolver;
        foreach (ClassModel model in classes)
            _classAt.TryAdd(model.Position, model);

        Dictionary<string, string> aliases = new(StringComparer.Ordinal);
        List<StaticImport> imports = [];
        List<string> namespaces = [];
        SyntaxNode root = tree.GetRoot();
        foreach (SyntaxNode node in root.DescendantNodes(n => n is not BlockSyntax))
        {
            switch (node)
            {
                case UsingDirectiveSyntax { NamespaceOrType: { } target } directive when TypeName.From(target) is { } name:
                    if (directive.Alias is { } alias)
                        aliases[alias.Name.Identifier.ValueText] = name.Segments[^1];
                    else if (directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                        imports.Add(new StaticImport(name.Key, name.Segments[^1]));
                    else
                        namespaces.Add(name.Key);
                    break;
                case TypeDeclarationSyntax type:
                    _typeAt[type.Identifier.SpanStart] = type;
                    Add(_typesByName, type.Identifier.ValueText, type);
                    break;
                case MethodDeclarationSyntax method:
                    _declaredNames.Add(method.Identifier.ValueText);
                    Add(_methodsByName, method.Identifier.ValueText, method);
                    if (IsExtension(method))
                        Add(_extensionsByName, method.Identifier.ValueText, method);
                    break;
            }
        }

        foreach (LocalFunctionStatementSyntax function in root.DescendantNodes().OfType<LocalFunctionStatementSyntax>())
            _declaredNames.Add(function.Identifier.ValueText);

        Aliases = aliases;
        StaticImports = [.. imports.Distinct()];
        UsingNamespaces = namespaces;
    }

    /// <summary>The tree.</summary>
    public SyntaxTree Tree { get; }

    /// <summary>Alias name to its target's type name (§4.4: <c>XAssert</c> → <c>Assert</c>).</summary>
    public IReadOnlyDictionary<string, string> Aliases { get; }

    /// <summary>The <c>using static</c> directives in this file.</summary>
    public IReadOnlyList<StaticImport> StaticImports { get; }

    /// <summary>The namespaces of the plain <c>using</c> directives in this file, global ones included.</summary>
    public IReadOnlyList<string> UsingNamespaces { get; }

    /// <summary>Whether a method or local function with this name is declared anywhere in the file.</summary>
    /// <param name="name">The name.</param>
    /// <returns>True when it is.</returns>
    public bool Declares(string name) => _declaredNames.Contains(name);

    /// <summary>Every method with this name declared in the file.</summary>
    /// <param name="name">The name.</param>
    /// <returns>The methods.</returns>
    public IReadOnlyList<MethodDeclarationSyntax> MethodsNamed(string name) => _methodsByName.GetValueOrDefault(name) ?? [];

    /// <summary>Whether the file has a <c>using</c> of the namespace or one of its sub-namespaces (§4.2).</summary>
    /// <param name="ns">The namespace.</param>
    /// <returns>True when it has.</returns>
    public bool Uses(string ns) => UsingNamespaces.Any(u =>
        string.Equals(u, ns, StringComparison.Ordinal) || u.StartsWith(ns + ".", StringComparison.Ordinal));

    /// <summary>
    /// The same-file methods a call may bind to (§12.1), before the argument count filter: methods
    /// of the caller's class, its enclosing classes and their same-file bases for <c>M(…)</c>,
    /// <c>this.M(…)</c> and <c>base.M(…)</c>; of a class declared here for <c>T.M(…)</c>; extension
    /// methods declared here for <c>x.M(…)</c>.
    /// </summary>
    /// <param name="call">The call.</param>
    /// <param name="name">The invoked name.</param>
    /// <returns>The candidates, and whether the receiver is an extension method's first argument.</returns>
    public (IReadOnlyList<MethodDeclarationSyntax> Candidates, bool Extension) Candidates(InvocationExpressionSyntax call, string name)
    {
        ArgumentNullException.ThrowIfNull(call);
        ArgumentNullException.ThrowIfNull(name);

        switch (call.Expression)
        {
            case SimpleNameSyntax:
            case MemberAccessExpressionSyntax { Expression: ThisExpressionSyntax or BaseExpressionSyntax }:
                return (Own(call, name), false);
            case MemberAccessExpressionSyntax { RawKind: (int)SyntaxKind.SimpleMemberAccessExpression } access:
                {
                    if (access.Expression is IdentifierNameSyntax or MemberAccessExpressionSyntax
                        && SyntaxText.TypeNameOf(access.Expression) is { } typeName
                        && _typesByName.TryGetValue(typeName, out List<TypeDeclarationSyntax>? types))
                    {
                        List<MethodDeclarationSyntax> statics = [.. types.SelectMany(t => Declared(t, name))];
                        if (statics.Count > 0)
                            return (statics, false);
                    }

                    return (_extensionsByName.GetValueOrDefault(name) ?? [], true);
                }

            default:
                return ([], false);
        }
    }

    /// <summary>
    /// The same-file members a simple name at <paramref name="at"/> may bind to (Spec 014 §5.2),
    /// nearest first: those of the first enclosing class, with its partial parts and same-file
    /// bases, that declares any member of that name. Fields are given as their declarators.
    /// </summary>
    /// <param name="at">Where the name is written.</param>
    /// <param name="name">The name.</param>
    /// <returns>The candidates of the nearest step; empty when none.</returns>
    public IReadOnlyList<SyntaxNode> MembersInScope(SyntaxNode at, string name)
    {
        ArgumentNullException.ThrowIfNull(at);
        ArgumentNullException.ThrowIfNull(name);

        HashSet<TypeDeclarationSyntax> seen = [];
        foreach (TypeDeclarationSyntax type in at.Ancestors().OfType<TypeDeclarationSyntax>())
        {
            List<SyntaxNode> found = [];
            foreach (TypeDeclarationSyntax part in PartsWithBases(type))
            {
                if (seen.Add(part))
                    found.AddRange(MembersOf(part, name));
            }

            if (found.Count > 0)
                return found;
        }

        return [];
    }

    /// <summary>The members of that name of every type with type name <paramref name="typeName"/> declared in this tree (Spec 014 §5.2's <c>T.N</c>).</summary>
    /// <param name="typeName">The type name.</param>
    /// <param name="name">The member name.</param>
    /// <returns>The candidates; empty when none.</returns>
    public IReadOnlyList<SyntaxNode> MembersOfType(string typeName, string name)
    {
        ArgumentNullException.ThrowIfNull(typeName);
        ArgumentNullException.ThrowIfNull(name);
        return _typesByName.TryGetValue(typeName, out List<TypeDeclarationSyntax>? types)
            ? [.. types.SelectMany(t => MembersOf(t, name))]
            : [];
    }

    /// <summary>Whether a type with this type name is declared in this tree.</summary>
    /// <param name="typeName">The type name.</param>
    /// <returns>True when one is.</returns>
    public bool DeclaresType(string typeName) => _typesByName.ContainsKey(typeName);

    private IEnumerable<TypeDeclarationSyntax> PartsWithBases(TypeDeclarationSyntax type) =>
        _classAt.TryGetValue(type.Identifier.SpanStart, out ClassModel? model)
            ? _resolver.PartsWithBases(model).Select(p => _typeAt.GetValueOrDefault(p.Position)).OfType<TypeDeclarationSyntax>()
            : [type];

    private static IEnumerable<SyntaxNode> MembersOf(TypeDeclarationSyntax type, string name)
    {
        foreach (MemberDeclarationSyntax member in type.Members)
        {
            switch (member)
            {
                case BaseFieldDeclarationSyntax field:
                    foreach (VariableDeclaratorSyntax declarator in field.Declaration.Variables)
                    {
                        if (declarator.Identifier.ValueText == name)
                            yield return declarator;
                    }

                    break;
                case PropertyDeclarationSyntax property when property.Identifier.ValueText == name:
                case MethodDeclarationSyntax method when method.Identifier.ValueText == name:
                case EventDeclarationSyntax @event when @event.Identifier.ValueText == name:
                case BaseTypeDeclarationSyntax nested when nested.Identifier.ValueText == name:
                case DelegateDeclarationSyntax @delegate when @delegate.Identifier.ValueText == name:
                    yield return member;
                    break;
            }
        }
    }

    private List<MethodDeclarationSyntax> Own(SyntaxNode call, string name)
    {
        List<MethodDeclarationSyntax> found = [];
        HashSet<TypeDeclarationSyntax> seen = [];
        foreach (TypeDeclarationSyntax type in call.Ancestors().OfType<TypeDeclarationSyntax>())
        {
            IEnumerable<TypeDeclarationSyntax> parts = _classAt.TryGetValue(type.Identifier.SpanStart, out ClassModel? model)
                ? _resolver.PartsWithBases(model).Select(p => _typeAt.GetValueOrDefault(p.Position)).OfType<TypeDeclarationSyntax>()
                : [type];
            foreach (TypeDeclarationSyntax part in parts)
            {
                if (seen.Add(part))
                    found.AddRange(Declared(part, name));
            }
        }

        return found;
    }

    private static IEnumerable<MethodDeclarationSyntax> Declared(TypeDeclarationSyntax type, string name) =>
        type.Members.OfType<MethodDeclarationSyntax>().Where(m => string.Equals(m.Identifier.ValueText, name, StringComparison.Ordinal));

    private static bool IsExtension(MethodDeclarationSyntax method) =>
        method.ParameterList.Parameters.FirstOrDefault()?.Modifiers.Any(SyntaxKind.ThisKeyword) == true
        && method.Parent is ClassDeclarationSyntax owner
        && owner.Modifiers.Any(SyntaxKind.StaticKeyword);

    private static void Add<T>(Dictionary<string, List<T>> map, string key, T value)
    {
        if (!map.TryGetValue(key, out List<T>? list))
            map[key] = list = [];
        list.Add(value);
    }
}

/// <summary>A <c>using static</c> directive.</summary>
/// <param name="Key">The imported type as written, dotted.</param>
/// <param name="TypeName">Its type name (§2): the last segment.</param>
internal sealed record StaticImport(string Key, string TypeName);
