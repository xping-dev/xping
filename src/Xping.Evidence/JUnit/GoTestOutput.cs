// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Text;
using System.Text.RegularExpressions;

namespace Xping.Evidence.JUnit;

/// <summary>
/// Finds the message in <c>go test</c> output (Spec 020 §6.2). gotestsum and go-junit-report write
/// the message <c>Failed</c> and no type for every failure, and put what went wrong in the text.
/// </summary>
internal static class GoTestOutput
{
    /// <summary>The message gotestsum and go-junit-report write for every failure.</summary>
    public const string GenericMessage = "Failed";

    private const RegexOptions Options = RegexOptions.CultureInvariant;

    // "[recovered]" before Go 1.25, "[recovered, repanicked]" from it: the same panic.
    private static readonly Regex PanicLine = new(@"^panic: (?<value>.*?)(?: \[recovered[^\]]*\])?$", Options);

    // "    cart_test.go:22: Total() = 41, want 42": t.Errorf, t.Fatal, t.Log.
    private static readonly Regex LogLine = new(@"^\s*[\w.-]+\.go:\d+: ?(?<text>.*)$", Options);

    // gotestsum's own lines around a test's output: "=== RUN", "=== PAUSE", "--- FAIL: …".
    private static readonly Regex StatusLine = new(@"^(?:=== [A-Z]+ |--- [A-Z]+: )", Options);

    /// <summary>The message for a failure whose writer gave only <see cref="GenericMessage"/>.</summary>
    /// <param name="text">The failure's text.</param>
    /// <returns>
    /// The panic's value, or the test's log output from its first log line on, one trimmed line
    /// each; <see langword="null"/> when the text has neither.
    /// </returns>
    public static string? Message(string? text)
    {
        if (text is null)
            return null;

        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');

        foreach (string line in lines)
        {
            Match panic = PanicLine.Match(line);
            if (panic.Success)
                return panic.Groups["value"].Value.Trim() is { Length: > 0 } value ? value : null;
        }

        StringBuilder message = new();
        bool started = false;
        foreach (string line in lines)
        {
            Match log = LogLine.Match(line);
            if (!started && !log.Success)
                continue;

            if (StatusLine.IsMatch(line))
                break;

            started = true;

            // A log entry's further lines (testify's "Error:", "expected:") are indented below it.
            string part = (log.Success ? log.Groups["text"].Value : line).Trim();
            if (part.Length == 0)
                continue;

            if (message.Length > 0)
                message.Append('\n');
            message.Append(part);
        }

        return message.Length > 0 ? message.ToString() : null;
    }
}
