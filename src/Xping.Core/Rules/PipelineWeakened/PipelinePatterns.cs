// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>What a flag of a test command does (Spec 086 §5.5).</summary>
internal enum FlagEffect
{
    /// <summary>Chooses which tests run.</summary>
    Filter,

    /// <summary>Runs no test.</summary>
    Skip,

    /// <summary>Lets the command pass when tests fail.</summary>
    Ignore,
}

/// <summary>How a flag is written (Spec 086 §5.5).</summary>
internal enum FlagForm
{
    /// <summary>The word, or the word with <c>=value</c> or <c>:value</c>.</summary>
    Word,

    /// <summary>Any word that starts with it; each full name is its own flag.</summary>
    Prefix,

    /// <summary>An MSBuild property (<c>-p:Name=value</c>).</summary>
    Property,

    /// <summary>Followed by the word <c>test</c>.</summary>
    ExcludedTask,
}

/// <summary>One row of §5.5's flag table: the spellings of one flag.</summary>
/// <param name="Runner">The runner.</param>
/// <param name="Effect">What it does.</param>
/// <param name="Form">How it is written.</param>
/// <param name="Names">Its spellings; the first one names it.</param>
internal sealed record FlagPattern(string Runner, FlagEffect Effect, FlagForm Form, params string[] Names);

/// <summary>A flag's use on a command.</summary>
/// <param name="Flag">The flag as written, without a value.</param>
/// <param name="Value">Its value; null when it has none.</param>
/// <param name="Written">The flag as written, with its value.</param>
/// <param name="IsInline">Whether the value is in the same word.</param>
internal sealed record FlagUse(string Flag, string? Value, string Written, bool IsInline);

/// <summary>A flag a command uses.</summary>
/// <param name="Name">Its name, the same for every spelling.</param>
/// <param name="Uses">Its uses, in order.</param>
internal sealed record CommandFlag(string Name, IReadOnlyList<FlagUse> Uses);

/// <summary>§5.5's tables as data, so a row is reviewed on its own (Spec 086, Q9).</summary>
internal static class PipelinePatterns
{
    /// <summary>The input a VSTest task's filter is in.</summary>
    public const string VsTestTaskFilter = "testFiltercriteria";

    /// <summary>The coverlet property.</summary>
    public const string Threshold = "Threshold";

    /// <summary>The GitHub events that run a workflow on a pull request (§5.6).</summary>
    public static IReadOnlyList<string> PullRequestEvents { get; } = ["pull_request", "pull_request_target", "merge_group"];

