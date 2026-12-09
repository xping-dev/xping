// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Xping.History.Tests.Size;

/// <summary>Runs the real <c>git</c> CLI, isolated from the developer's config. Local only: no remote.</summary>
internal sealed class GitCli(string root)
{
    public string Root { get; } = root;

    public async Task<byte[]> RunAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken, Func<Stream, Task>? input = null)
    {
        using Process process = Start(arguments, input is not null);
        Task<string> error = process.StandardError.ReadToEndAsync(cancellationToken);
        Task<byte[]> output = ReadAllAsync(process.StandardOutput.BaseStream, cancellationToken);

        if (input is not null)
        {
            await using (Stream stdin = process.StandardInput.BaseStream)
                await input(stdin);
        }

        byte[] bytes = await output;
        string message = await error;
        await process.WaitForExitAsync(cancellationToken);
        if (process.ExitCode != 0)
            throw new InvalidOperationException($"git {string.Join(' ', arguments)} failed ({process.ExitCode}): {message}");

        return bytes;
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await stream.CopyToAsync(buffer, cancellationToken);
        return buffer.ToArray();
    }

    public async Task<string> TextAsync(IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        Encoding.UTF8.GetString(await RunAsync(arguments, cancellationToken)).Trim();

    public Process Start(IReadOnlyList<string> arguments, bool redirectInput)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = Root,
            RedirectStandardInput = redirectInput,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        // No signing, hooks, templates or developer settings changing pack sizes.
        start.Environment["GIT_CONFIG_GLOBAL"] = Path.Combine(Root, "no-global-config");
        start.Environment["GIT_CONFIG_NOSYSTEM"] = "1";
        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        return Process.Start(start) ?? throw new InvalidOperationException("git did not start.");
    }

    /// <summary>The bytes of every <c>*.pack</c> under a repository's object store.</summary>
    public static long PackBytes(string gitDirectory) =>
        Directory.EnumerateFiles(Path.Combine(gitDirectory, "objects", "pack"), "*.pack").Sum(f => new FileInfo(f).Length);

    /// <summary>Deletes a generator's folder and the repositories in it.</summary>
    public static void DeleteRoot(string root)
    {
        if (!Directory.Exists(root))
            return;

        // Git marks object files read-only, which Directory.Delete refuses on Windows.
        foreach (string file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(root, recursive: true);
    }

    public static string Url(string directory) => new Uri(Path.GetFullPath(directory)).AbsoluteUri;

    public static string Unix(DateTimeOffset time) => time.ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture);
}

/// <summary>
/// Streams commits into one branch of a bare repository through <c>git fast-import</c>: one commit per
/// run in seconds rather than hours, with the same objects <c>git commit</c> would write.
/// </summary>
internal sealed class FastImport : IAsyncDisposable
{
    private readonly Process _process;
    private readonly Stream _input;
    private readonly Task<string> _error;
    private readonly string _branch;
    private readonly CancellationToken _cancellationToken;

    public FastImport(GitCli git, string repository, string branch, CancellationToken cancellationToken)
    {
        _branch = branch;
        _cancellationToken = cancellationToken;
        _process = git.Start(["-C", repository, "fast-import", "--quiet", "--done"], redirectInput: true);
        _input = new BufferedStream(_process.StandardInput.BaseStream, 1 << 20);
        _error = _process.StandardError.ReadToEndAsync(cancellationToken);
        _ = _process.StandardOutput.ReadToEndAsync(cancellationToken);
    }

    public async Task CommitAsync(DateTimeOffset when, string message, IEnumerable<KeyValuePair<string, ReadOnlyMemory<byte>?>> changes)
    {
        byte[] text = Encoding.UTF8.GetBytes(message);
        await WriteAsync($"commit refs/heads/{_branch}\ncommitter xping <xping@example.invalid> {GitCli.Unix(when)} +0000\ndata {text.Length}\n");
        await _input.WriteAsync(text, _cancellationToken);
        await WriteAsync("\n");

        foreach (KeyValuePair<string, ReadOnlyMemory<byte>?> change in changes)
        {
            if (change.Value is { } content)
            {
                await WriteAsync($"M 100644 inline {change.Key}\ndata {content.Length}\n");
                await _input.WriteAsync(content, _cancellationToken);
                await WriteAsync("\n");
            }
            else
            {
                await WriteAsync($"D {change.Key}\n");
            }
        }

        await WriteAsync("\n");
    }

    public async ValueTask DisposeAsync()
    {
        await WriteAsync("done\n");
        await _input.DisposeAsync();
        await _process.WaitForExitAsync(_cancellationToken);
        string error = await _error;
        int exitCode = _process.ExitCode;
        _process.Dispose();
        if (exitCode != 0)
            throw new InvalidOperationException($"git fast-import failed ({exitCode}): {error}");
    }

    private Task WriteAsync(string text) => _input.WriteAsync(Encoding.UTF8.GetBytes(text), _cancellationToken).AsTask();
}
