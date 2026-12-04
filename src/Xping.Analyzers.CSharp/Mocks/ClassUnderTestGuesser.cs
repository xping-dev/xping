// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;
using Xping.Core.Facts;

namespace Xping.Analyzers.CSharp.Mocks;

/// <summary>
/// The weak class-under-test guess (Spec 016 §9): candidates from the test class's name, the test's
/// constructions and the constructions and partial mocks its acting calls run on; the one with the
/// most signals wins, the name breaking a tie; confidence by signal count.
/// </summary>
internal static class ClassUnderTestGuesser
{
    // §9.2, longest first so `Tests` wins over `Test`.
    private static readonly string[] Suffixes = ["Fixture", "Should", "Tests", "Specs", "Test", "Spec"];

    /// <summary>Guesses the class under test of one test.</summary>
    /// <param name="scope">The test's names.</param>
    /// <param name="constructions">Its constructions, <c>actedOn</c> set.</param>
    /// <param name="actedPartials">The partial mocks an acting call runs on.</param>
    /// <returns>The guess, or null when there is none.</returns>
    public static ClassUnderTest? Guess(MockScope scope, IReadOnlyList<ConstructionDraft> constructions, IReadOnlyList<MockDraft> actedPartials)
    {
        ArgumentNullException.ThrowIfNull(scope);
        ArgumentNullException.ThrowIfNull(constructions);
        ArgumentNullException.ThrowIfNull(actedPartials);

        HashSet<string> typeParameters = TypeParameters(scope.Test);
        Dictionary<string, Candidate> candidates = new(StringComparer.Ordinal);
        Candidate? CandidateOf(string type)
        {
            string key = TypeNames.WithoutTypeArguments(type);
            if (typeParameters.Contains(key))
                return null;
            if (!candidates.TryGetValue(key, out Candidate? candidate))
                candidates[key] = candidate = new Candidate(key);
            return candidate;
        }

        foreach (ConstructionDraft construction in constructions)
        {
            if (CandidateOf(construction.Type) is not { } candidate)
                continue;
            candidate.Construction = true;
            candidate.ActingCall |= construction.ActedOn;
            candidate.Types.Add((construction.Span, construction.Type));
        }

        foreach (MockDraft mock in actedPartials)
        {
            if (CandidateOf(mock.Type) is not { } candidate)
                continue;
            candidate.ActingCall = true;
            candidate.Types.Add((mock.Span, mock.Type));
        }

        string? name = Name(scope);
        if (name is not null)
        {
            List<Candidate> named = [.. candidates.Values.Where(c => TypeNames.Matches(c.Key, name))];
            if (named.Count == 0 && !typeParameters.Contains(name))
                named.Add(candidates[name] = new Candidate(name));
            foreach (Candidate candidate in named)
                candidate.Name = true;
        }

        // §9.4: a construction alone is usually test data.
        List<Candidate> left = [.. candidates.Values.Where(c => c.Name || c.ActingCall)];
        if (left.Count == 0)
            return null;

        int most = left.Max(c => c.Signals.Count);
        left = [.. left.Where(c => c.Signals.Count == most)];
        if (left.Count > 1)
            left = [.. left.Where(c => c.Name)];
        if (left is not [{ } winner])
            return null;

        return new ClassUnderTest
        {
            Type = winner.Types.OrderBy(t => t.Span.Start).ThenBy(t => t.Span.End).Select(t => t.Type).FirstOrDefault() ?? name!,
            Confidence = winner.Signals.Count switch
            {
                >= 3 => Confidence.High,
                2 => Confidence.Medium,
                _ => Confidence.Low,
            },
            From = winner.Signals,
        };
    }

    // §9.2: the name of the declaring or nearest enclosing class with a test suffix, without it;
    // none for a generic class, or when neither N nor I + N is a token of the body or of a used
    // member's or parameter's declared type.
    private static string? Name(MockScope scope)
    {
        foreach (TypeDeclarationSyntax type in scope.Test.Ancestors().OfType<TypeDeclarationSyntax>())
        {
            string className = type.Identifier.ValueText;
            if (Suffixes.FirstOrDefault(s => className.EndsWith(s, StringComparison.Ordinal)) is not { } suffix)
                continue;

            string name = className[..^suffix.Length];
            if (name.Length == 0 || type.TypeParameterList is not null)
                return null;

            HashSet<string> tokens = Tokens(scope);
            return tokens.Contains(name) || tokens.Contains("I" + name) ? name : null;
        }

        return null;
    }

    // Spec 012 §8.2's body tokens (a local's name is `$`), and the declared types of the members
    // and parameters the test uses.
    private static HashSet<string> Tokens(MockScope scope)
    {
        HashSet<string> tokens = new(BodyTokens.Of(scope.Test) ?? [], StringComparer.Ordinal);
        HashSet<string> used = new(
            scope.Body?.DescendantNodes().OfType<IdentifierNameSyntax>().Select(n => n.Identifier.ValueText) ?? [],
            StringComparer.Ordinal);

        IEnumerable<TypeSyntax?> declared = scope.UsedMembers.Select(MockScope.MemberType)
            .Concat(scope.Test.ParameterList.Parameters.Where(p => used.Contains(p.Identifier.ValueText)).Select(p => p.Type));
        foreach (TypeSyntax type in declared.OfType<TypeSyntax>())
        {
            foreach (SyntaxToken token in type.DescendantTokens().Where(t => t.IsKind(SyntaxKind.IdentifierToken)))
                tokens.Add(token.ValueText);
        }

        return tokens;
    }

    // §9.1: a type parameter of the test or of a class around it is never a candidate.
    private static HashSet<string> TypeParameters(MethodDeclarationSyntax test)
    {
        HashSet<string> names = new(StringComparer.Ordinal);
        foreach (TypeParameterSyntax parameter in test.TypeParameterList?.Parameters ?? default)
            names.Add(parameter.Identifier.ValueText);
        foreach (TypeDeclarationSyntax type in test.Ancestors().OfType<TypeDeclarationSyntax>())
        {
            foreach (TypeParameterSyntax parameter in type.TypeParameterList?.Parameters ?? default)
                names.Add(parameter.Identifier.ValueText);
        }

        return names;
    }

    private sealed class Candidate(string key)
    {
        public string Key { get; } = key;

        public bool Name { get; set; }

        public bool Construction { get; set; }

        public bool ActingCall { get; set; }

        // The type texts of its constructions and partial mocks, with their spans (§9.4 step 4).
        public List<(TextSpan Span, string Type)> Types { get; } = [];

        // Spec 003 §3.5's fixed order.
        public List<ClassUnderTestSignal> Signals =>
        [
            .. Name ? [ClassUnderTestSignal.Name] : Array.Empty<ClassUnderTestSignal>(),
            .. Construction ? [ClassUnderTestSignal.Construction] : Array.Empty<ClassUnderTestSignal>(),
            .. ActingCall ? [ClassUnderTestSignal.ActingCall] : Array.Empty<ClassUnderTestSignal>(),
        ];
    }
}
