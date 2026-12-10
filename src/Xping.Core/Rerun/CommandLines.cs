// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Buffers;

namespace Xping.Core.Rerun;

/// <summary>What Windows makes of an argv (Spec 081 §5.4, §5.5).</summary>
internal static class CommandLines
{
    /// <summary>The longest command line planned: <c>cmd.exe</c> takes 8,191 characters.</summary>
    public const int Budget = 8000;

    private static readonly SearchValues<char> CmdUnsafe =
        SearchValues.Create([.. "%^&|<>()\"!", .. Enumerable.Range(0, 0x20).Select(c => (char)c)]);

    /// <summary>Whether an argv's command line is within <see cref="Budget"/>.</summary>
    /// <param name="argv">The argv.</param>
    /// <returns>True when it fits.</returns>
    public static bool Fits(IReadOnlyList<string> argv) => Length(argv) <= Budget;

    /// <summary>The command line's length, quoted as <c>ProcessStartInfo.ArgumentList</c> does on Windows.</summary>
    /// <param name="argv">The argv.</param>
    /// <returns>The length in characters.</returns>
    public static int Length(IReadOnlyList<string> argv) => argv.Sum(QuotedLength) + Math.Max(0, argv.Count - 1);

    /// <summary>Whether <c>cmd.exe</c> would read no part of an argv as syntax.</summary>
    /// <param name="argv">The argv.</param>
    /// <returns>True when a batch file can be started with it.</returns>
    public static bool IsCmdSafe(IReadOnlyList<string> argv) => !argv.Any(a => a.AsSpan().ContainsAny(CmdUnsafe));

    private static int QuotedLength(string argument)
    {
        if (argument.Length > 0 && !argument.Any(c => char.IsWhiteSpace(c) || c == '"'))
            return argument.Length;

        int length = 2;
        int backslashes = 0;
        foreach (char c in argument)
        {
            length++;
            if (c == '\\')
            {
                backslashes++;
                continue;
            }

            // A quote is escaped, and so is every backslash right before it.
            if (c == '"')
                length += backslashes + 1;
            backslashes = 0;
        }

        // The closing quote follows, so trailing backslashes are doubled.
        return length + backslashes;
    }
}
