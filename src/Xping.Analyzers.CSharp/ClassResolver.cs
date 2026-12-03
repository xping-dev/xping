// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Analyzers.CSharp;

/// <summary>
/// Inheritance by syntax (Spec 012 §7): resolves base names to class models in C#'s lookup order,
/// approximated, and lists the concrete classes each test runs on. When a base can't be resolved
/// for sure it is not followed: a missing entry costs a key, a wrong one mixes histories.
/// </summary>
internal sealed class ClassResolver
{
    private readonly Dictionary<string, List<ClassNode>> _byKey = new(StringComparer.Ordinal);
    private readonly Dictionary<ClassModel, ClassNode> _nodeOf = [];
    private readonly List<ClassNode> _nodes = [];
    private readonly Dictionary<ClassNode, ClassNode?> _bases = [];

    // Every class that could run a test, under each class on its base chain (itself included):
    // built once, so a test looks only at the classes that derive from its own.
    private Dictionary<ClassNode, List<ClassNode>>? _descendants;

    // Every namespace a scanned file declares, with its outer namespaces: what a relative `using`
    // namespace can bind to.
    private readonly HashSet<string> _namespaces = new(StringComparer.Ordinal);

    // §7.3 step 4: the namespaces of `global using` directives across the scanned files.
    private readonly List<string> _globalUsings;

    // §7.3 step 3: the names of `global using` aliases across the scanned files. Their targets
    // aren't followed; a name that matches one stops the lookup.
    private readonly HashSet<string> _globalAliases;

    private readonly bool _nearOnly;

    /// <summary>Builds the resolver over a set of class models.</summary>
    /// <param name="classes">The class models, in a deterministic order.</param>
    /// <param name="nearOnly">
    /// Follow a base only when it is found at step 1 or among the types of the deriving class's
    /// innermost enclosing namespace (§8.1): the facts analyzer sees one file, and a later step
    /// could have a nearer candidate in a file it doesn't see.
    /// </param>
    /// <param name="globalUsings">The namespaces of every scanned file's <c>global using</c> directives (step 4).</param>
    /// <param name="globalAliases">The names of every scanned file's <c>global using</c> aliases (step 3).</param>
    public ClassResolver(
        IEnumerable<ClassModel> classes,
        bool nearOnly = false,
        IEnumerable<TypeName>? globalUsings = null,
        IEnumerable<string>? globalAliases = null)
    {
        ArgumentNullException.ThrowIfNull(classes);
        _nearOnly = nearOnly;
        _globalAliases = new HashSet<string>(globalAliases ?? [], StringComparer.Ordinal);
        _globalUsings = [.. (globalUsings ?? []).Select(u => u.Key).Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)];

        // Partial parts with the same full name are one class; two non-partial declarations are
        // two classes (two test projects can have both, §7.1).
        Dictionary<string, ClassNode> partials = new(StringComparer.Ordinal);
        foreach (ClassModel model in classes)
        {
            ClassNode node;
            bool mergeable = model.IsPartial && !model.IsBlocker && !model.IsNonClass;
            if (mergeable && partials.TryGetValue(model.Key, out ClassNode? existing))
            {
                node = existing;
            }
            else
            {
                node = new ClassNode(model.Key, model.FullName, model.IsBlocker, model.IsNonClass);
                _nodes.Add(node);
                if (!_byKey.TryGetValue(model.Key, out List<ClassNode>? list))
                    _byKey[model.Key] = list = [];
                list.Add(node);
                if (mergeable)
                    partials[model.Key] = node;
            }

            node.Parts.Add(model);
            _nodeOf[model] = node;
            foreach (NamespaceScope ns in model.Namespaces)
            {
                for (int length = 1; length <= ns.Segments.Count; length++)
                    _namespaces.Add(string.Join('.', ns.Segments.Take(length)));
            }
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
        return RunsOn(test.DeclaringClass, test.MethodName, test.Framework);
    }

