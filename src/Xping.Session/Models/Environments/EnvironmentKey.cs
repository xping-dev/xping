// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace Xping.Session.Models.Environments;

/// <summary>
/// Builds <see cref="SessionEnvironment.Key"/> from the environment's parts (Spec 024 §6), and
/// applies <c>--env</c> (§7). A key is built once, when the environment is captured, and stored:
/// nothing rebuilds a stored key (Spec 001 §1).
/// </summary>
/// <remarks>
/// The key is <c>/</c>-joined segments, each present only when its part is known: the platform
/// (<c>&lt;os&gt;-&lt;arch&gt;</c>, or either alone), then <c>image:</c>, <c>pool:</c>, <c>job:</c>
/// and <c>leg:</c> with their values. Values are trimmed and <c>%</c>, <c>/</c> and control
/// characters percent-escaped, so every key maps back to exactly one set of parts. Runner tags,
/// the runner itself and the target never enter the key.
/// </remarks>
public static class EnvironmentKey
{
    /// <summary>The longest <c>--env</c> value, in UTF-16 code units (§7).</summary>
    public const int MaxOverrideLength = 256;

    /// <summary>Builds the key for an environment.</summary>
    /// <param name="runnerClass">The kind of runner, when known.</param>
    /// <param name="job">The CI job, when known.</param>
    /// <returns>The key. Never empty.</returns>
    public static string Build(RunnerClass? runnerClass, JobIdentity? job)
    {
        var segments = new List<string>(5);

        // OS and architecture spellings never overlap, so the platform needs no label.
        string? os = Name(runnerClass?.Os);
        string? arch = Name(runnerClass?.Arch);
        if (os is not null || arch is not null)
            segments.Add(os is not null && arch is not null ? os + "-" + arch : os ?? arch!);

        // Every other segment is labelled, so a missing part never shifts another into its place.
        Add(segments, "image:", runnerClass?.Image);
        Add(segments, "pool:", runnerClass?.Pool);
        Add(segments, "job:", job?.Name);
        Add(segments, "leg:", job?.MatrixLeg);

        return segments.Count == 0 ? SessionEnvironment.DefaultKey : string.Join("/", segments);
    }

    /// <summary>
    /// Applies <c>--env</c> (§7): sets the matrix leg, replacing any the provider gave, and builds the
    /// key from the environment's stored parts, marked as an override. The runner class and job name
    /// stay as captured.
    /// </summary>
    /// <param name="environment">The environment.</param>
    /// <param name="envOverride">The <c>--env</c> value. Trimmed; blank is no override.</param>
    /// <returns>The environment with the leg and key set, or as it was when there is no override.</returns>
    /// <exception cref="ArgumentException">
    /// <paramref name="envOverride"/> is not a valid value (<see cref="OverrideProblem"/>); the CLI rejects it first.
    /// </exception>
    public static SessionEnvironment WithOverride(SessionEnvironment environment, string? envOverride)
    {
        if (environment is null)
            throw new ArgumentNullException(nameof(environment));

        if (Present(envOverride) is not { } leg)
            return environment;
        if (OverrideProblem(envOverride) is { } problem)
            throw new ArgumentException(problem, nameof(envOverride));

        JobIdentity job = (environment.Job ?? new JobIdentity()) with { MatrixLeg = leg };
        return environment with
        {
            Job = job,
            Key = Build(environment.RunnerClass, job),
            KeySource = EnvironmentKeySource.Override,
        };
    }

    /// <summary>Checks an <c>--env</c> value (§7).</summary>
    /// <param name="envOverride">The value as given.</param>
    /// <returns>
    /// <see langword="null"/> when the value is usable, blank included (no override); else why not:
    /// longer than <see cref="MaxOverrideLength"/> after trimming, or with a control character.
    /// </returns>
    public static string? OverrideProblem(string? envOverride)
    {
        if (Present(envOverride) is not { } value)
            return null;

        if (value.Length > MaxOverrideLength)
        {
            return string.Format(
                CultureInfo.InvariantCulture,
                "--env is {0} characters long; the most is {1}.",
                value.Length,
                MaxOverrideLength);
        }

        foreach (char c in value)
        {
            if (IsControl(c))
                return "--env contains a control character.";
        }

        return null;
    }

    private static void Add(List<string> segments, string label, string? value)
    {
        if (Present(value) is { } part)
            segments.Add(label + Escape(part));
    }

    // Only what would make a key ambiguous or unprintable; every escaped character is ASCII, so one
    // UTF-8 byte each. Ordinary names stay readable.
    private static string Escape(string value)
    {
        StringBuilder? escaped = null;
        for (int i = 0; i < value.Length; i++)
        {
            char c = value[i];
            if (c is '%' or '/' || IsControl(c))
            {
                escaped ??= new StringBuilder(value, 0, i, value.Length + 8);
                escaped.Append('%').Append(((int)c).ToString("X2", CultureInfo.InvariantCulture));
            }
            else
            {
                escaped?.Append(c);
            }
        }

        return escaped?.ToString() ?? value;
    }

    private static bool IsControl(char c) => c < ' ' || c == '\u007F';

    // The schema's spelling of each value. A value this version doesn't know is left out of the key
    // rather than read as another OS or architecture.
    private static string? Name(RunnerOs? os) => os switch
    {
        RunnerOs.Linux => "linux",
        RunnerOs.Windows => "windows",
        RunnerOs.MacOS => "macos",
        _ => null,
    };

    private static string? Name(RunnerArch? arch) => arch switch
    {
        RunnerArch.X64 => "x64",
        RunnerArch.X86 => "x86",
        RunnerArch.Arm64 => "arm64",
        RunnerArch.Arm => "arm",
        _ => null,
    };

    private static string? Present(string? value) => string.IsNullOrWhiteSpace(value) ? null : value!.Trim();
}
