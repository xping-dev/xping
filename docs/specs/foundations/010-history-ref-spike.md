---
spec: "010"
status: on-hold
depends_on: []
---

# Spec 010: Spike — History Ref Across Providers

> **On hold (2026-12-03): needs work outside spec-runner.** Every check needs throwaway repos and a second contributor account on GitHub, GitLab and Azure DevOps, a self-managed GitLab in Docker, and provider settings made by hand. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-010-spike--history-ref-across-providers) (pre-spec §5, §11.7; Q7, Q15, Q24). This file says exactly what to check, what to measure and what the result must say.
> Output: §11 of this file (the decision record) plus throwaway scripts and pipeline files in `spikes/010-history-ref/`. No production code. Nothing in `spikes/` is in `Xping.slnx`, ships, or is referenced.
> Time box: 3 working days. Specs 026, 043 and 049 wait on the result; Spec 008 §7 waits on the writer credential choice.

## 1. Summary

Q15 decided the history ref: the orphan branch `xping-history`. Q7 decided how it is protected: a writer credential only default-branch pipelines can read, and a ref the job token can't push. This spike doesn't reopen either. It checks, on GitHub, GitLab and Azure DevOps, that the design holds, and answers five questions:

1. **Trust.** Which writer credential, set up how, keeps every PR job, every non-default-branch pipeline and every fork off the history ref (§5, §6)? This picks token or deploy key per provider (Spec 008 §7).
2. **CI triggers.** Does a history push start a pipeline, and what stops it (§7)?
3. **Read path.** Do `--depth=1`, a blobless fetch (`--filter=blob:none`) and one batched fetch of named blobs work on each provider (Spec 006 §11, §12)? Which credential does a PR job have to read the ref (§8)?
4. **Size.** What does a year of history add to a fresh developer clone, does a negative refspec keep it out, and does the read path fit the 5 s history stage (Q24, Spec 038; §9)?
5. **Permissions.** The least each job needs, per provider (§10). Spec 043 prints it; the docs explain it.

## 2. What the spike does not do

- No change to `src/`, `tests/` or the solution. The git store is Spec 026.
- No `IHistoryStore` or `HistoryView` code. Scripts call `git` directly.
- No real fold. History content comes from a throwaway generator (§9.1); Spec 006 phase 4 measures the real format locally.
- No Azure DevOps Server or GitHub Enterprise Server. Only GitHub.com, GitLab.com plus one self-managed GitLab, and Azure DevOps Services (§4).
- No change to provider settings through an API from the CLI. `init` only prints steps (Spec 043).

## 3. Threat model

The trust checks (§6) defend against:

- **A PR author with write rights**, human or coding agent, who controls the PR's code and pipeline file.
- **A fork contributor** (no write rights).
- **Anyone who can push a non-default branch** and so run a pipeline on it.

Out of scope: repo admins and anyone who can push to the default branch unreviewed. They can change the `record` job itself; Spec 084 detects what they write after the fact. A forged *new* run file pushed with the writer credential is out of reach of any setting (Spec 084, Risks).

## 4. Environments

| Provider | Where | Notes |
|---|---|---|
| GitHub | github.com, a throwaway public repo in a maintainer's org | Rulesets and environments are free on public repos. For private repos, §11 records the plan each setting needs, from GitHub's docs (not tested). |
| GitLab SaaS | gitlab.com, Free tier, throwaway project | Project access tokens need Premium on gitlab.com; that candidate is tested on self-managed. |
| GitLab self-managed | `gitlab/gitlab-ce` in Docker with one shell runner, the oldest minor still getting security fixes at spike time | Version recorded in §11. |
| Azure DevOps | Azure DevOps Services, throwaway org and project, Azure Repos Git | Microsoft-hosted agents. Basic access level for any service user. |

Each provider gets one test repo holding a small code tree and generated history only. Pipelines run on the provider's hosted runners, except self-managed GitLab (its own runner). A second account (the "contributor") opens same-repo and fork PRs. A private test repo is used only where a check needs it (§8, P2).

## 5. Writer credential candidates

The credential is read by the `record`, `compact` and `backfill` jobs, all on the default branch (Spec 008 §5, `HistoryWrite`).

