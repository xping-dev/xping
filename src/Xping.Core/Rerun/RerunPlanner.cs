// SPDX-License-Identifier: MIT
// Copyright (c) Xping

namespace Xping.Core.Rerun;

/// <summary>
/// Turns failed tests into the commands that re-run only them (Spec 081). Pure: no processes, no
/// IO, no clock, no environment.
/// </summary>
public static class RerunPlanner
{
    /// <summary>Plans one re-run attempt.</summary>
    /// <param name="request">What to re-run.</param>
    /// <returns>The plan; the same for the same request, whatever the order of its tests.</returns>
    public static RerunPlan Plan(RerunRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);

        (List<RerunTest> tests, List<RerunSkip> skipped) = Runnable(request);

        // The team asked for the template, so a broken one is reported, never replaced by a builder.
        if (request.Template is not null)
        {
            ParsedTemplate template = TemplateParser.Parse(request.Template);
            return template.Errors.Count > 0
                ? Unavailable(RerunRunner.Template, RerunUnavailableReason.InvalidTemplate, null, template.Errors)
                : TemplatePlans.Plan(request, template, tests, skipped);
        }

        DetectedRunner detected = RunnerDetection.Detect(request.Command, request.DotnetMode);
        if (detected.Program is null)
            return Unavailable(RerunRunner.Unknown, RerunUnavailableReason.EmptyCommand, null);

        return detected.Runner switch
        {
            RerunRunner.Unknown =>
                Unavailable(RerunRunner.Unknown, RerunUnavailableReason.UnknownRunner, detected.Program),
            RerunRunner.DotnetTestVSTest or RerunRunner.DotnetTestMtp =>
                DotnetTestPlans.Plan(request, detected, tests, skipped),
            _ => Unavailable(detected.Runner, RerunUnavailableReason.NotBuilt, detected.Program),
        };
    }

    private static RerunPlan Unavailable(
        RerunRunner runner, RerunUnavailableReason reason, string? program, IReadOnlyList<string>? errors = null) =>
        new(runner, [], [], new RerunUnavailable(reason, program, errors ?? []));

    // One test per key, in key order; the indistinct ones are skipped, since a re-run's outcome
    // couldn't be credited to the one that failed.
    private static (List<RerunTest> Runnable, List<RerunSkip> Skipped) Runnable(RerunRequest request)
    {
        List<RerunSkip> skipped = [];
        List<RerunTest> runnable = [];
        foreach (IGrouping<string, RerunTest> copies in request.Tests
            .GroupBy(t => t.Key, StringComparer.Ordinal)
            .OrderBy(g => g.Key, StringComparer.Ordinal))
        {
            if (copies.Any(t => t.Indistinct))
            {
                skipped.Add(new RerunSkip(copies.Key, RerunSkipReason.Indistinct));
                continue;
            }

            runnable.Add(copies
                .OrderBy(t => t.FullyQualifiedName, StringComparer.Ordinal)
                .ThenBy(t => t.ConcreteClass, StringComparer.Ordinal)
                .ThenBy(t => t.DisplayName, StringComparer.Ordinal)
                .ThenBy(t => t.SourceFile, StringComparer.Ordinal)
                .First());
        }

        return (runnable, skipped);
    }
}
