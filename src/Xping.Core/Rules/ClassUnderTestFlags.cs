// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Facts;
using Xping.Core.Rules.Inputs;

namespace Xping.Core.Rules;

/// <summary>
/// Sets the class-under-test flag on test changes (Spec 018 §5.3): whether a changed production
/// file of the test's language declares the guessed class under test.
/// </summary>
public static class ClassUnderTestFlags
{
    /// <summary>
    /// Returns <paramref name="changes"/> in the same order with <see cref="TestChange.ClassUnderTest"/>
    /// set on each, <c>unchanged</c> included. Pure.
    /// </summary>
    /// <param name="changes">The matcher's test changes.</param>
    /// <param name="production">The changed production files' declared types (<see cref="DeclaredTypes.Read"/>).</param>
    /// <returns>The changes with the flag set.</returns>
    public static IReadOnlyList<TestChange> Apply(IReadOnlyList<TestChange> changes, IReadOnlyList<ProductionTypes> production)
    {
        ArgumentNullException.ThrowIfNull(changes);
        ArgumentNullException.ThrowIfNull(production);
        return [.. changes.Select(c => c with { ClassUnderTest = Flag(c, production) })];
    }

    /// <summary>
    /// The simple name of a guessed type (§5.3 step 2): <c>&lt;…&gt;</c> groups removed, then trailing
    /// <c>?</c>, <c>*</c> and array ranks, then the part after the last <c>.</c> or <c>::</c>.
    /// </summary>
    /// <param name="type">A guessed type, as in the facts.</param>
    /// <returns>Its simple name; empty when nothing is left.</returns>
    public static string SimpleName(string type)
    {
        ArgumentNullException.ThrowIfNull(type);

        StringBuilder text = new(type.Length);
        int depth = 0;
        foreach (char c in type)
        {
            if (c == '<')
                depth++;
            else if (c == '>')
                depth = Math.Max(0, depth - 1);
            else if (depth == 0)
                text.Append(c);
        }

        string name = text.ToString().Trim();
        while (true)
        {
            if (name.EndsWith('?') || name.EndsWith('*'))
            {
                name = name[..^1].TrimEnd();
                continue;
            }

            if (name.EndsWith(']'))
            {
                int open = name.LastIndexOf('[');
                if (open >= 0 && name[(open + 1)..^1].All(c => c is ',' or ' '))
                {
                    name = name[..open].TrimEnd();
                    continue;
                }
            }

            break;
        }

        int dot = name.LastIndexOf('.');
        int colons = name.LastIndexOf("::", StringComparison.Ordinal);
        int start = Math.Max(dot + 1, colons < 0 ? 0 : colons + 2);
        return name[start..].Trim();
    }

    private static ClassUnderTestChange? Flag(TestChange change, IReadOnlyList<ProductionTypes> production)
    {
        TestVersion subject = change.Subject;
        TestVersion? other = ReferenceEquals(subject, change.New) ? change.Old : null;

        List<(string Type, string Name)> guesses = [];
        // An empty type can't be named in the flag; facts never hold one, but they are input.
        if (subject.Test.ClassUnderTest is { Type.Length: > 0 } first)
            guesses.Add((first.Type, SimpleName(first.Type)));
        if (other?.Test.ClassUnderTest is { Type.Length: > 0 } second)
        {
            string name = SimpleName(second.Type);
            if (!guesses.Exists(g => string.Equals(g.Name, name, StringComparison.Ordinal)))
                guesses.Add((second.Type, name));
        }

        if (guesses.Count == 0)
            return null;

        string language = subject.File.Language;
        ProductionTypes[] files =
        [
            .. production.Where(p => string.Equals(p.Language, language, StringComparison.Ordinal)),
        ];

        foreach ((string type, string name) in guesses)
        {
            string[] paths =
            [
                .. files
                    .Where(f => Declares(f, name))
                    .Select(f => f.Path)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ];
            if (paths.Length > 0)
                return new ClassUnderTestChange(type, changed: true, paths);
        }

        // The class may be in a file that wasn't read (Spec 011 §7.3): unknown, never false (§5.4).
        bool unknown = Array.Exists(files, f => !f.Complete);
        return new ClassUnderTestChange(guesses[0].Type, unknown ? null : false, []);
    }

    // An empty name would match a type named "I" through the interface prefix.
    private static bool Declares(ProductionTypes file, string name) =>
        name.Length > 0 && file.Types.Any(t => TypeNames.Matches(name, t));
}
