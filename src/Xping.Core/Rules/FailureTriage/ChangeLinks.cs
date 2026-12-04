// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using Xping.Core.Rules.Inputs;
using Xping.Session.Identity;
using Xping.Session.Models.Executions;

namespace Xping.Core.Rules.FailureTriage;

/// <summary>How a failing test relates to the diff (Spec 032 §7), strongest first.</summary>
internal enum LinkKind
{
    /// <summary>The test itself changed.</summary>
    TestChanged,

    /// <summary>The test's guessed class under test changed (Spec 018 §5).</summary>
    ClassUnderTestChanged,

    /// <summary>The test's file is in the diff.</summary>
    TestFileChanged,

    /// <summary>A changed production file is named after the test class.</summary>
    NamesChangedFile,
}

/// <summary>A link to the diff.</summary>
/// <param name="Kind">Which link.</param>
/// <param name="Change">The matching change it came from; null for a link without one.</param>
/// <param name="Paths">The paths behind it, ordinal.</param>
internal sealed record ChangeLink(LinkKind Kind, TestChange? Change, IReadOnlyList<string> Paths);

/// <summary>A failing test's change link (Spec 032 §7).</summary>
/// <param name="Linked">True with a link, false without; null when the inputs aren't there.</param>
/// <param name="Link">The link; null when there is none.</param>
/// <param name="FirstMatching">The first matching change in §7's order; null when none.</param>
internal sealed record LinkResult(bool? Linked, ChangeLink? Link, TestChange? FirstMatching)
{
    /// <summary>The link is unknown.</summary>
    public static LinkResult Unknown { get; } = new(null, null, null);
}

/// <summary>Links a failing test to the diff (Spec 032 §7).</summary>
internal static class ChangeLinks
{
    private static readonly string[] TestSuffixes = ["Tests", "Test", "Specs", "Spec"];

    /// <summary>The link of a failing execution.</summary>
    /// <param name="key">The group's key.</param>
    /// <param name="execution">The failure attempt's execution.</param>
    /// <param name="changes">The context's test changes; null when not available.</param>
    /// <param name="files">The context's changed files; null when not available.</param>
    /// <returns>The link.</returns>
    public static LinkResult Of(
        string key,
        TestExecution execution,
        IReadOnlyList<TestChange>? changes,
        IReadOnlyList<ChangedFile>? files)
    {
        if (changes is null || files is null)
            return LinkResult.Unknown;

        string declaration = IdentityKeys.DeclarationKey(key);

        // Spec 004 §6.1: the first by path, name and ordinal, so list order never matters. Merged
        // pieces share one new version; their old versions break the tie.
        TestChange[] matching =
        [
            .. changes
                .Where(c => c.New is { } version && DeclarationKeys.Of(version.Test).Contains(declaration, StringComparer.Ordinal))
                .OrderBy(c => c.New!.Path, StringComparer.Ordinal)
                .ThenBy(c => c.New!.Test.Name, StringComparer.Ordinal)
                .ThenBy(c => c.New!.Ordinal)
                .ThenBy(c => c.Old?.Path, StringComparer.Ordinal)
                .ThenBy(c => c.Old?.Test.Name, StringComparer.Ordinal)
                .ThenBy(c => c.Old?.Ordinal),
        ];
        TestChange? first = matching.Length > 0 ? matching[0] : null;

        if (Array.Find(matching, c => c.Kind != TestChangeKind.Unchanged) is { } changed)
            return new LinkResult(true, new ChangeLink(LinkKind.TestChanged, changed, [changed.New!.Path]), first);
        if (Array.Find(matching, c => c.ClassUnderTest?.Changed == true) is { } flagged)
            return new LinkResult(true, new ChangeLink(LinkKind.ClassUnderTestChanged, flagged, flagged.ClassUnderTest!.Paths), first);
        if (first is not null)
            return new LinkResult(true, new ChangeLink(LinkKind.TestFileChanged, first, [first.New!.Path]), first);

        if (execution.Identity.Source?.File is { } source
            && files.Any(f => string.Equals(f.File.Path, source, StringComparison.Ordinal)))
        {
            return new LinkResult(true, new ChangeLink(LinkKind.TestFileChanged, null, [source]), null);
        }

        foreach (string name in ClassNames(execution.Identity.FullyQualifiedName, execution.Identity.ConcreteClass))
        {
            string[] paths =
            [
                .. files
                    .Where(f => f.Role == FileRole.Production && string.Equals(Stem(f.File.Path), name, StringComparison.Ordinal))
                    .Select(f => f.File.Path)
                    .Distinct(StringComparer.Ordinal)
                    .Order(StringComparer.Ordinal),
            ];
            if (paths.Length > 0)
                return new LinkResult(true, new ChangeLink(LinkKind.NamesChangedFile, null, paths), null);
        }

        return new LinkResult(false, null, null);
    }

    /// <summary>
    /// The test class names a production file may be named after (§7), innermost nested class
    /// first, each without one trailing <c>Tests</c>, <c>Test</c>, <c>Specs</c> or <c>Spec</c>.
    /// </summary>
    /// <param name="fullyQualifiedName">The execution's fully qualified name.</param>
    /// <param name="concreteClass">The execution's concrete class; null when none.</param>
    /// <returns>The names; empty when the run name has no class part.</returns>
    public static IReadOnlyList<string> ClassNames(string fullyQualifiedName, string? concreteClass)
    {
        string runName = IdentityKeys.RunName(fullyQualifiedName, concreteClass);
        int dot = LastDotOutsideGroups(runName);
        if (dot < 0)
            return [];

        string classPart = WithoutGenerics(runName[..dot]);
        string[] segments = classPart[(classPart.LastIndexOf('.') + 1)..].Split('+');
        List<string> names = [];
        for (int i = segments.Length - 1; i >= 0; i--)
        {
            string name = WithoutSuffix(segments[i]);
            if (name.Length > 0)
                names.Add(name);
        }

        return names;
    }

    private static string WithoutSuffix(string name)
    {
        foreach (string suffix in TestSuffixes)
        {
            if (name.EndsWith(suffix, StringComparison.Ordinal))
                return name[..^suffix.Length];
        }

        return name;
    }

    private static int LastDotOutsideGroups(string text)
    {
        int depth = 0;
        int last = -1;
        for (int i = 0; i < text.Length; i++)
        {
            switch (text[i])
            {
                case '<' or '[':
                    depth++;
                    break;
                case '>' or ']':
                    depth = Math.Max(0, depth - 1);
                    break;
                case '.' when depth == 0:
                    last = i;
                    break;
            }
        }

        return last;
    }

    // Drops <…> and […] groups and a `n arity.
    private static string WithoutGenerics(string text)
    {
        StringBuilder kept = new(text.Length);
        int depth = 0;
        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];
            if (c is '<' or '[')
            {
                depth++;
                continue;
            }

            if (c is '>' or ']')
            {
                depth = Math.Max(0, depth - 1);
                continue;
            }

            if (depth > 0)
                continue;

            if (c == '`')
            {
                while (i + 1 < text.Length && char.IsAsciiDigit(text[i + 1]))
                    i++;
                continue;
            }

            kept.Append(c);
        }

        return kept.ToString();
    }

    // The file name without its last extension.
    private static string Stem(string path)
    {
        string name = path[(path.LastIndexOf('/') + 1)..];
        int dot = name.LastIndexOf('.');
        return dot < 0 ? name : name[..dot];
    }
}