    /// <summary>The flag table.</summary>
    public static IReadOnlyList<FlagPattern> Flags { get; } =
    [
        new("dotnet", FlagEffect.Filter, FlagForm.Word, "--filter"),
        new("dotnet", FlagEffect.Filter, FlagForm.Prefix, "--filter-"),
        new("dotnet", FlagEffect.Filter, FlagForm.Word, "--treenode-filter"),
        new("dotnet", FlagEffect.Filter, FlagForm.Property, "VSTestTestCaseFilter"),
        new("dotnet", FlagEffect.Skip, FlagForm.Word, "--list-tests", "-t"),
        new("dotnet", FlagEffect.Ignore, FlagForm.Word, "--ignore-exit-code"),

        new("vstest", FlagEffect.Filter, FlagForm.Word, "/TestCaseFilter", "--TestCaseFilter"),
        new("vstest", FlagEffect.Filter, FlagForm.Word, "/Tests", "--Tests"),
        new("vstest", FlagEffect.Filter, FlagForm.Word, VsTestTaskFilter),
        new("vstest", FlagEffect.Skip, FlagForm.Word, "/ListTests", "--ListTests"),

        new("pytest", FlagEffect.Filter, FlagForm.Word, "-k"),
        new("pytest", FlagEffect.Filter, FlagForm.Word, "-m"),
        new("pytest", FlagEffect.Filter, FlagForm.Word, "--deselect"),
        new("pytest", FlagEffect.Filter, FlagForm.Word, "--ignore"),
        new("pytest", FlagEffect.Filter, FlagForm.Word, "--ignore-glob"),
        new("pytest", FlagEffect.Skip, FlagForm.Word, "--collect-only", "--co"),

        new("node", FlagEffect.Filter, FlagForm.Word, "--testNamePattern", "-t"),
        new("node", FlagEffect.Filter, FlagForm.Word, "--testPathPattern", "--testPathPatterns"),
        new("node", FlagEffect.Filter, FlagForm.Word, "--testPathIgnorePatterns"),
        new("node", FlagEffect.Filter, FlagForm.Word, "--exclude"),
        new("node", FlagEffect.Skip, FlagForm.Word, "--listTests"),
        new("node", FlagEffect.Ignore, FlagForm.Word, "--passWithNoTests"),

        new("maven", FlagEffect.Filter, FlagForm.Word, "-Dtest"),
        new("maven", FlagEffect.Filter, FlagForm.Word, "-Dit.test"),
        new("maven", FlagEffect.Filter, FlagForm.Word, "-Dgroups"),
        new("maven", FlagEffect.Filter, FlagForm.Word, "-DexcludedGroups"),
        new("maven", FlagEffect.Skip, FlagForm.Word, "-DskipTests"),
        new("maven", FlagEffect.Skip, FlagForm.Word, "-DskipITs"),
        new("maven", FlagEffect.Skip, FlagForm.Word, "-Dmaven.test.skip"),
        new("maven", FlagEffect.Ignore, FlagForm.Word, "-Dmaven.test.failure.ignore"),
        new("maven", FlagEffect.Ignore, FlagForm.Word, "-DtestFailureIgnore"),

        new("gradle", FlagEffect.Filter, FlagForm.Word, "--tests"),
        new("gradle", FlagEffect.Skip, FlagForm.ExcludedTask, "--exclude-task", "-x"),

        new("go", FlagEffect.Filter, FlagForm.Word, "-run"),
        new("go", FlagEffect.Filter, FlagForm.Word, "-skip"),
        new("go", FlagEffect.Skip, FlagForm.Word, "-list"),
    ];

    private static readonly string[] LiteralFalse = ["false", "False", "FALSE", "no", "No", "NO", "off", "Off", "OFF"];

    private static readonly string[] PropertySwitches = ["-p:", "/p:", "-property:", "--property:", "/property:"];

    /// <summary>Whether a scalar's text is a literal false (§2).</summary>
    /// <param name="text">The text; null is not.</param>
    public static bool IsLiteralFalse(string? text) => text is not null && LiteralFalse.Contains(text, StringComparer.Ordinal);

    /// <summary>Whether a condition is literally false: <c>false</c> or <c>${{ false }}</c>.</summary>
    /// <param name="text">The text; null is not.</param>
    public static bool IsFalseCondition(string? text)
    {
        if (text is null)
            return false;
        string value = text.Trim();
        if (value.StartsWith("${{", StringComparison.Ordinal) && value.EndsWith("}}", StringComparison.Ordinal))
            value = value[3..^2].Trim();
        return IsLiteralFalse(value);
    }

    /// <summary>The flags of one effect a command uses.</summary>
    /// <param name="command">The command.</param>
    /// <param name="effect">The effect.</param>
    /// <returns>The flags, in the table's order.</returns>
    public static IReadOnlyList<CommandFlag> FlagsOf(TestCommand command, FlagEffect effect)
    {
        ArgumentNullException.ThrowIfNull(command);
        List<CommandFlag> result = [];
        foreach (FlagPattern pattern in Flags.Where(f => f.Effect == effect && string.Equals(f.Runner, command.Runner, StringComparison.Ordinal)))
        {
            IEnumerable<(string Name, FlagUse Use)> uses = Uses(pattern, command.Arguments);
            if (effect != FlagEffect.Filter)
                uses = uses.Where(u => !IsLiteralFalse(u.Use.Value));
            result.AddRange(uses
                .GroupBy(u => u.Name, StringComparer.Ordinal)
                .Select(g => new CommandFlag(g.Key, [.. g.Select(u => u.Use)])));
        }

        return result;
    }

    /// <summary>The last value a command gives an MSBuild property.</summary>
    /// <param name="words">The command's words.</param>
    /// <param name="name">The property.</param>
    /// <returns>The value; null when it isn't set.</returns>
    public static string? Property(IReadOnlyList<string> words, string name)
    {
        ArgumentNullException.ThrowIfNull(words);
        return words.Select(w => PropertyIn(w, name)).LastOrDefault(v => v is not null);
    }

