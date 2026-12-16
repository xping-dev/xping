// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using System.Globalization;
using System.Text;

namespace Xping.Core.Rerun;

/// <summary>Re-runs through the team's template, one invocation per test (Spec 081 §7.3).</summary>
internal static class TemplatePlans
{
    private const string RegexSpecials = "\\^$.|?*+()[]{}/";

    /// <summary>Plans the re-run.</summary>
    /// <param name="request">The request.</param>
    /// <param name="template">Its template, valid.</param>
    /// <param name="tests">The runnable tests, one per key, in key order.</param>
    /// <param name="skipped">The tests skipped so far.</param>
    /// <returns>The plan.</returns>
    public static RerunPlan Plan(
        RerunRequest request, ParsedTemplate template, IReadOnlyList<RerunTest> tests, List<RerunSkip> skipped)
    {
        bool inPlace = !template.Values.Contains(TemplateValue.Results);
        List<RerunInvocation> invocations = [];
        foreach (RerunTest test in tests)
        {
            string results = string.Create(
                CultureInfo.InvariantCulture, $"{request.ResultsDirectory}/{invocations.Count + 1}");
            Dictionary<TemplateValue, string?> values = Values(test, request.WorkingDirectory, results);
            if (template.Values.Any(v => string.IsNullOrEmpty(values[v])))
            {
                skipped.Add(new RerunSkip(test.Key, RerunSkipReason.NoValue));
                continue;
            }

            string[] argv = [.. template.Tokens.Select(t => string.Concat(t.Select(p => Render(p, values))))];
            if (!CommandLines.Fits(argv))
            {
                skipped.Add(new RerunSkip(test.Key, RerunSkipReason.TooLong));
                continue;
            }

            invocations.Add(new RerunInvocation(
                argv, inPlace ? null : results, RerunScope.Test, [test.Key], CommandLines.IsCmdSafe(argv)));
        }

        return new RerunPlan(
            RerunRunner.Template, invocations, [.. skipped.OrderBy(s => s.Key, StringComparer.Ordinal)], null);
    }

    private static Dictionary<TemplateValue, string?> Values(RerunTest test, string workingDirectory, string results)
    {
        RunName name = RunName.Of(test);
        return new Dictionary<TemplateValue, string?>
        {
            [TemplateValue.Name] = test.DisplayName,
            [TemplateValue.Fqn] = name.Name,
            [TemplateValue.Class] = name.HasMethod ? name.Class : null,
            [TemplateValue.Method] = name is { HasMethod: true, Class: not null } ? name.Method : null,
            [TemplateValue.File] = test.SourceFile is null ? null : Relative(test.SourceFile, workingDirectory),
            [TemplateValue.Results] = results,
        };
    }

    private static string Render(TemplatePart part, Dictionary<TemplateValue, string?> values)
    {
        if (part.Value is not { } value)
            return part.Text;

        string text = values[value]!;
        if (!part.Regex)
            return text;

        StringBuilder escaped = new(text.Length);
        foreach (char c in text)
        {
            if (RegexSpecials.Contains(c, StringComparison.Ordinal))
                escaped.Append('\\');
            escaped.Append(c);
        }

        return escaped.ToString();
    }

    // Both paths are repo-relative with '/'; the runner resolves paths from where it runs.
    private static string Relative(string file, string directory)
    {
        string[] from = directory.Split('/', StringSplitOptions.RemoveEmptyEntries);
        string[] to = file.Split('/');
        int shared = 0;
        while (shared < from.Length && shared < to.Length - 1 && from[shared] == to[shared])
            shared++;

        return string.Join('/', Enumerable.Repeat("..", from.Length - shared).Concat(to[shared..]));
    }
}
