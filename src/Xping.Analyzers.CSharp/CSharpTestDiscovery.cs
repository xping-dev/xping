// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Analyzers.CSharp.Skips;
using Xping.Core.Diagnostics;
using Xping.Session.Identity;
using Diagnostic = Xping.Core.Diagnostics.Diagnostic;

namespace Xping.Analyzers.CSharp;

/// <summary>
/// The per-file step every C# reader shares (Spec 012 §4–§6, §9.7): parses one file under P4,
/// finds its test declarations with their names, frameworks and fingerprints, and its class models
/// for inheritance. Syntax only, no compilation.
/// </summary>
public static class CSharpTestDiscovery
{
    /// <summary>Discovers the tests of one file.</summary>
    /// <param name="path">The repo-relative path, used in diagnostics.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="cancellationToken">Cancels the parse.</param>
    /// <returns>The tests, or a file marked unparsed when either tree has a syntax error (§3.1).</returns>
    public static FileDiscovery Discover(string path, string text, CancellationToken cancellationToken = default) =>
        Discover(path, text, everyCommentRun: false, cancellationToken);

    /// <summary>Discovers the tests of one file.</summary>
    /// <param name="path">The repo-relative path, used in diagnostics.</param>
    /// <param name="text">The file's text.</param>
    /// <param name="everyCommentRun">
    /// Whether to parse every comment run that names a test attribute (the facts, Spec 015 §10.2), or
    /// only those that end directly above a test (the scan: only they can cut an attached block, §17).
    /// </param>
    /// <param name="cancellationToken">Cancels the parse.</param>
    /// <returns>The tests, or a file marked unparsed when either tree has a syntax error (§3.1).</returns>
    internal static FileDiscovery Discover(string path, string text, bool everyCommentRun, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(text);

        ParsedSource parsed = CSharpParser.Parse(text, cancellationToken);
        if (parsed.HasErrors)
        {
            // A recovered tree can put a method in the wrong class; its class names still block
            // a lookup that would otherwise look unique, and its global alias names still stop
            // one before the using namespaces (§7.3).
            Walk blockers = new(path, parsed.First, nunitSignal: false, blocker: true, cancellationToken);
            return new FileDiscovery(
                path, parsed: false, [], [], blockers.Classes, [], [.. blockers.GlobalAliases.Distinct(StringComparer.Ordinal).Order(StringComparer.Ordinal)])
            {
                Source = parsed,
            };
        }

        bool nunit = parsed.Trees.Any(t => HasNUnitSignal(t, cancellationToken));

        // Facts come from the second tree when it has the test, so walk it first and keep the
        // first tree's tests only where the second has none at the same identifier (§3.2).
        Dictionary<int, ClassModel> classes = [];
        Dictionary<int, HashSet<string>> methodNames = [];
        Dictionary<int, HashSet<string>> attributes = [];
        Dictionary<int, PendingTest> tests = [];
        SortedDictionary<string, TypeName> globalUsings = new(StringComparer.Ordinal);
        SortedSet<string> globalAliases = new(StringComparer.Ordinal);
        foreach (SyntaxTree tree in parsed.Trees)
        {
            Walk walk = new(path, tree, nunit, blocker: false, cancellationToken);
            foreach (ClassModel model in walk.Classes)
            {
                // A method or a class marker active in either tree counts, as tests do (P4).
                classes.TryAdd(model.Position, model);
                Union(methodNames, model.Position, model.MethodNames);
                Union(attributes, model.Position, model.Attributes);
            }

            foreach (PendingTest test in walk.Tests)
                tests.TryAdd(test.Position, test);

            foreach (TypeName name in walk.GlobalUsings)
                globalUsings.TryAdd(name.Key, name);

            globalAliases.UnionWith(walk.GlobalAliases);
        }

        Dictionary<int, ClassModel> merged = classes.ToDictionary(
            c => c.Key,
            c => WithUnions(c.Value, methodNames[c.Key], attributes[c.Key]));

        // Spec 015 §10.2: a member parsed out of a comment run owns its lines, so the attached block
        // of a live test below it stops there.
        SourceText source = parsed.First.GetText(cancellationToken);
        // The attached-block walk passes over every `//` and `///` line up to a blank or code line,
        // so a run ending anywhere in that block counts, not only on the line above the test.
        HashSet<int> above = [.. tests.Values.SelectMany(t => CommentBlockAbove(source, source.Lines.GetLineFromPosition(t.Declaration.SpanStart).LineNumber - 1))];
        CommentScan comments = CommentFragments.Read(parsed, everyCommentRun ? _ => true : above.Contains, cancellationToken);
        bool Owned(SyntaxTrivia trivia) =>
            comments.OwnedLines.Contains(source.Lines.GetLineFromPosition(trivia.SpanStart).LineNumber);

        List<DiscoveredTest> found = [.. tests.Values
            .Select(t => t.Build(merged[t.ClassPosition], Owned))
            .OrderBy(t => t.Declaration.SpanStart)
            .ThenBy(t => t.Position)];

        return new FileDiscovery(
            path,
            parsed: true,
            found,
            [.. found.SelectMany(t => DiagnosticsOf(path, t))],
            [.. merged.Values.OrderBy(c => c.Position)],
            [.. globalUsings.Values],
            [.. globalAliases])
        {
            Source = parsed,
            Commented = comments,
        };
    }

