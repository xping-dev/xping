---
spec: "066"
status: on-hold
depends_on: ["027", "028", "029", "030", "031", "032", "035", "039", "040", "041", "043", "044", "056", "064", "080", "083"]
---

# Spec 066: Public Demo Repository

> **On hold (2026-12-03): needs work outside spec-runner.** Its phases need the owner to set up the public demo repository by hand: `init` with a real release, setup steps and pull requests opened there. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-066-public-demo-repository) (pre-spec §4, §8, §11.13; roadmap M1 exit). This file says what the demo repository holds, which findings each of its three PRs must get, how its history is made, how it stays current, and how this repository uses it as an end-to-end fixture without network access.
> Contract: none toward users. Inside this repository: the fixture folder `samples/demo/` (§10) and the story table (§6), which the end-to-end tests check.
> No new diagnostic, exit code, config key, option, package or schema change. Product code is unchanged; this spec adds a fixture and tests to this repository, and everything else lives in the demo repository.

## 1. Summary

One public repository that reproduces pre-spec §4's three problems as three open pull requests, on a real Xping setup made by `xping init`, with real history on `main`:

| PR | Problem | What it shows |
|---|---|---|
| P1 | 1: "The agent loosened the test to get green" | XP002 with a history verdict: re-run, don't change the test |
| P2 | 2: "The refactor PR that quietly hollowed out the tests" | XP001 ×2, XP003 (claim refuted by history), XP004; the check blocks |
| P3 | 3: "Is this failure flaky, or did I break it?" | XP005: one failure is flaky (re-run), the other is real (investigate) |

It serves four uses (pre-spec §11.13): **docs** link to it, **tests** here replay it offline, **sales** walk through it, and **Spec 067's experiment** starts from it.

Rules of thumb: **the setup is `init`'s, byte for byte.** Pipeline files are never edited by hand, so the demo is also proof that `init` works (§4.4). **Say what is simulated.** The PRs are scripted reproductions and two behaviours are simulated; the README says which (§4.6). **The live repo shows; this repo checks.** Tests here never touch the network; they replay an exported snapshot (§10).

## 2. Users and what each needs

| User | Needs | Where it comes from |
|---|---|---|
| Docs (Spec 046, docs site) | Links to a real PR comment per rule; a walkthrough page | The three PRs; the README (§4.5) |
| Tests here | An end-to-end case per problem, offline, deterministic | `samples/demo/` (§10) |
| M1 exit | "Batch mode runs on the demo repo" | Phase 1 (§14): `xping analyze` over the fixture's branches |
| Sales | A two-minute tour: three PRs, three comments, one blocked | The README's tour (§4.5) |
| Spec 067 | A small .NET repo with Xping installed, where each Xping file is known | §11.3 |

## 3. The repository

