---
spec: "082"
status: on-hold
depends_on: ["001", "008", "022", "023", "032", "038", "043", "047", "080"]
---

# Spec 082: Attempt Store for CI Re-runs

> **On hold (2026-12-03): needs work outside spec-runner.** Phase 2 needs a sandbox run on a real provider with its verification checks. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-082-attempt-store-for-ci-re-runs) (Q3, options B/C). This file says exactly what to build.
> Contract: the GitHub artifact naming and fan-in download `init` writes (§4), and the rule that decides whether a session of another run attempt is read (§5). Code: `AttemptAdmission` in `Xping.Evidence/Sessions`, applied by `ResultReader.ImportAsync`; `init`'s GitHub template.
> Two new diagnostics: XPD084 `AttemptSessionsDropped` (warning) and XPD085 `NoEarlierAttemptRead` (info). No new exit code, config key, option, package or schema change. **Xping downloads nothing and calls no API for this spec:** GitHub's own artifact actions move the files (§3), so Spec 055 O1 doesn't apply. GitHub only; GitLab and Azure DevOps are open point O1.

## 1. Summary

"Re-run failed jobs" in the CI UI runs the test job again in a new run attempt on a fresh machine. `xping capture` (Spec 080) can't see the earlier attempt, so XP005 (Spec 032) loses its evidence: a test that failed in attempt 1 and fails again in attempt 2 "the same way" is a real failure, not one to re-run again. This spec gets every earlier attempt's sessions of the same run and commit to the `check` job of the latest attempt, so Spec 023 assembles them as earlier run attempts and XP005 reads them as its `ciRerun` source.

The "store" is the CI run itself. On GitHub, every attempt's test job already uploads its capture folder as an artifact (Spec 043 §7.1). Today it uses one name with `overwrite: true`, so a re-run replaces attempt 1's artifact (Spec 055 §15). Here each attempt uploads under its own name, and the fan-in jobs download all of them with GitHub's action. Xping then reads a local folder, as it does today, and admits a session of another run attempt only when its own `run` block proves it is an earlier attempt of this run and this commit (§5).

Rules of thumb: **the CI moves the files, Xping reads a folder.** No download, no API call, no redirect (AGENTS.md). **Content decides, never a name.** An artifact name is only unique; a session is placed by its own `run` block, checked against the context. **Earlier attempts add evidence, never results.** `record` writes only its own attempt (Spec 023 §6.2), and XP005 only annotates (Q20).

## 2. Conventions

As Spec 038 §2 and Spec 047 §2. Also:

| Term | Meaning |
|---|---|
| Run attempt | GitHub's `GITHUB_RUN_ATTEMPT`: 1 for the first run, +1 for every re-run of any job of the run. The context's `RunAttempt` (Spec 008 §3.1). |
| This attempt | The context's run attempt. |
| Earlier attempt | A session whose own `run` has this run's provider and run id, a lower `runAttempt`, and no other repository or commit than the context's (§5.1). |
| The fan-in jobs | `check` and `record` in `init`'s layout: they download the test job's artifacts and read them with `--results` (Spec 043 §7.1). |

## 3. Where earlier attempts live

Three places could hold them. Only one works without breaking a hard rule.

| Place | Verdict |
|---|---|
| **The run's own artifacts, moved by GitHub's actions** | Chosen. Artifacts belong to the run, not the attempt: an attempt's artifacts stay listed in later attempts *(expected; check 1)*, which is why a fixed name fails with 409 on a re-run (Spec 051 §7.1). `actions/download-artifact` reads them with the job's runtime token, the same kind of step as `actions/checkout` (Spec 051 §7.3). Xping reads a local folder. |
| Xping downloads the artifacts through the API | Every artifact download is a `302` to Azure Blob Storage, which AGENTS.md allows only in backfill's download code (Spec 055 O1, decided 2026-12-03). It also needs `actions: read` on a PR job and the API client the breakdown named. No gain over the action. |
| The history ref | History is default-branch only (Q7): PR jobs have no writer credential, and PR runs must never reach history. Re-runs matter most on PRs. |

