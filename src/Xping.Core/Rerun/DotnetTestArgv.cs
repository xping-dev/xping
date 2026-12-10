// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rerun;

/// <summary>
/// A team's <c>dotnet test</c> command without the options a re-run replaces (Spec 081 §5.2, §6).
/// </summary>
internal sealed class DotnetTestArgv
{
    private const string Separator = "--";

    // They would compete with the added directory and filter.
    private static readonly string[] ReplacedSettings =
        ["RunConfiguration.ResultsDirectory=", "RunConfiguration.TestCaseFilter="];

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
        _prebuilt = mtp ? head.Any(t => OptionName(t) == "--test-modules") : head.Any(IsBinary);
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

        return new DotnetTestArgv(mtp, start, mtp ? WithoutMtpOptions(head) : WithoutVSTestOptions(head), tail);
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

    private static string[] WithoutVSTestOptions(string[] head)
    {
        List<string> kept = [];
        for (int i = 0; i < head.Length; i++)
        {
            string name = OptionName(head[i]);
            bool logger = name is "--logger" or "-l";
            if (!logger && name is not ("--filter" or "--results-directory"))
            {
                kept.Add(head[i]);
                continue;
            }

            bool inline = name.Length < head[i].Length;
            string? value = inline ? head[i][(name.Length + 1)..] : head.ElementAtOrDefault(i + 1);
            if (logger && value is not null && IsConsoleLogger(value))
            {
                kept.Add(head[i]);
                if (!inline)
                    kept.Add(value);
            }

            if (!inline)
                i++;
        }

        return [.. kept];
    }

    // MTP mode has no positional arguments, so every value up to the next option is the removed one's.
    private static string[] WithoutMtpOptions(string[] head)
    {
        List<string> kept = [];
        bool removing = false;
        foreach (string token in head)
        {
            if (token.StartsWith('-'))
            {
                string name = OptionName(token);
                removing = name is "--filter" or "--treenode-filter" or "--results-directory"
                    || name.StartsWith("--filter-", StringComparison.Ordinal)
                    || name.StartsWith("--report-", StringComparison.Ordinal);
            }

            if (!removing)
                kept.Add(token);
        }

        return [.. kept];
    }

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
