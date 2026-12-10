// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.Core.Rules.PipelineWeakened;

/// <summary>What a step's shell does when a command fails (Spec 086 §5.5).</summary>
/// <param name="IsKnown">False for a shell the file doesn't tell.</param>
/// <param name="IsPosix">Whether <c>set</c> changes it.</param>
/// <param name="Errexit">Whether it stops at a failing command.</param>
/// <param name="Pipefail">
/// Whether a pipe after a test command is silent: the shell has <c>pipefail</c>, or its pipes aren't
/// read (PowerShell, cmd, GitLab).
/// </param>
internal sealed record StepShell(bool IsKnown, bool IsPosix, bool Errexit, bool Pipefail)
{
    /// <summary>Azure <c>bash</c> and <c>script</c>.</summary>
    public static StepShell AzureBash { get; } = new(IsKnown: true, IsPosix: true, Errexit: false, Pipefail: false);

    /// <summary>PowerShell, which a native command's failure doesn't stop.</summary>
    public static StepShell PowerShell { get; } = new(IsKnown: true, IsPosix: false, Errexit: false, Pipefail: true);

    /// <summary>A GitLab script.</summary>
    public static StepShell GitLab { get; } = new(IsKnown: true, IsPosix: true, Errexit: true, Pipefail: true);

    private static StepShell Cmd { get; } = new(IsKnown: true, IsPosix: false, Errexit: false, Pipefail: true);

    private static StepShell Unknown { get; } = new(IsKnown: false, IsPosix: true, Errexit: true, Pipefail: true);

    /// <summary>A GitHub step's shell when the workflow names none.</summary>
    /// <param name="runsOn">The job's <c>runs-on</c>; null without one.</param>
    public static StepShell GitHubDefault(YamlNode? runsOn)
    {
        string runner = runsOn?.Render() ?? string.Empty;
        if (runner.Contains("${{", StringComparison.Ordinal))
            return Unknown;
        return runner.Contains("windows", StringComparison.OrdinalIgnoreCase) ? PowerShell : GitHub("bash -e {0}");
    }

    /// <summary>A GitHub step's shell, as the workflow names it.</summary>
    /// <param name="shell">The <c>shell</c> value.</param>
    public static StepShell GitHub(string shell)
    {
        ArgumentNullException.ThrowIfNull(shell);
        if (shell.Contains("${{", StringComparison.Ordinal))
            return Unknown;

        // GitHub expands the two names to these command lines; a `{0}` template is used as written.
        IReadOnlyList<string> words = TestCommands.WordsOf(shell.Trim() switch
        {
            "bash" => "bash --noprofile --norc -eo pipefail {0}",
            "sh" => "sh -e {0}",
            string other => other,
        });
        if (words.Count == 0)
            return Unknown;

        switch (words[0][(words[0].LastIndexOfAny(['/', '\\']) + 1)..])
        {
            case "pwsh" or "powershell":
                return PowerShell;
            case "cmd":
                return Cmd;
            case "bash" or "sh":
                ShellOptions options = new();
                options.Read(words);
                return new StepShell(IsKnown: true, IsPosix: true, options.Errexit, options.Pipefail);
            default:
                return Unknown;
        }
    }
}

/// <summary>A shell's options as its script runs.</summary>
internal sealed class ShellOptions
{
    /// <summary>It stops at a failing command.</summary>
    public bool Errexit { get; set; }

    /// <summary>A pipe fails when any command in it does.</summary>
    public bool Pipefail { get; set; }

    /// <summary>Whether <c>set</c> turns errexit off.</summary>
    /// <param name="words">The command's words.</param>
    public static bool TurnsErrexitOff(IReadOnlyList<string> words)
    {
        ShellOptions options = new() { Errexit = true };
        options.Read(words);
        return !options.Errexit;
    }

    /// <summary>Reads the options of <c>set</c>, or of the shell itself.</summary>
    /// <param name="words">The command's words, its name first.</param>
    public void Read(IReadOnlyList<string> words)
    {
        ArgumentNullException.ThrowIfNull(words);
        for (int i = 1; i < words.Count; i++)
        {
            string word = words[i];
            if (word.Length < 2 || word[0] is not ('-' or '+') || word[1] == '-')
                continue;

            bool on = word[0] == '-';
            if (word.Contains('e', StringComparison.Ordinal))
                Errexit = on;
            if (!word.Contains('o', StringComparison.Ordinal) || i + 1 >= words.Count)
                continue;

            // `-o`, and a cluster with it (`-eo`), take the next word as the option's name.
            i++;
            if (string.Equals(words[i], "errexit", StringComparison.Ordinal))
                Errexit = on;
            else if (string.Equals(words[i], "pipefail", StringComparison.Ordinal))
                Pipefail = on;
        }
    }
}