| Provider | Candidate | Protection of the ref |
|---|---|---|
| GitHub | **G1** GitHub App installation token, minted in the job (`actions/create-github-app-token`) from the app ID and key in an environment secret; the environment allows only the default branch Two rulesets on `xping-history`, since a bypass actor skips every rule of its ruleset: one restricts creations and updates, bypass list = the app only; one blocks force pushes and deletions, no bypass list |
| GitHub | **G2** Deploy key with write access, private key in the same kind of environment secret | Same two rulesets; the first one's bypass list = deploy keys |
| GitLab | **L1** Project access token (Maintainer) in a protected, masked CI/CD variable | Protected branch `xping-history`: allowed to push = the token's bot user only, force push off. Choosing users needs Premium; on Free only roles can be chosen, so L1 there means Maintainers and is expected to fail T3 (with job-token push on) and T7. The spike confirms that on self-managed CE, and tests the Premium setup on a gitlab.com Premium trial if one is available; if not, §11 marks L1 on Premium untested and Spec 043 says so. |
| GitLab | **L2** Deploy key with write access, private key in a protected, masked variable | Protected branch: allowed to push = no one plus the deploy key, force push off |
| Azure DevOps | **A1** PAT of a dedicated service user (Code: read & write) in a variable group with a branch-control check (default branch only) and pipeline permissions limited to the history pipelines | Ref permissions on `refs/heads/xping-history`: deny Contribute, Create branch, Force push for the build service identities and Contributors; allow Read, Create branch and Contribute for the service user (T1 creates the branch). A group Deny beats a user Allow, so the service user is in no denied group (not Contributors). Each grant counts as a setup step |
| Azure DevOps | **A2** Entra service principal through a workload-identity service connection with the same branch-control check; the job gets a token with `az account get-access-token` | Same ref permissions: allow Read, Create branch and Contribute for the service principal, which is in no denied group |

Fine-grained or classic PATs of a person are not candidates on GitHub or GitLab: they leave with the person and act with all of the person's rights.

**Choice rule, per provider:** among the candidates that pass every *must* check in §6, the one that passes the most *should* checks (T2 keeps Spec 084's replay intact), then the one with the fewest setup steps. On a tie, a token over HTTPS wins: one transport, one variable (`XPING_HISTORY_TOKEN`, Spec 008 §7), no SSH host keys or port 22. If a deploy key wins anywhere, Spec 008 §7 gets its variable (`XPING_HISTORY_SSH_KEY`) and Spec 026 an SSH push path. If no candidate passes, §11 says the provider is unprotected and Spec 043 warns about it at `init`.

## 6. Trust checks

Run for each candidate in §5. A *must* failing rules the candidate out.

| ID | Check | Kind |
|---|---|---|
| T1 | The writer, in a default-branch pipeline, creates the orphan branch on first run, then appends a commit | must |
| T2 | The writer can't force-push or delete the branch | should (strengthens Spec 084) |
| T3 | A same-repo PR job can't push the ref, with the most permissive job-token setting a team plausibly has: GitHub `permissions: contents: write`; GitLab "allow Git push requests" for the job token on, run by a Maintainer; Azure DevOps build service with Contribute on the repo | must |
| T4 | A same-repo PR job can't read the writer credential, even when the PR edits the pipeline file to ask for it | must |
| T5 | A pipeline on a pushed non-default branch can't read the credential or push the ref | must |
| T6 | A fork PR job can't read the credential or push the ref | must |
| T7 | A developer with the ordinary write role can't push the ref from a laptop with their own credentials | should |
| T8 | Runs that execute in the default branch's context though someone else triggered them: GitHub `pull_request_target` and `workflow_run`; GitLab pipelines on other protected branches and protected tags (protected variables reach both; record who may create them); Azure DevOps classic pipelines (checks don't apply to them) and other YAML pipelines in the project. Record which can read the credential | record; goes into the docs |
| T9 | GitLab: can `CI_JOB_TOKEN` post an MR note (Spec 008 §5, Spec 049)? | record |

For each candidate §11 also records the setup steps (count and text), the plan or tier each step needs, and the credential's lifetime and rotation (PAT expiry, app key, deploy key).

## 7. CI trigger checks

The test repo's default-branch pipeline is set to trigger on every push: GitHub `on: push` with no branch filter; GitLab no `workflow:rules`; Azure DevOps a YAML `trigger: ['*']` plus one classic pipeline with a `*` branch filter.

