// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;

namespace Xping.Cli.IntegrationTests;

/// <summary>Runs the built <c>xping</c> executable, or git, as a separate process.</summary>
internal static class XpingProcess
{
    public static Task<(int ExitCode, string Output, string Error)> RunAsync(string workingDirectory, params string[] args) =>
        StartAsync("dotnet", workingDirectory, [Path.Combine(AppContext.BaseDirectory, "xping.dll"), .. args]);

    public static async Task GitAsync(string workingDirectory, params string[] args)
    {
        var (exitCode, _, error) = await StartAsync("git", workingDirectory, args);
        if (exitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', args)} failed: {error}");
    }

    private static async Task<(int ExitCode, string Output, string Error)> StartAsync(
        string fileName, string workingDirectory, IReadOnlyList<string> args)
    {
        var start = new ProcessStartInfo(fileName)
        {
            WorkingDirectory = workingDirectory,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,

            // Redirected stdout is UTF-8 whatever the code page (Spec 007 §8); read it as such.
            StandardOutputEncoding = new System.Text.UTF8Encoding(encoderShouldEmitUTF8Identifier: false),
        };

        // A git hook or wrapper that runs the tests may point git at its own repo; the temp repo must win.
        foreach (string variable in (string[])["GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_COMMON_DIR"])
            start.Environment.Remove(variable);
        foreach (string arg in args)
            start.ArgumentList.Add(arg);

        using var process = Process.Start(start)!;
        var cancellation = TestContext.Current.CancellationToken;
        Task<string> output = process.StandardOutput.ReadToEndAsync(cancellation);
        Task<string> error = process.StandardError.ReadToEndAsync(cancellation);
        await process.WaitForExitAsync(cancellation);
        return (process.ExitCode, await output, await error);
    }
}

/// <summary>A temporary directory, deleted when disposed.</summary>
internal sealed class TempDirectory : IDisposable
{
    public string Path { get; } = Directory.CreateDirectory(
        System.IO.Path.Combine(System.IO.Path.GetTempPath(), "xping-it-" + Guid.NewGuid().ToString("N"))).FullName;

    public string Write(string relativePath, string text)
    {
        string full = System.IO.Path.Combine(Path, relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(full)!);
        File.WriteAllText(full, text);
        return full;
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(Path, recursive: true);
        }
        catch (IOException)
        {
            // Best effort: a leftover temp directory doesn't fail a test.
        }
        catch (UnauthorizedAccessException)
        {
            // Git marks object files read-only on Windows; leaving them is harmless.
        }
    }
}
