// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rules;

/// <summary>
/// The <c>.xping.yml</c> suppression key that docs and messages suggest for a rule (Spec 046 §3.1).
/// The YAML key of Spec 005's <see cref="Config.SuppressionTarget"/>.
/// </summary>
public enum SuppressionTargetKind
{
    /// <summary>A <c>test</c> entry: a test name.</summary>
    Test,

    /// <summary>A <c>path</c> entry: a file pattern.</summary>
    Path,
}
