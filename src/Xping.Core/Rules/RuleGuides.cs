// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Frozen;

namespace Xping.Core.Rules;

/// <summary>
/// The Markdown guide of each rule, embedded from <c>Rules/Guides/XPnnn.md</c> (Spec 046 §3.4).
/// SARIF ships parts of it as offline help, and the docs generator renders it into the rule page.
/// </summary>
public static class RuleGuides
{
    private const string ResourcePrefix = "Xping.Core.Rules.Guides.";
    private const string ResourceSuffix = ".md";

    /// <summary>The section headings, indexed by <see cref="RuleGuideSection"/>.</summary>
    internal static IReadOnlyList<string> Headings { get; } =
        ["What it finds", "Why it matters", "Examples", "Not flagged", "How to fix"];

    private static readonly Lazy<FrozenDictionary<string, IReadOnlyList<string>>> Guides = new(LoadEmbedded);

    /// <summary>The rule IDs that have an embedded guide, ordinal.</summary>
    internal static IReadOnlyList<string> RuleIds => [.. Guides.Value.Keys.Order(StringComparer.Ordinal)];

    /// <summary>A section of a rule's guide.</summary>
    /// <param name="ruleId">A catalog rule ID such as <c>XP001</c>.</param>
    /// <param name="section">The section.</param>
    /// <returns>The section's Markdown without its heading, trimmed, with LF line ends.</returns>
    /// <exception cref="ArgumentException">The rule has no guide: a bug, since every rule ships one.</exception>
    public static string Section(string ruleId, RuleGuideSection section)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        if (!Enum.IsDefined(section))
            throw new ArgumentOutOfRangeException(nameof(section), section, "Not a guide section.");

        return Guides.Value.TryGetValue(ruleId, out IReadOnlyList<string>? sections)
            ? sections[(int)section]
            : throw new ArgumentException($"Rule {ruleId} has no guide.", nameof(ruleId));
    }

    /// <summary>
    /// Splits a guide into its five sections. Headings are lines starting with <c>## </c> outside
    /// fenced code blocks; they must be exactly <see cref="Headings"/>, in order, with nothing but
    /// blank lines before the first and no level-1 heading anywhere.
    /// </summary>
    /// <param name="ruleId">The rule, for error messages.</param>
    /// <param name="markdown">The guide's text.</param>
    /// <returns>Each section's trimmed body, in <see cref="RuleGuideSection"/> order.</returns>
    /// <exception cref="InvalidDataException">The guide doesn't have the fixed sections.</exception>
    internal static IReadOnlyList<string> Parse(string ruleId, string markdown)
    {
        ArgumentNullException.ThrowIfNull(ruleId);
        ArgumentNullException.ThrowIfNull(markdown);

        // CRLF from a Windows checkout must not reach SARIF help.markdown (Spec 046 §7.2).
        string[] lines = markdown.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        List<string> headings = [];
        List<List<string>> bodies = [];
        Fence? fence = null;

        for (int i = 0; i < lines.Length; i++)
        {
            string line = lines[i];
            if (fence is { } open)
            {
                if (open.Closes(line))
                    fence = null;
            }
            else if (Fence.Opens(line) is { } opened)
            {
                fence = opened;
            }
            else if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                headings.Add(line[3..].Trim());
                bodies.Add([]);
                continue;
            }
            else if (line.StartsWith("# ", StringComparison.Ordinal) || line == "#")
            {
                throw Invalid(ruleId, $"line {i + 1} is a level-1 heading; the page renders its own");
            }

            if (bodies.Count == 0)
            {
                if (!string.IsNullOrWhiteSpace(line))
                    throw Invalid(ruleId, $"line {i + 1} comes before the first section");
            }
            else
            {
                bodies[^1].Add(line);
            }
        }

        if (fence is not null)
            throw Invalid(ruleId, "a code fence is not closed");
        if (!headings.SequenceEqual(Headings, StringComparer.Ordinal))
        {
            throw Invalid(ruleId,
                $"the sections are [{string.Join(", ", headings)}], not [{string.Join(", ", Headings)}]");
        }

        return [.. bodies.Select(body => string.Join('\n', body).Trim())];
    }

    private static FrozenDictionary<string, IReadOnlyList<string>> LoadEmbedded()
    {
        System.Reflection.Assembly assembly = typeof(RuleGuides).Assembly;
        Dictionary<string, IReadOnlyList<string>> guides = new(StringComparer.Ordinal);
        foreach (string name in assembly.GetManifestResourceNames())
        {
            if (!name.StartsWith(ResourcePrefix, StringComparison.Ordinal)
                || !name.EndsWith(ResourceSuffix, StringComparison.Ordinal))
            {
                continue;
            }

            string ruleId = name[ResourcePrefix.Length..^ResourceSuffix.Length];
            using Stream stream = assembly.GetManifestResourceStream(name)
                ?? throw new InvalidOperationException($"{name} is not embedded.");
            using StreamReader reader = new(stream);
            guides.Add(ruleId, Parse(ruleId, reader.ReadToEnd()));
        }

        return guides.ToFrozenDictionary(StringComparer.Ordinal);
    }

    private static InvalidDataException Invalid(string ruleId, string reason) =>
        new($"The guide of {ruleId} is not valid: {reason}.");

    /// <summary>A CommonMark code fence: three or more backticks or tildes, indented at most three spaces.</summary>
    private readonly record struct Fence(char Marker, int Length)
    {
        public static Fence? Opens(string line)
        {
            string text = Unindent(line);
            if (text.Length < 3 || (text[0] != '`' && text[0] != '~'))
                return null;

            char marker = text[0];
            int length = Run(text, marker);
            if (length < 3)
                return null;

            // A backtick fence's info string can't hold a backtick (CommonMark §4.5).
            return marker == '`' && text.IndexOf('`', length) >= 0 ? null : new Fence(marker, length);
        }

        public bool Closes(string line)
        {
            string text = Unindent(line);
            int length = Run(text, Marker);
            return length >= Length && text[length..].Trim().Length == 0;
        }

        private static string Unindent(string line)
        {
            int spaces = 0;
            while (spaces < line.Length && spaces < 4 && line[spaces] == ' ')
                spaces++;
            return spaces > 3 ? string.Empty : line[spaces..];
        }

        private static int Run(string text, char marker)
        {
            int length = 0;
            while (length < text.Length && text[length] == marker)
                length++;
            return length;
        }
    }
}