    // The lines of the comment block that ends at `line`: `//` and `///` lines only, as the
    // attached-block walk reads them.
    private static IEnumerable<int> CommentBlockAbove(SourceText source, int line)
    {
        for (; line >= 0 && source.Lines[line].ToString().TrimStart().StartsWith("//", StringComparison.Ordinal); line--)
            yield return line;
    }

    private static void Union(Dictionary<int, HashSet<string>> sets, int position, IEnumerable<string> values)
    {
        if (!sets.TryGetValue(position, out HashSet<string>? set))
            sets[position] = set = new HashSet<string>(StringComparer.Ordinal);
        set.UnionWith(values);
    }

    private static ClassModel WithUnions(ClassModel model, HashSet<string> names, HashSet<string> attributes) => new()
    {
        Path = model.Path,
        Position = model.Position,
        FullName = model.FullName,
        Key = model.Key,
        ContainingTypeKeys = model.ContainingTypeKeys,
        Namespaces = model.Namespaces,
        FileUsings = model.FileUsings,
        IsAbstract = model.IsAbstract,
        IsPartial = model.IsPartial,
        Attributes = attributes,
        Base = model.Base,
        MethodNames = names,
        IsBlocker = model.IsBlocker,
        IsNonClass = model.IsNonClass,
    };

    // XPD026 and XPD007 for one test (Spec 012 §6.4).
    internal static IEnumerable<Diagnostic> DiagnosticsOf(string path, DiscoveredTest test)
    {
        if (test.FingerprintNotLiteral)
        {
            yield return DiagnosticCodes.Create(
                DiagnosticCodes.FingerprintNotLiteral,
                $"The fingerprint attribute of {test.DeclaringName} has no plain string literal as its first argument, so the test has no fingerprint.",
                path,
                test.Line);
        }

        if (test.FingerprintConflict)
        {
            StringBuilder message = new();
            message.Append("The fingerprint markers of ").Append(test.DeclaringName).Append(" disagree (");
            List<string> values = [.. test.Markers.Distinct(StringComparer.Ordinal)];
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0)
                    message.Append(", ");
                QuotedText.Append(message, values[i], '"');
            }

            message.Append(')');
            if (test.Fingerprint is null)
            {
                message.Append("; the test has no fingerprint.");
            }
            else
            {
                message.Append("; keeping ");
                QuotedText.Append(message, test.Fingerprint, '"');
                message.Append('.');
            }