So the breakdown's "after `capture` or `check`, save the attempt's sessions" is the test job's existing upload step, and "load the earlier attempts" is the fan-in's existing download step with a pattern. Nothing new runs in the test job.

## 4. GitHub workflow

### 4.1 Upload: one artifact per job, leg and attempt

The test job's upload step (Spec 043 §7.2, §7.7) becomes:

```yaml
      - name: Upload Xping sessions
        if: ${{ !cancelled() }}
        uses: actions/upload-artifact@<sha> # <version>
        with:
          name: xping-results-${{ github.job }}-${{ strategy.job-index }}-${{ github.run_attempt }}
          path: .xping/capture/
          include-hidden-files: true
```

- **One name for every test job**, matrix or not. `strategy.job-index` is `0` in a job without a matrix *(expected; check 2)*, so `init`'s single test job and a team's matrix use one rule. Job id, leg index and attempt are unique in a run of one workflow file. Not across reusable workflows: two calls of one called workflow share its `github.job`. `docs/reference/ci.md` says to add a caller input to the name there (`xping-results-${{ inputs.suite }}-${{ github.job }}-…`); `init` writes no reusable workflows.
- **No `overwrite`.** Names are unique per attempt now, so nothing is ever replaced. A collision means two legs or attempts would lose each other's evidence; GitHub's 409 says so loudly, which is what a broken naming rule should do.
- The prefix stays `xping-results-`: Spec 055 §5.1 reads `xping-results-*` as session-only artifacts and binds each to its attempt by time, so backfill now gets every attempt instead of the last (Spec 055 O2 settled).

### 4.2 Download: every attempt

`check` and `record` download all of them:

```yaml
      - uses: actions/download-artifact@<sha> # <version>
        with:
          pattern: xping-results-*
          merge-multiple: true
          path: ${{ runner.temp }}/xping-sessions
```

- **`pattern`**, not `name`: one name can only fetch one attempt. The pattern also leaves out Spec 055's `xping-results.<job>` JUnit and TRX artifacts (a `.`, not a `-`) and Spec 051's `xping-check-result`, as Spec 043 §7.7 requires.
- **`merge-multiple: true`** puts every artifact's groups side by side at the folder root, as today's single download does, so `--results "$RUNNER_TEMP/xping-sessions"` is unchanged. Group folder names are unique (start time and capture id, Spec 080 §5.1), so attempts never collide. A self-hosted runner that kept attempt 1's group in its workspace uploads it again in attempt 2 (Spec 080 §4.8 keeps this run's groups); both copies are the same bytes, and the same session ids are read once (Spec 023 §5.1).
- `--results` naming a folder is a walk: each group is read whole, without Spec 080 §6.2's selection (Spec 080 §6.3). So the "newest attempt per project" rule (Spec 022 §7.1 rule 4) doesn't drop earlier attempts here; §5 decides instead.

### 4.3 What each re-run gives

| What the user re-runs | Artifacts the fan-in reads | Result |
|---|---|---|
| Nothing (attempt 1) | `…-1` | As today. |
| "Re-run failed jobs" after the test job failed | `…-1`, `…-2` (the test job and its dependents run again, *expected; check 3*) | XP005 sees attempt 1 as `ciRerun` of each test still failing in attempt 2 (Spec 032 §5). `record` writes attempt 2's run file only (Spec 023 §6.2). |
| "Re-run failed jobs" after only `check` or `record` failed | `…-1` | (Run-less sessions are dropped, §5.1 `noAttempt`.) Every session is attempt 1, so it is each test's newest attempt (Spec 032's R): the same verdicts as attempt 1's `check`. No XPD085: an earlier attempt was read. A re-run `record` writes nothing (XPD058): it keeps only its own attempt (Spec 023 §6.2), which ran no tests. Re-run the test job with it ("Re-run all jobs") to record the run; unchanged by this spec (Spec 040 §7.3, Spec 023 §12). |
| A matrix where one leg failed | Every leg's `…-1`, the re-run leg's `…-2` | Legs not re-run keep their attempt-1 sessions; the re-run leg's tests get `ciRerun` evidence. Legs must pass `--env` (Spec 043 §7.7) so they don't share a key. |
| "Re-run all jobs" | Every `…-1` and `…-2` | As the second row, for every job. |

