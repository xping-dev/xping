// SPDX-License-Identifier: MIT
// Copyright (c) Xping

using Xping.Core.Rerun;

namespace Xping.Core.Tests.Rerun;

public sealed class RerunGoldenTests
{
    public static TheoryData<string> Cases() => [.. RerunSamples.Cases()];

    [Theory]
    [MemberData(nameof(Cases))]
    public void GoldenPlansMatch(string name) =>
        Assert.Equal(
            File.ReadAllText(RerunSamples.PlanFile(name)).ReplaceLineEndings("\n"),
            RerunSamples.Json(RerunPlanner.Plan(RerunSamples.Request(name))));

    [Theory]
    [MemberData(nameof(Cases))]
    public void PlansDontDependOnTestOrder(string name)
    {
        RerunRequest request = RerunSamples.Request(name);
        string expected = RerunSamples.Json(RerunPlanner.Plan(request));

        // Fixed seeds, so a failure repeats.
        for (int seed = 0; seed < 5; seed++)
        {
            RerunTest[] tests = [.. request.Tests];
#pragma warning disable CA5394 // Not security: a repeatable shuffle.
            new Random(seed).Shuffle(tests);
#pragma warning restore CA5394
            Assert.Equal(expected, RerunSamples.Json(RerunPlanner.Plan(request with { Tests = tests })));
        }

        Assert.Equal(expected, RerunSamples.Json(RerunPlanner.Plan(request with { Tests = [.. request.Tests.Reverse()] })));
    }

    // Review the diff.
    [Fact(Explicit = true)]
    public void RegenerateGoldens()
    {
        foreach (string name in RerunSamples.Cases())
            File.WriteAllText(RerunSamples.PlanFile(name), RerunSamples.Json(RerunPlanner.Plan(RerunSamples.Request(name))));
    }
}