    /// <summary>The concrete classes a test runs on (§7.2).</summary>
    /// <param name="declaringClass">The class model the test is declared in; one this resolver holds.</param>
    /// <param name="method">The test method's name.</param>
    /// <param name="framework">The test's framework (§4.3).</param>
    /// <returns>The classes' full names, ordinal.</returns>
    public IReadOnlyList<string> RunsOn(ClassModel declaringClass, string method, string framework)
    {
        ArgumentNullException.ThrowIfNull(declaringClass);
        ArgumentNullException.ThrowIfNull(method);
        ArgumentNullException.ThrowIfNull(framework);

        ClassNode declaring = _nodeOf[declaringClass];
        Framework rules = TestAttributes.Frameworks.First(f => string.Equals(f.Name, framework, StringComparison.Ordinal));

        SortedSet<string> classes = new(StringComparer.Ordinal);
        if (Descendants().TryGetValue(declaring, out List<ClassNode>? candidates))
        {
            foreach (ClassNode node in candidates)
            {
                if (IsConcrete(node, rules) && Inherits(node, declaring, method))
                    classes.Add(node.FullName);
            }
        }

        return [.. classes];
    }

    /// <summary>
    /// The parts of a class and of each base on its chain that this resolver follows, the class's
    /// own parts first: where a same-file helper may be declared (Spec 013 §12.1).
    /// </summary>
    /// <param name="model">A class model this resolver holds.</param>
    /// <returns>The parts, nearest class first.</returns>
    public IReadOnlyList<ClassModel> PartsWithBases(ClassModel model)
    {
        ArgumentNullException.ThrowIfNull(model);
        if (!_nodeOf.TryGetValue(model, out ClassNode? node))
            return [model];

        List<ClassModel> parts = [];
        HashSet<ClassNode> seen = [];
        for (ClassNode? current = node; current is not null && seen.Add(current); current = BaseOf(current))
            parts.AddRange(current.Parts);
        return parts;
    }

    private Dictionary<ClassNode, List<ClassNode>> Descendants()
    {
        if (_descendants is not null)
            return _descendants;

        Dictionary<ClassNode, List<ClassNode>> descendants = [];
        foreach (ClassNode node in _nodes.Where(n => !n.IsBlocker && !n.IsNonClass && !n.Parts.Any(p => p.IsAbstract)))
        {
            HashSet<ClassNode> seen = [];
            for (ClassNode? current = node; current is not null && seen.Add(current); current = BaseOf(current))
            {
                if (!descendants.TryGetValue(current, out List<ClassNode>? list))
                    descendants[current] = list = [];
                list.Add(node);
            }
        }

        _descendants = descendants;
        return descendants;
    }

    private static bool IsConcrete(ClassNode node, Framework framework) =>
        !node.IsBlocker
        && !node.IsNonClass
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

    // §7.3: the first step with candidates decides; exactly one class that is no blocker is the
    // base. False when the name is not a scanned class (an interface, a package), so another
    // partial part may still name one.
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

            // An interface, struct, enum or delegate found here is what C# binds the name to: the
            // entry is no base class, and an outer class with the same name must not be taken.
            if (candidates.All(c => c.IsNonClass && !c.IsBlocker))
                return false;

