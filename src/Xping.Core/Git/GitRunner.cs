// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace Xping.Core.Git;

/// <summary>What one git call printed (Spec 011 §9).</summary>
/// <param name="ExitCode">git's exit code.</param>
/// <param name="Output">Standard output, as bytes: paths may not be UTF-8.</param>
/// <param name="Error">Standard error, read under <c>LC_ALL=C</c> so it can be matched.</param>
/// <param name="OutputLimitReached">
/// Standard output reached <see cref="GitRunOptions.MaxOutputBytes"/>: git was killed and
/// <paramref name="Output"/> is cut short.
/// </param>
public sealed record GitResult(int ExitCode, ReadOnlyMemory<byte> Output, string Error, bool OutputLimitReached = false)
{
    private static readonly Encoding Utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: false);

    /// <summary>Whether git exited with 0.</summary>
    public bool Succeeded => ExitCode == 0;

    /// <summary>Standard output decoded as UTF-8, invalid bytes replaced.</summary>
    public string OutputText => Utf8.GetString(Output.Span);

    /// <summary>The first line of standard output, without its line end; empty when there is none.</summary>
    public string FirstLine
    {
        get
        {
            string text = OutputText;
            int end = text.IndexOf('\n', StringComparison.Ordinal);
            return (end < 0 ? text : text[..end]).TrimEnd('\r');
        }
    }
}

/// <summary>Per-call settings for <see cref="GitRunner"/>.</summary>
public sealed record GitRunOptions
{
    /// <summary>Bytes written to git's standard input; null: standard input is closed at once.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Performance",
        "CA1819:Properties should not return arrays",
        Justification = "A byte buffer handed to a pipe; a read-only wrapper would only copy it.")]
    public byte[]? Input { get; init; }

    /// <summary>How long the call may take; null: <see cref="GitRunner.DefaultTimeout"/>.</summary>
    public TimeSpan? Timeout { get; init; }

    /// <summary>Sets <c>GIT_NO_LAZY_FETCH=1</c>, so a partial clone never fetches a missing object (§9).</summary>
    public bool NoLazyFetch { get; init; }

    /// <summary>Extra <c>-c key=value</c> entries, after the fixed ones.</summary>
    public IReadOnlyList<KeyValuePair<string, string>> Config { get; init; } = [];

    /// <summary>Extra environment variables. The variables that override <c>-C</c> are still removed.</summary>
    public IReadOnlyDictionary<string, string> Environment { get; init; } = new Dictionary<string, string>(StringComparer.Ordinal);

    /// <summary>
    /// Config entries passed through <c>GIT_CONFIG_COUNT</c>/<c>GIT_CONFIG_KEY_n</c>/<c>GIT_CONFIG_VALUE_n</c>,
    /// after the inherited ones, never on the command line: a value here (an auth header) doesn't
    /// show up in <c>ps</c> or in a message that quotes the arguments (Spec 026 §4.3).
    /// </summary>
    public IReadOnlyList<KeyValuePair<string, string>> ConfigEnvironment { get; init; } = [];

    /// <summary>
    /// Removes <c>GIT_CONFIG_PARAMETERS</c>, <c>GIT_CONFIG_COUNT</c> and its key and value
    /// variables from the inherited environment, so an inherited <c>git -c</c> entry can't win over
    /// <see cref="ConfigEnvironment"/> (Spec 026 §4.3).
    /// </summary>
    public bool DropInheritedConfigEnvironment { get; init; }

    /// <summary>
    /// The most standard output kept; git is killed when it is reached and the result says so
    /// (<see cref="GitResult.OutputLimitReached"/>). Null: no limit.
    /// </summary>
    public long? MaxOutputBytes { get; init; }
}

/// <summary>git couldn't be run, or a call timed out (Spec 011 §9).</summary>
public sealed class GitException : Exception
{
    /// <summary>Initializes a new instance.</summary>
    public GitException()
    {
    }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="message">What went wrong.</param>
    public GitException(string message)
        : base(message)
    {
    }

    /// <summary>Initializes a new instance with a cause.</summary>
    /// <param name="message">What went wrong.</param>
    /// <param name="innerException">The cause.</param>
    public GitException(string message, Exception innerException)
        : base(message, innerException)
    {
    }

    /// <summary>The call ran out of time and git was stopped.</summary>
    public bool TimedOut { get; init; }
}

/// <summary>
/// The one place that starts git (Spec 011 §9): <c>git -C &lt;root&gt;</c>, arguments never through a
/// shell, fixed config, no prompts, no index lock, a timeout per call, both streams drained.
/// </summary>
public sealed class GitRunner
{
    /// <summary>The timeout of any call but a fetch.</summary>
    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(30);

