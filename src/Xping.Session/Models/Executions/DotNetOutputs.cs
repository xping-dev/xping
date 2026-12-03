// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Text.RegularExpressions;

namespace Xping.Session.Models.Executions;

/// <summary>
/// Reads the assembly and the target framework from a .NET test binary's path (Spec 020 §5.3,
/// Spec 061 §6), so the JUnit and TRX importers and the SDK name both alike.
/// </summary>
public static class DotNetOutputs
{
    private const RegexOptions Options = RegexOptions.CultureInvariant | RegexOptions.IgnoreCase;

    // net10.0, net8.0-windows, net8.0-windows10.0.19041.0, netcoreapp3.1, net48, netstandard2.0.
    private static readonly Regex Tfm = new(
        @"^(?:net\d+\.\d+(?:-[a-z][a-z0-9.]*)?|netcoreapp\d+\.\d+|net\d{2,3}|netstandard\d+\.\d+)$",
        Options);

    // <os>[-<qualifier>]-<arch>: win-x64, linux-musl-x64, ubuntu.22.04-arm64.
    private static readonly Regex Rid = new(
        @"^[a-z][a-z0-9.]*(?:-[a-z0-9.]+)?-(?:x64|x86|arm64|arm|s390x|ppc64le|loongarch64|riscv64)$",
        Options);

    /// <summary>Reads a test binary's path.</summary>
    /// <param name="path">
    /// The path, with <c>/</c> or <c>\</c> separators, or just the file name.
    /// </param>
    /// <returns>
    /// The assembly (the file name without its extension) and the target, each absent when the path
    /// doesn't give it.
    /// </returns>
    /// <remarks>
    /// The target is the folder holding the binary when that is a TFM; else, when that folder is an
    /// artifacts-layout folder (<c>&lt;config&gt;[_&lt;tfm&gt;][_&lt;rid&gt;]</c>), its TFM part;
    /// else, when it is a runtime identifier, the folder above it when that is a TFM. The TFM check
    /// comes first, so <c>net8.0-windows</c> is never read as a runtime identifier, and the
    /// artifacts check before the RID one, since <c>release_net8.0_win-x64</c> ends like a RID.
    /// </remarks>
    public static DotNetOutput Parse(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return new DotNetOutput(null, null);

        string[] segments = path!.Trim().Replace('\\', '/').Split(['/'], StringSplitOptions.RemoveEmptyEntries);
        if (segments.Length == 0)
            return new DotNetOutput(null, null);

        string file = segments[segments.Length - 1];
        int dot = file.LastIndexOf('.');
        string? assembly = dot > 0 ? file.Substring(0, dot) : file;

        string? folder = segments.Length > 1 ? segments[segments.Length - 2] : null;
        string? above = segments.Length > 2 ? segments[segments.Length - 3] : null;

        return new DotNetOutput(string.IsNullOrWhiteSpace(assembly) ? null : assembly, TargetOf(folder, above));
    }

    private static string? TargetOf(string? folder, string? above)
    {
        if (folder is null)
            return null;

        if (Tfm.IsMatch(folder))
            return folder;

        if (folder.IndexOf('_') >= 0)
            return ArtifactsTarget(folder);

        return Rid.IsMatch(folder) && above is not null && Tfm.IsMatch(above) ? above : null;
    }

    // debug_net8.0 → net8.0, release_net8.0_win-x64 → net8.0. The last TFM part wins.
    private static string? ArtifactsTarget(string folder)
    {
        string[] parts = folder.Split('_');
        for (int i = parts.Length - 1; i > 0; i--)
        {
            if (Tfm.IsMatch(parts[i]))
                return parts[i];
        }

        return null;
    }
}

/// <summary>What a test binary's path says about it.</summary>
/// <param name="Assembly">The assembly's simple name, e.g. <c>Acme.Shop.Tests</c>.</param>
/// <param name="Target">The target framework moniker, e.g. <c>net10.0</c>.</param>
public sealed record DotNetOutput(string? Assembly, string? Target);
