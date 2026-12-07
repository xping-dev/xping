---
spec: "027"
status: done
depends_on: ["005", "007", "011", "017", "018", "019"]
---

# Spec 027: Batch Analysis Mode

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-027-batch-analysis-mode) (pre-spec §12.4–5; Q21, Q24, Q28). This file says exactly what to build.
> Contract: the hidden `xping analyze` command, its manifest (§4) and its pairs dump (§7.2), all internal; per-tuple output is Spec 007's check result with `mode: batch`. Code: the diff pipeline in `Xping.Cli/Analysis`, shared with `check` (Spec 038), and `AnalyzeCommand`. Three new diagnostics (XPD045–XPD047). No new package, no new exit code.

## 1. Summary

The public-PR study (Spec 065) and this repo's precision tests need to run the diff engine over many (repo, base, head) tuples, outside CI, without a provider, results or history. This spec builds that:

- a hidden command, `xping analyze`, for one tuple or a manifest of many (§3, §4);
- the **diff pipeline** it runs: change set → config → analyzers → matcher → class-under-test flag → rules → policy (§5). `check` (Spec 038) runs the same code and adds provider, results and history around it;
- one Spec 007 check result per tuple, `mode: batch` (§6);
- an optional dump of what the engine saw: the facts and the test pairs with their scores (§7).

Rules of thumb: **the study measures the shipped engine**: same pipeline, same rule list, same caps as `check`. **Batch reads only local git objects**: no fetch, no provider, no CI environment, no working tree. **The same tuple gives the same bytes**, whatever the machine, the clone's location or the order of the manifest.

Fetching PRs from GitHub is not here. It lives in Spec 065's tooling, in a separate repo, which hands this command local clones (AGENTS.md hard rule: no outbound calls).

## 2. Conventions

As Spec 004 §2 and Spec 011 §2. Also:

| Term | Meaning |
|---|---|
| Tuple | One (repo, base, head) to analyze, with an `id`. |
| Manifest | A JSON Lines file of tuples (§4). |
| B, M, H | Spec 011 §2: the base the tuple names, the merge base, the head. |
| Result | Spec 007's `CheckResult` for one tuple. |

## 3. Command

`analyze` is a subcommand of the root with `Hidden = true`: absent from `--help` and the docs, but parsed like any other. It is for Xping's own tooling, not for users; the stable contract users get is `check` and `check --local`.

**Single form**: one tuple, output like `check`.

```
xping analyze --base <rev> --head <rev> [--repo <path>] [--agent] [--format text|json] [--output <file>] [--facts <dir>]
```

**Manifest form**: many tuples, one file each.

```
xping analyze --manifest <file> --output <dir> [--facts <dir>] [--skip-existing]
```

| Option | Form | Meaning |
|---|---|---|
| `--repo <path>` | single | The repository. Default: the current directory. A worktree or a bare repo (§5.1). |
| `--base <rev>`, `--head <rev>` | single, required | Any revision git resolves locally (`<sha>`, `main`, `refs/pull/12/head`). |
| `--agent` | single | Authorship `agent` (§5.4), as `check --local --agent` (Spec 039). |
| `--format` | single | `text \| json`, default `text`. `text` is Spec 034's reporter. Both go through Spec 034's `ReporterFactory` and destination (stdout or `--output`), and the result's diagnostics go to stderr once whatever the format, as for `check` (Spec 034 §3). No `sarif`: nobody needs it here. |
| `--output` | both | Single: write the report to this file instead of stdout. Manifest, required: the directory for the results (§6.2), created if missing. |
| `--manifest <file>` | manifest | The manifest (§4). Excludes `--repo`, `--base`, `--head`, `--agent` and `--format`: a usage error (exit 64) names the clash. |
| `--facts <dir>` | both | Also write the facts and pairs dump (§7) into this directory, created if missing. Manifest form: not the `--output` directory. |
| `--skip-existing` | manifest | Don't run a tuple that already has a complete, non-error result (§6.2), so a stopped run can resume. |

Without `--manifest`, a missing `--base` or `--head` is exit 64, as any parse error (AGENTS.md: parse errors exit 64). So is `--manifest` without `--output`. Dump and result names must never meet: in the manifest form `--facts` must not be the `--output` directory, and in the single form `--output` must not be `<facts>/facts.json` or `<facts>/pairs.json`. Paths are compared after resolving, ignoring case, since macOS and Windows file systems do. A clash is exit 64.

## 4. Manifest

UTF-8 JSON Lines: one tuple per line, as a JSON object. Blank lines are skipped. Lines are numbered from 1 for diagnostics.

```json
{"id":"dotnet-runtime-101234","repo":"clones/dotnet-runtime","base":"3f2b…","head":"9c1e…","agent":true,"title":"Fix flaky timeout","description":"…"}
```

