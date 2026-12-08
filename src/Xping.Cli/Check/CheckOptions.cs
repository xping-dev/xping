// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers;
using Xping.Reporters;

namespace Xping.Cli.Check;

/// <summary>The options of <c>xping check</c> in CI mode (Spec 038 §3, §9).</summary>
/// <param name="Base">The <c>--base</c> value; null when not given.</param>
/// <param name="Results">The <c>--results</c> patterns. TODO(spec 038 phase 2): read through <c>ResultReader</c> (§4.4).</param>
/// <param name="Env">The <c>--env</c> leg. TODO(spec 038 phase 2): passed to <c>ProviderStamping.Environment</c>.</param>
/// <param name="Provider">The <c>--provider</c> value.</param>
/// <param name="Format">The <c>--format</c> value.</param>
/// <param name="Output">The <c>--output</c> path; null for stdout.</param>
/// <param name="NoComment">The <c>--no-comment</c> flag. TODO(spec 038 phase 3): the posting stage (§4.8).</param>
internal sealed record CheckOptions(
    string? Base,
    IReadOnlyList<string> Results,
    string? Env,
    ProviderChoice Provider,
    ReportFormat Format,
    string? Output,
    bool NoComment);