            yield return DiagnosticCodes.Create(DiagnosticCodes.FingerprintConflict, message.ToString(), path, test.Line);
        }
    }

    // §4.3: a using of NUnit.Framework in any form, or an NUnit-only attribute anywhere in the file.
    private static bool HasNUnitSignal(SyntaxTree tree, CancellationToken cancellationToken)
    {
        foreach (SyntaxNode node in tree.GetRoot(cancellationToken).DescendantNodes())
        {
            switch (node)
            {
                case UsingDirectiveSyntax { NamespaceOrType: { } target } when TypeName.From(target) is { } name
                    && name.Segments.Count >= 2
                    && name.Segments[0] == "NUnit"
                    && name.Segments[1] == "Framework":
                case AttributeSyntax attribute when TestAttributes.IsNUnitSignal(TestAttributes.NameOf(attribute.Name)):
                    return true;
            }
        }

        return false;
    }

    // One tree's classes and tests.
    private sealed class Walk
    {
        private readonly string _path;
        private readonly SyntaxTree _tree;
        private readonly bool _nunit;
        private readonly bool _blocker;
        private readonly UsingScope _fileUsings;

        public Walk(string path, SyntaxTree tree, bool nunitSignal, bool blocker, CancellationToken cancellationToken)
        {
            _path = path;
            _tree = tree;
            _nunit = nunitSignal;
            _blocker = blocker;
            CompilationUnitSyntax root = (CompilationUnitSyntax)tree.GetRoot(cancellationToken);
            _fileUsings = Usings(root.Usings);
            GlobalUsings = [.. root.Usings
                .Where(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)
                    && u.Alias is null
                    && !u.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                .Select(u => u.NamespaceOrType is { } target ? TypeName.From(target) : null)
                .OfType<TypeName>()];
            GlobalAliases = [.. root.Usings
                .Where(u => u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword) && u.Alias is not null)
                .Select(u => u.Alias!.Name.Identifier.ValueText)];
            Members(root.Members, [], [], [], cancellationToken);
        }

        // §7.3 step 4: global using namespaces apply to every file of the project, so the scan
        // collects them across files. Always global names: they are written at the top level.
        public List<TypeName> GlobalUsings { get; }

        // §7.3 step 3: a `global using` alias binds its name in every file of the project. Its
        // target isn't followed, so only the name is kept: it stops the lookup.
        public List<string> GlobalAliases { get; }

        public List<ClassModel> Classes { get; } = [];

        public List<PendingTest> Tests { get; } = [];

        private void Members(
            SyntaxList<MemberDeclarationSyntax> members,
            List<NamespaceScope> namespaces,
            List<ContainingType> types,
            List<string> typeKeys,
            CancellationToken cancellationToken)
        {
            foreach (MemberDeclarationSyntax member in members)
            {
                cancellationToken.ThrowIfCancellationRequested();
                switch (member)
                {
                    case BaseNamespaceDeclarationSyntax ns when TypeName.From(ns.Name) is { Global: false } name:
                        {
                            int parent = namespaces.Count == 0 ? 0 : namespaces[^1].Segments.Count;
                            List<string> segments = [.. namespaces.Count == 0 ? [] : namespaces[^1].Segments, .. name.Segments];
                            List<NamespaceScope> inner = [.. namespaces, new NamespaceScope(segments, parent, Usings(ns.Usings))];
                            Members(ns.Members, inner, types, typeKeys, cancellationToken);
                            break;
                        }

                    default:
                        TypeMember(member, namespaces, types, typeKeys, cancellationToken);
                        break;
                }
            }
        }

        private void TypeMember(
            MemberDeclarationSyntax member,
            List<NamespaceScope> namespaces,
            List<ContainingType> types,
            List<string> typeKeys,
            CancellationToken cancellationToken)
        {
            switch (member)
            {
                case TypeDeclarationSyntax type:
                    Type(type, namespaces, types, typeKeys, cancellationToken);
                    break;
                case EnumDeclarationSyntax e:
                    NonClass(e.Identifier, 0, namespaces, types, typeKeys);
                    break;
                case DelegateDeclarationSyntax d:
                    NonClass(d.Identifier, d.TypeParameterList?.Parameters.Count ?? 0, namespaces, types, typeKeys);
                    break;
            }
        }

        // §7.3: a same-named interface, struct, enum or delegate in a nearer scope is where C# binds
        // a base name, so it must stop the lookup before an outer class is taken.
        private void NonClass(SyntaxToken identifier, int arity, List<NamespaceScope> namespaces, List<ContainingType> types, List<string> typeKeys)
        {
            List<ContainingType> innerTypes = [.. types, new ContainingType(identifier.ValueText, arity)];
            Classes.Add(new ClassModel
            {
                Path = _path,
                Position = identifier.SpanStart,
                FullName = TestNames.BuildType(namespaces.Count == 0 ? [] : [.. namespaces[^1].Segments], innerTypes),
                Key = KeyOf(identifier, arity, namespaces, typeKeys),
                ContainingTypeKeys = typeKeys,
                Namespaces = namespaces,
                FileUsings = _fileUsings,
                IsAbstract = false,
                IsPartial = false,
                Attributes = new HashSet<string>(StringComparer.Ordinal),
                Base = null,
                MethodNames = new HashSet<string>(StringComparer.Ordinal),
                IsBlocker = _blocker,
                IsNonClass = true,
            });
        }

        private static string KeyOf(SyntaxToken identifier, int arity, List<NamespaceScope> namespaces, List<string> typeKeys)
        {
            string segment = TypeName.Segment(identifier.ValueText, arity);
            string prefix = namespaces.Count == 0 ? string.Empty : string.Join('.', namespaces[^1].Segments) + ".";
            return typeKeys.Count == 0 ? prefix + segment : typeKeys[^1] + "." + segment;
        }

        private void Type(
            TypeDeclarationSyntax type,
            List<NamespaceScope> namespaces,
            List<ContainingType> types,
            List<string> typeKeys,
            CancellationToken cancellationToken)
        {
            int arity = type.TypeParameterList?.Parameters.Count ?? 0;
            List<ContainingType> innerTypes = [.. types, new ContainingType(type.Identifier.ValueText, arity)];
            string key = KeyOf(type.Identifier, arity, namespaces, typeKeys);
            List<string> innerKeys = [.. typeKeys, key];

            bool isClass = type is ClassDeclarationSyntax
                || (type is RecordDeclarationSyntax record && !record.ClassOrStructKeyword.IsKind(SyntaxKind.StructKeyword));
            if (!isClass)
            {
                NonClass(type.Identifier, arity, namespaces, types, typeKeys);
            }
            else
            {
                List<string> namespaceNames = namespaces.Count == 0 ? [] : [.. namespaces[^1].Segments];
                Classes.Add(new ClassModel
                {
                    Path = _path,
                    Position = type.Identifier.SpanStart,
                    FullName = TestNames.BuildType(namespaceNames, innerTypes),
                    Key = key,
                    ContainingTypeKeys = typeKeys,
                    Namespaces = namespaces,
                    FileUsings = _fileUsings,
                    IsAbstract = type.Modifiers.Any(SyntaxKind.AbstractKeyword),
                    IsPartial = type.Modifiers.Any(SyntaxKind.PartialKeyword),
                    Attributes = new HashSet<string>(
                        type.AttributeLists.SelectMany(l => l.Attributes).Select(a => TestAttributes.NameOf(a.Name)),
                        StringComparer.Ordinal),
                    Base = type.BaseList?.Types.FirstOrDefault() is { } first ? TypeName.From(first.Type) : null,
                    MethodNames = new HashSet<string>(
                        type.Members.OfType<MethodDeclarationSyntax>().Select(m => m.Identifier.ValueText),
                        StringComparer.Ordinal),
                    IsBlocker = _blocker,
                });

                if (!_blocker)
                {
                    foreach (MethodDeclarationSyntax method in type.Members.OfType<MethodDeclarationSyntax>())
                    {
                        if (Test(method, namespaceNames, innerTypes, type.Identifier.SpanStart) is { } test)
                            Tests.Add(test);
                    }
                }
            }

            foreach (MemberDeclarationSyntax nested in type.Members)
                TypeMember(nested, namespaces, innerTypes, innerKeys, cancellationToken);
        }

        private PendingTest? Test(MethodDeclarationSyntax method, List<string> namespaces, List<ContainingType> types, int classPosition)
        {
            if (FrameworkOf(method, _nunit) is not { } framework)
                return null;

            return new PendingTest(
                method.Identifier.SpanStart,
                classPosition,
                TestNames.Build(namespaces, types, method.Identifier.ValueText),
                method.Identifier.ValueText,
                framework,
                method.ParameterList.Parameters.Count > 0,
                _tree.GetLineSpan(method.Span).StartLinePosition.Line + 1,
                method);
        }

        private static UsingScope Usings(SyntaxList<UsingDirectiveSyntax> usings)
        {
            Dictionary<string, TypeName> aliases = new(StringComparer.Ordinal);
            List<TypeName> namespaces = [];

            // global using directives apply to every file of the project: step 4, not this scope.
            foreach (UsingDirectiveSyntax directive in usings.Where(u => !u.GlobalKeyword.IsKind(SyntaxKind.GlobalKeyword)))
            {
                if (directive.NamespaceOrType is not { } target || TypeName.From(target) is not { } name)
                    continue;
                if (directive.Alias is { } alias)
                    aliases.TryAdd(alias.Name.Identifier.ValueText, name);
                else if (!directive.StaticKeyword.IsKind(SyntaxKind.StaticKeyword))
                    namespaces.Add(name);
            }

            return new UsingScope(aliases, namespaces);
        }
    }

    // §4.2: the attributes that can make a method a test.
    internal static IEnumerable<AttributeSyntax> MethodAttributes(MethodDeclarationSyntax method) => method.AttributeLists
        .Where(l => l.Target is null || l.Target.Identifier.IsKind(SyntaxKind.MethodKeyword))
        .SelectMany(l => l.Attributes);

    /// <summary>The test's framework (§4.3); null when the method has no test attribute (§4.2).</summary>
    /// <param name="method">The method.</param>
    /// <param name="nunitSignal">Whether the file has an NUnit signal.</param>
    /// <returns>The framework, or null.</returns>
    internal static string? FrameworkOf(MethodDeclarationSyntax method, bool nunitSignal)
    {
        foreach (AttributeSyntax attribute in MethodAttributes(method))
        {
            string name = TestAttributes.NameOf(attribute.Name);
            IReadOnlyList<Framework> frameworks = TestAttributes.FrameworksOf(name);
            if (frameworks.Count == 0)
                continue;

            return !TestAttributes.IsShared(name) ? frameworks[0].Name
                : nunitSignal || TestAttributes.QualifierOf(attribute.Name) is ["NUnit", ..] ? TestAttributes.NUnit
                : TestAttributes.XUnit;
        }

        return null;
    }

    /// <summary>
    /// The markers of one declaration (§6): native ones, then the attached comment block (§6.2),
    /// resolved (§6.3). Live tests and disabled ones (Spec 015 §10.1) share it.
    /// </summary>
    /// <param name="method">The declaration.</param>
    /// <param name="stop">Ends the attached-block walk at a comment (Spec 015 §10.2); null for never.</param>
    /// <returns>The markers.</returns>
    internal static DeclarationMarkers MarkersOf(MethodDeclarationSyntax method, Func<SyntaxTrivia, bool>? stop)
    {
        List<string> natives = [];
        bool notLiteral = false;
        foreach (AttributeSyntax attribute in MethodAttributes(method).Where(a => FingerprintAttributes.IsMatch(TestAttributes.SimpleNameOf(a.Name))))
        {
            if (PlainLiteral(attribute) is { } value)
            {
                if (Fingerprints.Normalize(value) is { } normalized)
                    natives.Add(normalized);
            }
            else
            {
                notLiteral = true;
            }
        }

        List<SyntaxTrivia> comments = [];
        foreach (AttributeListSyntax list in method.AttributeLists)
            AttachedComments(list.OpenBracketToken, comments, stop);
        AttachedComments(method.Modifiers.Count > 0 ? method.Modifiers[0] : method.ReturnType.GetFirstToken(), comments, stop);
        List<string> commentValues = [.. comments
            .Select(c => FingerprintMarkers.ParseComment(c.ToString()))
            .OfType<string>()];

        // §6.1: a non-literal native marker is read by the SDK at run time, so any value read
        // here could key the test differently; no fingerprint is safe, a second one is not.
        FingerprintResolution resolution = notLiteral
            ? new FingerprintResolution(null, Conflict: false)
            : FingerprintMarkers.Resolve(natives, commentValues);

        return new DeclarationMarkers(resolution, notLiteral, [.. natives, .. commentValues], comments);
    }

    // §6.1: the first positional argument, a single-line string literal whose value is its text
    // between the quotes, so `git grep -F` finds the value in the file.
    internal static string? PlainLiteral(AttributeSyntax attribute)
    {
        if (attribute.ArgumentList?.Arguments.FirstOrDefault() is not { NameEquals: null, NameColon: null } argument
            || argument.Expression is not LiteralExpressionSyntax literal
            || !literal.IsKind(SyntaxKind.StringLiteralExpression))
        {
            return null;
        }

        SyntaxToken token = literal.Token;
        string text = token.Text;
        if (token.IsKind(SyntaxKind.SingleLineRawStringLiteralToken))
            return token.ValueText;
        if (!token.IsKind(SyntaxKind.StringLiteralToken))
            return null;

        bool verbatim = text.StartsWith('@');
        string content = verbatim ? text[2..^1] : text[1..^1];
        bool escaped = verbatim ? content.Contains("\"\"", StringComparison.Ordinal) : content.Contains('\\', StringComparison.Ordinal);
        bool multiLine = content.Contains('\n', StringComparison.Ordinal) || content.Contains('\r', StringComparison.Ordinal);
        return escaped || multiLine ? null : content;
    }

    // §6.2: walks back from the token over single-line comments and whitespace; stops at a blank
    // line, a block comment, a directive, disabled text, the start of the trivia, or a line of a
    // member parsed out of a comment run (Spec 015 §10.2).
    private static void AttachedComments(SyntaxToken token, List<SyntaxTrivia> into, Func<SyntaxTrivia, bool>? stop)
    {
        SyntaxTriviaList trivia = token.LeadingTrivia;
        List<SyntaxTrivia> found = [];

        // The token's own line has content: the token.
        bool lineHasContent = true;
        for (int i = trivia.Count - 1; i >= 0; i--)
        {
            SyntaxTrivia t = trivia[i];
            if (t.IsKind(SyntaxKind.WhitespaceTrivia))
                continue;

            if (t.IsKind(SyntaxKind.EndOfLineTrivia))
            {
                if (!lineHasContent)
                    break;
                lineHasContent = false;
                continue;
            }

            if (!t.IsKind(SyntaxKind.SingleLineCommentTrivia) && !t.IsKind(SyntaxKind.SingleLineDocumentationCommentTrivia))
                break;
            if (stop is not null && stop(t))
                break;

            found.Add(t);
            lineHasContent = true;
        }

        found.Reverse();
        into.AddRange(found);
    }

    private sealed record PendingTest(
        int Position,
        int ClassPosition,
        string DeclaringName,
        string MethodName,
        string Framework,
        bool Parameterized,
        int Line,
        MethodDeclarationSyntax Declaration)
    {
        public DiscoveredTest Build(ClassModel declaringClass, Func<SyntaxTrivia, bool> stop)
        {
            DeclarationMarkers markers = MarkersOf(Declaration, stop);
            return new DiscoveredTest
            {
                DeclaringName = DeclaringName,
                MethodName = MethodName,
                Framework = Framework,
                Parameterized = Parameterized,
                Fingerprint = markers.Resolution.Fingerprint,
                FingerprintConflict = markers.Resolution.Conflict,
                FingerprintNotLiteral = markers.NotLiteral,
                Markers = markers.Values,
                Line = Line,
                Position = Position,
                Declaration = Declaration,
                AttachedComments = markers.AttachedComments,
                DeclaringClass = declaringClass,
            };
        }
    }
}

