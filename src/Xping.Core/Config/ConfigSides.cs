// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Diagnostics.CodeAnalysis;
using Xping.Core.Diagnostics;

namespace Xping.Core.Config;

/// <summary>
/// The base and head config of one run, and which side each section comes from (Spec 005 §10).
/// A pull request can't weaken the check that runs on it: policy comes from both sides, history and
/// analysis from base, and a wide suppression only once it is in both.
/// </summary>
/// <param name="Base">The base commit's config, or the defaults when it has none or it is invalid.</param>
/// <param name="Head">The head's config.</param>
public sealed record ConfigSides(XpingConfig Base, XpingConfig Head)
{
    /// <summary>Both sides from one file: a run without a diff base, or a default-branch run.</summary>
    /// <param name="config">The config.</param>
    /// <returns>The sides.</returns>
    [SuppressMessage(
        "Naming", "CA1720:Identifier contains type name",
        Justification = "Spec 005 §11 names it: one file for both sides. Not about System.Single.")]
    public static ConfigSides Single(XpingConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        return new(config, config);
    }

    /// <summary>
    /// Parses both sides of a run with a diff base. A null text means no file: the defaults. For
    /// base, pass null only when the base commit is present and lacks the file; a missing commit is
    /// the caller's exit 2 (§10).
    /// </summary>
    /// <param name="baseText">The base file's text, from <c>git show &lt;base&gt;:.xping.yml</c>.</param>
    /// <param name="baseLabel">How diagnostics name the base file, such as <c>&lt;base-sha&gt;:.xping.yml</c>.</param>
    /// <param name="headText">The head file's text.</param>
    /// <param name="headPath">How diagnostics name the head file.</param>
    /// <returns>
    /// The sides, null when head is invalid; and every diagnostic. Base errors come back as
    /// <see cref="DiagnosticCodes.BaseConfigUnusable"/> warnings, and base then means the defaults.
    /// </returns>
    public static (ConfigSides? Sides, IReadOnlyList<Diagnostic> Diagnostics) ForPullRequest(
        string? baseText, string baseLabel, string? headText, string headPath)
    {
        ArgumentNullException.ThrowIfNull(baseLabel);
        ArgumentNullException.ThrowIfNull(headPath);
        ConfigLoadResult head = headText is null
            ? new ConfigLoadResult(XpingConfig.Default, [])
            : ConfigLoader.Parse(headText, headPath);

        // Equal texts give one instance for both sides, so the policy is resolved once (PolicySides).
        if (string.Equals(baseText, headText, StringComparison.Ordinal))
            return (head.Config is null ? null : Single(head.Config), head.Diagnostics);

        var diagnostics = new List<Diagnostic>();
        XpingConfig baseConfig = XpingConfig.Default;
        if (baseText is not null)
        {
            ConfigLoadResult result = ConfigLoader.Parse(baseText, baseLabel);
            if (result.Config is null)
                diagnostics.AddRange(result.Diagnostics.Select(Unusable));
            else
            {
                baseConfig = result.Config;
                diagnostics.AddRange(result.Diagnostics);
            }
        }

        diagnostics.AddRange(head.Diagnostics);
        return (head.Config is null ? null : new ConfigSides(baseConfig, head.Config), diagnostics);
    }

    // §8: a broken base file never blocks the pull request that fixes it.
    private static Diagnostic Unusable(Diagnostic diagnostic) =>
        diagnostic.Severity == DiagnosticSeverity.Error
            ? DiagnosticCodes.Create(
                DiagnosticCodes.BaseConfigUnusable, diagnostic.Message, diagnostic.File, diagnostic.Line, diagnostic.Column)
            : diagnostic;

    /// <summary>
    /// The suppressions that apply, in head's order: every narrow (<c>test</c>) one from head, and a
    /// wide (<c>path</c>) one only when its key is in base too, as head writes it (§6.2, §10).
    /// </summary>
    public IReadOnlyList<AppliedSuppression> Suppressions
    {
        get
        {
            var baseKeys = new HashSet<string>(Base.Suppressions.Select(s => s.Key), StringComparer.Ordinal);
            return
            [
                .. Head.Suppressions
                    .Select(s => new AppliedSuppression(s, baseKeys.Contains(s.Key)))
                    .Where(s => s.Suppression.IsNarrow || s.InBase),
            ];
        }
    }

    /// <summary>Result file patterns: head's, the paths of this pipeline's own artifacts.</summary>
    public IReadOnlyList<GlobPattern> Results => Head.Results;

    /// <summary>History settings: base's, so a pull request can't point the check at a branch it controls.</summary>
    public HistoryConfig History => Base.History;

    /// <summary>Classification globs: base's, so a pull request can't reclassify files to escape rules.</summary>
    public AnalysisConfig Analysis => Base.Analysis;

    /// <summary>Capture settings: head's; <c>xping capture</c> has no base to read.</summary>
    public CaptureConfig Capture => Head.Capture;

    /// <summary>
    /// The configs whose policy Spec 019 resolves, taking the stricter level: base then head, or one
    /// when both sides are the same file.
    /// </summary>
    public IReadOnlyList<XpingConfig> PolicySides => ReferenceEquals(Base, Head) ? [Head] : [Base, Head];
}

/// <summary>A suppression that applies on this run (Spec 005 §10).</summary>
/// <param name="Suppression">Head's copy: its reason and line.</param>
/// <param name="InBase">
/// False for a narrow suppression new in head. Spec 019 applies such a one only to findings whose
/// test is on head (<see cref="Findings.TestSubject.OnHead"/>, or a finding from results), never to a
/// deleted test's (§6.2).
/// </param>
public sealed record AppliedSuppression(Suppression Suppression, bool InBase);
