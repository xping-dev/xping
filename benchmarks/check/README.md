# `xping check` benchmark

[Spec 038 §12.3](../../docs/specs/user-facing/038-check-ci-mode.md#123-ci-benchmark): times `xping check` on Q24's typical PR and fails when it misses the budget. Not in `Xping.slnx`; [`.github/workflows/benchmark.yml`](../../.github/workflows/benchmark.yml) runs it. No tests.

The assembly is named `Xping.History.Tests` because `Xping.History` shows its internals to that name only, and the linked size generator (`tests/Xping.History.Tests/Size/`) needs them.

## Commands

```sh
dotnet build benchmarks/check -c Release -o <bench>

# Spec 006's size generator. full: a year, 5 000 tests × 3 environments (about 1.5 h); small: seconds.
# Keeps <root>/depth1.git, the history's tip, which the fixture reads.
<bench>/Xping.History.Tests history --scale full --out <root>

# The C# repo (5 000 xUnit tests), the PR (40 files, 15 of them tests), TestResults/junit.xml and
# refs/remotes/origin/xping-history. Writes <out>/fixture.env (REPO, BASE_SHA, RESULTS_FILE).
<bench>/Xping.History.Tests fixture --out <out> --history <root>/depth1.git

# In <out>/repo, as the workflow does it (five times):
DOTNET_PROCESSOR_COUNT=2 taskset -c 0,1 xping check --provider none --base "$BASE_SHA" \
  --results "$RESULTS_FILE" --format json > <runs>/run-1.json

# Median per stage against CheckBudget: exit 1 when over.
<bench>/Xping.History.Tests summarize --runs <runs>
```

`--out` must be empty or absent. Local runs (no `taskset` on macOS) are for debugging; the bar is judged only in the workflow.