            resolved = candidates is [{ IsBlocker: false, IsNonClass: false } only] ? only : null;
            return true;
        }

        return false;
    }

    private IEnumerable<(IReadOnlyList<ClassNode> Candidates, bool Decisive)> Steps(ClassModel scope, TypeName name) =>
        _nearOnly ? NearSteps(scope, name) : AllSteps(scope, name);

    // §8.1: step 1, then the innermost enclosing namespace's own types (the global namespace's for
    // a class in none). A global:: name is not followed: it is looked up only at the global step.
    private IEnumerable<(IReadOnlyList<ClassNode> Candidates, bool Decisive)> NearSteps(ClassModel scope, TypeName name)
    {
        if (name.Global)
            yield break;

        for (int i = scope.ContainingTypeKeys.Count - 1; i >= 0; i--)
            yield return (Find(scope.ContainingTypeKeys[i] + "." + name.Key), false);

        yield return scope.Namespaces.Count == 0
            ? (Find(name.Key), false)
            : (Find(string.Join('.', scope.Namespaces[^1].Segments) + "." + name.Key), false);
    }

    private IEnumerable<(IReadOnlyList<ClassNode> Candidates, bool Decisive)> AllSteps(ClassModel scope, TypeName name)
    {
        if (name.Global)
        {
            yield return (Find(name.Key), false);
            yield break;
        }

        // 1. A type nested in the containing types, innermost first.
        for (int i = scope.ContainingTypeKeys.Count - 1; i >= 0; i--)
            yield return (Find(scope.ContainingTypeKeys[i] + "." + name.Key), false);

        foreach ((IReadOnlyList<ClassNode> Candidates, bool Decisive) step in NamespaceSteps(scope, scope.Namespaces.Count - 1, ownUsings: true, name))
            yield return step;
    }

    // 2. Each enclosing namespace from `level` outwards, innermost first; a dotted declaration is
    //    nested ones with its usings on the innermost. 3. The global namespace, then the file's
    //    aliases, then its using namespaces. 4. Global using namespaces. Level -1 is the file
    //    itself. Without `ownUsings` the
    //    directives written at `level` are skipped: C# resolves an alias's target without the
    //    directives beside it.
    private IEnumerable<(IReadOnlyList<ClassNode> Candidates, bool Decisive)> NamespaceSteps(
        ClassModel scope,
        int level,
        bool ownUsings,
        TypeName name)
    {
        string key = name.Key;
        for (int i = level; i >= 0; i--)
        {
            NamespaceScope ns = scope.Namespaces[i];
            yield return (Find(string.Join('.', ns.Segments) + "." + key), false);
            if (ownUsings || i < level)
            {
                yield return Alias(scope, i, name);
                yield return (Using(scope, i, ns.Usings, key), false);
            }

            for (int length = ns.Segments.Count - 1; length > ns.ParentLength; length--)
                yield return (Find(string.Join('.', ns.Segments.Take(length)) + "." + key), false);
        }

        yield return (Find(key), false);
        if (ownUsings || level >= 0)
        {
            yield return Alias(scope, -1, name);

            // A `global using` alias sits beside the file's own top-level aliases in C#, so it
            // binds the name before any using namespace. Its target isn't followed: decisive, empty.
            if (_globalAliases.Contains(name.Segments[0]))
                yield return ([], true);

            yield return (Using(scope, -1, scope.FileUsings, key), false);

            // 4. `global using` namespaces from any scanned file. They sit beside the file's own
            //    top-level directives in C#, so a top-level alias's target skips them too.
            yield return ([.. _globalUsings.SelectMany(u => Find(u + "." + key)).Distinct()], false);
        }
    }

    // Decisive when an alias matches the first segment, whether or not its target is scanned. The
    // target is looked up from the alias's own namespace outwards, as C# does: `using B =
    // Shared.Base;` inside `namespace Acme.Tests` means `Acme.Shared.Base` when that exists.
    private (IReadOnlyList<ClassNode> Candidates, bool Decisive) Alias(ClassModel scope, int level, TypeName name)
    {
        UsingScope usings = level < 0 ? scope.FileUsings : scope.Namespaces[level].Usings;
        if (!usings.Aliases.TryGetValue(name.Segments[0], out TypeName? target))
            return ([], false);

        TypeName full = new(target.Global, [.. target.Segments, .. name.Segments.Skip(1)]);
        IEnumerable<(IReadOnlyList<ClassNode> Candidates, bool Decisive)> steps = full.Global
            ? [(Find(full.Key), false)]
            : NamespaceSteps(scope, level, ownUsings: false, full);
        foreach ((IReadOnlyList<ClassNode> candidates, bool decisive) in steps)
        {
            if (candidates.Count > 0 || decisive)
                return (candidates, true);
        }

        return ([], true);
    }

    private IReadOnlyList<ClassNode> Using(ClassModel scope, int level, UsingScope usings, string key) =>
        [.. usings.Namespaces.SelectMany(u => Find(UsingNamespace(scope, level, u) + "." + key)).Distinct()];

    // A `using` namespace written inside a namespace block is itself looked up from that block
    // outwards, as an alias's target is: `using Shared;` inside `namespace Acme.Tests` means
    // `Acme.Shared` when a scanned file declares it. Only declared namespaces are known, so one
    // that exists only in a package or production code falls back to the global name.
    private string UsingNamespace(ClassModel scope, int level, TypeName name)
    {
        if (name.Global)
            return name.Key;
        for (int i = level; i >= 0; i--)
        {
            NamespaceScope ns = scope.Namespaces[i];
            for (int length = ns.Segments.Count; length > ns.ParentLength; length--)
            {
                string candidate = string.Join('.', ns.Segments.Take(length)) + "." + name.Key;
                if (_namespaces.Contains(candidate))
                    return candidate;
            }
        }

        return name.Key;
    }

    private List<ClassNode> Find(string key) =>
        _byKey.TryGetValue(key, out List<ClassNode>? nodes) ? nodes : [];

    private sealed class ClassNode(string key, string fullName, bool isBlocker, bool isNonClass)
    {
        public string Key { get; } = key;

        public string FullName { get; } = fullName;

        public bool IsBlocker { get; } = isBlocker;

        public bool IsNonClass { get; } = isNonClass;

        public List<ClassModel> Parts { get; } = [];
    }
}