    /// <summary>
    /// Whether a coverage threshold went down (§7.1): any comma-separated component lower on head,
    /// or the threshold gone. A component that isn't a number on either side isn't compared.
    /// </summary>
    /// <param name="old">The value on base; null when it has none.</param>
    /// <param name="new">The value on head; null when it has none.</param>
    public static bool IsThresholdLowered(string? old, string? @new)
    {
        if (old is null)
            return false;
        double?[] before = Numbers(old);
        if (@new is null)
            return before.All(n => n is not null);
        return before.Zip(Numbers(@new)).Any(pair => pair.Second < pair.First);
    }

    private static double?[] Numbers(string value) =>
    [
        .. value
            .Replace("%2c", ",", StringComparison.OrdinalIgnoreCase)
            .Split(',')
            .Select(p => double.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out double n) ? n : (double?)null),
    ];

    private static IEnumerable<(string Name, FlagUse Use)> Uses(FlagPattern pattern, IReadOnlyList<string> words)
    {
        // VSTest reads its switches in any case; the other runners don't.
        StringComparison comparison = string.Equals(pattern.Runner, "vstest", StringComparison.Ordinal)
            ? StringComparison.OrdinalIgnoreCase
            : StringComparison.Ordinal;

        for (int i = 0; i < words.Count; i++)
        {
            string word = words[i];
            string? next = i + 1 < words.Count ? words[i + 1] : null;
            switch (pattern.Form)
            {
                case FlagForm.Property:
                    if (PropertyIn(word, pattern.Names[0]) is { } property)
                        yield return (pattern.Names[0], new FlagUse(pattern.Names[0], property, word, IsInline: true));
                    break;
                case FlagForm.ExcludedTask:
                    foreach (string name in pattern.Names)
                    {
                        if (string.Equals(word, name, comparison) && string.Equals(next, "test", StringComparison.Ordinal))
                            yield return (pattern.Names[0], new FlagUse(name, next, $"{word} {next}", IsInline: false));
                        else if (string.Equals(word, name + "=test", comparison))
                            yield return (pattern.Names[0], new FlagUse(name, "test", word, IsInline: true));
                    }

                    break;
                case FlagForm.Prefix:
                    if (word.Length > pattern.Names[0].Length && word.StartsWith(pattern.Names[0], comparison))
                    {
                        FlagUse use = Use(word, word.IndexOfAny(['=', ':']), next);
                        yield return (use.Flag, use);
                    }

                    break;
                default:
                    foreach (string name in pattern.Names)
                    {
                        if (!word.StartsWith(name, comparison))
                            continue;
                        if (word.Length == name.Length)
                            yield return (pattern.Names[0], Use(word, -1, next));
                        else if (word[name.Length] is '=' or ':')
                            yield return (pattern.Names[0], Use(word, name.Length, next));
                    }

                    break;
            }
        }
    }

    private static FlagUse Use(string word, int separator, string? next) =>
        separator >= 0
            ? new FlagUse(word[..separator], word[(separator + 1)..], word, IsInline: true)
            : new FlagUse(word, next, next is null ? word : $"{word} {next}", IsInline: false);

    // `-p:A=1;Threshold=80`: a comma separates properties too, when a name and `=` follow it.
    private static string? PropertyIn(string word, string name)
    {
        string? prefix = PropertySwitches.FirstOrDefault(p => word.StartsWith(p, StringComparison.OrdinalIgnoreCase));
        if (prefix is null)
            return null;

        string? value = null;
        foreach (string part in word[prefix.Length..].Split(';'))
        {
            bool inProperty = false;
            foreach (string piece in part.Split(','))
            {
                int equals = piece.IndexOf('=', StringComparison.Ordinal);
                if (inProperty && equals < 0)
                {
                    value += "," + piece;
                    continue;
                }

                inProperty = equals >= 0 && string.Equals(piece[..equals].Trim(), name, StringComparison.OrdinalIgnoreCase);
                if (inProperty)
                    value = piece[(equals + 1)..];
            }
        }

        // `-p:Threshold=\"80,70\"`: the quotes are MSBuild's, not the value's.
        return value is ['"', .. var quoted, '"'] ? quoted : value;
    }
}
