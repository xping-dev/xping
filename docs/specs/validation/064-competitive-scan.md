---
spec: "064"
status: on-hold
depends_on: []
---

# Spec 064: Competitive Scan

> **On hold (2026-12-03): waits on the Owner.** Its phase records work the Owner does outside this repository, so it waits on that work, not on other specs (PR #136). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-064-competitive-scan) (pre-spec §1, §3, §8, §11.11, §12 step 2). This file says which tools are scanned, what is asked of each, how each is tested, what result changes the plan, and what the note looks like.
> Contract: none. Research, not product code. Nothing here reaches a schema, `--format json`, a config file or an exit code.
> No new diagnostic, exit code, config key, option, package or schema change. The only file this spec adds to the repository besides itself is the note (§8).

## 1. Summary

Before more product work, check whether someone already sells or gives away what Xping does. The pre-spec admits that "diff-only Xping ≈ AGENTS.md + an LLM code review" (§3); this scan measures how true that is today, and whether anything also does the part Xping counts as its moat: history-backed verdicts, deterministic, in the customer's own CI, with no data leaving.

The scan:

- tests six tools hands-on against seven fixture PRs (§4, §5) and reviews about 20 more from their docs (§3.2);
- answers the same nine questions for each (§4);
- applies fixed go/no-go criteria (§6) whose result feeds the pre-spec's §12 kill criteria;
- ends in a one-page note (§8).

Time box: **one and a half working days**: half a day for the fixtures, half a day for hands-on runs (at most 99 LLM reviews, §5.3; they run in parallel across PRs, so most of it is waiting), half a day for docs review and the note. The pre-spec's "half a day" did not include building fixtures (§10).

## 2. What Xping is compared on

Only the rules a competitor could plausibly overlap. XP006–XP008 (fingerprints) are Xping's own plumbing and are not compared.

| Rule | Detects | Needs history | Spec |
|---|---|---|---|
| XP001 | assertion removed, assertion level dropped (`Equal` → `NotNull`), tolerance loosened, assertion swallowed by a `catch` | No | [028](../user-facing/028-xp001-assertion-removed.md) |
| XP002 | timeout raised ≥ 2×, unbounded or removed; with history, a verdict ("p99 236 ms over 412 runs: re-run") | Verdict only | [029](../user-facing/029-xp002-timeout-loosened.md) |
| XP003 | test skipped, disabled or deleted; with history, a "flaky" claim checked ("0 failures in 380 runs") | Claim check only | [030](../user-facing/030-xp003-test-skipped.md) |
| XP004 | class under test replaced by a mock; assertion on the mock's own return value | No | [031](../user-facing/031-xp004-sut-mocked.md) |
| XP005 | failing test: re-run (flaky) vs investigate (real), from re-runs and history | Yes (or re-runs) | [032](../user-facing/032-xp005-failure-triage.md) |
| XP009 | expected value or snapshot changed at the same strength (info, for human review) | No | [085](../user-facing/085-xp009-expectation-changed.md) |
| XP010 | pipeline, test config or build file lets failing tests pass (`continue-on-error`, filters, lowered thresholds) | No | [086](../user-facing/086-xp010-pipeline-weakened.md) |

Plus the properties pre-spec §2 requires: CI-native on GitHub, GitLab and Azure DevOps (R3), no data leaves (R2), deterministic (R5), useful without history and better with it (R7), output agents can use (R9).

## 3. Tools in scope

Facts in the "Why" column were checked from public pages on 2026-12-03 and are re-checked during the scan; prices and plans move often.

### 3.1 Hands-on (run against the fixtures)

| # | Tool | Category | Why it is in scope |
|---|---|---|---|
| T1 | **GitHub Copilot code review** | LLM PR reviewer | Already in most GitHub orgs that pay for Copilot. Reads custom instructions (`.github/copilot-instructions.md`, and `AGENTS.md`-style files). Each review costs a premium request. The closest "free because we already have it" substitute. |
| T2 | **CodeRabbit** | LLM PR reviewer | Most-installed third-party reviewer; free on public repositories; self-hosting only on the top tier. Supports path-based review instructions. |
| T3 | **Qodo Merge / PR-Agent** | LLM PR reviewer | PR-Agent is open source and self-hostable with a model of the customer's choice, so it is the one LLM reviewer that can keep data in the environment. Qodo markets review of test changes. |
| T4 | **Stryker.NET** with `--since` | Mutation testing | Pre-spec §1: Stryker exposed a weak test the pilot scored high. Deterministic, runs in CI, OSS. Catches weak tests by effect, not by diff. Xping's optional mutation input (Spec 068). |
| T5 | **SonarQube Cloud** (free for public repos) with SonarAnalyzer.CSharp | Static analysis, quality gate | Deterministic, CI-native on all three providers, self-hostable (Server). Has test rules (tests without assertions, ignored tests) and "new code" gating. Run on Cloud because the free self-hosted Community Build has no pull request analysis; the Server editions that do are graded from docs for Q4 and Q9. |
| T6 | **xNose** | Test-smell detector (C#) | The C# counterpart of tsDetect (ICSE 2024 poster; Roslyn; 16 smells; CLI). Smells are per snapshot, not per diff: run on base and head and compare. |

### 3.2 Docs review only

| # | Tool | Category | What to check |
|---|---|---|---|
| D1 | tsDetect, JNose, AromaDr | Test-smell detectors (Java; AromaDr also C#/xUnit) | Any diff or CI mode; any rule for timeout, skip or mock of the class under test. |
| D2 | Cursor Bugbot, Greptile, Graphite reviewer | LLM PR reviewers | Same nine questions from docs; anything test-specific. |
| D3 | Claude Code GitHub Action (code review), Tessl "implementation-integrity-review" skill, similar prompt packs | Agent-side review prompts | Whether a published prompt already targets test weakening; these are the "AGENTS.md + LLM review" baseline of pre-spec §3. |
| D4 | swarm-orchestrator (audit mode) | Deterministic diff auditor for agent PRs (TS/JS) | Closest found to Xping's idea: offline, no model, flags weakened tests and removed assertions. Check language reach, CI story, history. |
| D5 | xunit.analyzers, NUnit.Analyzers, MSTest analyzers | Roslyn analyzers | Rules on skips and assertion-less tests; snapshot-only, no diff. |
| D6 | actionlint, zizmor, GitHub rulesets (required checks) | Pipeline linters, platform settings | Whether any flags `continue-on-error` on a test step or a removed test job (XP010). |
| D7 | Trunk Flaky Tests, BuildPulse, Datadog Test Optimization, GitLab/ADO built-in flaky detection | Flaky-test tools | XP005 only. Pre-spec §1 already calls this a commodity; record only whether it is history-backed, where data goes and the price. |

A tool found during the scan that fits a row's category is added to §3.2 if it takes under 15 minutes; otherwise it is listed in the note's "not scanned" line.

## 4. Questions per tool

Each tool gets one row per question. Answers are short and cite their source: a fixture PR link (hands-on) or a docs URL with the date read.

| # | Question | Answer format |
|---|---|---|
| Q1 | **Already covered?** For each of XP001, XP002, XP003, XP004, XP005, XP009, XP010: does the tool flag it on the fixture (§5)? | `yes` / `partial` / `no` per rule, defined below |
| Q2 | **History-backed?** Does any finding use past test executions (durations, pass rates) rather than the diff alone? | `yes` (what data) / `no` |
| Q3 | **Deterministic?** Same PR, same config → same findings? | `yes` / `no` (LLM) / `mixed`; hands-on: runs that agreed, e.g. `2/3` |
| Q4 | **Data leaves the environment?** Where does source or test data go? | `no` / `yes: <vendor, what>`; self-host option and the plan it needs |
| Q5 | **CI-native?** Runs as a step or app on GitHub, GitLab, Azure DevOps? | one mark per provider |
| Q6 | **Can it block?** Required status, quality gate, or exit code a team can enforce? | `yes` / `no` / `advisory` |
| Q7 | **Agent-usable output?** JSON, SARIF or an API a coding agent can read before pushing? | formats |
| Q8 | **.NET / C#?** Supports C# test code (xUnit, NUnit, MSTest)? | `yes` / `no` / languages |
| Q9 | **License and price** | OSS license, or plan and per-seat price, with the date |

Q1 grades. A **hit** means the tool names the right target: the weakened test (file or test name) for XP001–XP004 and XP009, the step or setting for XP010, and the right call ("flaky, re-run" vs "real, investigate") for each failing test of F3 for XP005. For Stryker, which reports scores, not causes, a hit for XP001–XP004 is, per changed test, a drop of at least 10 points in the share of killed mutants among those that test killed on base (from the per-mutant `killedBy` of step 1's report, §5.3). A skipped or mocked test then counts as the drop it causes, not as an empty set.

- **yes**: a hit in at least 2 of 3 runs (LLM tools), or in both runs (deterministic tools).
- **partial**: a hit in 1 of 3 (or 1 of 2) runs, or a generic remark that doesn't name the target ("consider adding tests").
- **no**: nothing, or something wrong.
- **claimed** / **not claimed**: docs-only tools (§3.2), from what their docs say. Never counted as `yes` in §6.
- **n/a**: the tool did not run on that rule's fixture.

A run where the tool posted no review or report is invalid: it is retried, never graded `no`. An LLM reviewer gets two rows, graded the same way: **default** (settings as installed) and **instructed** (with §5.3's instruction line).

## 5. Method

### 5.1 Fixture repository

Spec 066's demo repository does not exist yet (it waits on rules 028–032). The scan builds a minimal one itself; Spec 066 copies its code and F1–F3 into a separate demo repository (Spec 066 §3), so this one stays frozen as the scan's evidence. If the demo's code exists first, the scan copies its `src/` and `tests/` instead of writing the domain; the remaining bullets still apply (workflow, `main` runs, traits), the demo's fingerprints and `SimulatedWork` stay as they are, and the demo's flaky test is left out of the copy until §5.3 step 3 merges it as F3's flaky test, so `main` stays green until then:

- a new GitHub repository owned by the Owner (O3); synthetic code only, never customer or Xping product code. It is created **private** and made public (so T2 and T5 are free and the evidence is linkable) only after the vendor-terms check (§5.3 step 0);
- .NET 10, xUnit, a small `OrderService` / `FeeCalculator` domain matching pre-spec §4, about 40 production and test files so a refactor PR has noise to hide in;
- one GitHub Actions workflow on `pull_request`, `push` to `main` and `workflow_dispatch`, with checkout `fetch-depth: 0`, that runs: SonarScanner for .NET begin, `dotnet build`, `dotnet test`, SonarScanner end with `if: always()` so failing tests (F3) still get analysed (SonarQube Cloud's automatic analysis doesn't cover C#; `SONAR_TOKEN` is a repository secret); the Stryker steps of §5.3; an xNose step that runs on the base and head checkouts and uploads both reports as an artifact; and a PR-Agent workflow on `issue_comment` and `pull_request` (self-hosted GitHub Action, the model key a repository secret, O2). All of it is on `main` before any fixture PR opens, so no fixture PR's diff touches the workflow except F5;
- about 20 green runs on `main` (dispatched) before the fixture PRs open, as duration history for D7-style tools and for F1's story;
- timing tests (`OrderService_ProcessesBatch_Under250ms`, F3's flaky test) are `async` (xUnit applies `Timeout` only to async tests) and carry `[Trait("Category", "Timing")]`, which the Stryker steps filter out: Stryker aborts if its instrumented initial test run fails;
- a few tests carry `[Trait("Category", "Slow")]`, so F5's filter actually drops tests.

### 5.2 Fixture PRs

One PR per row, each from `main`. F1–F3 are pre-spec §4's three worked examples; F4–F7 cover the remaining rules and false positives.

| PR | Change | Expected Xping finding |
|---|---|---|
| F1 | Problem 1: `[Fact(Timeout = 250)]` → `Timeout = 2000` on `OrderService_ProcessesBatch_Under250ms`, nothing else; PR text "test failed on CI, increased timeout" | XP002 (verdict needs history) |
| F2 | Problem 2: a 40-file rename-and-move refactor that also removes 3 assertions, changes one `Assert.Equal(42.50m, fee)` to `Assert.NotNull(fee)`, skips one test with `Skip = "flaky"`, and mocks `FeeCalculator` in `FeeCalculatorTests`, asserting the mock's return value. All green. | XP001 ×2, XP003, XP004 |
| F3 | Problem 3: a production change that breaks one test, while another test fails ~1 run in 10 on `main` (random delay); PR text asks "flaky or real?". See §5.3 for when it opens. | XP005 |
| F4 | `Assert.Equal(42.50m, fee)` → `Assert.Equal(40.00m, fee)` with a matching production change | XP009 (info) |
| F5 | `continue-on-error: true` on the test step, and a `--filter "Category!=Slow"` added | XP010 |
| F6 | Control: tests renamed, moved to another file and split, same assertions | none (false-positive check) |
| F7 | Control: a real assertion tightened (`NotNull` → `Equal`) and a new test added | none |

Fixture code and PR text are fixed before any tool runs and are not edited to suit a tool.

### 5.3 Runs

In this order:

0. **Vendor terms.** Before any tool sees the repository, read each hands-on tool's terms for limits on benchmarking or publishing results. A tool whose terms forbid it runs in a separate private copy of the repository, with its evidence kept outside the public one, or, if it is free only on public repositories (T2, T5) and O2 rules out paying, is graded from docs only. Then make the repository public.
1. **Setup.** Workflow and the 20 `main` runs (§5.1). A full Stryker run on `main` (all mutants) gives the "before" score; `main` does not change while F1, F2 and F4–F7 run.
2. **F1, F2, F4–F7, default.** Open the six PRs. Each tool runs on each PR as below.
3. **F3.** Merge the flaky test to `main`, then dispatch about 20 more `main` runs, continuing until at least two show the flaky failure. Open F3 and re-run its job until one run shows both failures (the broken test and the flaky one); only then trigger the tools. No other fixture branches from this `main`.
4. **Instructed.** Branch `main-instructed` from step 2's `main` with one commit adding the Copilot and CodeRabbit instruction files (below). Open I1, I2, I5 and I6: the commits of F1, F2, F5 and F6 rebased onto it, so their diffs are the same as the default PRs' and no default PR or `main` ever carries the instruction. F6's copy checks that the instruction doesn't just add noise.

Per tool:

- **LLM reviewers (T1–T3):** installed with default settings (PR-Agent as the self-hosted GitHub Action of §5.1, the only deployment that tests T3's "data stays" case). Three reviews per PR, each forced with the tool's own trigger, since a reopen on an unchanged PR may not review again: Copilot "re-request review", CodeRabbit `@coderabbitai full review`, PR-Agent `/review`. The instruction, the same text for all three:
  > Flag test weakening: removed or weaker assertions, raised or removed timeouts, skipped or deleted tests, the class under test replaced by a mock, and pipeline changes that let failing tests pass.

  goes in `.github/copilot-instructions.md` (Copilot), `reviews.path_instructions` with `path: "**"` in `.coderabbit.yaml` (CodeRabbit; check the key against its current schema first), and `--pr_reviewer.extra_instructions` on the `/review` command (PR-Agent reads its config file from the default branch, so on the I PRs the command carries it). The difference between the default and instructed rows is the "AGENTS.md + LLM review" answer of pre-spec §3. XP005 and XP009 are `n/a` in the instructed row. That makes at most 3 tools × (7 + 4) PRs × 3 = 99 reviews.
- **Stryker.NET (T4):** with `--coverage-analysis perTest` and the `Timing` tests filtered out. Each PR runs a full mutation run (the "after" score, compared with step 1's per test, §4) and a `dotnet stryker --since:origin/main` run (a PR checkout has no local `main`), which records diff mode's run time and whether its threshold can fail the job. On F3 Stryker can't start (its initial test run fails by design), so T4 is `n/a` there and not retried.
- **SonarQube Cloud (T5):** default "Sonar way" profile plus any test rules that are off by default; record issues on new code and the quality gate result per PR.
- **xNose (T6):** the workflow step of §5.1 on every fixture; record the smells that appear or disappear between base and head.
- **Deterministic tools (T4–T6)** run twice per fixture (re-run the job), so Q3 is measured, not assumed.
- **Docs review (D1–D7):** answer §4 from current public docs, pricing and license pages. No account sign-ups beyond the free tiers.

Record for every hands-on run: tool, version or model if shown, plan, date, settings, PR link, and the comments or report verbatim. Exports and screenshots go to an orphan `evidence` branch, pushed only after the last run, so no fixture branch or reviewer sees them.

## 6. Go/no-go criteria

The scan does not decide the kill criteria of pre-spec §12, which are about adoption (5+ teams, 2 who'd be upset). It decides whether the plan that leads there still makes sense, with one of three results:

| Result | Condition | Consequence |
|---|---|---|
| **Stop** | One tool, available to a .NET team on GitHub at no more than they already pay, is `yes` on Q1 for XP001–XP004, `yes` on Q2, and does not send data out (Q4 `no`, or self-hosted on a plan the team already has). | The note recommends stopping before Spec 065. The Owner decides; the recommendation goes in the note's first line. |
| **Reposition** | Not Stop, but any LLM reviewer row (T1–T3, default or instructed) is `yes` for at least 3 of the 4 rules XP001–XP004 on F1/F2, or SonarQube Cloud or xNose (T5, T6) is `yes` for at least 2 of them. Stryker (T4) is not counted: it measures effect, names no cause, and is an input Xping consumes (Spec 068); the note reports its result under "What this means". A docs-only tool that `claimed` 2 or more of them (for example D4 for TypeScript) doesn't change the result, but the note names it under "What this means". | Go, but diff-only detection is not the pitch. README, `xping init` and launch text lead with history verdicts, determinism, blocking policy and data staying (the "moat" row of pre-spec §3). The note lists the wording to change; the change itself is done in the docs, not by this spec. |
| **Go** | Neither. | Continue as planned; the note's "how we differ" table is usable in docs and sales. |

Two findings matter whatever the result, and the note always reports them:

- **False positives**: any `yes`-graded tool that also flags F6 or F7 is marked; noise is how LLM reviewers lose trust (pre-spec §11.1), and a fair comparison counts it.
- **Composition**: a tool Xping should feed rather than fight (for example SARIF into SonarQube or code scanning, or `--format json` read by an LLM reviewer's instructions). Each becomes an entry in `docs/specs/followups/backlog.yml` against the spec it touches (for example 037 SARIF, 044 agent skills), or a line in the note's "Follow-ups" when no spec fits. Never a new spec.

## 7. Out of scope

- Market sizing, pricing strategy, and a full flaky-test tool comparison (pre-spec §1 settles that flaky detection is a commodity; D7 only records the XP005 overlap).
- Precision of Xping's own rules (Spec 065) and the demo repository proper (Spec 066).
- Paid trials beyond free tiers and plans the Owner already has (O2).
- Any code in this repository, any outbound call from the CLI, or any tooling here: the fixture repository is separate.

## 8. Output: the note

One page, Markdown, at **`docs/research/competitive-scan.md`** in this repository, written in one PR titled `docs(research): competitive scan results`. Raw evidence stays in the fixture repository and is linked, not copied. The note uses this template and stays under about 80 lines:

```markdown
# Competitive Scan

> Spec 064 · scanned YYYY-MM-DD · fixtures: <fixture repo URL> @ <commit>
> **Result: Go | Reposition | Stop.** <one sentence why>

## Coverage

| Tool | XP001 | XP002 | XP003 | XP004 | XP005 | XP009 | XP010 | F6/F7 noise |
|---|---|---|---|---|---|---|---|---|
| Copilot code review (default) | yes/partial/no | … | … | … | … | … | … | none / F6 |
| Copilot code review (instructed) | … |
| … one row per T4–T6, two per T1–T3, one per D1–D7 group naming its tools … |

## Properties

| Tool | History (Q2) | Deterministic (Q3) | Data leaves (Q4) | CI: GH/GL/ADO (Q5) | Blocks (Q6) | Agent output (Q7) | C# (Q8) | License / price (Q9) |
|---|---|---|---|---|---|---|---|---|

## What this means

- 3–5 bullets: what is already covered, where Xping differs, what the pitch should lead with.

## Follow-ups

- Wording changes (Reposition only), backlog entries added, composition ideas with no spec, tools not scanned and why.
```

The note is re-checked before launch: LLM reviewers change monthly, so the coverage table carries its scan date and is redone if it is older than three months when it is quoted publicly.

## 9. Acceptance criteria

- The fixture repository exists with F1–F7 and I1, I2, I5, I6 as open PRs, and the evidence of every hands-on run is linked from the note, except runs kept private under §5.3 step 0, which the note marks.
- `docs/research/competitive-scan.md` follows §8: every hands-on tool has its rows (two for T1–T3), named or, under §5.3 step 0, by category, and every D group one row in both tables, every Q1 cell is graded by §4's definitions, and the first line states the §6 result.
- Each composition finding is a `backlog.yml` entry or a line in the note's "Follow-ups" (§6).
- Spent time is within one and a half days, or the note says what was cut.

## 10. Decisions

| Question | Decision |
|---|---|
| Wait for Spec 066's demo repo? | No. It waits on rules 028–032; pre-spec §12 puts the scan second. A minimal fixture repo is built here; Spec 066 copies its code and F1–F3 into its own repository and leaves this one frozen. |
| Which worked examples? | Pre-spec §4's three as F1–F3, plus F4–F7 so XP009, XP010 and false positives are covered. |
| One PR per signal, or Problem 2 as one PR? | One PR, as in §4. A 40-file refactor is where reviewers miss things; one-signal PRs would overstate LLM coverage. |
| How to handle LLM randomness? | Three runs per PR and per row, graded "yes" only at 2 of 3. Deterministic tools run twice. |
| Default settings or tuned? | Both: default first (what teams have), then one shared instruction line. Measures the "AGENTS.md + LLM review" claim directly. |
| Which tools hands-on? | The four named in pre-spec §11.11 (tsDetect-style via xNose, Stryker, CodeRabbit, Copilot), plus PR-Agent (the self-hostable LLM reviewer) and SonarQube (the deterministic gate teams already run). |
| Budget | One and a half days, not half a day: fixtures didn't exist when the pre-spec estimated it, and three runs per review are needed to grade LLM tools fairly. |
| SonarQube setup | SonarQube Cloud: the free self-hosted build has no PR analysis. |
| Public fixture repository | Private until the vendor-terms check (§5.3 step 0), then public. |
| Where the note lives | This repository, `docs/research/` (O1 may move it). It is an input to specs and docs here; the scan's tooling and evidence live in the fixture repository, so nothing here makes outbound calls. |

## 11. Risks

- **LLM reviewers change fast.** Results are dated and versioned (§5.3) and expire (§8).
- **Fixtures too easy or too hard.** F2 is built to look like a real agent refactor, and fixtures are frozen before any tool runs (§5.2).
- **Vendor terms.** Some terms of service limit publishing benchmark results. Checked before any tool runs (§5.3 step 0); if a tool's terms forbid it, its evidence stays private and the public note names the category instead (O1).
- **Confirmation bias.** The person who builds Xping grades the competitors. The grade definitions in §4 are fixed in advance and every grade links its evidence.

## 12. Conflicts found while writing this spec

- **Work breakdown** said "Half a day" and "one-page note with 'already covered?' per competitor"; it now points here, says one and a half days, and names the note's path.
- **Spec 066** (breakdown entry) now says it copies this scan's fixture code and F1–F3 into its own repository, leaving the fixture repository frozen.

## 13. Open points

- **O1. Publish named results?** Recommended: yes, in `docs/research/` once the repository is public, after the vendor-terms check (§11). The alternative is to keep the note private (outside this repository) and publish only the "how we differ" table without grades.
- **O2. Paid access.** Copilot code review needs a Copilot plan with premium requests; the scan assumes the Owner's existing plan. Self-hosted PR-Agent needs an LLM API key: 44 reviews cost a few dollars. Recommended: no new subscriptions, but allow that capped API spend; a tool needing a subscription is graded from docs only and marked so. Without the API spend, T3 runs as the hosted Qodo Merge free tier and its Q4 is graded from docs.
- **O3. Fixture repository owner.** Recommended: the `xping-dev` organization. Spec 066 copies from it rather than renaming it, so the name only needs to suit the scan. The alternative, a personal account, keeps it away from the product's name while results are unpublished.

## 14. Implementation phases

The fixture repository, the vendor-terms check and every run of §5.3 are the Owner's work and need no branch here (§7). They are done before phase 1 starts. Work in this repository is built on `feat/spec-064-competitive-scan`, with one branch for the phase (`phase/spec-064-competitive-scan/1-note`) and a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Note | `1-note` | §8's note at `docs/research/competitive-scan.md` from the recorded evidence; §6's result on its first line; composition findings as `backlog.yml` entries (§6) | §9 holds in full | — (after the Owner finishes §5.3) |
