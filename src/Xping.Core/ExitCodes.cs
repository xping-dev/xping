// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core;

/// <summary>
/// Process exit codes of the <c>xping</c> command. This is a public contract: CI scripts branch
/// on these values. Documented in <c>docs/reference/exit-codes.md</c>.
/// </summary>
public static class ExitCodes
{
    /// <summary>The command ran and nothing reached the blocking policy level.</summary>
    public const int Success = 0;

    /// <summary>At least one finding reached a <c>block</c> policy in <c>.xping.yml</c>.</summary>
    public const int Blocked = 1;

    /// <summary>
    /// An input or the setup (test results, history, configuration, CI environment) is missing,
    /// unreadable or refused, or an output can't be written.
    /// </summary>
    public const int InputError = 2;

    /// <summary><c>fingerprint add --check</c> found a test without a fingerprint or a fingerprint on more than one test.</summary>
    public const int FingerprintCheckFailed = 3;

    /// <summary>
    /// The history branch reads fine but failed verification: a commit broke its rules, or a file is
    /// invalid (<c>history verify</c>, <c>history repair</c>, <c>compact</c>).
    /// </summary>
    public const int HistoryVerificationFailed = 4;

    /// <summary>The user cancelled the run (Ctrl+C). 128 + SIGINT, the usual shell convention.</summary>
    public const int Cancelled = 130;

    /// <summary>The command line could not be parsed (unknown option, missing argument). Same value as <c>EX_USAGE</c>.</summary>
    public const int UsageError = 64;

    /// <summary>The command exists but is not implemented yet. Same value as <c>EX_UNAVAILABLE</c>.</summary>
    public const int NotImplemented = 69;

    /// <summary>Xping failed unexpectedly. Same value as <c>EX_SOFTWARE</c>.</summary>
    public const int InternalError = 70;

    /// <summary>
    /// <c>capture</c> only: the test command was found but couldn't be started (not a regular file,
    /// not executable). As <c>env</c> and POSIX shells use it.
    /// </summary>
    public const int CommandNotExecutable = 126;

    /// <summary><c>capture</c> only: the test command was not found. As <c>env</c> and POSIX shells use it.</summary>
    public const int CommandNotFound = 127;
}
