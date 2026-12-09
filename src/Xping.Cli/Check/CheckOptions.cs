// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Providers;
using Xping.Reporters;

namespace Xping.Cli.Check;

/// <summary>The options of <c>xping check</c> (Spec 038 §3, §9; Spec 039 §3).</summary>
/// <param name="Base">The <c>--base</c> value; null when not given.</param>
/// <param name="Results">The <c>--results</c> patterns; empty when not given (§4.4).</param>
/// <param name="Env">The <c>--env</c> leg, the import context's <c>EnvOverride</c> (§4.4); null when not given.</param>
/// <param name="Provider">The <c>--provider</c> value.</param>
/// <param name="Format">The <c>--format</c> value.</param>
/// <param name="Output">The <c>--output</c> path; null for stdout.</param>
/// <param name="NoComment">The <c>--no-comment</c> flag: post no PR comment (§4.8).</param>
/// <param name="Local">The <c>--local</c> flag: check the working tree, read no provider, post nothing (Spec 039).</param>
/// <param name="Agent">The <c>--agent</c> flag: authorship <c>agent</c> (Spec 039 §4.6); only with <c>--local</c>.</param>
internal sealed record CheckOptions(
    string? Base,
    IReadOnlyList<string> Results,
    string? Env,
    ProviderChoice Provider,
    ReportFormat Format,
    string? Output,
    bool NoComment,
    bool Local,
    bool Agent);