GitHub re-runs use the original event's `GITHUB_SHA` and workflow file, so every attempt tests the same commit with the same steps.

## 5. Admitting another attempt's sessions (`AttemptAdmission`)

A session file names its own run attempt. Spec 008 §9 keeps it when the file's `provider` and `runId` equal the context's, and Spec 023 orders and XP005 sources attempts by it. So a session claiming another attempt of this run is evidence about this run, and must prove it.

### 5.1 The rule

Applied in CI only (the import context has a `Run` with a `RunAttempt`), to every session read from a session file (store, capture group, named file, walk), on the file's own `run` **before stamping** and **before selection**: Spec 022 §7.1 and Spec 080 §6.2 select among admitted sessions only, so a dropped session never supersedes an admitted one under their rule 4. The first row that matches wins:

| The file's `run` | Result |
|---|---|
| No `run`, or no `provider`, `runId` or `runAttempt`, and the context's `RunAttempt` is 1 | This attempt, stamped as today. |
| The same, and the context's `RunAttempt` is above 1 | Dropped, reason `noAttempt`. |
| `provider` and `runId` present, and one differs from the context's | Not this run: stamped as today (Spec 008 §9, below). |
| `repository` present on both sides and different | Dropped, reason `otherRepository`. |
| `commitSha` present on both sides and different | Dropped, reason `otherCommit`. |
| `runAttempt` equal to the context's | This attempt, as today. |
| `runAttempt` lower | **Earlier attempt:** kept with its own `runAttempt`. |
| `runAttempt` higher | Dropped, reason `laterAttempt`, for named files and walks only. In a store or capture folder, Spec 022 §7.1 rule 3 and Spec 080 §6.2 leave it out with XPD034, as before. |

