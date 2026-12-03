// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Analyzers.CSharp;

/// <summary>
/// Inheritance by syntax (Spec 012 §7): resolves base names to class models in C#'s lookup order,
/// approximated, and lists the concrete classes each test runs on. When a base can't be resolved
/// for sure it is not followed: a missing entry costs a key, a wrong one mixes histories.
/// </summary>
/// <remarks>
/// TODO(spec): Spec 012 phase 3 — step 4 (<c>global using</c> namespaces across the scanned files)
/// and the identity scan that feeds every test file's classes in at once.
/// </remarks>
internal sealed class ClassResolver
{
    private readonly Dictionary<string, List<ClassNode>> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<ClassModel, ClassNode> _nodeOf = [];
    private readonly List<ClassNode> _nodes = [];
    private readonly Dictionary<ClassNode, ClassNode?> _bases = [];

    /// <summary>Builds the resolver over a set of class models.</summary>
    /// <param name="classes">The class models, in a deterministic order.</param>
    public ClassResolver(IEnumerable<ClassModel> classes)
    {
        ArgumentNullException.ThrowIfNull(classes);

        // Partial parts with the same full name are one class; two non-partial declarations are
        // two classes (two test projects can have both, §7.1).
        Dictionary<string, ClassNode> partials = new(StringComparer.Ordinal);
        foreach (ClassModel model in classes)
        {
            ClassNode node;
            if (model.IsPartial && !model.IsBlocker && partials.TryGetValue(model.Key, out ClassNode? existing))
            {
                node = existing;
            }
            else
            {
                node = new ClassNode(model.Key, model.FullName, model.IsBlocker);
                _nodes.Add(node);
                if (!_byKey.TryGetValue(model.Key, out List<ClassNode>? list))
                    _byKey[model.Key] = list = [];
                list.Add(node);
                if (model.IsPartial && !model.IsBlocker)
                    partials[model.Key] = node;
            }

            node.Parts.Add(model);
            _nodeOf[model] = node;
        }
    }

    /// <summary>
    /// The concrete classes a test runs on (§7.2): its declaring class and every class derived from
    /// it, when concrete for the test's framework and not hiding the method.
    /// </summary>
    /// <param name="test">A test from one of the files whose classes this resolver holds.</param>
    /// <returns>The classes' full names, ordinal.</returns>
    public IReadOnlyList<string> RunsOn(DiscoveredTest test)
    {
        ArgumentNullException.ThrowIfNull(test);

        ClassNode declaring = _nodeOf[test.DeclaringClass];
        Framework framework = TestAttributes.Frameworks.First(f => string.Equals(f.Name, test.Framework, StringComparison.Ordinal));

        SortedSet<string> classes = new(StringComparer.Ordinal);
        foreach (ClassNode node in _nodes.Where(n => IsConcrete(n, framework)))
        {
            if (Inherits(node, declaring, test.MethodName))
                classes.Add(node.FullName);
        }

        return [.. classes];
    }

    private static bool IsConcrete(ClassNode node, Framework framework) =>
        !node.IsBlocker
        && !node.Parts.Any(p => p.IsAbstract)
        && (!framework.ClassMarkerRequired || node.Parts.Any(p => p.Attributes.Overlaps(framework.ClassMarkers)));

    // Walks up from the class; a class on the way that declares a method of the same name hides
    // the inherited test from itself and everything below it (§7.2).
    private bool Inherits(ClassNode node, ClassNode declaring, string method)
    {
        HashSet<ClassNode> seen = [];
        for (ClassNode? current = node; current is not null && seen.Add(current); current = BaseOf(current))
        {
            if (current == declaring)
                return true;
            if (current.Parts.Any(p => p.MethodNames.Contains(method)))
                return false;
        }

        return false;
    }

    private ClassNode? BaseOf(ClassNode node)
    {
        if (_bases.TryGetValue(node, out ClassNode? cached))
            return cached;

        // A partial class's base list may be on any part, and a part may list only interfaces, so
        // each part's first entry is tried in turn, with that part as the scope, until one finds
        // classes (§7.1, §7.3).
        ClassNode? resolved = null;
        foreach (ClassModel part in node.Parts.Where(p => p.Base is not null))
        {
            if (Resolve(part, part.Base!, out resolved))
                break;
        }

        _bases[node] = resolved;
        return resolved;
    }

    // §7.3: the first step with candidates decides; exactly one non-blocker is the base. False
    // when no step finds a class, so the name is not a scanned class (an interface, a package).
    private bool Resolve(ClassModel scope, TypeName name, out ClassNode? resolved)
    {
        resolved = null;
        foreach ((IReadOnlyList<ClassNode> candidates, bool decisive) in Steps(scope, name))
        {
            if (candidates.Count == 0)
            {
                // A matching alias binds the name even when its target isn't scanned; C# looks
                // no further, so neither does this.
                if (decisive)
                    return false;
                continue;
            }

            resolved = candidates is [{ IsBlocker: false } only] ? only : null;
            return true;
        }

        return false;
    }

    private IEnumerable<(IReadOnlyList<ClassNode> Candidates, bool Decisive)> Steps(ClassModel scope, TypeName name)
    {
        string key = name.Key;
        if (name.Global)
        {
            yield return (Find(key), false);
            yield break;
        }

        // 1. A type nested in the containing types, innermost first.
        for (int i = scope.ContainingTypeKeys.Count - 1; i >= 0; i--)
            yield return (Find(scope.ContainingTypeKeys[i] + "." + key), false);

        // 2. Each enclosing namespace, innermost first; a dotted declaration is nested ones with
        //    its usings on the innermost.
        for (int i = scope.Namespaces.Count - 1; i >= 0; i--)
        {
            NamespaceScope ns = scope.Namespaces[i];
            yield return (Find(string.Join('.', ns.Segments) + "." + key), false);
            yield return Alias(ns.Usings, name);
            yield return (Using(ns.Usings, key), false);
            for (int length = ns.Segments.Count - 1; length > ns.ParentLength; length--)
                yield return (Find(string.Join('.', ns.Segments.Take(length)) + "." + key), false);
        }

        // 3. The global namespace, then the file's aliases, then its using namespaces.
        yield return (Find(key), false);
        yield return Alias(scope.FileUsings, name);
        yield return (Using(scope.FileUsings, key), false);
    }

    // Decisive when an alias matches the first segment, whether or not its target is scanned.
    private (IReadOnlyList<ClassNode> Candidates, bool Decisive) Alias(UsingScope usings, TypeName name) =>
        usings.Aliases.TryGetValue(name.Segments[0], out TypeName? target)
            ? (Find(string.Join('.', [.. target.Segments, .. name.Segments.Skip(1)])), true)
            : ([], false);

    private IReadOnlyList<ClassNode> Using(UsingScope usings, string key) =>
        [.. usings.Namespaces.SelectMany(u => Find(u + "." + key)).Distinct()];

    private List<ClassNode> Find(string key) =>
        _byKey.TryGetValue(key, out List<ClassNode>? nodes) ? nodes : [];

    private sealed class ClassNode(string key, string fullName, bool isBlocker)
    {
        public string Key { get; } = key;

        public string FullName { get; } = fullName;

        public bool IsBlocker { get; } = isBlocker;

        public List<ClassModel> Parts { get; } = [];
    }
}
