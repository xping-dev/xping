// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Facts;

namespace Xping.Core.Rules.Inputs;

/// <summary>What a changed file is for (Spec 004 §7.3, owner Spec 011).</summary>
public enum FileRole
{
    /// <summary>Test source.</summary>
    Test,

    /// <summary>Production source.</summary>
    Production,

    /// <summary>A snapshot or approved file.</summary>
    Snapshot,

    /// <summary>A CI pipeline definition.</summary>
    Pipeline,

    /// <summary>Test runner configuration.</summary>
    TestConfig,

    /// <summary>A build file.</summary>
    Build,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>A changed file and its role (Spec 004 §7.3, owner Spec 011).</summary>
/// <param name="File">Both versions of the file.</param>
/// <param name="Role">What the file is for, from Spec 011's classification and <c>.xping.yml</c>.</param>
public sealed record ChangedFile(SourceFilePair File, FileRole Role);
