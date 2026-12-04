// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Collections.Generic;

namespace Xping.Session.Models.Environments;

/// <summary>What the provider's variables say about the runner (Spec 024 §4.2).</summary>
/// <param name="Os">The operating system, where the provider has a variable for it.</param>
/// <param name="Arch">The architecture, where the provider has a variable for it.</param>
/// <param name="Image">The hosted image.</param>
/// <param name="Pool">The agent pool.</param>
/// <param name="Tags">Runner tags, sorted ordinal. Information only, not part of the key.</param>
/// <param name="Type">Who hosts the runner.</param>
/// <param name="Name">The runner's name. Sensitive: session only, never history or the check result.</param>
public sealed record RunnerFacts(
    RunnerOs? Os,
    RunnerArch? Arch,
    string? Image,
    string? Pool,
    IReadOnlyList<string>? Tags,
    RunnerType? Type,
    string? Name)
{
    /// <summary>Nothing known.</summary>
    public static RunnerFacts Unknown { get; } = new(null, null, null, null, null, null, null);
}