| Property | Type | Rule |
|---|---|---|
| `id` | string, required | `^[A-Za-z0-9][A-Za-z0-9._-]{0,99}$`, and not a Windows device name (`CON`, `PRN`, `AUX`, `NUL`, `COM1`–`COM9`, `LPT1`–`LPT9`, any case, alone or before a `.`); unique in the manifest by ordinal compare after case folding, so two ids never map to one file on a case-insensitive file system. Names the output files (§6.2). |
| `repo` | string, required | A path. Relative paths are relative to the manifest's directory, not the current one, so a manifest moves with its clones. |
| `base`, `head` | string, required | As `--base`, `--head`. |
| `agent` | boolean | As `--agent`. Default `false`. |
| `title`, `description` | string | The PR's title and description, as Spec 065's tooling fetched them. Cut as Spec 008 §3.1 cuts them (1 024 and 65 536 UTF-16 code units, never inside a surrogate pair). Untrusted (Q28): matched and quoted, never interpreted. |

A `null` for an optional property (`agent`, `title`, `description`) reads as absent: a PR without a body comes back from the API as `null`. Required strings must not be empty. A leading UTF-8 BOM is skipped.

The whole manifest is read and checked before any tuple runs. Any problem is **XPD045** (error) with the line number, one per problem, and exit 2 with nothing run:

- the file is missing, unreadable, over 64 MiB or not UTF-8;
- a line isn't a JSON object, or holds an unknown property (a typo such as `haed` must not silently drop a field), a property twice, a wrong type or a value outside its rule;
- a required property is missing, or an `id` repeats (both lines named);
- more than 100 000 tuples.

A `repo` that doesn't exist, or a revision git can't resolve, is not a manifest problem: it is that tuple's input error (§6.3). A study manifest names clones made earlier; one may be gone.

Tuples run **in manifest order, one at a time** (§10). To use more cores, split a manifest that has passed the check above (`split -l`) and run one process per part into the same `--output` directory. Ids are unique, so the parts never write the same result. A duplicate across parts of a manifest that was split unchecked is not detected; temp files carry the process ID (§6.2), so even then each final file is one process's complete write.

## 5. The diff pipeline (`Xping.Cli/Analysis`)

`check` (Spec 038), `check --local` (Spec 039) and `analyze` share one pipeline, so a study finding is what a PR would have shown. It lives in `Xping.Cli`: it wires `Xping.Core` to `Xping.Analyzers.*`, and only the CLI may reference both (AGENTS.md module boundaries). Spec 038 adds the provider context, the identity scan, result import, history and the side reporters around it; it does not rebuild these steps.

### 5.1 Repository

`--repo` (or the manifest's `repo`) is resolved to an absolute path. `git rev-parse --is-bare-repository` picks the root: the path itself for a bare repo, `git rev-parse --show-toplevel` otherwise. Missing or not a git repo → **XPD017** `WorkspaceUnavailable` (Spec 007 §7), an input error for that tuple. Its message names the repo as the tuple wrote it (the manifest's `repo` value or `--repo`), never the resolved absolute path: there is no repo root yet to scrub it with.

A **partial clone** is refused with **XPD047** `PartialCloneRefused` before anything is read. `AnalyzeCommand` checks it, not `DiffPipeline`: `check` in CI allows partial clones to fetch lazily from `origin` (Spec 011 §9). The check: `git config --get extensions.partialClone` finds it set, or `git config --type=bool --get-regexp` finds any `remote.<name>.promisor` set to true. A config git can't read counts as partial: refusing is the safe side. Git only honours `GIT_NO_LAZY_FETCH` from 2.44 (Spec 011 §9); on older git a missing blob would be fetched from a third-party remote, against AGENTS.md's hard rule. Refusing the clone holds on every git version.

A bare repo works because batch reads only objects (§5.2–§5.3). In a worktree, the working tree, the index and untracked files are never read; what is checked out doesn't change the result.

### 5.2 Range and change set

Spec 011 `Commits` mode with `ChangeRequest(RepoRoot, Commits, ExplicitBase: base, DiffBaseSha: null, DiffBaseRef: null, Head: head, ProviderCommitSha: null, PullRequestHeadSha: null, DiffExpected: true, ProviderMergeCommitPossible: false, AllowFetch: false)`.

- B and H are resolved locally (`rev-parse --verify --end-of-options <rev>^{commit}`). Either missing → XPD024. M is `git merge-base B H`; none (unrelated histories, or a shallow clone cut above it) → XPD024 at once (Spec 011 §4.3: no deepening in batch).
- So the diff is GitHub's "files changed" view of a PR: `M..H`, the same three-dot diff `check` gets from a merge commit's first parent.
- No download: `analyze` refuses partial clones (§5.1), and `GIT_NO_LAZY_FETCH=1` (Spec 011 §9) stays as a second guard. Spec 065's tooling makes full clones, or fetches the PR refs into one.
- Same caps as `check`: the file cap, the per-file size limit, the rename limit (Spec 011 §5, §7.3). A study PR over the cap gets the diagnostics a real PR would.
- Commit messages: Spec 011 §8 over `M..H`.