/// <summary>The markers of one declaration (Spec 012 §6).</summary>
/// <param name="Resolution">The resolved fingerprint.</param>
/// <param name="NotLiteral">Whether a native marker has no plain string literal (XPD026).</param>
/// <param name="Values">Every marker value, native ones first, then comments top to bottom.</param>
/// <param name="AttachedComments">The attached comment block (§6.2), top to bottom.</param>
internal sealed record DeclarationMarkers(
    FingerprintResolution Resolution,
    bool NotLiteral,
    IReadOnlyList<string> Values,
    IReadOnlyList<SyntaxTrivia> AttachedComments);

/// <summary>What <see cref="CSharpTestDiscovery.Discover(string, string, CancellationToken)"/> found in one file.</summary>
public sealed class FileDiscovery
{
    internal FileDiscovery(
        string path,
        bool parsed,
        IReadOnlyList<DiscoveredTest> tests,
        IReadOnlyList<Diagnostic> diagnostics,
        IReadOnlyList<ClassModel> classes,
        IReadOnlyList<TypeName> globalUsings,
        IReadOnlyList<string> globalAliases)
    {
        Path = path;
        Parsed = parsed;
        Tests = tests;
        Diagnostics = diagnostics;
        Classes = classes;
        GlobalUsings = globalUsings;
        GlobalAliases = globalAliases;
    }