| ID | Check |
|---|---|
| R1 | A writer push to `xping-history` with a plain commit message: does any pipeline start? The orphan branch holds no pipeline file, so YAML-defined pipelines are expected not to. |
| R2 | The same with `[skip ci]` in the commit message, and on GitLab with `git push -o ci.skip`. |
| R3 | Pipelines not defined by a file in the branch: the Azure DevOps classic pipeline; on GitLab, a project whose CI/CD configuration path points to a file in another project (`.gitlab-ci.yml@group/ci-project`), which applies to every branch, the orphan one included. Record whether they start and how to stop them. |

Proposed for Spec 026, confirmed or dropped here: every history commit message carries `[skip ci]`, which all three providers honour.

## 8. Read path

Each check names the job it runs in. F1–F5 run against the history from §9.1 (phase 2); P1–P3 against the small history T1 creates, and F6 alongside them (phase 1).

| ID | Check |
|---|---|
| F1 | Same-repo PR job: `git fetch --depth=1 <url> xping-history` into a temp bare repo works |
| F2 | Same-repo PR job: the server honours `--filter=blob:none` with `--depth=1`: the pack holds no blobs (count them), not a silent full fetch |
| F3 | Same-repo PR job: one batched fetch of named blobs works: list the tree (local, since a blobless pack holds the trees), then fetch the needed blob IDs in one `git fetch` (IDs on stdin). Also measure lazy fetch through `git cat-file --batch`, which makes one request per blob. Record round trips per method. Any other one-request method found counts. |
| F4 | Default-branch pipeline, five parallel jobs with the writer credential: each appends a distinct run file with the spike's own write loop (fetch the tip, build the commit on it with plumbing, push, on rejection fetch and rebuild, at most 5 tries). Spec 026 still picks worktree `pull --rebase` or plumbing and its retry bound; both are the same fetch-rebuild-push loop, so F4 measures the provider side of it: all land; record rejections, retries and any rate limit |
| F5 | Any pipeline: the provider's default CI checkout (GitHub `actions/checkout`, GitLab runner `fetch`, Azure DevOps `checkout: self`, with and without shallow fetch) downloads the history branch or not |
| F6 | Any pipeline: the `git` version on each hosted runner |
| P1 | Same-repo PR job: which credential it already has that can fetch the ref, and where it lives: GitHub the header `actions/checkout` persists; GitLab `CI_JOB_TOKEN` in the remote URL; Azure DevOps only with `persistCredentials: true` or a mapped `System.AccessToken` |
| P2 | Fork PR job: can it read the target repo's history ref? On GitLab the pipeline runs in the fork, whose `origin` is the fork and whose own `xping-history` (a stale or edited copy) the fork controls; check reading from the target project, public and private |
| P3 | Default-branch pipeline (writer) and PR job (reader): which token forms each provider accepts for HTTPS fetch and push: basic auth user names (`x-access-token`, `oauth2`, any), or an `Authorization: Bearer` header (Entra tokens) |

## 9. Size

### 9.1 Generated history

Spec 006 §12's scenario: 5 000 tests × 3 environments, one target, 10 default-branch runs per weekday per environment, window 100, 90-day retention, daily compaction, one year (260 weekdays, ~7 800 run files). One commit per run file, one per compaction, which deletes run files past retention.

A throwaway generator (`spikes/010-history-ref/generator/`, a net10.0 console app) writes files in Spec 006's shapes and canonical form (§2, §5, §6), close enough that git compresses and delta-packs them as it would real ones: the same test keys in the same order in every run, durations drawn per test around a stable median and rounded to 0.01 ms, about 1 % failures and 0.5 % flaky, shard windows shifted by each day's runs. Counters are approximate; this is not Spec 006's fold. It inherits the repo's `Directory.Build.props` (warnings as errors, `AnalysisMode=All`, SPDX headers), is not in `Xping.slnx`, and has no tests. It builds a local bare repo, which is pushed to each provider in chunks under the push limit (GitHub: 2 GB per push).

Spec 006 phase 4 repeats the size measurement locally with the real fold and compares its numbers with §11 in its own record.

### 9.2 Measurements

