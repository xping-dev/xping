// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.Core.Rerun;

/// <summary>The runner a command starts.</summary>
/// <param name="Runner">The runner.</param>
/// <param name="Program">The program, as diagnostics name it; null when there is no command.</param>
/// <param name="ArgumentsStart">Where the arguments after <c>dotnet test</c> start; 0 for other runners.</param>
internal sealed record DetectedRunner(RerunRunner Runner, string? Program, int ArgumentsStart);

/// <summary>Finds the runner in a command's argv (Spec 081 §4).</summary>
internal static partial class RunnerDetection
{
    private static readonly string[][] Launchers =
        [["npx"], ["pnpm", "exec"], ["yarn"], ["bunx"], ["uv", "run"], ["poetry", "run"], ["pipenv", "run"]];

    /// <summary>Detects the runner.</summary>
    /// <param name="command">The wrapped argv.</param>
    /// <param name="mode">What <c>dotnet test</c> runs tests with.</param>
    /// <returns>The runner; <c>Program</c> is null when the command is empty.</returns>
    public static DetectedRunner Detect(IReadOnlyList<string> command, DotnetTestMode mode)
    {
        int start = LauncherLength(command);
        if (start >= command.Count)
            return new DetectedRunner(RerunRunner.Unknown, null, 0);

        string shown = string.Join(' ', command.Take(start + 1).Select(FileName));
        string? first = command.ElementAtOrDefault(start + 1);

        string name = ProgramName(command[start]);
        if (name == "dotnet" && first == "test")
        {
            RerunRunner dotnet = mode == DotnetTestMode.Mtp ? RerunRunner.DotnetTestMtp : RerunRunner.DotnetTestVSTest;
            return new DetectedRunner(dotnet, shown, start + 2);
        }

        RerunRunner runner = name switch
        {
            "pytest" or "py.test" => RerunRunner.Pytest,
            "mvn" or "mvnw" => RerunRunner.Maven,
            "gradle" or "gradlew" => RerunRunner.Gradle,
            "jest" => RerunRunner.Jest,
            "vitest" => RerunRunner.Vitest,
            _ when PythonPattern().IsMatch(name) && first == "-m" && command.ElementAtOrDefault(start + 2) == "pytest"
                => RerunRunner.Pytest,
            _ => RerunRunner.Unknown,
        };
        return new DetectedRunner(runner, shown, 0);
    }

    // How many tokens of the command are a launcher prefix.
    private static int LauncherLength(IReadOnlyList<string> command)
    {
        foreach (string[] launcher in Launchers)
        {
            if (command.Count >= launcher.Length
                && ProgramName(command[0]) == launcher[0]
                && command.Skip(1).Take(launcher.Length - 1).SequenceEqual(launcher.Skip(1), StringComparer.Ordinal))
            {
                return launcher.Length;
            }
        }

        return 0;
    }

    private static string FileName(string path) => path[(path.AsSpan().LastIndexOfAny('/', '\\') + 1)..];

    // Compared without case and without the extensions Windows starts programs by.
    private static string ProgramName(string path)
    {
#pragma warning disable CA1308 // Runner names are compared in lower case, never normalized for security.
        string name = FileName(path).ToLowerInvariant();
#pragma warning restore CA1308
        foreach (string extension in (ReadOnlySpan<string>)[".exe", ".cmd", ".bat"])
        {
            if (name.EndsWith(extension, StringComparison.Ordinal))
                return name[..^extension.Length];
        }

        return name;
    }

    [GeneratedRegex(@"^python(3(\.[0-9]+)?)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex PythonPattern();
}