    /// <summary>The file's path, as given.</summary>
    public string Path { get; }

    /// <summary>
    /// False when either tree has a syntax error (Spec 012 §3.1): the file has no tests, and its
    /// side is <c>notAnalyzed</c>/<c>parseError</c>.
    /// </summary>
    public bool Parsed { get; }

    /// <summary>The test declarations, in source order.</summary>
    public IReadOnlyList<DiscoveredTest> Tests { get; }

    /// <summary>
    /// XPD026 and XPD007 for the tests, with their lines. Only the facts analyzer reports them, and
    /// only for the new side (§6.4).
    /// </summary>
    public IReadOnlyList<Diagnostic> Diagnostics { get; }

    // The file's class models (§7.1); blockers when it has syntax errors (§7.3).
    internal IReadOnlyList<ClassModel> Classes { get; }

    // The namespaces of the file's `global using` directives in either tree (§7.3 step 4), by key.
    internal IReadOnlyList<TypeName> GlobalUsings { get; }

    // The names of the file's `global using` aliases in either tree (§7.3 step 3), ordinal.
    internal IReadOnlyList<string> GlobalAliases { get; }

    // The file's trees (§3.2).
    internal ParsedSource Source { get; init; } = null!;

    // The members parsed out of comment runs (Spec 015 §10.2) and the lines they own.
    internal CommentScan Commented { get; init; } = CommentScan.Empty;
}

