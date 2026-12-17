// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Cli.Capture;

/// <summary>
/// Finds the program a command starts, as a shell would (Spec 080 §4.2), so <c>capture</c> can tell
/// "not found" (127) from "can't start" (126) and see batch files.
/// </summary>
internal static class ProgramLookup
{
    private const string DefaultPathExt = ".COM;.EXE;.BAT;.CMD";

    /// <summary>Looks up <paramref name="name"/>.</summary>
    /// <param name="name">The command's <c>argv[0]</c>.</param>
    /// <param name="workingDirectory">The directory the command runs in.</param>
    /// <param name="path">The <c>PATH</c> variable; null when unset.</param>
    /// <param name="pathExt">The <c>PATHEXT</c> variable (Windows); null when unset.</param>
    /// <param name="windows">Whether to search as Windows does.</param>
    /// <returns>The program, or why it can't be run.</returns>
    public static ProgramLookupResult Find(string name, string workingDirectory, string? path, string? pathExt, bool windows)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (name.Length == 0)
            return ProgramLookupResult.NotFound(name, "the command is empty");

        bool hasDirectory = name.Contains('/', StringComparison.Ordinal) || (windows && name.Contains('\\', StringComparison.Ordinal));
        string[] extensions = windows ? Extensions(pathExt) : [];
        if (hasDirectory)
        {
            string full = Path.GetFullPath(name, workingDirectory);
            return Candidate(full, extensions, windows) is { } found
                ? Check(name, found, windows)
                : ProgramLookupResult.NotFound(name, "no such file");
        }

        IEnumerable<string> directories = (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries);

        // cmd.exe and CreateProcess look in the current directory first.
        if (windows)
            directories = directories.Prepend(workingDirectory);

        foreach (string directory in directories)
        {
            string full;
            try
            {
                full = Path.GetFullPath(Path.Combine(directory, name), workingDirectory);
            }
            catch (ArgumentException)
            {
                continue;
            }

            // A directory or non-executable file on PATH is passed over, as shells do, unless nothing else is found.
            if (Candidate(full, extensions, windows) is { } found && Check(name, found, windows) is { Path: not null } usable)
                return usable;
        }

        // Found only as something that can't run: say so (126), not "not found".
        foreach (string directory in (path ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            string full = Path.Combine(directory, name);
            if (!windows && File.Exists(full))
                return Check(name, full, windows);
        }

        return ProgramLookupResult.NotFound(name, "not found on PATH");
    }

    /// <summary>Whether a resolved program runs through <c>cmd.exe</c> (Spec 081 §5.5).</summary>
    /// <param name="program">The resolved path.</param>
    /// <returns>Whether it is a <c>.cmd</c> or <c>.bat</c> file.</returns>
    public static bool IsBatchFile(string program) =>
        Path.GetExtension(program) is { } extension
        && (extension.Equals(".cmd", StringComparison.OrdinalIgnoreCase) || extension.Equals(".bat", StringComparison.OrdinalIgnoreCase));

    private static string[] Extensions(string? pathExt) =>
        (string.IsNullOrEmpty(pathExt) ? DefaultPathExt : pathExt).Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    // Windows: the name as given when its extension is in PATHEXT, then with each one appended.
    private static string? Candidate(string full, string[] extensions, bool windows)
    {
        if (!windows)
            return File.Exists(full) || Directory.Exists(full) ? full : null;

        string extension = Path.GetExtension(full);
        if (extension.Length > 0 && extensions.Contains(extension, StringComparer.OrdinalIgnoreCase) && File.Exists(full))
            return full;

        foreach (string candidate in extensions.Select(e => full + e))
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return Directory.Exists(full) ? full : null;
    }

    private static ProgramLookupResult Check(string name, string full, bool windows)
    {
        if (Directory.Exists(full))
            return ProgramLookupResult.NotExecutable(name, full, "is a directory");
        if (!windows && !OperatingSystem.IsWindows() && (File.GetUnixFileMode(full) & (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0)
            return ProgramLookupResult.NotExecutable(name, full, "is not executable");
        return ProgramLookupResult.Found(full);
    }
}

/// <summary>What <see cref="ProgramLookup.Find"/> found.</summary>
/// <param name="Path">The program's full path; null when it can't be run.</param>
/// <param name="ExitCode">126 or 127 when it can't be run; null when found.</param>
/// <param name="Message">Why it can't be run, naming it; null when found.</param>
internal sealed record ProgramLookupResult(string? Path, int? ExitCode, string? Message)
{
    public static ProgramLookupResult Found(string path) => new(path, null, null);

    public static ProgramLookupResult NotFound(string name, string reason) =>
        new(null, Xping.Core.ExitCodes.CommandNotFound, $"{name}: {reason}");

    public static ProgramLookupResult NotExecutable(string name, string full, string reason) =>
        new(null, Xping.Core.ExitCodes.CommandNotExecutable, $"{name}: {full} {reason}");
}
