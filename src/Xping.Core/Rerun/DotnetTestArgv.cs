// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.Core.Rerun;

/// <summary>
/// A team's <c>dotnet test</c> command without the options a re-run replaces (Spec 081 §5.2, §6).
/// </summary>
internal sealed partial class DotnetTestArgv
{
    private const string Separator = "--";
    private const int Kept = -1;

    // They would compete with the added directory and filter.
    private static readonly string[] ReplacedSettings =
        ["RunConfiguration.ResultsDirectory=", "RunConfiguration.TestCaseFilter="];

    // Options whose value may name a .dll or .exe that is no test binary.
    private static readonly string[] PathOptions =
        ["-e", "--environment", "-d", "--diag", "--test-adapter-path", "-s", "--settings", "-o", "--output", "--artifacts-path"];

    private readonly bool _mtp;
    private readonly string[] _head;
    private readonly string[] _tail;
    private readonly bool _noBuild;
    private readonly bool _prebuilt;

    private DotnetTestArgv(bool mtp, string[] start, string[] head, string[] tail)
    {
        _mtp = mtp;
        _head = [.. start, .. head];
        _tail = tail;
        _noBuild = head.Any(t => OptionName(t) == "--no-build");
        _prebuilt = mtp ? head.Any(t => OptionName(t) == "--test-modules") : HasBinary(head);
    }

    /// <summary>Reads a command.</summary>
    /// <param name="command">The wrapped argv.</param>
    /// <param name="detected">Where its arguments start, and which runner it has.</param>
    /// <returns>The command.</returns>
    public static DotnetTestArgv Parse(IReadOnlyList<string> command, DetectedRunner detected)
    {
        bool mtp = detected.Runner == RerunRunner.DotnetTestMtp;
        string[] start = [.. command.Take(detected.ArgumentsStart)];
        string[] arguments = [.. command.Skip(detected.ArgumentsStart)];
        int separator = Array.IndexOf(arguments, Separator);
        string[] head = separator < 0 ? arguments : arguments[..separator];
        string[] tail = separator < 0 ? [] : arguments[(separator + 1)..];
        if (!mtp)
            tail = [.. tail.Where(t => !ReplacedSettings.Any(s => t.StartsWith(s, StringComparison.OrdinalIgnoreCase)))];

        // What follows "--" reaches MTP's applications like any other option.
        return mtp
            ? new DotnetTestArgv(mtp, start, WithoutReplacedOptions(head, mtp), WithoutReplacedOptions(tail, mtp))
            : new DotnetTestArgv(mtp, start, WithoutReplacedOptions(head, mtp), tail);
    }

    /// <summary>The filter and report options of each invocation that re-runs a batch.</summary>
    /// <param name="runNames">The batch's run names.</param>
    /// <returns>One list per invocation: one with VSTest, two with MTP.</returns>
    public IReadOnlyList<IReadOnlyList<string>> Options(IReadOnlyList<string> runNames) => _mtp
        ?
        [
            // MSTest and NUnit read the first, xUnit the second; each rejects the other.
            ["--filter", DotnetTestPlans.Filter(runNames, throughMsBuild: false), "--report-trx"],
            ["--filter-method", .. runNames, "--report-xunit-junit"],
        ]
        // Given a binary, dotnet test hands the filter to vstest.console without MSBuild.
        : [["--filter", DotnetTestPlans.Filter(runNames, throughMsBuild: !_prebuilt), "--logger", "trx"]];

    /// <summary>The command with options added.</summary>
    /// <param name="options">One invocation's <see cref="Options"/>.</param>
    /// <param name="resultsDirectory">Its results directory.</param>
    /// <returns>The argv.</returns>
    public IReadOnlyList<string> With(IReadOnlyList<string> options, string resultsDirectory) =>
    [
        .. _head,
        .. _noBuild || _prebuilt ? (string[])[] : ["--no-build"],
        .. options,
        "--results-directory", resultsDirectory,
        .. _tail.Length == 0 ? (string[])[] : [Separator, .. _tail],
    ];