### 5.3 Config

In batch (`Commits` mode) both sides come from commits, never from the working tree: base from M, head from H, read with `GitChangeSource.ReadFile` and passed to `ConfigSides.ForPullRequest` (Spec 005 §10). So the head side is what the PR's own commit says, as in CI. A missing file is the defaults (public repos have none). An invalid base file is XPD012 and the defaults; an invalid head file is that tuple's input error (exit 2), as for `check`.

In `WorkingTree` mode (`check --local`, Spec 039) `DiffPipeline` reads the head side from the working tree instead, as Spec 005 §10 says; the base side still comes from M. `check` in CI reads head from H, as batch does.

The analysis config (test globs, `analysis.production`) comes from base, as Spec 005 §10 says, and feeds Spec 011's `ClassificationOptions`. So step order: range (§5.2) → config → change set load.

### 5.4 Analysis, rules, policy

1. `StaticAnalysis.Run` over the `Test` files' `SourceFilePair`s with the analyzers `check` uses (Spec 003 §4; Spec 011 §7.2 for omitted files) → `ChangeSetFacts`.
2. `TestChangeMatcher.Match` (Spec 017) → `TestMatch`.
3. `DeclaredTypes.Read` and `ClassUnderTestFlags.Apply` (Spec 018 §5.5).
4. `RuleInputs`:
   - `TestChanges`, `ChangedFiles` from steps 2–3 and the change set;
   - `PullRequestText(title, description, commitMessages)`; title and description from the manifest, `null` in the single form;
   - `Results` and `Baselines`: `null`. Rules that require them are skipped with XPD029 (Spec 018 §3.3); rules with optional history run diff-only. "Diff-only rules" needs no separate list;
   - `FingerprintSearch`: Spec 033's `GitFingerprintSearch.ForCommit` over the head **commit** H (`git grep -F -l` for every value at once, then the matched blobs), not the checkout, prefetched with the values of step 2's changes (Spec 033 §4.5). Until Spec 033 phase 2 ships, `null`.
5. `RuleEngine.Run(CheckRules.All, inputs, PolicyEngine.OffRuleIds(sides), time, ct)` (Spec 018), called inside `CheckEvaluation` (§9). The same list as `check`; no batch-only rules, no batch-only off switch.
6. `PolicyEngine.Resolve(findings, sides, hasDiffBase: true, testChanges, authorship)` (Spec 019). Authorship: `--agent` or `agent: true` gives `agent` with one signal, kind `agentFlag` (Spec 019 §7), text `Marked as agent-authored by the caller.`; otherwise Spec 050's detection over the range's commits (git signals only: there is no provider), and `AuthorshipVerdict.Unknown` until Spec 050 ships. The agent overlay then applies as in CI. Spec 039's `--agent` uses the same signal.
7. `CheckResults.Build(CheckMode.Batch, …)` (Spec 007 §12), called by the command with the evaluation's findings, diagnostics and stages (§9).