- **`noAttempt`.** A session that names no attempt (a containerized step without the CI variables writes a run-less capture group or SDK session, Spec 008 §15) can't be placed once a run has two attempts: stamping it with this attempt would put attempt 1's executions next to attempt 2's in one slot (Spec 023 §5.5) and let `record` write them twice. This holds even when only `check` was re-run: nothing says those sessions aren't attempt 1's next to an attempt 2's. In attempt 1 nothing changes. The warning says to pass the CI variables into the container.
- **Other runs.** A named file or walk holding another run's sessions is the user's input, read as Spec 022 §8 reads named files: stamped with this run, as before this spec. It is not an attempt, and this spec doesn't police it. Only sessions that claim *this* run are checked, and then for every attempt, this one included.
- A commit or repository absent on either side doesn't drop: the SDK writes only `provider`, `runId` and `runAttempt` in `run` (Spec 061 §4), and a context without a commit (Spec 008 §3.1) can't compare. Run id and attempt already place the session in this run; the commit and repository checks catch a folder mixed from elsewhere when both sides name one. `capture`'s and the importers' sessions are stamped, so they always carry both.
- Commits compare as lowercase hex; repositories as `owner/name`, case-insensitive (GitHub's names are). Provider and run id compare ordinally.
- The job is not compared. Spec 023 pairs attempts within one environment, whose key holds the runner class and job identity (`job.name`, `job.matrixLeg`, Spec 024); GitHub's job ids change per attempt and appear in no session.
- Stamping then runs as Spec 008 §9 says. Run attempts, commits and repositories of JUnit and TRX files always come from the context, so the rule never touches them.

On GitHub, with the CI variables in the test step, no drop can happen in `init`'s layout: an attempt can't download a later one's artifact, and every attempt of a run has one commit and repository. Other drops mean files from somewhere else (a hand-edited or hand-assembled results folder) and are a warning.

### 5.2 Dropped sessions (XPD084)

One XPD084 per command when any session was dropped: the counts per reason and the first three file paths, ordinal. The rest is read. It never changes the exit code: a broken earlier attempt must not fail this one's check.

### 5.3 No earlier attempt read (XPD085)

In `check` only, one XPD085 (info) when the context's `RunAttempt` is above 1 and some environment has sessions of this attempt read from session files (`EvidenceFormat.XpingSession`, Spec 023 §3) but no session of an earlier attempt. Per environment, so a matrix leg that lost its attempt-1 artifact is found even when other legs bring theirs. It names those environment keys. JUnit and TRX files don't count: they always take the context's attempt (§5.1), so per-attempt names would only make two attempts collide (Spec 023 §5.5), and the hint would be wrong for them. It says that XP005 has no CI re-run evidence there, gives the likely causes in order, and shows §4.1's name for the last one. Causes: attempt 1 failed or was cancelled before `capture` wrote a group (a restore or build failure, a lost runner): nothing to fix; attempt 1's artifact is past its retention; a hand-written workflow with a fixed artifact name and `overwrite: true`. Not shown on GitLab and Azure DevOps, which have no run attempt (Spec 008 §3.1).

## 6. What reads earlier attempts

Nothing new beyond §5. Each consumer already handles them:

| Consumer | Behaviour |
|---|---|
| Spec 023 assembly | Orders attempts by run attempt first and numbers them per run attempt (§5.6); a collision never reaches across run attempts (§5.5). |
| XP005 (Spec 032) | R is each test's newest run attempt. Attempts of other run attempts are the `ciRerun` source, second in strength after `capture`; `rerunAttempts.runAttempts` lists them. A test that failed in attempt 1 and passed in R gets no finding (Spec 032 §4.1). |
| `record` (Spec 040) | Writes only its own attempt (Spec 023 §6.2, Spec 006 §5.2 step 1). Earlier attempts' runs belong to the run file their own `record` wrote. |
| Other rules | Read the assembled run as today. |
| The check result | No new field. `inputs.results[]` lists every group's session files, all attempts (Spec 080 §6.4). |

## 7. Trust

Earlier attempts' artifacts come from the same workflow file at the same commit as this attempt's (§4.3), uploaded by the same test job, so they are exactly as trusted as this attempt's own artifact, which the fan-in already reads under the importers' rules: schema validation, XPD002 for an unreadable named file, XPD033 for one in a group (Spec 080 §6.4). No new size limit: an attempt adds one more artifact of the size the test job already uploads.

A PR's author controls the test job in every attempt, so they can forge an "attempt 1 passed" session. The most it does is change an XP005 verdict, which is info and never changes the exit code (Q20); history never reads PR runs (Q7). §5 makes such a forgery name this run, this commit and a lower attempt, so it can't come from another run or commit by accident. Nothing here is a security boundary (Spec 022 §15).

## 8. GitLab and Azure DevOps (not in this spec)

Both lack two things GitHub has. Open point O1.

- **A run attempt in the session.** Only GitHub has one (Spec 008 §3.1). Azure DevOps has `System.JobAttempt` per job; GitLab has none (a retry is a new job id). Without it, Spec 023 reads two attempts of one test as two runs in one slot and marks them indistinct unless it can prove a re-run (Spec 023 §5.5), which is worse than not reading the earlier attempt. Adding one means a new `run` field or new meaning for `runAttempt` in Specs 001, 008, 022 and 023.
- **A CI-native way to the earlier attempt's files.** Azure DevOps has one: `PublishPipelineArtifact` names per job attempt (artifact names can't be reused in a run, Spec 048 §3.2), and `DownloadPipelineArtifact` without a name fetches all of a run's. GitLab has none: `needs:` hands a job only the latest attempt's artifacts, so an earlier attempt is reachable only through the API, whose download redirects to a CDN on gitlab.com, allowed only for backfill (Spec 054 O1), or a per-pipeline cache, which isn't kept on runners without a shared cache.