    private static string[] WithoutReplacedOptions(string[] tokens, bool mtp)
    {
        List<string> kept = [];
        for (int i = 0; i < tokens.Length; i++)
        {
            string token = tokens[i];
            string? next = tokens.ElementAtOrDefault(i + 1);
            string name = OptionName(token);
            bool inline = name.Length < token.Length;

            if (MsBuildProperty().Match(token) is { Success: true } property)
            {
                bool separate = !property.Groups["value"].Success;
                string value = separate ? next ?? "" : property.Groups["value"].Value;
                string rest = string.Join(';', value.Split(';').Where(p => !IsCoverage(p)));
                if (separate && next is not null)
                    i++;
                if (rest == value || rest.Length > 0)
                    kept.AddRange(separate ? next is null ? [token] : [token, rest] : [token[..^value.Length] + rest]);
                continue;
            }

            if (!mtp && name is ("--logger" or "-l"))
            {
                string? logger = inline ? token[(name.Length + 1)..] : next;
                bool keep = logger is not null && IsConsoleLogger(logger);
                if (keep)
                    kept.Add(token);
                if (!inline && next is not null)
                {
                    i++;
                    if (keep)
                        kept.Add(next);
                }

                continue;
            }

            int values = mtp ? MtpValues(name) : name is "--filter" or "--results-directory" ? 1 : Kept;
            if (values == Kept)
            {
                kept.Add(token);
                continue;
            }

            if (inline && values == 1)
                values = 0;
            for (; values > 0 && i + 1 < tokens.Length && !(mtp && tokens[i + 1].StartsWith('-')); values--)
                i++;
        }

        return [.. kept];
    }

    // How many values a replaced MTP option takes; Kept for an option that stays. A project or
    // solution path may follow, so a single-value option never takes a second token.
    private static int MtpValues(string name) =>
        name is "--filter" or "--treenode-filter" or "--results-directory" ? 1
        : name.StartsWith("--filter-", StringComparison.Ordinal) ? int.MaxValue
        : name.StartsWith("--report-", StringComparison.Ordinal) ? name.EndsWith("-filename", StringComparison.Ordinal) ? 1 : 0
        : name is "--coverage" or "--coverlet" ? 0
        : name.StartsWith("--coverage-", StringComparison.Ordinal) || name.StartsWith("--coverlet-", StringComparison.Ordinal) ? 1
        : Kept;

    // Coverage of the failed tests alone would overwrite the first run's file.
    private static bool IsCoverage(string property)
    {
        string name = property.Split('=')[0].Trim();
        return name.Equals("CollectCoverage", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("Coverlet", StringComparison.OrdinalIgnoreCase);
    }

    private static bool HasBinary(string[] head)
    {
        for (int i = 0; i < head.Length; i++)
        {
            if (PathOptions.Contains(head[i], StringComparer.Ordinal))
                i++;
            else if (IsBinary(head[i]))
                return true;
        }

        return false;
    }

    [GeneratedRegex("^(--?|/)(p|property)([:=](?<value>.*))?\\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.ExplicitCapture | RegexOptions.Singleline)]
    private static partial Regex MsBuildProperty();

    // The option of "--opt", "--opt=value" or "--opt:value"; a token that is no option as it is.
    private static string OptionName(string token)
    {
        int end = token.StartsWith('-') ? token.AsSpan().IndexOfAny('=', ':') : -1;
        return end < 0 ? token : token[..end];
    }

    private static bool IsConsoleLogger(string value) =>
        string.Equals(value.Split(';')[0].Trim(), "console", StringComparison.OrdinalIgnoreCase);

    private static bool IsBinary(string token) =>
        !token.StartsWith('-')
        && (token.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)
            || token.EndsWith(".exe", StringComparison.OrdinalIgnoreCase));
}