Stage timings use Spec 038's names, as far as they apply: `git` (§5.1, which `AnalyzeCommand` times and adds to the pipeline's `git` stage, then §5.2 and the config read), `analysis` (steps 1–3, plus Spec 033's fingerprint prefetch, which `FingerprintSearches.Create` times and the caller adds to this entry), `rules`, `policy`. The single form adds `startup`.

### 5.5 Environment

Batch never reads CI variables: no Spec 008 detection, no provider adapter, no token. A study running inside a GitHub Actions job gets the same results as on a laptop. The `inputs` fields that come from a provider (`provider`, `repository`, `event`, `run`, `pullRequest`) are absent.

## 6. Output

### 6.1 The result

One Spec 007 check result per tuple, with:

- `mode: batch` (a new value, §14);
- `inputs.base` `{ sha: M, ref }` and `inputs.head` `{ sha: H, ref }`. `sha` is the merge base (Spec 011 §10), as in every mode. `ref` is always written in batch: the base or head **input** exactly as the tuple gave it, a full SHA included. So `base.ref` names B, not `sha`, and B stays in the result when it differs from M;
- `inputs.changes` `{ files, testFiles }` (new, §14): changed files in the change set, and those with role `Test`. Spec 065 measures the p90 PR size from it (Q24);
- `inputs.results: []`; no `history`;
- `exitCode`: what `check` would exit for these findings (Spec 007 §6), so a precision test can assert it.

Paths go through Spec 007's `MessageScrubber` with the tuple's repo root, so no absolute clone path is written and the bytes don't depend on where the clone sits.

### 6.2 Files (manifest form)

- `<output>/<id>.json`: the result, `CheckResultJson.Write`. Written to `<id>.json.<pid>.tmp` in the same directory, then renamed over the target, so a file that exists is complete. It is the tuple's **last** write: the facts dump (§7) is renamed into place first, so a result file means every file of the tuple is there. `--skip-existing` skips a tuple when `<id>.json` exists, its `outcome` isn't `error`, and, with `--facts`, both dump files exist. Anything else runs again, so a resume after a bug fix redoes the failed tuples, and adding `--facts` on resume fills the dumps. On cancellation the running tuple's temp files are deleted; a killed process can leave `.tmp` files, which a later run ignores and never reads as results.
- stdout: one line per tuple, `<id> <outcome> <n> findings` (`<id> skipped` with `--skip-existing`), then `<n> tuples: <a> pass, <b> warn, <c> block, <d> error, <e> skipped`. A run that stops (XPD046) or is cancelled prints no summary line. Tuple diagnostics go into its result only, not to stderr: a 10 000-tuple run would otherwise print one XPD029 per tuple.
- Output files are only ever written under `--output` and `--facts`, by `id`, which §4 limits to safe names.

### 6.3 Failures per tuple

A tuple that fails gets an error result (Spec 007 §7) and the run goes on:

| Cause | Result |
|---|---|
| Repo missing or not a repo | XPD017, `exitCode: 2`. |
| A partial clone (§5.1) | XPD047, `exitCode: 2`. |
| A revision or blob missing, no merge base | XPD024, `exitCode: 2`. |
| Invalid head `.xping.yml` | XPD009, `exitCode: 2`. |
| An exception in the pipeline | XPD018 with the exception type and the scrubbed message, `exitCode: 70`. The stack trace goes to the verbose log. |

Rule failures are already contained by the engine (XPD030, Spec 018 §3.4) and analyzer failures per file (XPD008). They give a normal result.

## 7. Facts dump (`--facts`)

Written before the result (§6.2), by the same temp-and-rename rule. Manifest form: `<facts>/<id>.facts.json` and `<facts>/<id>.pairs.json`. Single form: `<facts>/facts.json` and `<facts>/pairs.json`. Facts quote source; they stay on the machine that ran the batch (Spec 003 §5).

### 7.1 `facts.json`

The `ChangeSetFacts` of §5.4 step 1, written with `FactsJson` (Spec 003 §5), canonical form. A tuple that fails before step 1 writes neither file, and an older dump under its name is deleted, so a dump on disk is always the last run's (both forms). One that fails after step 1 (an internal error, §6.3) still writes both: they are what helps debug it.

### 7.2 `pairs.json`

What the matcher and the flag decided, for labelling and for tuning Spec 017's thresholds (Q11). Internal: versioned by `pairsVersion`, changed freely, read only by Spec 065's tooling.

```
pairs:      pairsVersion: 1, changes[], candidates[], diagnostics[]
change:     kind, isPrimary, old?, new?, pairedBy?, score?, ambiguousWith[], classUnderTest?
candidate:  old, new, measure, score, runnerUp, outcome
test:       path, name, span
classUnderTest: type, changed?, paths[]
```

- `changes` and `candidates` in Spec 017 §7's order; `ambiguousWith` in its order. Enum values camelCase. `test.name` is the facts' fully qualified name (Spec 003 §3.2), `span` the test's span. `classUnderTest.changed` is absent when unknown (Spec 018 §5.4).
- `diagnostics`: the matcher's (XPD028), as in Spec 007 §3.3.
- Scores are written as Spec 007 §4.2 writes doubles: shortest round-trip form, always with a fraction or exponent.
- Writer rules, stated here because they differ from `FactsJson`'s: fixed property order (as listed above), two-space indent, `\n` line ends and a trailing newline, no `null` (absent instead), and empty arrays and `false` (`isPrimary`) **written**, so "none" is explicit.

`MatchJson.Write(TestMatch, IReadOnlyList<TestChange>, Stream)` in `Xping.Core/Matching` writes it; no reader.

## 8. Exit codes

| Code | Single form | Manifest form |
|---|---|---|
| 0 | `pass` or `warn` | Every tuple ran or was skipped, none with an internal error. Tuple input errors don't count: a study manifest has PRs whose commits are gone. |
| 1 | `block` | never |
| 2 | Input error (§6.3) or an output file that can't be written (XPD046) | XPD045, or XPD046; the run stops at the first unwritable file. Wins over 70: a run that stopped is reported as stopped. |
| 64 | Parse error | Parse error |
| 70 | Internal error | At least one tuple had one (§6.3). All tuples still run first. |
| 130 | Cancelled | Cancelled: the running tuple stops and its temp files are deleted (§6.2). |

Batch-level diagnostics (XPD045, XPD046) go to stderr as text, one per line, `<code> <file>:<line>: <message>` (the location when there is one); they belong to no tuple, so no result holds them. The single form's `--facts` dump that can't be written is XPD046 the same way, and no report is written, except when the tuple also had an internal error: then the error report is still written and the exit is 70, as for any internal error.

No new codes (AGENTS.md). The single form follows `check` so a precision test asserts `check`'s exit code. Exit 2 for an output that can't be written is not a new meaning: Spec 007 §11 already gives it to `check --output`. Only the wording of `ExitCodes.InputError` and `docs/reference/exit-codes.md` lagged; this spec's phase 1 widens it (§13).

## 9. C# API (`Xping.Cli/Analysis`)

```csharp
internal sealed record DiffRequest(
    string RepoRoot, ChangeRequest Change, string? Title, string? Description);

internal sealed record DiffAnalysis(
    ChangeSet Changes,
    ConfigSides Sides,
    ChangeSetFacts Facts,
    TestMatch Match,
    IReadOnlyList<TestChange> TestChanges,     // with ClassUnderTest set
    ClassificationOptions Classification,     // what Changes was loaded with; Spec 033's search reuses it
    PullRequestText PullRequestText,
    IReadOnlyList<Diagnostic> Diagnostics,     // change set, config (XPD012), analysis, matcher, XPD031
    IReadOnlyList<StageTiming> Stages);        // git, analysis

internal sealed class DiffPipeline
{
    public DiffPipeline(GitChangeSource git, IReadOnlyList<IStaticAnalyzer> analyzers,
        IReadOnlyList<IDeclaredTypeReader> readers, TimeProvider time);

    // §5.2–§5.4 steps 1–3. An input error (XPD024 from Spec 011, an invalid head config from
    // ConfigSides.ForPullRequest) throws DiffInputException with its diagnostics. Null when Spec 011's
    // Resolve returns null (a check run without a diff base, Spec 038 §4.3); never in batch, which has a base.
    public DiffAnalysis? Analyze(DiffRequest request, CancellationToken cancellationToken);
}

internal sealed class DiffInputException : Exception { public IReadOnlyList<Diagnostic> Diagnostics { get; } }

internal static class CheckEvaluation
{
    // §5.4 steps 4–6 with CheckRules.All. diff is null for a check without a diff base (Spec 011 §3:
    // a push or scheduled run); then hasDiffBase is false and TestChanges, ChangedFiles are null.
    // check passes its assembled run (Spec 023) and baselines; analyze passes null for both.
    // sides: null when diff is set (diff.Sides is used: both sides, Spec 018 §3.2); required when diff is
    // null (ConfigSides.Single). Both or neither is an ArgumentException.
    public static Evaluation Evaluate(
        DiffAnalysis? diff, ConfigSides? sides, TestRun? results, IBaselineSource? baselines,
        IFingerprintSearch? fingerprints, AuthorshipVerdict authorship,
        TimeProvider time, CancellationToken cancellationToken);

    // The same with another rule list: tests only (InternalsVisibleTo the test project).
    internal static Evaluation Evaluate(IReadOnlyList<IRule> rules, /* the same parameters */ …);
}

internal sealed record Evaluation(
    PolicyResult Policy,                        // Spec 019: resolved findings and summary
    IReadOnlyList<Diagnostic> Diagnostics,      // diff's, then the engine's (XPD029, XPD030), then policy's
    IReadOnlyList<StageTiming> Stages,          // diff's stages, then rules, policy
    IReadOnlyList<RuleRun> Runs);               // Spec 018 §3.7, for the verbose log (Spec 038 §4.6)

internal static class BatchManifest
{
    // §4. All problems as XPD045; Tuples empty when there are any. path is absolute; shownAs is
    // how diagnostics name the file (the path as the user gave it), path when null.
    public static (IReadOnlyList<BatchTuple> Tuples, IReadOnlyList<Diagnostic> Diagnostics) Read(
        string path, string? shownAs = null);
}

// The analyzers the pipeline is built with: always CheckAnalyzers.Set, registered in DI and carried
// on CliContext.Analyzers, so an in-process test can add an analyzer that fails in ways real ones don't.
internal sealed record AnalyzerSet(IReadOnlyList<IStaticAnalyzer> Analyzers, IReadOnlyList<IDeclaredTypeReader> Readers);

internal sealed record BatchTuple(int Line, string Id, string Repo, string Base, string Head,
    bool Agent, string? Title, string? Description,
    string RepoAsWritten);   // Repo is absolute; RepoAsWritten is the manifest's value, for XPD017 (§5.1)
```

- `RepoRoot` is already resolved (§5.1); `AnalyzeCommand` gives XPD017 itself when it can't be.
- `DiffInputException` maps to an error result with exit 2 (§6.3), in `analyze` and in `check`.
- Internal to the CLI: Spec 038 and Spec 039 call `DiffPipeline` and `CheckEvaluation`; nothing outside `Xping.Cli` does.
- `AnalyzeCommand` builds the `ChangeRequest` of §5.2, runs both, then calls `CheckResults.Build(CheckMode.Batch, inputs, evaluation.Policy.Summary, evaluation.Policy.Findings, diagnostics, timing, …)` itself, and writes the result (§6) and the dump (§7). The caller builds the result, so `check` adds its own diagnostics (provider, import, history, reporters) and stages (`startup`, `provider`, `import`, `history`, `posting`, the identity scan's time in `analysis`, and the `git` time of an `Analyze` that returns `null`; Spec 038 §7.1, §9). The fingerprint prefetch is already in `DiffAnalysis.Stages` (§5.4) to the evaluation's before `Build`.
- Only `CheckEvaluation` references `CheckRules.All` (Spec 018 §4), so `check` and `analyze` can't run different lists.

## 10. Decisions

| Question | Decision |
|---|---|
| CLI command vs separate tool (breakdown) | Hidden CLI command. The study measures the shipped binary, pipeline and rule list; a separate tool would drift. Hidden, so users don't build on it. |
| One tuple or a manifest | Both. The single form is what precision tests and a human debugging one PR use; the manifest is what the study runs. |
| Manifest format | JSON Lines. One tuple per line splits with `split -l` for parallel processes, and a bad line is easy to name. |
| Parallel tuples | No: one at a time. Roslyn analysis of a large PR takes hundreds of MB; several at once in one process make memory, not time, the limit, and add nothing a second process can't. Sharding the manifest (§4) gives the same speed-up. |
| Who builds the result | The command calls `CheckResults.Build`; `CheckEvaluation` returns findings, diagnostics and stages. `check` has diagnostics and stages of its own to add. |
| Output shape | Spec 007's check result per tuple. No second findings format to keep in sync; the study reads what agents read. `mode: batch` tells it apart. |
| PR size for Q24 | `inputs.changes` on the result (§6.1), filled by `check` too, rather than a batch-only index file. An index would need rebuilding on `--skip-existing` and would duplicate the results. |
| Policy | Applied, from the tuple's own `.xping.yml` on both sides (defaults when absent). Levels are part of what the study reports ("rules that default to `warn`"). |
| Authorship | `--agent` / `agent: true` from the caller, who knows the PR author from the API; otherwise Spec 050's git-only detection. Never a provider call. |
| Repo config and the working tree | Read from commits only (§5.3). A worktree's checkout state never changes a result. |
| Per-tuple failure | An error result and the run goes on (§6.3). Exit 2 only for problems with the batch itself; 70 if any tuple hit a bug. |
| Resume | `--skip-existing`, made safe by temp-and-rename writes. |
| Facts dump | Spec 003's `FactsJson` for facts; a small internal `pairs.json` for the matcher's changes and candidates (Spec 017 §7). |
| Fingerprint search | On the head commit, not the checkout (§5.4). Spec 033 builds the lookup over a commit; `check` passes HEAD. |

## 11. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD045 | `BatchManifestInvalid` | error | The manifest can't be used (§4). One per problem, with the line; nothing runs. |
| XPD046 | `OutputUnwritable` | error | An output or facts directory can't be created, or a file in it can't be written. Names the path (scrubbed) and the OS error. Exit 2; the manifest form stops. |
| XPD047 | `PartialCloneRefused` | error | `analyze` was pointed at a partial clone (§5.1). Older git would fetch missing blobs from its remote. Names the repo as the tuple wrote it; the hint is a full clone. That tuple's input error. |

Added to `Xping.Core/Diagnostics/DiagnosticCodes.cs` and `docs/reference/diagnostics.md`. XPD044 is Spec 026's; these are the next free codes. XPD046 is generic, and already in the code: Spec 007 phase 3 added it for `check --output` (Spec 007 §11). This spec adds XPD045 and XPD047 and widens XPD046's doc row to output directories if needed.

## 12. Tests

`Xping.Cli.Tests/Analysis` (pure, no git):

- `AValidManifestReads` / `RelativeRepoPathsAreRelativeToTheManifest` / `BlankLinesAreSkipped`
- `AnUnknownPropertyIsInvalid` / `AMissingHeadIsInvalid` / `ABadIdIsInvalid` (`../x`, `.x`, 101 characters) / `AWindowsDeviceNameIsNotAnId` / `IdsThatDifferOnlyInCaseClash` / `EveryProblemIsReportedWithItsLine` / `ATooLargeManifestIsInvalid`
- `TitleAndDescriptionAreCutLikeSpec008`
- `ManifestAndSingleFormOptionsDontMix` (exit 64) / `ManifestNeedsAnOutputDirectory` / `FactsAndOutputMustDiffer` (also by case only, and the single form's `--output <facts>/facts.json`) / `TheSingleFormNeedsBaseAndHead`

`Xping.Cli.IntegrationTests/Analyze` (`TempGitRepo`, Spec 011):

- `TheSingleFormPrintsACheckResult` (`mode: batch`, `inputs.base.sha` is M, `inputs.changes` counts) / `TheSingleFormExitsAsCheckWould`
- `TheDiffIsFromTheMergeBase` (base advanced after the branch point: its later commits are not in the change set)
- `ABareCloneGivesTheSameResult` / `TheCheckoutDoesNotMatter` (a dirty worktree on another branch: same bytes) / `ConfigComesFromTheCommits` (an uncommitted `.xping.yml` that turns everything off is ignored)
- `AnInvalidHeadConfigIsATupleError` / `AMissingCommitIsATupleErrorAndTheRunGoesOn` / `AMissingRepoIsATupleError` (the message holds the manifest's relative path: same bytes from two working directories) / `APartialCloneIsRefused` (`extensions.partialClone` set, any git version: XPD047) / `SkipExistingRerunsErrorsAndMissingDumps` / `AnInternalErrorInOneTupleExits70AfterTheRest` (a fake analyzer that throws an unexpected exception from the pipeline, not from inside `StaticAnalysis`'s per-file isolation) / `AnInternalErrorAfterTheAnalysisKeepsTheDump` (a bug in the evaluation, after step 1: exit 70, both dump files written, §7.1)
- `ManifestOrderDoesNotChangeAnyResult` / `TheSameManifestTwiceGivesTheSameBytes` (results through `CheckResultJson.ForComparison`, facts and pairs as they are) / `TheClonePathIsNotInTheOutput` (same tuple from two directories)
- `SkipExistingSkipsCompleteResults` / `ATempFileIsNeverTakenForAResult` / `FactsAreWrittenBeforeTheResult` (a directory where the result goes, so its rename fails: facts present, no result, so a resume runs it again) / `CancellingDeletesTheTempFiles`
- `CiVariablesAreIgnored` (GitHub and GitLab PR variables set: no `provider` in `inputs`, same bytes) / `NothingIsFetched` (a partial clone with an `origin` that would serve its missing blob: XPD047, and the remote saw no request)
- `TheFactsDumpRoundTrips` (`FactsJson.Write` of `FactsJson.Read(facts.json)` gives the file's bytes, and the same bytes as writing the pipeline's facts) / `PairsListChangesAndCandidates` (Spec 017's `renamed-reformatted` source)
- `AnUnwritableOutputIsXPD046`
- `AgentAppliesTheAgentOverlay` (a config with an `agents` overlay raising XP001)
- `ThePipelineIsCheckOwn`: a guard that Spec 038's `CheckPipeline` and `AnalyzeCommand` both call `DiffPipeline` and `CheckEvaluation` (added by Spec 038 when `check` is wired; listed here so it isn't forgotten).

**Precision regression fixtures** (`samples/batch/`): one folder per case with `base/` and `head/` trees (the repo at each commit) and `expected.json` (the result through `ForComparison`, with M and H written as `<merge-base>` and `<head>`: the SHAs are git's, not the case's). The test builds a repo with two commits per case, runs one manifest over all of them and compares. Cases from the start: `no-test-change`, `renamed-reformatted` (two body pairs, no weakening finding). Each rule spec (028–031, 033, 085, 086) adds its worked example, with the source of its `samples/facts` folder, so a change that moves a finding shows up as a golden diff.

Diagnostics sync: `DiagnosticCodesMatchTheReferencePage` covers XPD045–XPD047.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Cli/Analysis` | New: `DiffRequest`, `DiffAnalysis`, `DiffPipeline`, `CheckEvaluation`, `BatchManifest`, `BatchTuple`; `CheckAnalyzers`, the one list of test analyzers and declared-type readers the pipeline is built with, so `check` and `analyze` read the same languages. |
| `Xping.Cli/Commands/AnalyzeCommand.cs` | New, hidden (§3); registered in `XpingApp.BuildRootCommand`. |
| `Xping.Core/Matching` | New: `MatchJson` (§7.2). |
| `Xping.Core/Results` | `CheckMode.Batch`; `CheckInputs.Changes` (`ChangeCounts(int Files, int TestFiles)`). |
| `Xping.Reporters/Json` | Writer and reader for `mode: batch` and `inputs.changes`. |
| `schema/check-result.schema.json` | `mode` enum gains `batch`; `inputs.changes`. Spec 007 phase 1 writes the schema with both if it lands after this spec's text (Spec 007 §3 already lists them); otherwise this spec adds them and refreshes the baseline (Spec 007 §10). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD045–XPD047. |
| `samples/batch/`, `samples/README.md` | §12's fixtures. |
| `samples/check-results/batch.json`, `full.json` | The `batch.json` golden and `inputs.changes` in `full.json` (Spec 007 §15), so `EveryEnumValueIsInAGolden` and `ARoundTripIsLossless` cover them. |
| `Xping.Core/ExitCodes.cs`, `docs/reference/exit-codes.md` | `InputError`'s text: "an input is missing or unreadable, or an output can't be written" (§8). Same code, wording made to match Spec 007 §11. |

No new package, no new exit code. `check` stays as it is until Spec 038 moves onto the pipeline.

### Out of scope

- Collecting PRs, cloning, labelling (Spec 065, separate repo).
- The identity scan and result import (Spec 012 §9, Specs 020–023): batch imports no results.
- History (Spec 026): no `IHistoryStore` is opened.
- Parallel tuples in one process (§10).

## 14. Risks

- **Untrusted clones.** The study runs over thousands of third-party repos. Batch runs only object reads (`rev-parse`, `merge-base`, `diff --raw` with `--no-ext-diff --no-textconv`, `cat-file`, `log`, `grep` on a commit) under Spec 011 §9's fixed config, so no hook, filter, diff driver or fsmonitor runs. A clone made with `git clone` carries no config from its remote. A `.git` directory from somewhere else (a tarball) could carry local config; the study tooling must make its own clones. Analyzers already treat source as hostile input (Spec 012).
- **Memory on a huge PR.** The file cap bounds one tuple (Spec 011 §7.3). A process that grows across tuples would be a leak; `TheSameManifestTwiceGivesTheSameBytes` runs enough tuples to show it in a profiler, and the pipeline keeps nothing between tuples.
- **Hidden but reachable.** Someone may script `xping analyze` in CI to avoid `check`'s provider work. It still applies policy and exits 1 on `block`, so it is not a bypass; it just lacks history and results.
- **Study clones are partial or shallow.** Every such tuple is XPD024, visible in the stdout summary. The study tooling must clone fully.
- **PR merge base differs from GitHub's.** When the PR's base branch moved and was force-pushed, B from the API may not be an ancestor of the merge base GitHub used. Accepted: the study records B as the API gives it; a tuple without a merge base is an error, never an empty diff.

## 15. Conflicts found while writing this spec

- **Spec 007 `mode` had `ci | local` only.** Batch results need to be told apart from CI ones; `batch` added (additive, Spec 007 §3.1, §12).
- **Q24 asks Spec 065 to measure the p90 PR size**, but no output carried it. `inputs.changes` added to Spec 007 §3.2, filled by every mode.
- **Spec 033 looks fingerprints up "on the checked-out head".** Batch has no checkout (bare clones, any worktree state). Spec 033's breakdown now says the lookup runs over a commit, HEAD for `check`.
- **Spec 018 §4 said only `check` references `CheckRules.All`**, and **Spec 004 §7.6 said `IFingerprintSearch` reads the checkout.** Both updated: `CheckEvaluation` passes the list for both commands, and the search reads the head commit outside `--local`.
- **Spec 007 §3.1's `exitCode`** is the process's exit code; in the manifest form one process writes many results. For `mode: batch` it is what `check` would exit (§6.1); Spec 007 §3.1 updated.
- **Exit 2's documented text named inputs only**, while Spec 007 §11 already used it for an unwritable `--output`. The text is widened (§8, §13); the meaning `check` gives it is unchanged.
- **Spec 007's goldens** need a `mode: batch` file and `inputs.changes` in `full.json`; Spec 007 §15 updated.
- **Spec 038 said nothing about sharing.** Its breakdown entry now starts from `DiffPipeline` and `CheckEvaluation`, so `check` and the study can't diverge.
- **Spec 005 §10 listed the commands that read two config sides** without batch. Added: batch reads both sides from commits.
- **Breakdown dependencies** listed 011, 017, 018, 007. Policy (019) and config sides (005) are needed too, since batch applies policy. Updated.

## 16. Implementation phases

Built on `feat/spec-027-batch-analysis` off `main`, one branch per phase (`phase/spec-027-batch-analysis/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Pipeline | `1-pipeline` | §5, §6.1, §9 (`DiffPipeline`, `CheckEvaluation`), `CheckMode.Batch`, `inputs.changes`, the single form of §3, §8's single column. | Single-form integration tests; `samples/batch/` with the two starting cases. | — (Specs 011 phase 2, 012 phase 1, 017, 018 phases 1–2, 019, 007 phase 1) |
| 2. Manifest | `2-manifest` | §4, §6.2, §6.3, §7, §8's manifest column, XPD045–XPD047 (with §5.1's partial-clone refusal, for both forms), `MatchJson`. | Manifest tests; the rest of the integration tests. | 1 |

Spec 018 phase 2 (`IDeclaredTypeReader`, `DeclaredTypes`, `ClassUnderTestFlags`, the reshaped `TestChange`) is needed to build phase 1. Phase 3 (the C# reader) and the rules (028–031) are not: without the reader the pipeline passes no readers, the flags are absent, and the results have no findings. They are needed for the study to be useful (M1 exit: batch runs on the demo repo and three OSS repos).

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