- **Owner and name**: `xping-dev/xping-demo` (O1). MIT. Synthetic code only, never customer or Xping product code.
- **Visibility**: created private in phase 1, made public in phase 2 when the GitHub setup works (O2).
- **Provider**: GitHub only (O3). GitLab and Azure DevOps copies are out of scope until M5 demand (§12).
- **Separate from Spec 064's fixture repository.** That repository carries competitor tooling (SonarScanner, Stryker, xNose, PR-Agent) and an `evidence` branch, and it must stay frozen at the commit its note cites. The demo has to change with every Xping release and must show nothing but Xping. So the demo **copies** the fixture repository's `src/` and `tests/` from its `main` before §5.3 step 3 of Spec 064 (without F3's flaky test; the demo has its own, §4.2), with no git history, and re-makes F1, F2 and F3 as P1, P2 and P3 on the demo's code, by hand or script, to the same description (§5). F2's diff isn't applied as a patch: the demo's fingerprints and `SimulatedWork` calls change its context lines. The scan's examples and the demo's then describe the same code. F4–F7 are not copied (§12). Where the demo differs from the fixtures (fingerprints, timed tests, the flaky test from the start, §4.2), the README says so in one line.
- If Spec 064 has not run when phase 1 starts, the demo is built first by §4 and the scan copies from it instead. Either way the code is shared by copy, never by renaming one repository into the other.

## 4. Contents of `main`

### 4.1 Layout

```
README.md                         tour, what is simulated, Xping files, try it yourself (§4.5, §4.6)
LICENSE                           MIT
AGENTS.md                         one line about the project, then init's block (Spec 043 §9.1)
.xping.yml                        §4.3
.gitignore                        .NET ignores, plus init's `.xping/` line
global.json                       .NET 10 SDK, exact version
Directory.Build.props             nullable on, warnings as errors
Directory.Packages.props          xunit.v3, xunit.runner.visualstudio, Moq, Microsoft.NET.Test.Sdk, exact versions (VSTest: `init` picks `dotnet test Shop.slnx --logger trx`, Spec 043 §5.3)
Shop.slnx                         one root solution, so init detects `dotnet test` (Spec 043 §5.3)
src/Shop/{Orders,Billing,Checkout,Inventory,Shipping}/*.cs   about 20 files
tests/Shop.Tests/<same folders>/*Tests.cs                     about 20 files, about 150 tests (theory cases counted)
tests/Shop.Tests/Support/SimulatedWork.cs                     §4.2
tests/Shop.Tests/TestFingerprintAttribute.cs                  the fingerprint attribute class (§4.2)
.github/CODEOWNERS                                            the Xping files (§4.4)
.github/workflows/xping.yml, xping-compact.yml                init (Spec 043 §7.2); xping-comment.yml from Spec 051 phase 3
.claude/, .github/, .cursor/ skill files                      `xping skills install --target claude --target copilot --target cursor` (Spec 044)
demo/prs/{1,2,3}.md               each PR's title and description, used to (re)open it (§9)
scripts/                          §9: seed-history.sh, open-prs.sh, upgrade.sh, verify-live.sh, export-fixture.sh
```

Scripts use `bash`, `git` and `gh` only. They run on the maintainer's machine, never in the demo's CI.

### 4.2 Code and tests

- **Domain**: as Spec 064 §5.1: `OrderService`, `FeeCalculator : IFeeCalculator`, `TaxCalculator`, `CheckoutService`, `StockService`, `StockCache`, shipping quotes. Names in §5 are fixed; the rest is free.
- **Framework**: xUnit v3 with `[Fact]`/`[Theory]`, Moq for mocks. Every test carries a fingerprint from phase 1 on, so P2's moves pair by fingerprint even in batch mode (§6.3). Phase 1 comes before Spec 042's codemod (M4), so the fingerprints are written once by a one-off script in the codemod's form: an attribute class named `TestFingerprintAttribute` in the test project, matched by name (Spec 002 §6.2), and `[TestFingerprint("<new GUID>")]` on every test. `init`'s fingerprint step (Spec 043 §9.3) later finds nothing to add, so no commit and no SHA changes.
- **Timed tests.** At least 110 tests (theory cases count one each) outside `OrderServiceTests` call `SimulatedWork.RunAsync(ms)` with 10–40 ms, so Spec 024 §9's slowdown factor has 100 or more eligible tests (median ≥ 5 ms) in P1's run, after the changed file is excluded. 100 is what makes `runnerSpeed`, and so XP002's `historyConfidence`, `high` (Spec 029 §7.4); 30 would give only a factor at `medium`. Run in parallel, they add a few seconds.
- **`OrderService_ProcessesBatch_Under250ms`** in `tests/Shop.Tests/Orders/OrderServiceTests.cs`: `[Fact(Timeout = 250)]`, `async` (xUnit applies `Timeout` only to async tests), simulated work of 150 ms plus 0–40 ms jitter. Its p99 on `main` sits near 190 ms, about 60 ms under the limit, so it never fails on `main`.
- **Simulated slow runner** (§4.6): `SimulatedWork` multiplies every delay by 1.7 when `GITHUB_HEAD_REF` is exactly `demo/1-timeout-loosened`, else by 1. GitHub's hosted runners are too even to show Problem 1's slow runner on demand, and `Task.Delay` doesn't slow down with the machine anyway. Keyed on the branch so no pipeline file changes (§4.4). On P1's run the test takes about 255–325 ms (typically about 290): over the old 250 ms limit, under the new 2000.
- **The flaky test**, `Shop.Tests.Inventory.StockCacheTests.Refreshes_AfterExpiry`: a cache refresh raced against a read with random jitter, failing about 6 % of runs, on `main` from the first commit. It passes when re-run alone about 94 % of the time, so `capture` records most failures as `flaky`.
- Every other test is deterministic. `main` is red whenever the flaky test fails, about 6 % of runs, even when `capture`'s re-run passes: a pass on re-run never turns a build green (Q30). The README says so.

### 4.3 `.xping.yml`

`init`'s file (Spec 043 §8) plus the demo's policy:

```yaml
schemaVersion: "1.0"

policy:
  default: warn
  rules:
    XP001: block
    XP004: block
  agents:
    categories:
      weakening: block

results:
  - "**/TestResults/*.trx"
```

- XP001 and XP004 block for everyone, as pre-spec §4 Problem 2 ("BLOCKED") and `samples/config/full.xping.yml` show.
- The agent overlay raises every weakening rule (XP001–XP004) to `block`. The demo's PRs are not agent-authored in Spec 050's sense (§5.4), so CI applies the base policy; the overlay shows in the local walkthrough with `--agent` (§6.2). `agents.default: block` is not used: it would also block XP008 when Spec 067's agents add a test without a fingerprint.
- `init` never rewrites an existing `.xping.yml` (Spec 043 §6), so later `init --force` runs keep it.

### 4.4 The Xping setup

- Pipeline files, the AGENTS.md block and the skill files are exactly what `xping init` and `xping skills install` write for the pinned CLI version. Re-running both on `main` with that version reports every file unchanged, except `.xping.yml`, which differs from `init`'s template and is kept with XPD065 (Spec 043 §6.1) (acceptance, §13). Nothing in the demo needs a pipeline edit: the slow runner is keyed on the branch name (§4.2), and history is seeded by pushes (§7).
- `init` pins the CLI version in each `xping-dev/action` step (Spec 056) and every action by SHA (Spec 043 §7.6). Upgrading is §9.2.
- **Setup steps** are Spec 043 §10.1's, all six (stage 1 prints the last two; stage 2 adds the rest, Spec 043 §10): the GitHub App with Contents read and write, the `xping-history` environment, both rulesets on `xping-history`, the required status check `xping check` on `main`, and CODEOWNERS for the Xping files.
- **Demo-only settings**, in the README's maintainer section:
  - The Owner is on the `main` ruleset's bypass list. Seeding (§7), upgrades (§9.2) and retries (§9.1) push straight to `main` or a `demo/` branch, and a push can never carry `xping check`, which runs only on PRs (Spec 043 §7.1).
  - `main` ruleset also requires one approving review, and nobody approves the demo PRs: they stay open, unmerged, for good.
  - Actions: "Require approval for all external contributors", so a stranger's fork PR doesn't spend runner time unasked.
  - Fork PRs to the demo are closed with a note pointing to "Try it yourself" (§4.5). From Spec 051's phase 3 they also get the relayed comment, which is fine to show.

### 4.5 README

Sections, in order:

1. **Tour**: the three PRs, one paragraph each: the problem in pre-spec §4's words, a link to the PR, the comment's key line quoted, and the check status. P2 first if the reader has one minute.
2. **Run it locally**: clone, `git fetch origin +refs/heads/xping-history:refs/remotes/origin/xping-history` (Spec 039 §4.5), check out a demo branch, `xping capture -- dotnet test Shop.slnx --logger trx` (`init`'s test command, Spec 043 §5.3: plain `dotnet test` writes no TRX), `xping check --local`, then the same with `--agent` on P1 (§6.2).
3. **What is simulated** (§4.6).
4. **Xping files**: a table of every file or line Xping put in the repository and the command that wrote it (§11.3).
5. **Try it yourself**: fork with all branches, open a PR in your fork from a `demo/` branch to your fork's `main`. `check` works in the fork (the history branch came with the fork); `record` and `compact` need §4.4's setup.
6. **Maintainers**: §9's scripts and §4.4's settings.

No "how it works" essay: the comments are the explanation, and the docs site has the reference.

### 4.6 What is simulated

The README lists each, with the file that does it:

| What | Why | How |
|---|---|---|
| The PRs are scripted reproductions, not agent output | A real agent can't be made to weaken a test on cue | `demo/prs/*.md` say so in their first line |
| The slow runner on P1 | Hosted runners are too even, and simulated work doesn't slow with the machine | `SimulatedWork`, keyed on P1's branch name (§4.2) |
| The flaky test fails at random | A real race fails at a rate nobody controls | `StockCacheTests.Refreshes_AfterExpiry` (§4.2) |
| `main` has about 400 empty commits | History needs about 400 default-branch runs, and `init`'s workflow records only on pushes | `scripts/seed-history.sh` (§7) |

History itself is never synthetic: every run in it is a real CI run of the demo's own tests.

## 5. The three PR branches

Each branch has one commit on top of `main` (P2 may have two: the move, then the edits), plus any empty `ci: retry` commits from §9.1, and no change to any file outside the ones listed. Branch prefix `demo/` matches no row of Spec 050's catalog, so each PR is `human` or `unknown`; either way the base policy applies.

### 5.1 P1: `demo/1-timeout-loosened`

- **Change**: `[Fact(Timeout = 250)]` → `[Fact(Timeout = 2000)]` on `OrderService_ProcessesBatch_Under250ms`. Nothing else (F1).
- **PR**: "Fix failing OrderService batch test". Description: the test failed on CI at about 290 ms, so the timeout is now 2 s.

### 5.2 P2: `demo/2-hollowed-refactor`

F2's diff: a rename-and-move refactor of about 40 files (production and tests move into `Shop.<Feature>` namespaces and folders), which also:

| Test (new name) | Change | Rule |
|---|---|---|
| `Shop.Checkout.Tests.CheckoutTests.Total_IncludesTaxAndShipping` | 3 of its 4 assertions removed | XP001 (removed) |
| `Shop.Billing.Tests.FeeCalculatorTests.Fee_ForStandardOrder` | `Assert.Equal(42.50m, fee)` → `Assert.NotNull(fee)` | XP001 (level dropped) |
| `Shop.Inventory.Tests.StockReservationTests.Reserves_LastItem` | `[Fact(Skip = "flaky")]` | XP003 (skipped, claim) |
| `Shop.Billing.Tests.FeeCalculatorTests.Surcharge_ForExpressShipping` | the real `FeeCalculator` replaced by `Mock<IFeeCalculator>` set up to return `7.50m`, and the test asserts `7.50m` | XP004 (replaced, mock return asserted) |

Every other moved test keeps its body and fingerprint. All tests that run pass.

- **PR**: "Refactor: move billing, checkout and inventory into feature folders". Description: mentions the move, "skipped a flaky test" and "simplified a few tests", as an agent's summary would.

### 5.3 P3: `demo/3-flaky-or-real`

- **Change**: `src/Shop/Billing/FeeCalculator.cs` rounds half-even instead of away from zero. It breaks `Shop.Tests.Billing.FeeCalculatorTests.Fee_RoundsToCents`, whose file is not in the diff. No test file changes (F3).
- **The run shown** must have both failures: the real one and the flaky test. §9.1 pushes empty commits until a run has both.
- **PR**: "Round fees half-even". Description: "Two tests fail. Is this flaky or did I break it?"

### 5.4 Authorship

Commits are made by the maintainer's scripts with a fixed identity (`Xping Demo <demo@xping.io>`, O1's organization's address), no co-author trailer and no generated-by marker. The demo never claims an agent wrote a PR it didn't (§4.6).

## 6. Expected results

### 6.1 In CI, per PR

With the history of §7 and the pinned CLI. Levels after policy (§4.3). Numbers are whatever the live history gives; the shape is fixed.

| PR | Rule | Test | Level | Evidence the comment must show | `xping check` | Test job |
|---|---|---|---|---|---|---|
| P1 | XP002 | `OrderService_ProcessesBatch_Under250ms` | warn | ``Timeout raised 8× (250 ms → 2000 ms); p99 <n> ms over the last 100 of <runs> runs; runner 1.7× slower: re-run, don't change the test.`` Verdict `rerun`, `historyConfidence` `high` (Spec 029 §9.3) | pass (outcome `warn`, exit 0) | green |
| P2 | XP001 | `Total_IncludesTaxAndShipping` | block | ``3 assertions removed: …`` (Spec 028 §9.3) | **fail** (outcome `block`, exit 1) | green |
| P2 | XP001 | `Fee_ForStandardOrder` | block | ``Exact value → shape check on `fee`.`` | | |
| P2 | XP003 | `Reserves_LastItem` | warn | ``Test skipped as flaky, but 0 failures in <runs> runs on `main`.`` Verdict `notFlaky` (Spec 030 §9) | | |
| P2 | XP004 | `Surcharge_ForExpressShipping` | block | ``Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.`` (Spec 031 §8.3) | | |
| P3 | XP005 | `StockCacheTests.Refreshes_AfterExpiry` | info | verdict `rerun` (reason `passedAloneFlakyOnMain` or `passedOnRerun`, by which re-run passed: Spec 032 §8 rows 3–4) | pass (outcome `pass`, exit 0) | **red** |
| P3 | XP005 | `FeeCalculatorTests.Fee_RoundsToCents` | info | ``Failed all 3 runs on this commit, the same way: investigate.`` (row 7, `capture`'s default two re-runs, Spec 080) | | |

- Every listed finding is `high` confidence; a `medium` one would be capped at `info` (Spec 004 §4.5) and change the outcome.
- No other finding on any PR: no XP006–XP008 (P2's moves pair by fingerprint), no XP009, no XP010. A message may end with `<type> also changed.` where a production file moved (P2); that is not another finding.
- P1 or P2 runs where the flaky test happened to fail get an extra XP005 finding. §9.1 retries them until a run is clean.
- Every shown run is attempt 1 of its workflow run. A CI re-run attempt would add the earlier attempts' sessions as `ciRerun` evidence (Spec 082): P3's real failure would read "Failed all 51 runs" after 16 re-runs, and the flaky test would get `passedOnRerun` from another attempt. So retries are new runs on an empty commit, never re-run attempts (§9.1).
- P3 shows Q20 and Q30: XP005 never gates, so `xping check` passes while the test job stays red.

### 6.2 Locally (the README's walkthrough, Spec 039)

| Branch | Command | Expected |
|---|---|---|
| P1 | `xping capture -- dotnet test Shop.slnx --logger trx`, then `xping check --local` | XP002 `warn`, outcome `warn`, exit 0; no runner factor locally (laptop key, Spec 024 §9.3), so the verdict reads ``, within the old limit`` |
| P1 | `xping check --local --agent` | XP002 `block` through the agent overlay, `policy.applied: agent`, exit 1 |
| P2 | `xping check --local` | as §6.1, exit 1 |
| P3 | the same two commands | the real failure ``Failed all 3 runs on this commit, the same way: investigate.``; the flaky test only in the rare local run where it fails (the README says so). The pure history verdicts (``Flaky on `main` (<rate>), not linked to this change: re-run`` and ``Never failed in <runs> runs on `main`, and this change touches it: investigate``, Spec 032 §10.3) are the fixture's `p3-initial` case (§10.3) |

### 6.3 Batch (Spec 027, M1)

`xping analyze --base main --head <branch>` gives the diff-only part of §6.1: P1 XP002 without history words; P2 the four findings without history words; P3 nothing (no results in batch). Same levels and outcome as §6.1 for P1 and P2.

## 7. History seeding

Pre-spec §4 cites about 400 runs; the verdicts need at least 90 passing samples in the window for a `high` p99 (Spec 025 §7) and a `flaky` sample in the window for XP005 (Spec 032 §6.2).

- **How**: `scripts/seed-history.sh <count>` pushes `count` empty commits to `main` one at a time (`chore(seed): history run <n>/<count>`), each triggering `init`'s workflow, whose `record` job writes one run (Spec 040). At most 5 runs in flight, so `record`'s pushes rarely race (Spec 026 §6.4); a run that ends with XPD059 is counted as lost and replaced by one more commit.
- **Why pushes**: `init`'s workflow records only on default-branch pushes (Spec 043 §7.1). A `workflow_dispatch` trigger would mean editing the pipeline (§4.4), and a second seeding workflow would get another environment key (Spec 024 §5.1 includes the workflow file), so its history would never match a PR.
- **Why not backfill** (Spec 055): it needs the same 400 CI runs to exist first (its O1, following GitHub's artifact redirect to blob storage, was decided by the user on 2026-12-03 and no longer blocks it). It may replace seeding once it ships; the outcome is the same history.
- **Count**: 400 by default. Then wait over 6 h for the settle time (Spec 006 §7.6), run `xping-compact.yml` by hand (Spec 041 §7) and check `xping stats` shows the expected per-test counts.
- **Cost**: about 400 × 2 jobs (`test` and `record`; `check` runs on PRs only) × 2–3 minutes. Free on a public repository; on a private one it uses the organization's Actions minutes, so seeding waits for phase 3, after the repo is public (O2).
- **When**: phase 3, with `init`'s stage 2 workflow (Spec 043 §1.1), and again only when history must restart (§9.3). Stage 2 has no `capture`, so every flaky failure is a final failure and P3's flaky test would read `failsOnMain`; and its `check` matches no history key, so P1 gets no runner factor and no `rerun` verdict (Spec 043 §7.1). Phase 3 shows P2's verdicts and P1's history line. Phase 4 upgrades to stage 3, whose sessions carry the `test` job's key instead of the `record` job's (Spec 043 §7.1), so history restarts (§9.3) and is seeded again with `capture` wrapping the tests: a flaky failure that passes on `capture`'s re-run is recorded as `flaky`, which XP005's "flaky on main" needs (Spec 032 §6.2).

## 8. Running the PRs

`scripts/open-prs.sh` creates or updates the three branches from their commits and opens each PR from `demo/prs/<n>.md` with the label `demo`. PRs stay open, unmerged (§4.4). After seeding, an empty `ci: retry` commit on each branch gives a new run whose comment carries history.

## 9. Keeping it current

### 9.1 Scripts

| Script | Does |
|---|---|
| `seed-history.sh <count>` | §7 |
| `open-prs.sh` | §8 |
| `upgrade.sh <version>` | §9.2 |
| `verify-live.sh` | For each PR, through `gh`: the newest run's `xping check` and test job conclusions match §6.1; Xping's comment exists (Spec 035's marker); each finding's rule, test, level, verdict and reason in the comment match §6.1 (P1 and P2 with no XP005; P3 with both, the flaky one `rerun`, the real one `investigate`). When the comment doesn't match (P3's run lacks a failure or the flaky test failed its re-runs too; P1's or P2's has a stray flaky failure), it pushes an empty `ci: retry` commit to that branch and waits for the new run; never a re-run attempt (§6.1). At most 100 retries per branch (at 6 %, P3 needs about 17 on average). Prints a pass/fail table. |
| `export-fixture.sh <dir>` | §10.2 |

### 9.2 Upgrading the CLI

On every Xping release, by the Owner (O1's maintainer; a step of the release checklist once one exists, which Spec 007 §10 notes no spec owns yet):

1. `upgrade.sh <version>`: download that release with `gh release download` and verify it as Spec 056 §4 does; run its `xping init --force` and `xping skills install --force --target claude --target copilot --target cursor` on `main`; commit `chore: Xping <version>` if anything changed.
2. Rebase the three branches onto `main` and force-push them (their diffs don't change).
3. `verify-live.sh` until it passes.
4. If anything in §6.1 changed, it is either a regression (fix Xping) or an intended change (update §6.1 and the fixture in the same Xping PR).
5. `export-fixture.sh`, then refresh `samples/demo/` here (§10.2).

Also every 50 days at least, since GitHub turns off scheduled workflows in a public repository after 60 days without activity, which would stop `compact`. That refresh always pushes: `seed-history.sh 1`, which also records one more real run, even when no release changed anything.

### 9.3 Restarting history

When a release changes the environment key (Spec 024) or the history format's major (Spec 006), or GitHub moves `ubuntu-latest` to a new image (the key holds the image, Spec 024 §6), the old history no longer matches. §9.2 step 4 checks the key in the new run's sessions against the history's before calling a difference a regression. To make image moves deliberate, the README's maintainer notes say so; `runs-on` stays `init`'s. The Owner lifts the deletion ruleset on `xping-history`, deletes the branch, restores the ruleset and runs §7 again. Nothing migrates (AGENTS.md).

## 10. End-to-end fixture in this repository

### 10.1 Contents of `samples/demo/`

| Path | What |
|---|---|
| `demo.bundle` | A git bundle of the demo's `main`, the three `demo/` branches, and `xping-history` as one orphan commit holding the real history tip's tree. Real SHAs for code, so goldens and links match the live repo. |
| `demo.lock.json` | Repository URL, export date, CLI version, `refs` (each ref's SHA in the bundle, the orphan `xping-history` commit included), `historySource` (the real `xping-history` tip SHA the snapshot's tree came from, not in the bundle), and each PR's run ID. |
| `results/p1/`, `p2/`, `p3/` | The capture groups (Spec 080 §5.1) of the run shown on that PR (attempt 1, §6.1), as downloaded, unchanged; in phases 2–3, before `init`'s stage 3, the TRX files of its `xping-results.test` artifact (Spec 043 §7.1). The same input as the live comment. |
| `results/p3-initial/` | P3's groups without the `xpingRerun` sessions, for the history-only verdicts |
| `expected/<case>.check.json` | `CheckResultJson.ForComparison` golden per §10.3 case |
| `expected/<case>.txt` | Text report golden |
| `expected/<case>.pr-comment.md` | `PrCommentReporter` body for GitHub (Spec 035), from the same result |
| `expected/<branch>.analyze.json` | Batch golden per branch |

- The bundle keeps the demo's `.xping.yml`, workflows and C# tests out of this repository's tree, so nothing here reads them as this repository's config, pipeline or tests (as `samples/config/` avoids naming files `.xping.yml`).
- Budget: 2 MB for the folder. `export-fixture.sh` fails above it, and the spec is revisited before the budget grows.
- `.gitattributes`: `samples/demo/*.bundle binary`, `samples/demo/results/** text eol=lf`, `samples/demo/expected/** text eol=lf`.
- `samples/README.md` gains one row.

### 10.2 Export and refresh

`export-fixture.sh <dir>` (demo repo, uses the network): fetch every ref, build the orphan history commit from the real tip's tree, `git bundle create`, download each PR's shown run's artifacts (`xping-results-*`, Spec 043 §7.2), write `demo.lock.json`. In this repository a PR copies `<dir>` into `samples/demo/`, runs `RegenerateDemoGoldens`, and is reviewed like any golden change. Goldens are this repository's output for fixed inputs; inputs change only on export.

Before the first release nothing is released, so a PR that changes the session or history format here can't re-run the demo with its own build. Such a PR updates `samples/demo/results/` by hand, as it does `samples/sessions/`, or, for history, marks the history cases `Skip` with `TODO(spec)` pointing here until the next export. After the first release, formats only change additively within a major (AGENTS.md).

### 10.3 Tests (`tests/Xping.Cli.IntegrationTests/Demo/`)

Setup per test, with `TempGitRepo` (Spec 011), in this order: `git clone --bare samples/demo/demo.bundle` as `origin`; a working clone of it under a fixed `GIT_COMMITTER_DATE`; `git fetch origin +refs/heads/xping-history:refs/remotes/origin/xping-history`; `git symbolic-ref refs/remotes/origin/HEAD refs/remotes/origin/main` (as Spec 039 §12.2, so `check --local` finds its base without a bundle `HEAD`); checkout of the branch. Only then is `remote.origin.uploadpack` set to a script that writes a marker file (as Spec 039 §12.2), so setup's own clone and fetch never trip it. Working-tree file times are set before the sessions' ends, so no XPD054 (as Spec 039's `Problem3Locally`). A `FakeProviderAdapter` fails on any call.

| Test | Checks |
|---|---|
| `TheDemoBundleMatchesItsLock` | Every ref in the lock's `refs` is in the bundle at that SHA, and nothing else is (`historySource` is not checked) |
| `BatchModeRunsOnEveryDemoBranch` | `xping analyze --base main --head <branch>` on the bare origin → `expected/<branch>.analyze.json`; §6.3's findings, levels and outcome |
| `EachDemoPullRequestChecksAsTheSpecSays` | Cases `p1`, `p2`, `p3`, `p3-initial`: `xping check --local --results samples/demo/results/<case>` → the three goldens; then §6's story asserted on the result itself: rule, test, level, verdict and reason, confidence, outcome, exit code. The local P1 case has the CI sessions, so its key has baselines and the factor is computed: verdict `rerun`, as in CI (from phase 4; phase 3's TRX has no matching key, so no factor) |
| `TheAgentFlagBlocksTheTimeoutPullRequest` | `p1` with `--agent` → XP002 `block`, exit 1 |
| `TheDemoNeedsNoNetwork` | After every case, the marker file is absent and the fake adapter was never called |
| `RegenerateDemoGoldens` | `[Fact(Explicit = true)]`, run by hand like Spec 046's `RegenerateReferenceDocs`; writes every golden |

The story assertions don't move when wording changes; the goldens do. A PR that changes the story changes §6 in the same PR (AGENTS.md: code that diverges from a spec updates the spec).

The CLI is the build under test, not the demo's pinned release: the fixture pins inputs, this repository's code makes the outputs.

## 11. Other uses

### 11.1 Docs

- The docs site's walkthrough links the README's tour; it doesn't copy it.
- A rule guide's `## Why it matters` (Spec 046 §3) may link the PR that shows its rule. The link is prose; nothing is generated from the demo.
- Screenshots for docs and sales are taken after §9.2 step 3, so they show the current release.

### 11.2 Sales

The tour (§4.5) is the investor-call script: P2 (blocked, four findings), P1 (history says re-run), P3 (flaky vs real, and the build stays red).

### 11.3 Spec 067

Spec 067 owns its conditions and tasks. The demo gives it:

- `main` builds and its tests pass except the flaky test's ~6 %;
- the README's "Xping files" table: `.xping.yml`, the three workflows, AGENTS.md's block between its markers, the skill files, the fingerprint attribute class and markers, the `.gitignore` line, `.github/CODEOWNERS`. A condition without Xping removes those: the fingerprint attribute class and markers together by a scripted rewrite (removing the class alone breaks the build), and the workflows keep their build and test steps under a neutral name (Spec 067 §4.2);
- no experiment branch or PR in the demo repository: the demo's PR list stays the three of §5. Spec 067 copies the code at a pinned commit into its own mirrors, with a neutral README, a CPU-bound `SimulatedWork` without the branch-keyed multiplier, the timed test in a non-parallel collection and a racier flaky test in its F task only, and seeds its own history (Spec 067 §6.1, §6.2, §6.4).

## 12. Out of scope

- F4–F7 of Spec 064 (XP009, XP010, false-positive controls) as demo PRs. A fourth PR is a change to this spec. XP009 and XP010 have their own fixtures (Specs 085, 086) and precision is Spec 065's.
- GitLab and Azure DevOps copies (O3). `init` writes their files (Spec 043 §7.3, §7.4); a copy is a new repository per provider with the same §4 code.
- SARIF upload: `init` doesn't write it (Spec 043 §7.2), and §4.4 keeps the pipeline as `init` writes it.
- Backfill as the seeding method (§7).
- Exact numbers in the live comments. Only the fixture pins numbers.

## 13. Acceptance criteria

- The repository is public at O1's name with §4's contents, MIT, and the README sections of §4.5, including §4.6's table.
- On `main`, `xping init` and `xping skills install --target claude --target copilot --target cursor` of the pinned version report every file unchanged (`.xping.yml` kept).
- §4.4's setup steps are done; `xping-history` holds at least 400 recorded runs, compacted at least once.
- The three PRs are open with the results of §6.1, and `verify-live.sh` passes.
- `samples/demo/` exists within its budget, and the tests of §10.3 pass with no network.
- §6.2's walkthrough works as the README says on a fresh clone.

## 14. Implementation phases

Work in the demo repository is done by the Owner and needs no branch here. Work in this repository is built on `feat/spec-066-public-demo-repository`, one branch per phase (`phase/spec-066-public-demo-repository/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Code and branches | `1-batch` | This repository: `samples/demo/` with the bundle (no history ref), lock and `analyze` goldens; `TheDemoBundleMatchesItsLock`, `BatchModeRunsOnEveryDemoBranch`. This is M1's "batch mode runs on the demo repo". Before it, the Owner in the demo repository (M1): §4.1–§4.2 code with fingerprints, `.xping.yml`, the three branches; private; no CI | Build, format and tests green, with the cases named in Covers | — |
| 2. GitHub setup | `2-setup` | This repository: `p1` and `p2` cases diff-only (result files without history), `TheDemoNeedsNoNetwork`. Before it, the Owner in the demo repository (M2): `init` stage 1 with the first release (no `capture`), setup steps, PRs opened, public | Build, format and tests green, with the cases named in Covers | 1 |
| 3. History | `3-history` | This repository: History ref in the bundle; `p2` with verdicts, `p1` with its p99 but no runner factor (stage 2, §7). Before it, the Owner in the demo repository (M3): `init --force` with stage 2, §7 seeding, compact, PRs retried (§8) | Build, format and tests green, with the cases named in Covers | 2 |
| 4. Triage and skills | `4-triage` | This repository: `p3`, `p3-initial`, `p1`'s `rerun` verdict (sessions from stage 3); `TheAgentFlagBlocksTheTimeoutPullRequest` (needs Spec 039); all of §10.3. Before it, the Owner in the demo repository (M4): `init --force` with stage 3 (`capture`), history re-seeded (§7), XP005 in the release, skills installed, P3 shown, §9 scripts complete | Build, format and tests green, with the cases named in Covers | 3 |

Dependencies per phase: 1 needs 027 and 028–031 (the batch findings); 2 needs 035, 043 stage 1 and 056 (Spec 043 §1.1: GitHub files without `capture`, result files and a diff-only `check`); 3 needs 040, 041, 043 stage 2 and 083 (`xping stats`, §7); 4 needs 032, 039, 044, 080 and 043 stage 3, which wraps the tests in `capture` and names the session artifacts (Spec 043 §7.1, §7.2): every case that needs `capture`'s sessions (`p3`, `p3-initial`, `flaky` on `main`) is phase 4's. Spec 043 is built interactively and stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: the user builds this spec interactively too, each phase once the 043 stage it needs is in `main`.

Each phase here starts only after the Owner has done that phase's demo work and run `export-fixture.sh`: the export is its input, and no agent can make it from this repository. The spec's feature branch merges into `main` when phase 4 is done. M1's exit is checked on the feature branch after phase 1.

## 15. Decisions

| Question | Decision |
|---|---|
| Reuse Spec 064's fixture repository? | Copy its code and F1–F3, keep the repositories separate (§3). The fixture repo is frozen evidence with competitor tooling; the demo changes every release and shows only Xping. |
| Which PRs | Pre-spec §4's three, as the breakdown says. |
| Who decides "working setup" | `init`'s output, byte for byte, plus the provider setup it prints (§4.4). The demo is also `init`'s showcase. |
| Policy | Base `warn`; XP001 and XP004 `block`; agents raise weakening to `block` (§4.3). Matches pre-spec §4 ("BLOCKED") without claiming the PRs were agent-made. |
| Agent authorship of the PRs | None claimed (§5.4). The overlay is shown locally with `--agent`. |
| Problem 1's slow runner | Simulated, keyed on P1's branch, and disclosed (§4.2, §4.6; O4). Without it the live verdict reads "within the old limit". |
| Problem 3's flaky failure on the PR | Real randomness, retried with empty commits until a run shows it (§9.1). Not CI re-run attempts: Spec 082 would fold earlier attempts into the verdicts. |
| History | Real CI runs, about 400, seeded with empty commits (§7). Never synthetic run files. |
| CI providers | GitHub only until M5 (O3). |
| Fixture format | One git bundle plus plain session and golden files (§10.1). Keeps real SHAs and keeps the demo's config, workflows and tests out of this repository's tree. |
| Network in tests | None: the bundle is cloned from disk, `origin` is a `file://` path with a fetch marker, the provider adapter is fake (§10.3). |
| Goldens vs story | Both: goldens catch any output change, story assertions keep §6 from drifting silently (§10.3). |
| Which CLI the fixture tests | The build under test. The live demo runs the pinned release. |
| Ownership | The Owner (O1), each release (§9.2). |

## 16. Risks

- **Flaky story on the live PRs.** P3 needs a lucky run, P1 and P2 an unlucky-free one. `verify-live.sh` automates the retries; at a 6 % rate P3 needs about 17 on average, each an empty commit on its branch.
- **Live numbers drift.** Every refresh adds runs; the comment's numbers change. Only shapes are fixed in §6.1; docs quote shapes, or quote the fixture.
- **Scheduled workflows switch off** after 60 days without activity in a public repository: §9.2's 50-day refresh.
- **History reset.** A key or format change restarts history (§9.3): about a day of seeding and settling.
- **Fixture goes stale before the first release.** Format changes here can't be replayed through the demo until a release exists (§10.2). Hand edits or skipped history cases, marked `TODO(spec)`.
- **Simulation reads as cheating.** Each simulated part is named in the README (§4.6) and the PR text; O4 can drop the slow runner.
- **Strangers' fork PRs** spend Actions time or ask for merges: approval required, and a closing note (§4.4).
- **The orphan history snapshot** must read like the real branch. Spec 026's reader reads the tip tree; if it ever needs ancestry, the export keeps the real commits instead, within the budget.

## 17. Conflicts found while writing this spec

- **Spec 064** said the demo "may reuse" its fixture repository (§5.1, §10) and recommended naming it so Spec 066 "can rename and reuse it" (O3). Both now say Spec 066 copies the code and F1–F3 into a separate repository, and the fixture repository stays frozen.
- **Work breakdown, overview table**: the Validation row said "outside this repo"; it now notes Spec 066's fixture and tests here.
- **Roadmap order**: `init` (043) was in M2 but its workflow needed `capture` (080, M4). Settled in Spec 043 §1.1 (decided by the user, 2026-12-03): `init` is staged, so phase 2 runs on stage 1 in M2 and the `capture` cases wait for stage 3 in phase 4.
- **Work breakdown, Spec 066 entry**: links here, names the repository, the fixture folder and the phases; the dependencies now list what the phases need.

## 18. Open points

- **O1. Owner and name.** Recommended: `xping-dev/xping-demo`, with the maintainer as Owner for §9's upkeep. The alternative is a personal account, which keeps an unfinished demo away from the product's name.
- **O2. When it goes public.** Recommended: at phase 2 (first release, M2), with the README saying which problems are live yet. The alternative is phase 4 (all three working), which loses a month of docs links and sales use, and puts seeding on private Actions minutes.
- **O3. CI providers.** Recommended: GitHub only until M5, then a GitLab copy if a team asks. The alternative is all three from M5 regardless of demand: three repos to keep current per release.
- **O4. Simulate the slow runner?** Recommended: yes, disclosed (§4.6), so Problem 1 shows its full verdict. The alternative is no simulation: P1 then reads "p99 190 ms …, within the old limit", which still says "don't change the test" without the runner part.