    /// <summary>The timeout of a fetch.</summary>
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(120);

    // Each overrides -C, so a git hook that exports GIT_DIR (and runs dotnet test) can't point a
    // call at another repo.
    private static readonly string[] RemovedVariables =
    [
        "GIT_DIR", "GIT_WORK_TREE", "GIT_INDEX_FILE", "GIT_OBJECT_DIRECTORY",
        "GIT_ALTERNATE_OBJECT_DIRECTORIES", "GIT_NAMESPACE",
    ];

    // On the command line, so they win over every config file and GIT_CONFIG_* entry.
    private static readonly string[] FixedConfig =
    [
        "core.quotePath=false", "i18n.logOutputEncoding=UTF-8", "color.ui=false", "log.showSignature=false",
    ];

    private readonly string _executable;

    /// <summary>Initializes a new instance that runs <c>git</c> from <c>PATH</c>.</summary>
    public GitRunner()
        : this("git")
    {
    }

    /// <summary>Initializes a new instance.</summary>
    /// <param name="executable">The git executable.</param>
    public GitRunner(string executable)
    {
        ArgumentException.ThrowIfNullOrEmpty(executable);
        _executable = executable;
    }

    /// <summary>Runs git with the default options.</summary>
    /// <param name="directory">The folder git runs in (<c>-C</c>).</param>
    /// <param name="arguments">The arguments after the fixed options.</param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <returns>What git printed and its exit code.</returns>
    /// <exception cref="GitException">git can't be run, or timed out.</exception>
    public GitResult Run(string directory, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        Run(directory, arguments, null, cancellationToken);

    /// <summary>Runs git.</summary>
    /// <param name="directory">The folder git runs in (<c>-C</c>).</param>
    /// <param name="arguments">The arguments after the fixed options.</param>
    /// <param name="options">Per-call settings; null for the defaults.</param>
    /// <param name="cancellationToken">Kills git and propagates.</param>
    /// <returns>What git printed and its exit code.</returns>
    /// <exception cref="GitException">git can't be run, or timed out.</exception>
    public GitResult Run(string directory, IReadOnlyList<string> arguments, GitRunOptions? options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        ArgumentNullException.ThrowIfNull(arguments);
        options ??= new GitRunOptions();
        TimeSpan timeout = options.Timeout ?? DefaultTimeout;
        cancellationToken.ThrowIfCancellationRequested();

        ProcessStartInfo start = new(_executable)
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardErrorEncoding = Encoding.UTF8,
        };
        start.ArgumentList.Add("-C");
        start.ArgumentList.Add(directory);
        foreach (string entry in FixedConfig)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add(entry);
        }

        foreach ((string key, string value) in options.Config)
        {
            start.ArgumentList.Add("-c");
            start.ArgumentList.Add($"{key}={value}");
        }

        foreach (string argument in arguments)
            start.ArgumentList.Add(argument);

        if (options.DropInheritedConfigEnvironment)
            DropConfigEnvironment(start.Environment);
        foreach ((string key, string value) in options.Environment)
            start.Environment[key] = value;
        PrepareEnvironment(start.Environment, options.NoLazyFetch);
        AddConfigEnvironment(start.Environment, options.ConfigEnvironment);

        Process process;
        try
        {
            process = Process.Start(start) ?? throw new GitException("git could not be run.");
        }
        catch (Win32Exception ex)
        {
            throw new GitException($"git could not be run: {ex.Message}", ex);
        }