Until then both read the latest attempt only, as today: GitLab's retried job hands its own artifacts to the fan-in; on Azure DevOps a retried test job fails its publish step on the reused artifact name (Spec 043 §17).

## 9. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| **XPD084** | `AttemptSessionsDropped` | warning | A session file claimed another attempt of this run that isn't an earlier attempt of this commit, or named no attempt in a re-run (§5.1). Counts per reason (`otherCommit`, `otherRepository`, `laterAttempt`, `noAttempt`), the first three paths. Also a session of this attempt naming another commit or repository. |
| **XPD085** | `NoEarlierAttemptRead` | info | `check` in run attempt 2 or later read no earlier attempt for some environment (§5.3). Names the attempt and environments, the likely causes, and §4.1's artifact name. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them.

## 10. Fixtures

| Path | Content |
|---|---|
| `samples/attempts/github-rerun/` | Phase 1, hand-built: the fan-in folder of a "Re-run failed jobs" run, as `merge-multiple` leaves it. Capture groups of attempts 1 and 2 of one job (`run.runAttempt` 1 and 2, one commit), first runs only (`--max-tests 0`), so `capture`'s stronger source doesn't decide: test `A` fails in both the same way, test `B` fails in attempt 1 only, test `C` passes in both. Plus `context.json`: the attempt-2 `check` job's context. |
| `samples/attempts/mismatch/` | Hand-built: `github-rerun`'s attempt-2 group, with its attempt-1 group replaced by three copies: one on another commit, one on another repository, one claiming attempt 3. Plus a copy with `commitSha` and `repository` removed, as the SDK writes it (admitted), a run-less copy (`noAttempt`), and a copy of another run id (stamped as this attempt, as before this spec). |
| `samples/attempts/github-recorded/` | Phase 2: the same scenario recorded from a sandbox repository's real run, attempt 1 and "Re-run failed jobs", `capture` with `--max-tests 0`, with each job's `GITHUB_RUN_ATTEMPT`, `GITHUB_SHA` and `strategy.job-index` saved beside it (as Spec 055 §9 records jobs). Replaces nothing; both stay. |

## 11. Tests

`Xping.Evidence.Tests/Sessions`:

- `AnEarlierAttemptOfThisCommitKeepsItsAttempt` / `AnEarlierAttemptOfAnotherCommitIsDropped` / `AnSdkSessionWithoutACommitIsAdmitted` / `AContextWithoutACommitAdmitsEarlierAttempts` / `AnotherRepositoryIsDropped` / `ALaterAttemptIsDropped`
- `ThisAttemptOnAnotherCommitIsDropped` / `AnotherRunIsStampedAsBefore` / `AFileWithoutAnAttemptIsStampedAsBefore` / `TheRuleReadsTheFilesRunBeforeStamping` / `JUnitAndTrxAreNeverDropped`
- `NothingIsDroppedWithoutAContextAttempt` (local; GitLab and Azure DevOps contexts) / `ARunlessSessionIsDroppedOnlyInAReRun` / `AdmissionComesBeforeRuleFour` (a later attempt of another commit doesn't supersede an admitted earlier one)
- `DropsGiveOneXPD084WithCountsAndThreePaths` / `AWalkKeepsEveryEarlierAttemptOfAGroup` (rule 4 isn't applied to a walk, §4.2)

`Xping.Cli.Tests/Check`:

- `AReRunWithoutEarlierAttemptsIsXPD085` / `AMatrixLegWithoutItsFirstAttemptIsXPD085` / `TheFirstAttemptNeverGivesXPD085` / `JUnitAndTrxAloneNeverGiveXPD085` / `ACheckOnlyReRunReadsAttemptOneWithoutXPD085` / `NoAttemptNoXPD085` (GitLab context)

`Xping.Cli.Tests/Init` (Spec 043 §14.2; replaces `TheGitHubArtifactFollowsTheBackfillConvention`):

- `TheGitHubArtifactIsNamedPerJobLegAndAttempt` (§4.1's name, no `overwrite`) / `FanInJobsDownloadEveryAttempt` (`pattern: xping-results-*`, `merge-multiple: true`, no `name:`, in `check` and `record`)

`Xping.Cli.IntegrationTests/Attempts` (no network; `context.json` through `FakeProviderAdapter`, Spec 008 §13):

- `ASecondAttemptSeesTheFirstAttemptsFailure` (breakdown acceptance): `check` over `github-rerun` at attempt 2: XP005 for `A` is `investigate`, source `ciRerun`, `runAttempts [1]`, "the same way"; `B` gets no finding (it passed in R); no XPD085.
- `AttemptsFromAnotherCommitAreIgnored` (breakdown acceptance): `check` over `mismatch`: XPD084 with one count per reason; `A`'s `ciRerun` evidence comes from the copy without a commit only.
- `RecordWritesOnlyItsOwnAttempt`: `record --fan-in` over `github-rerun` at attempt 2, into a temporary bare repository as the history remote: the run file holds attempt 2's executions only.
- `TheRecordedReRunMatchesTheHandBuiltOne` (phase 2): the same assertions over `github-recorded`.

## 12. Code changes

| Where | Change |
|---|---|
| `Xping.Evidence/Sessions/AttemptAdmission.cs` (new) | `Admit(RunContext? file, RunContext? context) → AttemptAdmissionResult` (`ThisRun`, `EarlierAttempt`, or `Dropped` with a reason). Pure. |
| `Xping.Evidence/Results/ResultReader.cs` | `ImportAsync` admits each session file's sessions before stamping (§5.1) and collects drops into one XPD084. `ResultRead` is unchanged: `check` finds earlier attempts in its `Inputs` (§5.3). |
| `Xping.Evidence/ImportDiagnostics` | `AttemptSessionsDropped` (XPD084) wording. |
| `Xping.Cli/Check` | XPD085 after import (§5.3). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD084, XPD085. |
| `Xping.Cli/Init/Templates/github/xping.yml` | §4.1's upload name without `overwrite`; §4.2's download in `check` and `record`. |
| `docs/reference/ci.md` | The naming rule for hand-written workflows (§4.1, reusable workflows included), the download (§4.2), the CI variables in containers (§5.1), that GitLab and Azure DevOps read the latest attempt only, and that retrying the Azure DevOps test job is unsupported until O1 (§8). |
| `samples/attempts/`, `samples/README.md` | §10. |

No new dependency. No API client, no `ICiProviderAdapter` member (Spec 008 §8 reserved one; not needed).

### Out of scope

- GitLab and Azure DevOps (§8, O1).
- Re-runs in history: history stays default-branch only, one run file per attempt (Spec 006).
- Fork-safe commenting (Spec 051): its `xping-check-result` artifact is separate and keeps `overwrite: true`, since only the latest result is relayed.
- A finding for a test that failed in an earlier attempt and passed in R (Spec 032 §4.1: the step saw it pass).

## 13. Verification checks *(expected)*

Phase 2 runs each on the sandbox run of §10 and records the answer in `samples/attempts/README.md`. A failed check changes this spec in the same PR.

| # | Expected | If not |
|---|---|---|
| 1 | In attempt 2, `download-artifact` with `pattern` lists and downloads the artifacts attempt 1 uploaded, of the re-run job and of jobs not re-run. | No CI-native store on GitHub: the design falls back to Xping downloading by API, which needs AGENTS.md's backfill-only redirect exception (Spec 055 O1) extended to this spec by a new decision. |
| 2 | `strategy.job-index` is `0` in a job without `strategy`. | The name drops it for `init`'s single job (`xping-results-<job>-<attempt>`) and keeps it in the matrix rule. |
| 3 | "Re-run failed jobs" re-runs the failed test job's dependents (`check`, `record`) even when they succeeded. | `init`'s docs tell users to re-run `check` too; nothing in Xping changes. |
| 4 | `GITHUB_SHA` and the session's `run.commitSha` are equal in every attempt of one run. | The commit rule is removed from §5.1: provider, run id and attempt place a session, and the repository rule stays. |

## 14. Decisions

| Question | Decision |
|---|---|
| Where earlier attempts are kept (breakdown: "GitHub via workflow artifacts, `actions: read`") | The run's own artifacts, downloaded by GitHub's action (§3). No Xping download, so no `actions: read` for this and no redirect question. |
| Share the artifact with Spec 051 (breakdown) | No. 051's holds one check result for a trusted relay; this one is the test job's sessions, which the fan-in already downloads. Different producers, readers and lifetimes. |
| "Files are picked by the artifact's key; a file whose `run` disagrees with its key is dropped" (breakdown) | No key is trusted: names are only unique (§4.1). Each session's own `run` is checked against the context (§5.1); that covers what the key check meant. |
| "Size limits, schema validation" (breakdown) | The importers' existing rules (§7). The artifact has the author and trust of the one the fan-in already reads. |
| Attempt matching on job identity (breakdown) | By environment key, as Spec 023 pairs attempts (§5.1). Job ids aren't in sessions. |
| `overwrite: true` (Spec 043, Spec 055 O2) | Dropped: per-attempt names never collide, and a collision should fail loudly (§4.1). |
| Spec 022 §7.1 rule 4 for downloaded folders | Not applied: a walk reads groups whole (Spec 080 §6.3), and §5 decides. Rule 4 stays for stores and capture folders. |
| Run-less sessions in a re-run | Dropped (§5.1 `noAttempt`), also when only `check` re-ran. Keeping them where no session carries an attempt would read two attempts' run-less sessions as one slot (collisions, double records); one rule with a warning and a fix is better than a partial guess. |
| Build GitHub first; split per provider (breakdown) | GitHub only here. GitLab and Azure DevOps need a session attempt first (§8, O1). |
| Complexity (breakdown: L) | S: no provider IO. One pure rule, two diagnostics, a template change. |

## 15. Risks and open points

- **O1. GitLab and Azure DevOps.** Recommended: a later spec for Azure DevOps, scheduled with M5's ADO parity, that adds a job attempt to the session's `run` (Specs 001, 008, 022, 023), names the artifact per job attempt (also fixing the retried publish step, Spec 043 §17) and downloads every attempt, as here. GitLab stays latest-attempt only until it offers a CI-native way to an earlier job's artifacts, or the user extends Spec 054 O1's backfill-only redirect exception (decided 2026-12-03) to this spec. User decision: whether to schedule the Azure DevOps spec now.
- **Retention.** An attempt-1 artifact past the repository's artifact retention is gone; GitHub allows re-runs for 30 days, and retention can be set as low as 1 day. XPD085 says so.
- **Artifact storage.** Every re-run attempt keeps its own artifact instead of replacing the last. Session artifacts are small (compressed JSON); accepted.
- **More input for `check`.** Each attempt adds one artifact's sessions to import and assemble, inside Q24's import stage. GitHub allows up to 50 attempts; only re-run jobs add any.
- **JUnit or TRX across attempts.** A hand-written workflow that downloads earlier attempts' JUnit or TRX gets them stamped with this attempt (§5.1), so two attempts collide in one slot (Spec 023 §5.5). `docs/reference/ci.md` says: only `capture`'s groups or SDK sessions cross attempts.
- **Re-running only a failed `record`** records nothing (§4.3); the run reaches history only when the test job runs again. Pre-existing (Spec 023 §12, Spec 040 §7.3), not changed here.
- **Containerized test steps without the CI variables** lose their sessions in a re-run (`noAttempt`, §5.1), where they were read before. Passing the variables in fixes it (Spec 008 §15); reading them would double them in history. In attempt 1 a self-hosted workspace can still upload yesterday's run-less groups (Spec 080 §4.8 keeps up to 10), which the walk reads as this run's: pre-existing, and the same fix applies.
- **Azure DevOps test-job retries fail** at the publish step today (Spec 043 §17); `docs/reference/ci.md` says retrying the test job there is unsupported until O1.
- **A matrix without `--env`** shares one key across legs, so a leg not re-run and the re-run leg look like one test's attempts. Spec 043 §7.7 requires `--env`; Spec 023 §5.5 marks the unprovable cases indistinct.
- **Verification checks 1–4** (§13) are documented behaviour, not yet observed. Check 1 is the one the design rests on.

## 16. Conflicts found while writing this spec

- **Spec 043 §7.2, §7.7, §14.2, §15** named the GitHub artifact `xping-results` (`xping-results-<job>-<index>` in a matrix) with `overwrite: true` and downloaded it by name, so a re-run replaced attempt 1's sessions. Now §4's names and download. Spec 043 updated, and its §17 gains the Azure DevOps retry risk (§8).
- **Spec 055 §5.1, §5.3, §7.2, §9, §10, §13, §14, §15 O2** described `init`'s artifact as `xping-results` with `overwrite: true` and left O2 to this spec. Settled by per-attempt names (§4.1): backfill reads every attempt. Spec 055 updated.
- **Spec 008 §3.1, §8** reserved an `ICiProviderAdapter` member for the attempt store and named it a user of `PullRequest.HeadSha`. Neither is needed. **Spec 008 §9 and Spec 022 §5** kept a file's own `runAttempt` for any session of this run; now only when §5 admits it. Specs 008 and 022 updated.
- **Specs 022 §7.1, §8 and 080 §6.2, §6.3** read named files and groups "without selection", and read run-less sessions by time in CI; §5 now applies to them too (`noAttempt` in a re-run). Updated.
- **Specs 047 §7, §12, §16, 048 §13, 049 §13, 051 §7.3, §10, §14, 052 §7.3, §15** expected this spec to download artifacts through the API and to share `BackfillArchive`. It does neither. Updated.
- **Breakdown** dependencies listed 001, 008, 047–049, 080. Now 001, 008, 022, 023, 032, 043, 047, 080; complexity S. Updated.

## 17. Implementation phases

Built on `feat/spec-082-attempt-store` off `main`, one branch per phase (`phase/spec-082-attempt-store/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §11 | Depends on |
|---|---|---|---|---|
| 1. Admission | `1-admission` | §5, §9; `AttemptAdmission`, `ResultReader`, XPD084, XPD085 in `check`; the hand-built fixtures. | `Xping.Evidence.Tests/Sessions`, `Xping.Cli.Tests/Check`, the integration tests over hand-built fixtures | — (Spec 008 §9 stamping, Spec 022 phase 2, Spec 080 phase 1, Specs 032, 038) |
| 2. GitHub layout | `2-github` | §4 in `init`'s template and `docs/reference/ci.md`; the sandbox run, verification checks 1–4 (§13), `github-recorded`. | `Xping.Cli.Tests/Init` rows, `TheRecordedReRunMatchesTheHandBuiltOne` | 1 (Spec 043 phase 4, stage 3: its session artifact per job and leg with `overwrite: true`, which this phase replaces) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and the breakdown's acceptance criteria pass (§11).
