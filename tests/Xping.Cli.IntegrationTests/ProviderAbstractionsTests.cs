// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text;
using System.Text.RegularExpressions;
using Xping.Testing;

namespace Xping.Cli.IntegrationTests;

/// <summary>
/// The provider contract holds no provider's variable names (Spec 008 §13): each reader lives in its
/// provider's project.
/// </summary>
public sealed partial class ProviderAbstractionsTests
{
    [Fact]
    public void NoProviderSpecificCodeInAbstractions()
    {
        string root = RepositoryPaths.Combine("src", "Xping.Providers.Abstractions");
        var offenders = Directory.EnumerateFiles(root, "*.cs", SearchOption.AllDirectories)
            .Where(file => !IsBuildOutput(root, file))
            .SelectMany(file => StringLiterals(File.ReadAllText(file))
                .Where(literal => ProviderVariable().IsMatch(literal))
                .Select(literal => $"{Path.GetRelativePath(root, file)}: \"{literal}\""))
            .ToList();

        Assert.Empty(offenders);
    }

    [Theory]
    [InlineData("var a = \"GITHUB_SHA\";", "GITHUB_SHA")]
    [InlineData("var a = @\"x \"\"CI_JOB_ID\"\"\";", "x \"CI_JOB_ID\"")]
    [InlineData("var a = $\"{b}SYSTEM_X\";", "{b}SYSTEM_X")]
    [InlineData("var a = \"\"\"\n  BUILD_X\n  \"\"\";", "\n  BUILD_X\n  ")]
    [InlineData("// \"GITHUB_SHA\"\nvar a = 1;", null)]
    [InlineData("/* \"TF_BUILD\" */ var c = '\"';", null)]
    public void LiteralsAreFoundAndCommentsSkipped(string source, string? literal)
    {
        ArgumentNullException.ThrowIfNull(source);
        List<string> expected = literal is null ? [] : [literal];

        Assert.Equal(expected, StringLiterals(source));
    }

    [Theory]
    [InlineData("GITHUB_SHA", true)]
    [InlineData("TF_BUILD", true)]
    [InlineData("XPING_CI_THING", false)]
    [InlineData("XPING_HISTORY_TOKEN", false)]
    public void TheProviderPrefixesAreMatched(string literal, bool matches) =>
        Assert.Equal(matches, ProviderVariable().IsMatch(literal));

    private static bool IsBuildOutput(string root, string file)
    {
        string first = Path.GetRelativePath(root, file).Split(Path.DirectorySeparatorChar)[0];
        return first is "bin" or "obj";
    }

    // The contents of every string literal in C# source; comments and char literals are skipped.
    private static List<string> StringLiterals(string source)
    {
        List<string> literals = [];
        int i = 0;
        while (i < source.Length)
        {
            char c = source[i];
            if (c == '/' && At(source, i + 1) == '/')
            {
                i = source.IndexOf('\n', i) is var end and >= 0 ? end : source.Length;
            }
            else if (c == '/' && At(source, i + 1) == '*')
            {
                i = source.IndexOf("*/", i + 2, StringComparison.Ordinal) is var end and >= 0 ? end + 2 : source.Length;
            }
            else if (c == '\'')
            {
                i++;
                while (i < source.Length && source[i] != '\'')
                    i += source[i] == '\\' ? 2 : 1;
                i++;
            }
            else if (c == '"')
            {
                bool verbatim = PrefixHas(source, i, '@');
                int quotes = 0;
                while (At(source, i + quotes) == '"')
                    quotes++;

                if (quotes >= 3)
                {
                    string close = new('"', quotes);
                    int end = source.IndexOf(close, i + quotes, StringComparison.Ordinal);
                    end = end < 0 ? source.Length : end;
                    literals.Add(source[(i + quotes)..end]);
                    i = end + quotes;
                }
                else if (quotes == 2)
                {
                    literals.Add(string.Empty);
                    i += 2;
                }
                else
                {
                    var text = new StringBuilder();
                    i++;
                    while (i < source.Length)
                    {
                        if (verbatim && source[i] == '"' && At(source, i + 1) == '"')
                        {
                            text.Append('"');
                            i += 2;
                        }
                        else if (source[i] == '"')
                        {
                            break;
                        }
                        else if (!verbatim && source[i] == '\\')
                        {
                            text.Append(source, i, Math.Min(2, source.Length - i));
                            i += 2;
                        }
                        else
                        {
                            text.Append(source[i++]);
                        }
                    }

                    literals.Add(text.ToString());
                    i++;
                }
            }
            else
            {
                i++;
            }
        }

        return literals;
    }

    private static char At(string source, int index) => index < source.Length ? source[index] : '\0';

    // @"…", $@"…", @$"…".
    private static bool PrefixHas(string source, int quote, char prefix) =>
        (quote >= 1 && source[quote - 1] == prefix) || (quote >= 2 && source[quote - 2] == prefix && source[quote - 1] == '$');

    [GeneratedRegex(@"(?<![A-Za-z0-9_])(GITHUB_|CI_|SYSTEM_|BUILD_|TF_BUILD)", RegexOptions.CultureInvariant)]
    private static partial Regex ProviderVariable();
}