/// <summary>One test declaration (Spec 012 §4.1).</summary>
public sealed class DiscoveredTest
{
    /// <summary>The canonical name where the method is declared (§5).</summary>
    public required string DeclaringName { get; init; }

    /// <summary>The method's name, without <c>@</c> or type parameters.</summary>
    public required string MethodName { get; init; }

    /// <summary><c>xunit</c>, <c>nunit</c> or <c>mstest</c> (§4.3).</summary>
    public required string Framework { get; init; }

    /// <summary>Whether the method declares a parameter (§4.4).</summary>
    public required bool Parameterized { get; init; }

    /// <summary>The resolved fingerprint (§6.3); null when there is none, on a conflict, or with a non-literal native marker.</summary>
    public required string? Fingerprint { get; init; }

    /// <summary>Whether the markers disagreed (XPD007).</summary>
    public required bool FingerprintConflict { get; init; }

    /// <summary>Whether a native marker has no plain string literal (XPD026, §6.1).</summary>
    public required bool FingerprintNotLiteral { get; init; }

    /// <summary>
    /// Every marker value read, native ones first, then comments top to bottom, normalized, those
    /// of a conflict included (§9.7). A non-literal native marker has no value here.
    /// </summary>
    public required IReadOnlyList<string> Markers { get; init; }

    /// <summary>The 1-based line the declaration starts on (its first attribute list).</summary>
    public required int Line { get; init; }

    // The identifier's position: one method in both trees has the same one (§3.2).
    internal int Position { get; init; }

    internal MethodDeclarationSyntax Declaration { get; init; } = null!;

    // The attached comment block (§6.2), top to bottom.
    internal IReadOnlyList<SyntaxTrivia> AttachedComments { get; init; } = [];

    internal ClassModel DeclaringClass { get; init; } = null!;

    /// <inheritdoc/>
    public override string ToString() => DeclaringName;
}
