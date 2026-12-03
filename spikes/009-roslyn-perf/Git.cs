// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;

namespace Xping.Spikes.RoslynPerf;

/// <summary>The few git reads the harness needs, done before any clock starts.</summary>
internal static class Git
{
    public static string Run(string repo, params string[] args)
    {
        ProcessStartInfo info = new("git") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        info.ArgumentList.Add("-C");
        info.ArgumentList.Add(repo);
        foreach (string a in args)
            info.ArgumentList.Add(a);

        using Process process = Process.Start(info) ?? throw new InvalidOperationException("git did not start");
        Task<string> error = process.StandardError.ReadToEndAsync();
        string output = process.StandardOutput.ReadToEnd();
        process.WaitForExit();

        // git grep exits 1 when nothing matched.
        if (process.ExitCode != 0 && !(args[0] == "grep" && process.ExitCode == 1))
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error.Result}");
        return output;
    }

    /// <summary>Tracked <c>.cs</c> files present in the working tree (the sparse checkout holds all of them).</summary>
    public static List<string> CSharpFiles(string repo) =>
        [.. Run(repo, "ls-files", "-z", "--", "*.cs")
            .Split('\0', StringSplitOptions.RemoveEmptyEntries)
            .Where(p => File.Exists(Path.Combine(repo, p)))];

    public static GlobalUsings GlobalUsings(string repo)
    {
        GlobalUsings globals = new(new(StringComparer.Ordinal), new(StringComparer.Ordinal));
        foreach (string line in Run(repo, "grep", "-h", "-E", "^[[:space:]]*global[[:space:]]+using[[:space:]]", "--", "*.cs").Split('\n'))
        {
            string rest = line.Trim();
            if (!rest.StartsWith("global", StringComparison.Ordinal))
                continue;
            rest = rest["global".Length..].TrimStart()["using".Length..].Trim().TrimEnd(';').Trim();
            if (rest.Contains('=', StringComparison.Ordinal) || rest.Length == 0)
                continue;
            if (rest.StartsWith("static ", StringComparison.Ordinal))
                globals.Statics.Add(rest["static ".Length..].Trim().Replace("global::", string.Empty, StringComparison.Ordinal));
            else
                globals.Namespaces.Add(rest.Replace("global::", string.Empty, StringComparison.Ordinal));
        }

        return globals;
    }
}