/// <summary>Finds what masks a test command's exit code (Spec 086 §5.5).</summary>
internal static partial class ExitCodeMasking
{
    /// <summary>The test commands of a script, each with what masks it.</summary>
    /// <param name="lines">The script's logical lines.</param>
    /// <param name="shell">The shell that runs it.</param>
    public static IReadOnlyList<StepCommand> Commands(IReadOnlyList<LogicalLine> lines, StepShell shell)
    {
        ArgumentNullException.ThrowIfNull(lines);
        ArgumentNullException.ThrowIfNull(shell);

        int lastSavedExit = -1;
        Masking?[] exitZeroFrom = new Masking?[lines.Count + 1];
        for (int at = lines.Count - 1; at >= 0; at--)
        {
            if (lastSavedExit < 0 && SavedExit().IsMatch(lines[at].Text))
                lastSavedExit = at;
            exitZeroFrom[at] = lines[at].Segments.FirstOrDefault(IsExitZero) is { } zero
                ? new Masking("exitZero", zero.Text, zero.Line)
                : exitZeroFrom[at + 1];
        }

        ShellOptions options = new() { Errexit = shell.Errexit, Pipefail = shell.Pipefail };

        // The `set +e` of an earlier line that no `set -e` undid.
        Masking? turnedOff = null;
        List<StepCommand> commands = [];
        for (int at = 0; at < lines.Count; at++)
        {
            Masking? turnedOffBefore = turnedOff;
            for (int i = 0; i < lines[at].Segments.Count; i++)
            {
                ScriptSegment segment = lines[at].Segments[i];
                if (shell.IsPosix && segment.Words is ["set", ..])
                {
                    options.Read(segment.Words);
                    if (options.Errexit)
                        turnedOff = turnedOffBefore = null;
                    else if (ShellOptions.TurnsErrexitOff(segment.Words))
                        turnedOff = new Masking("errexitOff", segment.Text, segment.Line);
                }

                if (segment.Test is not { } test)
                    continue;

                bool errexitOff = shell.IsKnown && !options.Errexit;
                List<Masking> masks = [.. OnLine(lines[at], i, errexitOff, pipes: shell.IsKnown && !options.Pipefail)];
                if (turnedOffBefore is not null && lastSavedExit <= at)
                    masks.Add(turnedOffBefore);
                if (errexitOff && exitZeroFrom[at + 1] is { } exitZero)
                    masks.Add(exitZero);
                commands.Add(new StepCommand(test, masks));
            }
        }

        return commands;
    }

    // The constructs on the test command's own line.
    private static IEnumerable<Masking> OnLine(LogicalLine line, int test, bool errexitOff, bool pipes)
    {
        ScriptSegment[] after = [.. line.Segments.Skip(test + 1)];
        ScriptSegment? or = after
            .TakeWhile(s => s.Operator != SegmentOperator.Then)
            .FirstOrDefault(s => s.Operator == SegmentOperator.Or && Succeeds(s));
        if (or is not null)
            yield return new Masking("orTrue", line.Text, or.OperatorLine);

        ScriptSegment? then = after.FirstOrDefault(s => s.Operator == SegmentOperator.Then && s.Text is "true" or "exit 0");
        if (errexitOff && then is not null)
            yield return new Masking("thenSucceed", line.Text, then.OperatorLine);

        if (pipes && after.FirstOrDefault() is { Operator: SegmentOperator.Pipe } pipe)
            yield return new Masking("piped", line.Text, pipe.OperatorLine);
    }

    private static bool Succeeds(ScriptSegment segment) =>
        segment.Text is "true" or ":" or "exit 0" or "return 0" || segment.Words is ["echo", ..];

    private static bool IsExitZero(ScriptSegment segment) =>
        segment.Text is "exit 0" || LastExitCodeReset().IsMatch(segment.Text);

    // `exit $code`, `exit "$rc"`, `exit $?`.
    [GeneratedRegex("""(^|[\s;&|{(])exit\s+"?\$""")]
    private static partial Regex SavedExit();

    [GeneratedRegex(@"^\$(global:)?LASTEXITCODE\s*=\s*0$", RegexOptions.IgnoreCase)]
    private static partial Regex LastExitCodeReset();
}
