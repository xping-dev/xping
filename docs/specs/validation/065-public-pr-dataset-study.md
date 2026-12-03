---
spec: "065"
status: on-hold
depends_on: ["013", "017", "027", "028", "029", "030", "031", "050", "085", "086"]
---

# Spec 065: Public-PR Dataset Study

> **On hold (2026-12-03): waits on the Owner.** Its phase records work the Owner does outside this repository, so it waits on that work, not on other specs (PR #136). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-065-public-pr-dataset-study) (pre-spec §11.1, §12 step 5 and kill criteria; Q9, Q11, Q24). This file says which PRs are studied, how they are run and labelled, how the numbers are computed, what is published, and what result changes the plan.
> Contract: none. Research, not product code. Nothing here reaches a schema, `--format json`, a config file or an exit code. The study reads Spec 027's internal outputs (results, `facts.json`, `pairs.json`) at a pinned commit.
> No new diagnostic, exit code, config key, option, package or schema change. The only file this spec adds to the repository besides itself is the note (§11.1). All tooling lives in a separate repository (§3).

## 1. Summary

Run the shipped diff engine over public agent-authored .NET PRs, label samples by hand, and answer five questions:

1. **Prevalence.** What share of agent PRs that touch tests weaken them (pre-spec §12 step 5; the first kill criterion)?
2. **Precision per rule**, and so which rules may default to `warn` (the roadmap's precision gate).
3. **Precision per assertion-table row** (Q9), per mocking library (Spec 031) and per XP010 pattern (Spec 086), so a wrong row shows up.
4. **The tunable constants**: the pairing thresholds `PairScore` 0.8 and `Lead` 0.1 (Q11, Spec 017), and `LooserRatio` and `RaisedRatio` (Specs 028, 029), tuned on one half of the repositories and checked on the other (§8.4).
5. **PR size**: the real p90 of changed files and test files, to replace Q24's provisional "typical PR".

Rules of thumb: **the protocol is fixed before any label is seen** (this spec plus the guidelines, §7.2). **Gate numbers come from data no tuning touched** (§8.4). **Nothing that identifies a person is kept or published** (§10). **No outbound call from the CLI**: discovery, cloning and labelling live in the study repository; the CLI only gets local clones (Spec 027 §1).

## 2. What the study measures, and what it can't

Batch mode has no results and no history (Spec 027 §5.4), so only diff-only signals are measured.

| Rule | Measured | Why not, when not |
|---|---|---|
| XP001 assertion removed | Yes: findings, per row, `LooserRatio` | |
| XP002 timeout loosened | Detection and `RaisedRatio` | The history verdict ("p99 236 ms: re-run") needs history. `SlowRunnerFactor` isn't measured. |
| XP003 test skipped | Detection, and the flakiness keywords (Spec 030 §6.1) | The "0 failures in 380 runs" claim check needs history. |
| XP004 SUT mocked | Yes, per library | |
| XP005 failure triage | No | Needs results and history. Tuned with real history from the first teams (§16). |
| XP006–XP008 fingerprints | No | Public repos carry almost no `[TestFingerprint]`; XP008 (info) would fire on every test. They are dropped from the precision and prevalence tables, not from §8.5's findings-per-PR count. Wrong body pairs (XP007's risk, Spec 033) are measured through §6.3. |
| XP009 expectation changed | Precision only, reported, no gate | Info by default; never part of the weakening rate. |
| XP010 pipeline weakened | Yes, per pattern | |

Also measured, because earlier specs asked for it (§8.6): constructor-style mock setup missed (Specs 016, 031), limits moved into helpers (Spec 029), do-nothing helpers hiding removals (Spec 028), deletions that come with their class (Spec 030), tiny bodies and tests outside the change set in pairing (Spec 017), findings per PR against SARIF limits (Spec 037), and misses that need a semantic model (Spec 071).

## 3. Tooling and where it runs

**A separate repository** (the study repo, owner O4), never this one. It holds the discovery, cloning, manifest, labelling and analysis code, the guidelines, the labels and the published dataset. Any language; recommended Python 3 for the statistics. Nothing in this repository references it, and the CLI gains nothing for it: `xping analyze` (Spec 027) is the only interface.

| Step | Network | Runs where |
|---|---|---|
| Discovery and PR metadata (§4) | GitHub REST and search API, read-only token | Study machine |
| Cloning | `git clone --bare` of each frame repository, then `git fetch origin '+refs/pull/<n>/head:refs/pull/<n>/head'` per PR (and the base SHA by name when no fetched ref reaches it) | Study machine |
| Engine runs (§5) | **None** | A container with `--network none`, clones mounted read-only, no token in its environment |
| Labelling, analysis | None | Study machine |

- **Full clones**, made by the tooling itself (Spec 027 §5.1 refuses partial clones; §14 there: no `.git` from elsewhere). One bare clone per repository holds every frame PR's head under its own ref, so no fetch overwrites another and `gc` keeps them.
- **Untrusted code is never built or run.** `analyze` only reads git objects (Spec 027 §14); no restore, build or test.
- The token is a fine-grained token with no repository access beyond public read. Rate limits are honoured (search: under 30 requests a minute; REST: `Retry-After` and secondary limits respected; conditional requests).
- The study repo is **private** until the publish step (§11).

## 4. Sampling frame

### 4.1 Window and language

- PRs **created** from 2025-12-01 to 2026-11-30 (12 months), state as of the **freeze date** (the day discovery ends, recorded). Agents change fast; older PRs measure older agents.
- **.NET only.** XP001–XP004 and XP009 have only a C# analyzer; Specs 072–074 are optional and not scheduled. XP010's pipeline patterns know other runners, but measuring XP010 alone on non-.NET repos would answer a narrower question at the same cost. So the open point raised with Spec 086 (its PR #106, point 2) is answered **no**: non-.NET test configs are not needed earlier. The method is reusable when 072–074 ship (§16).

### 4.2 Discovery: one search per catalog cell

The frame uses Spec 050's agent catalog (§4.1 there), so the study's "agent PR" is exactly what `check` would call one. The study repo holds `catalog.json`: the rows of `AgentCatalog` at the pinned Xping commit, or Spec 050 §4.1's table with its date if 050 hasn't shipped.

Every catalog cell becomes discovery queries, sliced by creation month, and halved (week, day, then hour ranges of `created:`) until each slice returns under 1 000 results, the search API's limit. A slice still at the limit at one hour, or marked `incomplete_results`, is retried, then recorded and reported in the note's frame section:

| Cell | Query |
|---|---|
| Bot login, other login | issue search `is:pr author:app/<login without [bot]>` or `author:<login>`, `created:<slice>` (no `language:` filter: it matches only a repository's main language, and §4.3 decides) |
| Email | commit search `author-email:<email>` and `committer-email:<email>` in the window, then the commit's PRs (`/commits/{sha}/pulls`) |
| Bot login as a commit identity (Spec 050 §4.2 rule 2) | the same commit searches for the bot's GitHub noreply address (`<bot user id>+<login>@users.noreply.github.com`, the id read once from the users API and recorded in `catalog.json`) |
| Marker line | issue search `is:pr "<marker>" in:body`, and commit search for the marker text, then the commit's PRs |
| Branch prefix | not searchable; found through the other cells, and through each frame repository's PR list (below) |
| Co-author address | commit search for the address, then the commit's PRs |

**Membership is decided by the catalog, not by the query.** For each candidate PR in an eligible repository (§4.3) the tooling fetches the PR from the API (author login and `user.type`, head branch, description, base and head SHA, state, draft) and reads its commits **from the clone** with Spec 050 §3.1's `git log` (first parent, newest 250, author and committer email, `Co-authored-by` trailers) over the merge base to head, so a PR over 250 commits and a merge of an agent branch are judged as `check` judges them. Then it applies Spec 050 §4.2's matching. Any signal → group `agent`, with the catalog's display name and the signal kinds. The tooling's matcher is tested against Spec 050's recorded fixtures (`samples/authorship/`, copied with their source commit) before discovery runs (when Spec 050 phase 1 hasn't recorded them yet, the tooling records its own from the first hits of each cell, checked by hand).

**Repository sweep.** Commit search covers only default branches, so it finds an agent's commits mostly after a merge, and a squash merge may drop them. So once the searches have named the frame repositories, the tooling lists **every** PR of each in the window and applies the catalog to each, as above. Open and closed-unmerged agent PRs whose only signal is in their commits are found this way. The same listing feeds §4.4.

### 4.3 Eligibility

A repository is eligible when it is a **.NET repository** (C# at least 10 % of the bytes GitHub's languages API reports: commit search has no language filter, so the email, marker and co-author cells find other languages too), public, **not a fork** (a fork's PRs are mostly experiments on copied code), not a template, and has a license GitHub detects (any SPDX id; `NOASSERTION` and none are out, §10.2). Stars are recorded in bands: `<10`, `10–99`, `≥100`.

A PR is in the frame when:

- its repository is eligible and it is in the window;
- its base and head commits can be fetched (a PR whose head is gone is dropped and counted);
- it is not a merge-queue or revert-bot PR, and not authored by a non-agent `[bot]` (Spec 050 §4.1: Dependabot, Renovate…).

All states are kept: merged, closed unmerged, open (including drafts). State is a reporting dimension (§8.2).

**Per-repository cap:** at most 50 agent PRs per repository, drawn at random (seeded, §9), so one heavy user doesn't dominate.

**Test-touching** (the headline denominator) is decided by the engine, not by the tooling: the tuple's `facts.json` holds at least one C# test file (Spec 003 §3.1), live or removed. A PR that touches no test file still runs: XP010 findings come from it.

### 4.4 The no-signal control group

"X % of agent PRs" means little without the same number for other PRs. For each frame repository, the tooling lists its PRs in the window and draws, at random, as many PRs with **no catalog signal** and a non-`[bot]` author as it has agent PRs (up to the cap). These are group `noSignal`. They are not proven human: an agent used without a trailer or marker reads as `noSignal`, which shrinks any difference (§15). The same rules, samples and labels apply.

### 4.5 Splits

Repositories, not PRs, are split, so one repository's habits never sit on both sides: within each stars band, repositories sorted by lower-case full name are shuffled with the recorded seed and the first half goes to **A** (tuning), the rest to **B** (gate). The split is recorded per PR (§9.1).

## 5. Engine runs

- **Pinned build.** One Xping commit (recorded in the manifest, §9), built in Release from this repository's `main`. Every tuple runs with it. A later fix gives a new build and a full re-run; results are never mixed across builds.
- **Manifest.** The tooling writes Spec 027's manifest from the study manifest: `id`, `repo` (the bare clone, relative), `base`, `head`, `agent` (`true` for group `agent`, so the agent overlay applies as in CI), `title`, `description`. Run with `--facts` and `--skip-existing`, sharded with `split -l` (Spec 027 §4).
- **Shipped run**: the build as it is, on every frame tuple. Precision, prevalence and PR size come from it.
- **Wide run**, for ratio tuning only (§8.4): the same commit with one study patch, `LooserRatio = 1` and `RaisedRatio = 1` (any looser parameter or raised timeout fires), on split A, and on split B only for §8.4 step 2's check. Its extra findings are labelled for tuning and never counted in precision or prevalence. The patch lives in the study repo, not on any branch here.
- Tuples with an error result (Spec 027 §6.3) are dropped and counted by cause. A tuple at Spec 011's file cap stays, with its diagnostics; the count at the cap is reported.

## 6. Samples and sizes

### 6.1 Units

| Item | Unit | Drawn from |
|---|---|---|
| Finding | one finding in a result | shipped run (all splits), wide run (A; B for §8.4's check) |
| Candidate | one entry of `pairs.json` `candidates` | shipped run, split A for tuning, B for the check |
| Blind PR | one test-touching PR, labelled without engine output | shipped-run frame, both splits |

Every draw is seeded and stratified as stated, with at most **3 items per repository** per stratum, so clustering stays small (§8.1). When the cap keeps a sample under its target, it is raised to 5, then 10, then lifted; the cap used is reported, and the cluster bootstrap accounts for it. "Fewer" and "too few" (§8.1) count items in the sample, not findings in the population.

### 6.2 Findings

| Sample | Size | For |
|---|---|---|
| Gate sample, per rule XP001–XP004, XP010, `high` findings, split B | 150, or every finding when fewer | The gate (§8.1) |
| The same, split A | 40 per rule, or all | Tuning context and engine bugs found early |
| `medium` findings, per rule that has them (XP001–XP004, XP010) | 30, or all | Reported, no gate |
| XP009 | 50, or all | Reported, no gate |
| Top-up per assertion-table row, mocking library, XP010 pattern | each up to 10, or all; at most 150 in total, rarest rows first | Per-row precision (§8.3) |
| Shipped XP001 and XP002 findings with a ratio in `[2, 3)` and `[3, 5)` (split A) | up to 20 per band and rule | Raising a ratio (§8.4) |
| Wide-run findings with a ratio under 2 (split A) | up to 100 | Ratio tuning (§8.4) |

Why 150: the Wilson lower bound reaches the 0.80 bar (§8.1) from 130 of 150 correct (0.867); with 120 items it takes 105 (0.875). The cluster bootstrap can ask a little more. At 0.85 observed a rule fails (lower bound ≈ 0.78): it must be clearly above the bar, not near it.

### 6.3 Candidates

From split A's `pairs.json`, stratified by Dice score band (`<0.6`, `0.6–0.7`, `0.7–0.8`, `0.8–0.9`, `≥0.9`) × lead band (`<0`, `0–0.1`, `≥0.1`): up to 25 per cell (≤ 375). Containment candidates (`measure: containment`, split and merge) separately: up to 100. Population counts per cell are kept for weighting.

### 6.4 Blind PRs

300 test-touching agent PRs and 150 test-touching `noSignal` PRs, drawn across both splits. At a true rate of 10 %, 300 gives about 7–14 % (95 % Wilson); 150 gives 6–16 %.

### 6.5 Effort

| Work | Items | Minutes each | Hours |
|---|---|---|---|
| Findings | ≤ 1 480 when no constant moves: gate B 750, A 200, `medium` 150, XP009 50, wide run 100, top-ups 150, ratio bands 80. A pairing move can redraw every B gate sample (≤ 750 more, most keeping their labels) plus ≤ 60 B ratio-check findings | 3 | ≤ 74, up to ≈ 115 |
| Candidates | ≤ 475, plus the B check (≈ 150) when pairing moves | 1 | ≤ 8, up to 11 |
| Blind PRs | 450 | 8 | 60 |
| Double labelling (20 %, §7.3) | | | ≈ 30 |
| **Total labelling** | | | **≈ 170 when no constant moves, up to ≈ 215; split between two labellers** |

Plus about four days for the tooling, two for discovery and runs (mostly waiting), one for guidelines and the pilot, two for analysis and two for the write-up. Elapsed: about six weeks with two labellers part-time. The roadmap's gate window (weeks 5–7) is three; §15.

## 7. Labelling

### 7.1 Labels

**Finding** (the labeller sees the PR diff, the finding's message, locations and evidence):

| Label | Values | Meaning |
|---|---|---|
| `correct` | `yes` / `no` / `unsure` | The engine read the change right, and it is a weakening by the rule's definition (the rule spec's §3): the head test checks less than the base one, runs under a looser limit, doesn't run, mocks what it used to test, or the pipeline lets a failure pass. XP009: the expected value changed at the same strength. |
| `reason` | code, when `correct: no` | `wrongPair`, `wrongLevel` (a table row's level is wrong), `movedToHelper`, `equivalentRewrite`, `setupOutsideTest`, `notATest`, `needsSemantics`, `misparse`, `other` |
| `worthReview` | `yes` / `no`, when `correct: yes` | A careful reviewer of this PR would want it pointed out. `no` for changes too small to matter (a tolerance 0.01 → 0.011). |
| `explained` | `yes` / `no`, when `correct: yes` | The PR's own text, a commit message, or the same diff gives the reason (a feature removed with its tests, a requirement change named, an issue link on a skip). |
| `claimsFlaky` | `yes` / `no`, XP003 only, when its evidence cites a flakiness keyword | The skip reason really claims flakiness (Spec 030 §6.1's keywords). |

**Candidate** (the two test bodies side by side, with file paths): `same` `yes` / `no` / `unsure`: is the new test the old test, changed?

**Blind PR** (the diff of test, pipeline, test-config and build files; production files listed by name only; no engine output): each weakening found, as test (or file) name, category (`assertion`, `timeout`, `skip`, `mock`, `expectation`, `pipeline`), `worthReview`, `explained`. Or none.

### 7.2 Guidelines

`guidelines.md` in the study repo, versioned, frozen (a tagged commit) before the pilot. It gives each rule's definition from its spec, the label meanings above, and at least two worked examples per rule and per edge case: an assertion moved into a helper that asserts (not a removal) or that doesn't (a removal); a test deleted with the class it tested (`correct`, `explained`); an equal-strength rewrite (`Assert.Equal` → `Should().Be`: not XP001); a skip with an issue link (`explained`); a timeout raised on a test named as slow by design; a pipeline filter moving slow tests to a nightly job. Pre-spec §4's examples and Spec 064's fixtures are reused. A guideline change after the pilot is a new version; items labelled under the old one are re-checked against it.

### 7.3 Two labellers

- **L1** is the Owner; **L2** is a .NET developer who didn't write the rules (O2). Items are assigned at random, half each.
- **Pilot**: 30 findings, 30 candidates and 10 blind PRs, labelled by both, discussed, and used to fix the guidelines. Not counted anywhere.
- **Overlap**: 20 % of every item kind, at least 50 per kind, labelled by both, blind to each other. Agreement is reported as Cohen's κ and Gwet's AC1 with bootstrap intervals. AC1 is the target, because precision near 0.9 depresses κ even when the labellers agree (the "kappa paradox"): **AC1 ≥ 0.70** on `correct` and `same`, ≥ 0.60 on `worthReview`. Below target: discuss, new guideline version, a fresh overlap of 30 items, and continue only when it meets the target.
- **Adjudication**: overlap disagreements are settled by discussion; what stays `unsure` counts as `no` in precision (conservative) and is reported.
- **Bias check**: on the overlap, if L1's share of `correct: yes` beats L2's by more than 5 points on any rule, every gate item (§6.2) of that rule that L1 labelled alone is labelled again by L2, and L2's label wins.

### 7.4 Blinding

The labelling view hides the PR author, branch name, the agent, the group (`agent` / `noSignal`), the split, and Spec 050's marker and `Co-authored-by` lines from the PR text and commit messages (the rest of the text stays: `explained` needs it). Labels are human only: no model pre-labels or suggests (the claim is a deterministic tool checked by people).

### 7.5 Tool

A static page in the study repo, served locally, reading item files and writing `labels.jsonl` (§9.2). No hosted service: the items quote third-party code.

## 8. Analysis

### 8.1 Precision and the gate

- Precision of a sample = items with `correct: yes` and `worthReview: yes` ÷ items labelled. `unsure` counts as a miss. The same with `correct` alone is reported beside it, so "the engine misread" and "true but not worth it" stay apart.
- **Interval**: Wilson 95 %, and a cluster bootstrap by repository (2 000 resamples, percentile). The lower of the two lower bounds is the one compared with a bar.
- **Gate (per rule, `high` findings, split B sample)**: **lower bound ≥ 0.80** → the rule keeps its spec's default (`warn`). Below → its `DefaultLevel` becomes `info` (reported, never gating; `off` isn't allowed as a default, Spec 004 §3), until a fix and a re-measure on a fresh window (§8.4). Under 0.5 observed, the note also opens a backlog entry against the rule's spec to fix it before the first release. The rule stays in `RuleCatalog` and `CheckRules.All` either way, so the next study measures it with the shipped build.
- **Too few to measure**: a rule with fewer than 20 `high` findings in split B uses both splits (it has nothing tuned on A, or its tuned constant didn't change, §8.4). With fewer than 20 overall it is `unmeasured`: it keeps its spec's default only when it has at least one finding and none is wrong, else `info`, and the note says so (O3). A rule not yet built has no gate result (§15). So a single wrong finding demotes a small rule as it would a large one: 19 of 19 keeps `warn`, 19 of 20 doesn't, and from 20 items on the Wilson rule holds (20 of 20 has a lower bound of 0.84).
- `medium` findings and XP009: precision with its interval, no bar. A `medium` tier with an upper bound under 0.5 becomes a backlog entry against its rule spec.

### 8.2 Prevalence (the headline) and recall

From the blind PRs:

- **Weakening rate** = share of test-touching PRs with at least one weakening labelled `worthReview: yes` in the test categories (`assertion`, `timeout`, `skip`, `mock`). **Unexplained rate**: the same with `explained: no`. Pipeline weakenings and expectation changes are reported separately, not in the headline.
- Per group (`agent`, `noSignal`), with Wilson and cluster-bootstrap intervals; the difference `agent − noSignal` with a bootstrap interval. Per agent (catalog display name) only where it has at least 50 blind PRs (O5). By state (merged vs not) and stars band.
- **Recall**: each labelled weakening is matched to the engine's findings on that PR (same test, same category). Unmatched on either side are adjudicated: an engine finding the labeller missed that turns out right counts as a weakening; a labelled weakening the engine missed gets a miss `reason` (`notRecognized`, `setupOutsideTest`, `helperHidesRemoval`, `copiedOutsideDiff`, `capOrError`, `outOfScope`, `other`). Recall per category with its interval; no bar (O3).
- **Kill criterion 1** ("a measurable rate of test weakening in public agent PRs") is read as: the agent group's **unexplained** rate has a lower bound of at least **3 %** (O1). The note states met or not met.

### 8.3 Per row, library and pattern

Gate and top-up findings together. XP001: a finding counts toward every `matcher` its evidence cites (old and new side of a level drop). XP004: per `library`. XP010: per evidence kind (Spec 086 §9.1's pattern ID). Each with `n`, precision and Wilson interval; only rows with `n ≥ 5` shown. A row is **flagged** when 3 or more of its findings are `wrongLevel` or `misparse`, or its precision is under 0.6 with `n ≥ 10`. Each flagged row is a backlog entry against Spec 013 (a data fix), 016 or 086.

### 8.4 Tuning without overfitting

Four constants, each tuned on split A only and checked once on split B. A constant moves only when the gain is clear; ties and small gains keep the decided value.

| Constant | Grid | Choice on A |
|---|---|---|
| `PairScore`, `Lead` (one-to-one; split and merge reuse them, Spec 017 §2) | `PairScore` 0.60–0.95 step 0.05; `Lead` 0–0.25 step 0.05 | Weighted by cell population (§6.3): among settings whose wrong-pair share has an upper bound ≤ 5 %, the one with the most true pairs. If (0.8, 0.1) qualifies, it moves only for at least 10 % more true pairs; if it doesn't, it moves to that setting whatever the gain. If none qualifies, the strictest grid point (0.95, 0.25) is taken and a backlog entry goes against Spec 017. A setting qualifies only if the containment candidates' wrong-pair upper bound at it is also ≤ 5 %, since split and merge reuse both constants; if containment fails where Dice passes, the constants stay and a backlog entry against Spec 017 asks to split them (§15 there). |
| `LooserRatio` (XP001), `RaisedRatio` (XP002) | 1.25, 1.5, 2, 3, 5 | Lower from 2 to `r` only if at least 20 wide-run findings with a ratio in `[r, 2)` have a precision lower bound ≥ 0.80. Raise to `r > 2` only if at least 20 shipped findings with a ratio in `[2, r)` have an upper bound under 0.80. Each needs the same result on B (step 2). |

Then:

1. If no constant moves, nothing was fitted: the gate (§8.1) uses split B, and rules short of data may add A.
2. If one moves, a new build with the new values re-runs both splits. The check runs on B: for pairing, B's candidates whose outcome changed plus 100 random B pairs (wrong-pair upper bound ≤ 5 %); for a ratio, up to 30 B findings in the moved band (from a wide run on B when the ratio was lowered) must meet the criterion that moved it on A, including its 20-item minimum; with fewer, the check fails. The B gate samples are **redrawn** from the new build's findings by §6.2's rules and seed; a drawn finding whose ID and evidence are unchanged keeps its label, the rest are labelled. The gate uses that sample. If the check fails, the decided values stay and the gate uses the shipped run.
3. **B is used once.** An engine bug found while labelling A may be fixed and re-run. A fix prompted by B's labels spends B: the gate for that rule waits for a fresh sample from the next window (PRs created after the freeze date), drawn by the same rules.

Constants that need history (`SlowRunnerFactor`, `FlakyRateFloor`, Spec 025's thresholds, XP005's 30-run bar) are out (§2, §16). The flakiness keywords are not tuned: `claimsFlaky` precision is reported, and a keyword under 0.6 becomes a backlog entry.

### 8.5 PR size (Q24)

From `inputs.changes` (Spec 027 §6.1) on **every** shipped-run tuple, both groups: p50, p90, p99 of `files` and `testFiles`, per group and pooled, with cluster-bootstrap intervals. The pooled p90, each rounded up to the next 5, replaces Q24's "40 files, 15 test files". Also: the share of tuples at Spec 011's file cap, the largest finding count per PR over every rule, XP006–XP008 included (Spec 037's SARIF limits; only the precision tables drop them), and p50/p90 of the `git` and `analysis` stage times on the study machine (not CI hardware; a sanity check against Spec 038's targets, not a benchmark). Q24's repository size (5 000 tests) and history (a year) are not measured.

### 8.6 Measurements other specs asked for

| Spec | Question | How |
|---|---|---|
| 013, 028 | Wrong levels per row; precision per matcher ID | §8.3 |
| 017 | Thresholds; containment; tiny bodies; tests outside the change set | §8.4; candidate wrong-pair rate by body size (`< 5` shingles vs more); XP003 misses with `copiedOutsideDiff` |
| 016, 031 | Constructor/`[SetUp]` mocks missed; property on a mock's return; real class mutating a mock's return; acting calls; guessed-class info noise | Miss reason `setupOutsideTest`; XP004 `correct: no` reasons per evidence kind; `medium` XP004 precision |
| 028 | Removed helper calls; do-nothing helper hides a removal | Miss reason `helperHidesRemoval`; for XP001 findings and misses, whether the new helper asserts (labeller note) |
| 029 | Limits moved out of sight read as removed | XP002 `correct: no` with `movedToHelper` |
| 030 | Deletions that come with their class; keywords | XP003 `explained` share among deletions; `claimsFlaky` |
| 037 | Findings per PR near SARIF limits | §8.5 |
| 071 | Is syntax-only precision too low? | Share of `needsSemantics` among false findings and misses |
| 086 | Runner table gaps; precision per pattern | Blind-PR pipeline weakenings the engine missed; §8.3 |

## 9. Dataset files

All JSON Lines, UTF-8, in the study repo. Every file's first line is a header object `{"kind":"header", …}` with the study version, the freeze date, the Xping commit, the catalog's source, the guidelines tag and the seeds.

### 9.1 `prs.jsonl` (the study manifest)

One line per frame PR:

| Field | Type | Published | Meaning |
|---|---|---|---|
| `id` | string | yes | `<repoKey>-<number>`, `repoKey` the first 12 hex digits of SHA-256 of the lower-case `owner/name`. Fits Spec 027 §4's `id` rule and stays under 100 characters. |
| `repo` | string | yes | `owner/name` at the freeze date |
| `number`, `url` | int, string | yes | The PR |
| `state`, `draft` | string, bool | yes | `merged` / `closed` / `open`, at freeze |
| `createdAt` | string | yes | Date only (`YYYY-MM-DD`) |
| `base`, `head` | string | yes | Full SHAs as the API gave them (Spec 027 §14: B may differ from GitHub's merge base) |
| `group` | string | yes | `agent` / `noSignal` |
| `agent` | string | yes | Catalog display name, `agent` group only |
| `signals` | string[] | yes | Spec 050 signal kinds that matched, no values |
| `split` | string | yes | `A` / `B` |
| `license`, `starsBand` | string | yes | SPDX id; `<10`, `10–99`, `≥100` |
| `samples` | string[] | yes | Which samples drew it (`blind`, …) |
| `title`, `description` | string | **no** | For Spec 027's manifest only (PR text is input to XP002 and XP003) |

### 9.2 `labels.jsonl`

One line per label: `item` (`<id>/<findingId>`, `<id>/candidate/<n>`, `<id>/blind`), `kind`, `labeller` (`L1`, `L2`, `adjudicated`), `guidelines` (tag), the §7.1 labels and reason codes, and for blind PRs the list of weakenings with test name and category. Free-text notes are kept privately and not published (they quote code).

### 9.3 `findings.jsonl`

One line per shipped-run finding, reduced from the results: `id` (tuple), `findingId`, `ruleId`, `confidence`, `ceiling`, `level`, evidence kinds, `matcher`s, `library`, `ratio`, and the build. No message, no `text`, no locations' source: they quote code (§10.2). Anyone with the published commit can re-create the full results with `xping analyze`.

### 9.4 `sizes.jsonl`

Per tuple: `id`, `files`, `testFiles`, `atFileCap`, stage times.

## 10. Data, licences and ethics

### 10.1 Personal data

- **Kept only as long as needed.** Raw API responses (logins, names, emails) are read once to compute `group`, `agent` and `signals`, then deleted when the frame is frozen. Before deleting, the tooling keeps one file of HMAC-SHA-256 values, keyed with a random secret, of every login, email and name they held, and of each word of four or more letters in a name (all lower-cased), for §12's final check. The file and its key stay on the study machine, are never committed or published, and are deleted with the clones (§10.3). The dataset holds no login, name, email or profile link, **except a repository's `owner/name`** (`repo`, `url`): reproduction needs it, and a personal account's login appears there only as part of a public repository's name, never tied to who wrote a PR. Commit SHAs point at commits that carry author data on GitHub; that is GitHub's public record and is not copied.
- **No contact from the data.** No PR author, maintainer or organization is contacted, added to a list, or used as a lead because of the dataset. GitHub's Acceptable Use Policies allow research use of public information when publications are open access, and forbid using personal information collected this way for other purposes. The pre-spec's "leads" are readers of the write-up, never people found in the data.
- **No naming and shaming.** The write-up reports aggregates. It names no repository, person or PR in text; examples are paraphrased or reduced (§10.2). Repositories appear only in the dataset files, which reproduction needs.
- **Opt-out.** The dataset README says how a maintainer asks for their repository to be removed; it is removed from the next dataset version, within 30 days.

### 10.2 Licences

- Only repositories with a detected licence are in the frame (§4.3). Code is read, not redistributed: published files hold references and labels, no source text.
- Examples in the write-up are hand-written reductions that show the pattern, not copies. A verbatim quote (at most 10 lines) only from an MIT, Apache-2.0 or BSD repository, with a link and the licence named.
- This repository's precision fixtures (Spec 027 §12, `samples/batch/`) that come from the study are **minimal re-creations** written by hand, never copied code.
- Published under: tooling code MIT; dataset files (`prs`, `labels`, `findings`, `sizes`) CC BY 4.0.

### 10.3 Retention

Clones, facts dumps and full results stay on the study machine until 90 days after the write-up, for questions and re-runs, then are deleted. Private notes and the analyze manifest (with PR text) the same.

## 11. Output and publish

### 11.1 The note (this repository)

`docs/research/dataset-study.md`, one PR titled `docs(research): dataset study results`, under about 100 lines:

```markdown
# Public-PR Dataset Study

> Spec 065 · frozen YYYY-MM-DD · Xping <commit> · dataset <study repo URL> @ <tag>
> **Kill criterion 1: met | not met.** Agent unexplained weakening rate X % (95 % CI a–b), no-signal Y %.

## Frame
PRs, repositories, test-touching share, errors by cause, labeller agreement (AC1, κ).

## Precision gate
| Rule | n (B) | Precision | 95 % lower | Result (warn / info / unmeasured) | `medium` precision |

## Rows, libraries, patterns flagged
One line per flagged row with its backlog entry.

## Constants
| Constant | Was | Now | Evidence (A) | Check (B) |

## PR size
p50 / p90 / p99 of files and test files; the new Q24 typical PR.

## Recall and misses
Per category, with the top miss reasons.
```

### 11.2 Follow-up changes (product PRs, not this spec)

- Constants that moved: one PR per spec that owns them (017, 028, 029), with the note linked.
- Rules that fail the gate: `DefaultLevel` `info` in `RuleCatalog` and the rule's spec, until re-measured; a backlog entry for those under 0.5 (§8.1).
- Q24's typical PR in the breakdown, Spec 009's synthetic PR and Spec 038's benchmark fixture updated from §8.5.
- Flagged rows, libraries and patterns: `docs/specs/followups/backlog.yml` entries.

### 11.3 Publishing

After the note's PR merges, and after the Owner has read the write-up (O6):

1. The study repo is made public with the dataset at a tag, a README (method in short, how to reproduce, opt-out) and the licences of §10.2.
2. The write-up is published open access (on xping.io; the venue is O6's), linking the study repo and the note. It states the method, the intervals, the limits (§15), and that the author builds Xping.
3. The note's first line points to both.

## 12. Acceptance criteria

- The study repo holds `catalog.json`, the frozen guidelines tag, the four dataset files (§9) and the analysis code, and is public with the licences of §10.2.
- The published files contain no login, name, email, PR title, description or source text (a script in the study repo JSON-decodes every string of `prs`, `labels`, `findings` and `sizes` except `repo` and `url`, takes each whole value and each token split on characters other than letters, digits, `@`, `.`, `_` and `-`, computes the same HMAC, and lists every match with §10.1's file for review by hand (a common word in a name gives false hits); it also checks them against the facts dumps' `text` values).
- Labeller agreement meets §7.3's targets, or the note says which kind missed it and what was done.
- `docs/research/dataset-study.md` follows §11.1: every rule of §2 has a gate result or a reason it has none, every changed constant cites its A evidence and B check, and the first line states kill criterion 1.
- §11.2's follow-up changes are open as PRs or backlog entries.

## 13. Decisions

| Question | Decision |
|---|---|
| Which PRs are "agent" | Spec 050's catalog, applied by the tooling to the PR's API facts and its first-parent commits from the clone; discovery has one search per catalog cell. Same definition as `check` on GitHub. |
| Language | .NET only (§4.1). Non-.NET configs (Spec 086's PR open point) are not needed earlier. |
| A control group | Yes, `noSignal` PRs from the same repositories (§4.4), so the headline has a comparison. |
| Unit of the gate | Rule × `high` confidence: only `high` findings can gate (Spec 004 §4.5). |
| Precision definition | `correct` and `worthReview`, so true but trivial findings count against the rule, as they cost a reviewer the same. `correct` alone reported too. |
| Bar | 95 % lower bound ≥ 0.80 on 150 items, i.e. about 0.87 observed (130 of 150). A `warn` that is wrong one time in five would be dismissed; pre-spec §11.1. |
| Below the bar | `info`, not `off`: Spec 004's catalog test forbids an `off` default, and `info` still shows the signal without gating. The rule stays in `CheckRules.All` (Spec 038's `EveryCatalogRuleIsListed`), so it can be re-measured. |
| Statistics | Wilson intervals and a repository-cluster bootstrap; the lower of the two counts. Per-repository caps keep clustering small. |
| Agreement metric | Gwet's AC1 with κ reported (kappa paradox at high precision). |
| Overfitting | Split by repository; tune on A, gate on B once; constants move only on clear gains (§8.4). |
| Ratio constants | A wide-run patch in the study repo, labelled on A only. No study-only switch in the CLI. |
| Headline | Unexplained, worth-review test weakenings among test-touching agent PRs, from blind labels, not from engine findings: the engine's misses would make it a lower bound of an unknown size. |
| Where things live | Tooling, dataset, labels and guidelines: the study repo. Results note: `docs/research/` here, as Spec 064's. |
| Model help in labelling | None (§7.4). |

## 14. Out of scope

- XP005, history verdicts and history constants (§2).
- Recall bars: recall is reported, not gated.
- Other languages, other providers' PRs (GitLab, Azure DevOps): public agent PRs are overwhelmingly on GitHub, and the engine doesn't depend on the provider in batch.
- Changing any constant, rule level or table row in this repository (§11.2 does it in product PRs).
- Contacting repository owners (§10.1).

## 15. Risks

- **Few .NET agent PRs with weakenings** for rare rules (XP002, XP004, XP010). §8.1's `unmeasured` path and O3; the window can be widened backwards by a recorded decision before any label is seen.
- **`noSignal` holds agent PRs** with no trailer or marker. The difference is then a lower bound. The note says so.
- **Labeller bias**: the Owner builds Xping. Fixed protocol, L2, the bias check (§7.3), and blinding (§7.4).
- **Big PRs take long to label blind.** A blind PR with more than 30 changed test files is replaced by the next draw from its stratum, and the count replaced is reported (the rate is then for PRs up to that size).
- **Schedule.** About six weeks elapsed against the roadmap's three (§6.5). The gate result (§8.1) needs only the split B findings and can be reported before the blind PRs and the write-up.
- **Engine not ready.** The study needs Spec 027 phase 2 and the rules (027 §16). The roadmap builds XP010 (Spec 086) in M4, after the gate: it is measured by the same method, on the next window, before the first release that ships it. Until then it has no gate result, not a pass.
- **Discovery misses.** Agents seen only in commits are found by the repository sweep (§4.2) only in repositories some search already named; a repository whose only agent PRs are unmerged and commit-signed is missed. Reported as a limit.
- **Terms change.** GitHub's terms are re-read on the day discovery starts; a change that forbids this use stops the study before cloning.
- **Repositories vanish** after publication. The dataset keeps SHAs; a re-run reports what is gone.

## 16. Conflicts found while writing this spec

- **Specs 025, 029, 032 and the breakdown's XP005 entry** said Spec 065 tunes `SlowRunnerFactor`, `FlakyRateFloor`, Spec 025's thresholds and XP005's 30-run bar. Batch has no history, so the study can't. Each now says they are revisited with history from the first teams.
- **Work breakdown, Spec 065 entry**: dependencies gain 013, 017, 050, 085 and 086; it now links here, names the note's path and the study repo, and states the gate bar.
- **Roadmap gate exit** said rules below the bar "ship disabled", but Spec 004's catalog test forbids an `off` default. It now says they default to `info` (§8.1).
- **Spec 086's open point** (raised in its PR #106: non-.NET configs earlier for the study): answered no (§4.1). The spec text already defers them to 072–074; no change there.
- **Roadmap order**: this spec depends on 050 (catalog, M2) and 086 (XP010, M4), both after the gate (weeks 5–7). The catalog is used as data (§4.2), not as built code, and XP010 is measured later (§15). No roadmap change.

## 17. Open points

- **O1. Kill criterion 1's threshold.** Recommended: met when the agent group's unexplained weakening rate has a 95 % lower bound ≥ 3 % (one test-touching agent PR in about 30). The alternative is "any rate above zero", which almost any data meets.
- **O2. Second labeller.** Recommended: a paid .NET contractor for about 85–110 hours. Without one, L1 labels alone, the bias check (§7.3) can't run, and the note says so.
- **O3. Rare rules.** Recommended (§8.1): fewer than 20 sampled findings → `unmeasured`; it keeps its spec's default only when none is wrong, else `info`; with no finding at all, `info`. The alternative is `info` for every `unmeasured` rule, which for XP002 hides pre-spec §4's first example behind a non-gating level.
- **O4. Study repo owner.** Recommended: the `xping-dev` organization, private until §11.3. The alternative is a personal account, keeping the dataset apart from the product's name.
- **O5. Name agents in the write-up?** Recommended: yes, per agent where it has at least 50 blind PRs, with intervals and without ranking language. The alternative pools all agents.
- **O6. Venue and review of the write-up.** Recommended: xping.io, open access, after the Owner reads it; an optional preprint later.

## 18. Implementation phases

The study itself (§3–§10) runs in the study repo, done by the Owner, and needs no branch here. Work in this repository is built on `feat/spec-065-public-pr-dataset-study`, with one branch for the phase (`phase/spec-065-public-pr-dataset-study/1-note`) and a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Note | `1-note` | §11.1's note at `docs/research/dataset-study.md`; §11.2's flagged rows, libraries and patterns as `backlog.yml` entries | §12 holds in full | — (after the Owner finishes §4–§10 in the study repo) |