        using (process)
            return Wait(process, options.Input, options.MaxOutputBytes, timeout, Describe(arguments), cancellationToken);
    }

    /// <summary>Removes every variable through which the environment passes git config.</summary>
    /// <param name="environment">The child's environment, changed in place.</param>
    internal static void DropConfigEnvironment(IDictionary<string, string?> environment)
    {
        foreach (string key in environment.Keys.Where(IsConfigVariable).ToList())
            environment.Remove(key);

        static bool IsConfigVariable(string name) =>
            string.Equals(name, "GIT_CONFIG_PARAMETERS", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, "GIT_CONFIG_COUNT", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("GIT_CONFIG_KEY_", StringComparison.OrdinalIgnoreCase)
            || name.StartsWith("GIT_CONFIG_VALUE_", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Appends <paramref name="entries"/> after the <c>GIT_CONFIG_COUNT</c> entries already set.</summary>
    /// <param name="environment">The child's environment, changed in place.</param>
    /// <param name="entries">The entries, in the order git should read them.</param>
    internal static void AddConfigEnvironment(IDictionary<string, string?> environment, IReadOnlyList<KeyValuePair<string, string>> entries)
    {
        if (entries.Count == 0)
            return;

        // An unparsable inherited count makes git fail on its own; starting at 0 keeps ours valid.
        int start = environment.TryGetValue("GIT_CONFIG_COUNT", out string? count)
            && int.TryParse(count, NumberStyles.None, CultureInfo.InvariantCulture, out int inherited)
            ? inherited
            : 0;
        for (int i = 0; i < entries.Count; i++)
        {
            string index = (start + i).ToString(CultureInfo.InvariantCulture);
            environment["GIT_CONFIG_KEY_" + index] = entries[i].Key;
            environment["GIT_CONFIG_VALUE_" + index] = entries[i].Value;
        }

        environment["GIT_CONFIG_COUNT"] = (start + entries.Count).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Applies §9's environment: the variables that override <c>-C</c> removed, English messages, no
    /// prompts, no optional locks, and <c>GIT_NO_LAZY_FETCH</c> when asked. Everything else, config
    /// from the environment included, is kept.
    /// </summary>
    /// <param name="environment">The child's environment, changed in place.</param>
    /// <param name="noLazyFetch">Whether a partial clone may fetch missing objects.</param>
    internal static void PrepareEnvironment(IDictionary<string, string?> environment, bool noLazyFetch)
    {
        foreach (string name in RemovedVariables)
        {
            // Windows names are case-insensitive, and the dictionary may not be.
            foreach (string key in environment.Keys.Where(k => string.Equals(k, name, StringComparison.OrdinalIgnoreCase)).ToList())
                environment.Remove(key);
        }

        environment["LC_ALL"] = "C";
        environment["LANGUAGE"] = "C";
        environment["GIT_TERMINAL_PROMPT"] = "0";
        environment["GIT_OPTIONAL_LOCKS"] = "0";
        if (noLazyFetch)
            environment["GIT_NO_LAZY_FETCH"] = "1";
    }

    private static GitResult Wait(
        Process process, byte[]? input, long? maxOutput, TimeSpan timeout, string command, CancellationToken cancellationToken)
    {
        using CancellationTokenSource timer = new(timeout);
        using CancellationTokenSource linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timer.Token);

        bool limitReached = false;
        Task<byte[]> output = maxOutput is { } max
            ? ReadAtMostAsync(process.StandardOutput.BaseStream, max, () =>
            {
                limitReached = true;
                Kill(process);
            }, linked.Token)
            : ReadAllAsync(process.StandardOutput.BaseStream, linked.Token);
        Task<string> error = process.StandardError.ReadToEndAsync(linked.Token);
        Task write = WriteAllAsync(process.StandardInput.BaseStream, input, linked.Token);
        try
        {
            Task.WhenAll(output, error, write, process.WaitForExitAsync(linked.Token)).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            Kill(process);
            cancellationToken.ThrowIfCancellationRequested();
            throw new GitException(string.Create(
                CultureInfo.InvariantCulture,
                $"git {command} timed out after {timeout.TotalSeconds:0} s and was stopped."))
            {
                TimedOut = true,
            };
        }

        return new GitResult(process.ExitCode, output.Result, error.Result, limitReached);
    }

    private static async Task<byte[]> ReadAllAsync(Stream stream, CancellationToken cancellationToken)
    {
        using MemoryStream buffer = new();
        await stream.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private static async Task<byte[]> ReadAtMostAsync(Stream stream, long max, Action onLimit, CancellationToken cancellationToken)
    {
        using MemoryStream buffer = new();
        byte[] chunk = new byte[81920];
        while (true)
        {
            int read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false);
            if (read == 0)
                return buffer.ToArray();

            if (buffer.Length + read > max)
            {
                await buffer.WriteAsync(chunk.AsMemory(0, (int)(max - buffer.Length)), cancellationToken).ConfigureAwait(false);
                onLimit();
                return buffer.ToArray();
            }

            await buffer.WriteAsync(chunk.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
        }
    }

    private static async Task WriteAllAsync(Stream stream, byte[]? input, CancellationToken cancellationToken)
    {
        try
        {
            if (input is { Length: > 0 })
                await stream.WriteAsync(input, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // git exited before reading everything (say, it failed early): its exit code and
            // stderr say why.
        }
        finally
        {
            try
            {
                await stream.DisposeAsync().ConfigureAwait(false);
            }
            catch (IOException)
            {
                // The pipe is already broken; there is nothing left to flush.
            }
        }
    }

    private static void Kill(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        catch (InvalidOperationException)
        {
            // Already exited.
        }
        catch (Win32Exception)
        {
            // Exiting while being killed.
        }
    }

    // The subcommand, for messages: the first argument that isn't an option.
    private static string Describe(IReadOnlyList<string> arguments) =>
        arguments.FirstOrDefault(a => !a.StartsWith('-')) ?? "call";
}