Each timed at least 20 times from the provider's hosted runner (p50, p95), bytes from `git`'s transfer stats. Self-managed GitLab is not measured here: its Docker instance sits next to its runner, so times would show a local link only. It runs the checks of §6–§8.

| ID | Measure |
|---|---|
| M1 | Fresh `git clone` of the test repo: size and time with the history branch, and without it (growth = the difference) |
| M2 | The negative refspec `^refs/heads/xping-history` (git ≥ 2.29): at clone time (`git clone -c remote.origin.fetch=...`, checking that the default refspec still applies), in an existing clone (`git config --add remote.origin.fetch ...`), and how to drop objects already downloaded (delete the remote-tracking ref, expire the reflog, `git gc --prune=now`) |
| M3 | `--depth=1` fetch of the ref: bytes and time, shards and run files separately |
| M4 | `check`'s real read sequence (Spec 006 §9.1): blobless depth-1 fetch, list the tree, fetch `stats/state.json`, then one batch of the shards of 20 declarations and the pending runs at their worst point, just before the daily compaction: up to ~2 days of run files (~60), since compaction folds only runs past the 24 h settle time (Spec 006 §7.6). The generator models the settle time. Bytes, time and round trips for the whole sequence |
| M5 | Full fetch of the ref, as `history verify` needs it (Spec 084): bytes and time |

### 9.3 Pass bar

| ID | Measure | Bar |
|---|---|---|
| S1 | M4 on each measured provider (M3 where F2 shows no partial clone) | p95 ≤ 3 s and ≤ 20 MB downloaded (the 5 s history stage, Spec 038, less the 2 s loading ceiling of Spec 006 §12) |
| S2 | M1 growth | ≤ 1 GB for the year (Spec 006 §12) |
| S3 | M1 with the negative refspec | The history branch adds less than 1 MB |

M5 has no bar: `history verify` runs on a schedule. If S3 fails, no format fallback helps: §11 says which refspec form does work, or that developers can't keep the branch out on that provider, and Spec 043 drops the hint there. If S1 or S2 fails, or a provider has no partial clone (F2), §11 picks from Spec 006 §12's fallbacks (shorter default `history.retainDays`, a per-shard run table, coarser rounding, a smaller window) and says what each buys. A provider without partial clone uses `--depth=1` (M3) and S1 is checked against M3.

## 10. Permissions

For each provider, the least each job needs, with the setting's exact name:

- **PR check job:** read the repo and the history ref (P1), comment (Spec 035; GitHub `pull-requests: write`, GitLab a project access token per Q5, Azure DevOps `System.AccessToken` contribute to PRs), the API lookups of Spec 008 §6.
- **`record` job:** read the repo, the writer credential, the job-time lookup (GitHub `actions: read`, Spec 008 §6).
- **Scheduled `history verify` + `compact` job:** read the full ref (M5), the writer credential.
- **`backfill` job:** the writer credential, and the provider API reads of past runs (Spec 052, Spec 008 §10).
- **The writer itself:** the narrowest scope the provider allows (GitHub App: `contents: write` only; GitLab: `write_repository`; Azure DevOps: Code read & write).

## 11. Decision record

To be filled in by the spike. Required contents:

- **Environments:** provider, version (self-managed GitLab), runner image, git version (F6), test repo names (not secrets).
- **Trust:** a provider × candidate table with T1–T9 results; the chosen credential per provider with the choice rule applied (§5); setup steps, tier, lifetime; the T8 contexts the docs must warn about.
- **Triggers:** R1–R3 per provider; whether `[skip ci]` goes into Spec 026.
- **Read path:** F1–F5 and P1–P3 per provider; the batch-fetch method Spec 026 should use; the minimum git version Spec 026 requires.
- **Size:** M1–M5 per provider; S1–S3 pass or fail; the fallback if one fails (§9.3).
- **Permissions:** §10's table per provider, ready for Spec 043.
- **Changes to other specs:** Spec 008 §7 (token or deploy key), Spec 026 (read credential, fetch source, batch method, commit message, git floor, credential form), Spec 043 (setup steps, refspec hint), Spec 049 (T9), Spec 006 §12 (fallback, if any).

