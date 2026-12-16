// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Core.Rerun;

/// <summary>Re-runs of <c>dotnet test</c>: with VSTest (Spec 081 §5) and with MTP (§6).</summary>
internal static class DotnetTestPlans
{
    private const string FilterSpecials = "\\()&|=!~";

    /// <summary>Plans the re-run.</summary>
    /// <param name="request">The request; its command is <c>dotnet test</c>.</param>
    /// <param name="detected">Where its arguments start, and which of the two it runs.</param>
    /// <param name="tests">The runnable tests, one per key.</param>
    /// <param name="skipped">The tests skipped so far.</param>
    /// <returns>The plan.</returns>
    public static RerunPlan Plan(
        RerunRequest request, DetectedRunner detected, IReadOnlyList<RerunTest> tests, List<RerunSkip> skipped)
    {
        SortedDictionary<string, List<string>> keysByRunName = new(StringComparer.Ordinal);
        foreach (RerunTest test in tests)
        {
            RunName name = RunName.Of(test);
            if (!name.HasMethod)
                skipped.Add(new RerunSkip(test.Key, RerunSkipReason.CustomName));
            else if (keysByRunName.TryGetValue(name.Name, out List<string>? keys))
                keys.Add(test.Key);
            else
                keysByRunName.Add(name.Name, [test.Key]);
        }

        DotnetTestArgv argv = DotnetTestArgv.Parse(request.Command, detected);
        List<RerunInvocation> invocations = [];
        List<string> batch = [];
        foreach (string name in keysByRunName.Keys.Where(n => !HasFixtureArguments(n)))
        {
            if (Fits([.. batch, name]))
            {
                batch.Add(name);
                continue;
            }

            Close();
            Start(name);
        }

        Close();
        foreach (string name in keysByRunName.Keys.Where(HasFixtureArguments))
        {
            Start(name);
            Close();
        }

        return new RerunPlan(
            detected.Runner, invocations, [.. skipped.OrderBy(s => s.Key, StringComparer.Ordinal)], null);

        bool Fits(IReadOnlyList<string> names) => Commands(names).All(c => CommandLines.Fits(c.Argv));

        void Start(string name)
        {
            if (Fits([name]))
                batch.Add(name);
            else
                skipped.AddRange(keysByRunName[name].Select(k => new RerunSkip(k, RerunSkipReason.TooLong)));
        }

        void Close()
        {
            if (batch.Count == 0)
                return;

            string[] keys = [.. batch.SelectMany(n => keysByRunName[n]).Order(StringComparer.Ordinal)];
            invocations.AddRange(Commands(batch).Select(c => new RerunInvocation(
                c.Argv, c.Directory, RerunScope.Method, keys, CommandLines.IsCmdSafe(c.Argv))));
            batch.Clear();
        }

        // The batch's command lines, with the results directories they would get.
        List<(IReadOnlyList<string> Argv, string Directory)> Commands(IReadOnlyList<string> names)
        {
            List<(IReadOnlyList<string> Argv, string Directory)> commands = [];
            foreach (IReadOnlyList<string> options in argv.Options(names))
            {
                string directory = string.Create(
                    CultureInfo.InvariantCulture, $"{request.ResultsDirectory}/{invocations.Count + commands.Count + 1}");
                commands.Add((argv.With(options, directory), directory));
            }

            return commands;
        }
    }

    /// <summary>The filter selecting every case of each run name (Spec 081 §5.1).</summary>
    /// <param name="runNames">The run names.</param>
    /// <param name="throughMsBuild">
    /// Whether the filter reaches the runner as an MSBuild property, which reads <c>,</c>, <c>;</c> and
    /// <c>"</c> as syntax.
    /// </param>
    /// <returns>The filter.</returns>
    public static string Filter(IReadOnlyList<string> runNames, bool throughMsBuild) =>
        string.Join('|', runNames.Select(runName =>
        {
            string clause = "FullyQualifiedName=" + Escape(runName);
            return throughMsBuild
                ? clause
                    .Replace("%", "%25", StringComparison.Ordinal)
                    .Replace(",", "%2C", StringComparison.Ordinal)
                    .Replace(";", "%3B", StringComparison.Ordinal)
                    .Replace("\"", "%22", StringComparison.Ordinal)
                : clause;
        }));

    // NUnit's adapter crashes on some of them ('(', a string holding a quote), and takes every other
    // test of the filter with it. So each such run name gets a batch of its own.
    private static bool HasFixtureArguments(string runName) => runName.AsSpan().ContainsAny("()\"");

    private static string Escape(string runName)
    {
        StringBuilder escaped = new(runName.Length);
        foreach (char c in runName)
        {
            if (FilterSpecials.Contains(c, StringComparison.Ordinal))
                escaped.Append('\\');
            escaped.Append(c);
        }

        return escaped.ToString();
    }
}