## 12. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| History ref | Not reopened: `xping-history` (Q15). |
| Token or deploy key | Picked per provider by the choice rule (§5): must checks first, then the most should checks, then setup steps, then token over HTTPS. |
| Threat model | PR authors with write rights, forks, non-default-branch pushers. Not repo admins (§3). |
| History content for the size test | A throwaway generator in Spec 006's shapes (§9.1). Spec 006's real generator needs its fold (phase 3); the spike doesn't wait for it. |
| Providers and versions | GitHub.com, GitLab.com Free, the oldest supported self-managed GitLab CE, Azure DevOps Services. No GHES, no Azure DevOps Server (§4). |
| Where history is read from | The repository Spec 008 names, as a clone URL Spec 026 builds per provider from the context (on Azure DevOps `{collection}{project}/_git/{repo}`, project and repo percent-encoded), not the checkout's `origin`: a GitLab fork pipeline's `origin` is the fork (P2). Spec 026 updated. |
| CI trigger exclusion | Proposed: `[skip ci]` in every history commit message, plus the orphan branch carrying no pipeline file; R1–R3 confirm it. |
| Where the decision record lives | In this file (§11), as for Spec 009: AGENTS.md puts each spec's file in its section folder. |
| Pass bar | S1 from the history stage target (Spec 038), S2 from Spec 006 §12's 1 GB threshold (§9.3). |
| Time box order | Trust (§6) first, then triggers and the read path (§7, §8), then size (§9). If time runs out, the size items in §11 are marked `TODO(spec)`, with Spec 006 phase 4's local numbers if it has run and Spec 006 §12's estimate if not, and Spec 026 keeps the provisional read path until they are measured. |

## 13. Risks

- **Provider behaviour changes.** GitLab's job-token push setting and rulesets are recent and still moving. §11 records the date and versions; Spec 043's docs link the provider pages.
- **Plan tiers.** Some defences may need a paid plan (private-repo environments and rulesets on GitHub, project access tokens on gitlab.com). §11 says which; on a lower tier history still works but writes are unprotected, and Spec 043 warns.
- **The generator is not the real format.** Delta compression depends on content. Spec 006 phase 4 checks with the real fold.
- **Network noise.** Hosted runners vary. Each number is a p95 over at least 20 runs.
- **Three days is short.** Missing items in §11 are marked `TODO(spec)` with what is left.

## 14. Conflicts found while writing this spec

- **Spec 008 §7 left token vs deploy key to this spec**, but the breakdown's scope didn't say how to choose. §5 adds candidates and a choice rule.
- **Spec 008 §5 and Spec 049 cite this spec** for the GitLab job token not posting MR notes. Added as T9.
- **The read credential was missing.** Spec 026 fetches into a temp location, which doesn't inherit the checkout's credentials. Added as P1; Spec 026 updated.
- **GitLab fork pipelines run in the fork**, whose `origin` holds a history branch the fork controls. Added as P2; Spec 026 now reads from the repository Spec 008 names.
- **Spec 084 needs the full ref**, which the breakdown didn't measure. Added as M5.
- **CI checkouts may download the history branch** (Azure DevOps non-shallow checkouts fetch every branch). Added as F5.
- **The size test needs history files**, but Spec 006's generator needs the fold, and this spike has no dependency. §9.1 uses a throwaway generator.
- **`[skip ci]` and the trigger exclusion** had no owner. Proposed for Spec 026 (§7).
- **Spec 006 §12 put its size record in `docs/specs/decisions/`**, which AGENTS.md doesn't have. Spec 006 now keeps it in its own §12.

Done with this spec (doc only): work-breakdown Spec 010 scope and acceptance; Spec 026 read source, read credential, commit message, git floor (from 010); Spec 043 tier warning; Spec 006 §12 record location.

## 15. Implementation phases

Built on `feat/spec-010-history-ref-spike` off `main`, one branch per phase (`phase/spec-010-history-ref-spike/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Trust and triggers | `1-trust` | §4–§7, §8 P1–P3 and F6: test repos, candidate setups, pipeline files in `spikes/010-history-ref/pipelines/<provider>/`, the trust and trigger checks | §11 trust and trigger parts filled in; credential chosen per provider | — |
| 2. Read path, size and record | `2-size` | §8 F1–F5, §9, §10: the generator, measurement scripts, results as JSON in `spikes/010-history-ref/results/<provider>.json`, the decision record; status set to done | §11 filled in with every required item; Specs 006 §12, 008, 026, 043, 049 updated where the result changes them | 1 |
