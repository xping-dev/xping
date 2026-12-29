---
spec: "010"
status: done
depends_on: []
---

# Spec 010: Spike — History Ref Across Providers

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-010-spike--history-ref-across-providers) (pre-spec §5, §11.7; Q7, Q15, Q24). This file says exactly what to check, what to measure and what the result must say.
> Output: §11 of this file (the decision record) plus throwaway scripts and pipeline files in `spikes/010-history-ref/`. No production code. Nothing in `spikes/` is in `Xping.slnx`, ships, or is referenced.
> Time box: 3 working days. Specs 026, 043 and 049 wait on the result; Spec 008 §7 waits on the writer credential choice.

## 1. Summary

Q15 decided the history ref: the orphan branch `xping-history`. Q7 decided how it is protected: a writer credential only default-branch pipelines can read, and a ref the job token can't push. This spike doesn't reopen either. It checks, on GitHub, GitLab and Azure DevOps, that the design holds, and answers five questions:

1. **Trust.** Which writer credential, set up how, keeps every PR job, every non-default-branch pipeline and every fork off the history ref (§5, §6)? This picks token or deploy key per provider (Spec 008 §7).
2. **CI triggers.** Does a history push start a pipeline, and what stops it (§7)?
3. **Read path.** Do `--depth=1`, a blobless fetch (`--filter=blob:none`) and one batched fetch of named blobs work on each provider (Spec 006 §11, §12)? Which credential does a PR job have to read the ref (§8)?
4. **Size.** What does a year of history add to a fresh developer clone, does a negative refspec keep it out, and does the read path fit the 7 s history stage (Q24, Spec 038; §9)?
5. **Permissions.** The least each job needs, per provider (§10). Spec 043 prints it; the docs explain it.

## 2. What the spike does not do

- No change to `src/`, `tests/` or the solution. The git store is Spec 026.
- No `IHistoryStore` or `HistoryView` code. Scripts call `git` directly.
- No fold code of its own. History content comes from Spec 006 phase 4's generator, run from a spike console (§9.1).
- No Azure DevOps Server or GitHub Enterprise Server. Only GitHub.com, GitLab.com and Azure DevOps Services; self-managed GitLab was planned but untested (§4).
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
| GitLab SaaS | gitlab.com, throwaway group and project, on a Premium-or-higher trial; Free behaviour from Free-tier settings | Project access tokens and choosing users in protected branches need Premium on gitlab.com. |
| GitLab self-managed | Not tested: no instance was available in the time box. §11 marks it untested and Spec 043's docs say so. | — |
| Azure DevOps | Azure DevOps Services, throwaway org and project, Azure Repos Git | Microsoft-hosted agents. Basic access level for any service user. |

Each provider gets one test repo holding a small code tree and generated history only. Pipelines run on the provider's hosted runners. A second account (the "contributor") opens same-repo and fork PRs. A private test repo is used only where a check needs it (§8, P2).

## 5. Writer credential candidates

The credential is read by the `record`, `compact` and `backfill` jobs, all on the default branch (Spec 008 §5, `HistoryWrite`).

| Provider | Candidate | Protection of the ref |
|---|---|---|
| GitHub | **G1** GitHub App installation token, minted in the job (`actions/create-github-app-token`) from the app ID and key in an environment secret; the environment allows only the default branch Two rulesets on `xping-history`, since a bypass actor skips every rule of its ruleset: one restricts creations and updates, bypass list = the app only; one blocks force pushes and deletions, no bypass list |
| GitHub | **G2** Deploy key with write access, private key in the same kind of environment secret | Same two rulesets; the first one's bypass list = deploy keys |
| GitLab | **L1** Project access token (Maintainer) in a protected, masked CI/CD variable | Protected branch `xping-history`: allowed to push = the token's bot user only, force push off. Choosing users needs Premium; on Free only roles can be chosen, so L1 there means Maintainers and is expected to fail T3 (with job-token push on) and T7. The spike tests the Premium setup on a gitlab.com trial, and the Free setup with Free-tier settings. |
| GitLab | **L2** Deploy key with write access, private key in a protected, masked variable | Protected branch: allowed to push = no one plus the deploy key, force push off |
| Azure DevOps | **A1** PAT of a dedicated service user (Code: read & write) in a variable group with a branch-control check (default branch only) and pipeline permissions limited to the history pipelines | Ref permissions on `refs/heads/xping-history`: deny Contribute, Create branch, Force push for the build service identities and Contributors; allow Read, Create branch and Contribute for the service user (T1 creates the branch). A group Deny beats a user Allow, so the service user is in no denied group (not Contributors). Each grant counts as a setup step |
| Azure DevOps | **A2** Entra service principal through a workload-identity service connection with the same branch-control check; the job gets a token with `az account get-access-token` | Same ref permissions: allow Read, Create branch and Contribute for the service principal, which is in no denied group |

Fine-grained or classic PATs of a person are not candidates on GitHub or GitLab: they leave with the person and act with all of the person's rights.

**Choice rule, per provider:** among the candidates that pass every *must* check in §6, the one that passes the most *should* checks (T2 keeps Spec 084's replay intact), then a short-lived or secret-free credential over a stored secret that never expires (added after phase 1: G2 had one step fewer than G1, §11.2), then the one with the fewest setup steps. On a tie, a token over HTTPS wins: one transport, one variable (`XPING_HISTORY_TOKEN`, Spec 008 §7), no SSH host keys or port 22. If a deploy key wins anywhere, Spec 008 §7 gets its variable (`XPING_HISTORY_SSH_KEY`) and Spec 026 an SSH push path. If no candidate passes, §11 says the provider is unprotected and Spec 043 warns about it at `init`.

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
| T8 | Runs that execute in the default branch's context though someone else triggered them: GitHub `pull_request_target` and `workflow_run`; GitLab pipelines on other protected branches and protected tags (protected variables reach both; record who may create them); Azure DevOps classic pipelines (pipeline permissions don't apply to them; the branch control check does, §11.2) and other YAML pipelines in the project. Record which can read the credential | record; goes into the docs |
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

The generator is Spec 006 phase 4's (`tests/Xping.History.Tests/Size/`: the real writers and the real fold, one commit per run through `git fast-import`, a compaction a day, a full repack at the end). A spike console, `spikes/010-history-ref/generator/` (net10.0, the repo's `Directory.Build.props`, not in `Xping.slnx`, no tests), compiles those files as links, unchanged, and keeps the bare repo Spec 006's test deletes. The repo is pushed to each provider under the push limit (GitHub: 2 GB per push; the year is 1.0 GB, so one push).

This replaced the throwaway generator first planned here: Spec 006's existed by the time phase 2 ran, and real files make the delta compression real.

Spec 006 phase 4 repeats the size measurement locally with the real fold and compares its numbers with §11 in its own record.

### 9.2 Measurements

Each timed at least 20 times from the provider's hosted runner (p50, p95), bytes from `git`'s transfer stats. Self-managed GitLab is not measured: none was available (§4).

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
| S1 | M4 on each measured provider (M3 where F2 shows no partial clone) | p95 ≤ 5 s and ≤ 20 MB downloaded (the 7 s history stage, Spec 038, less the 2 s loading ceiling of Spec 006 §12). It was 3 s, of a 5 s stage, until 2026-12-10 (§11.5) |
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

Phase 1 (trust, triggers, P1–P3, F6) ran 2026-12-04 to 2026-12-07. Every result below links to its run in `spikes/010-history-ref/results/phase1-log.md`, which also holds the exact setting values. Phase 2 (read path F1–F5, size, permissions) ran 2026-12-07; its runs are in `phase2-log.md`, its numbers in `results/<provider>.json`.

### 11.1 Environments

| Provider | Test repos | Runner, git (F6) | Tier |
|---|---|---|---|
| GitHub.com | `xping-spike/history-ref` (public), `xping-spike/history-ref-private` (P2), forks under the contributor | `ubuntu-24.04`, git 2.56.1 | org Free |
| GitLab.com | `xping-spike/history-ref` (public), `xping-spike/ci-config` (R3), `xping-admin/history-ref-private` (P2), forks under the contributor | `saas-linux-small-amd64` with image `debian:trixie-slim`: git 2.47.3. The job image supplies git, so the floor is the image's, not the runner's | group on an Ultimate trial (Premium features); Free behaviour from Free-tier settings and GitLab's docs |
| GitLab self-managed | **untested**: no instance was available in the time box | — | — |
| Azure DevOps Services | org `xping-spike`, project `history-ref` (private), repos `history-ref` and the contributor's fork `history-ref-fork` | `ubuntu-24.04`, git 2.56.1 | free tier (1 Microsoft-hosted job, granted once billing is set up; the old request form is retired) |

Accounts: a maintainer (admin) and one contributor per provider (GitHub Write, GitLab Developer, Azure DevOps Contributors).

### 11.2 Trust

| Candidate | T1 | T2 | T3 | T4 | T5 | T6 | T7 | Result |
|---|---|---|---|---|---|---|---|---|
| G1 GitHub App | pass | pass | pass | pass | pass | pass | pass | passes |
| G2 deploy key | pass | pass | pass | pass | pass | pass | pass | passes |
| L1 project access token, Premium (push = the bot user) | pass | pass | pass | pass | pass | pass | pass | passes; needs Premium |
| L1 on Free (push = Maintainers) | pass | pass | **fail**: a Maintainer's MR job token appended | pass | pass | pass | fail: a Maintainer pushes from a laptop | ruled out |
| L2 deploy key (push = No one + the key) | pass | pass | **fail**: the key's creator's job token appends, fork code included when that Maintainer runs a fork MR in the parent | pass | pass | pass | pass (Developer) | ruled out |
| A1 service user PAT | pass | pass with the post-run step | pass | pass | pass | pass | pass | passes |
| A2 Entra service principal | pass | pass with the post-run step | pass | pass | pass | pass | pass | passes |

Untested: L2 with the key created by a dedicated account that never runs pipelines (it might pass T3 on Free; it needs a third account and a seat); everything on self-managed GitLab.

What the checks showed, beyond pass or fail:

- **GitHub.** Environment `xping-history` limited to `main` keeps the secret out of every PR, branch and fork run (T4–T6). Two rulesets on `refs/heads/xping-history`: creations and updates restricted with the app (or deploy keys) as the only bypass; deletions and non-fast-forwards blocked with no bypass. The job token with `contents: write` is refused (GH013). A Write-role contributor can't add a deploy key. Deploy keys may be disabled at org level ("Security and quality"); fork PR workflows on private repos need org and repo options on.
- **GitLab.** Protected variables reach every protected ref, not only the default branch (T8). A deploy key's creator can push to a branch protected for that key, "even if the branch is protected against changes from all users" (GitLab docs, observed). Choosing a user in "Allowed to push" needs Premium; project access tokens need Premium on gitlab.com. Job-token Git push is off by default; the T3 failures need it on. A fork MR pipeline runs in the parent when someone with rights runs it there, in the fork otherwise (Spec 049's recording, 2026-12-27: also when the author isn't a parent member). GitLab runs it in the parent itself when the MR's author can push to the target (Spec 049 §16, check 8).
- **Azure DevOps.** The creator of a branch gets explicit Allow Contribute, Force push and Remove others' locks on it, replacing any entry set before (and Manage permissions while the repo setting "Permissions management" is on). So the writer that creates `xping-history` can rewrite it until an admin denies it Force push and Manage permissions on the ref: a setup step after the first `record` run. Without Manage permissions the writer can't change the ACL (A2's attempt: 403). Project admins sit in the default team, a member of Contributors, so the Contributors deny applies to them too. Pipeline permissions and the branch control check both stop PR and branch runs; the check alone stops them even when an admin permits the pipeline.

**Choice per provider (§5, with the rule line added there):**

| Provider | Chosen | Why |
|---|---|---|
| GitHub | **G1** | G1 and G2 pass everything. G2 has one step fewer (8 against 7), but that step is enabling deploy keys at org level, and G2 is a stored secret that never expires and needs an SSH path (Spec 026), a second variable (Spec 008 §7) and port 22. The added rule line puts a short-lived token ahead of a never-expiring stored secret before steps are counted. |
| GitLab.com Premium and Ultimate | **L1** | the only candidate that passes every must |
| GitLab.com Free | **none**: unprotected | no tested candidate passes T3 with job-token push on. Spec 043 warns at `init`: history works, writes are unprotected; keep job-token Git push off (the default). |
| GitLab self-managed | **untested** | Spec 043's docs say L1 on Premium is expected to behave as on gitlab.com, unverified |
| Azure DevOps | **A2** | A1 and A2 pass everything with the same steps (11) and both are tokens over HTTPS. A2 stores no secret, has nothing to expire or rotate and uses no user seat. A1's PAT in a variable group is readable by anyone who can read the project if it is saved without the lock (seen in the spike). |

**Setup steps of the chosen candidates** (Spec 043 prints these):

- **G1 (8):** create a GitHub App with Repository permissions → Contents: Read and write only, webhook off; install it on the repo; generate a private key; create the environment `xping-history` with deployment branches limited to the default branch; add the secret `XPING_APP_KEY` (the key) and the variable `XPING_APP_ID`; ruleset 1 on `xping-history`: restrict creations and updates, bypass = the app; ruleset 2: restrict deletions, block force pushes, no bypass. Works on public repos on Free; on private repos environments with branch limits and rulesets need Team or higher (GitHub's docs, not tested). Lifetime: the key doesn't expire; installation tokens last one hour.
- **L1 (3):** create a project access token, role Maintainer, scope `write_repository` only; add the CI/CD variable `XPING_HISTORY_TOKEN` with Protect variable and Masked and hidden; protect `xping-history` with Allowed to push and merge = the token's bot user only, Allowed to merge = No one, force push off. Premium or Ultimate. Lifetime: at most 365 days on gitlab.com; rotate yearly.
- **A2 (11):** register an Entra app (no secret, no Azure role); create a service connection: Azure Resource Manager → Workload identity federation (manual), scope level Management group (the tenant root group), so `AzureCLI@2` logs in without a subscription (scope Subscription fails without a role); add the connection's issuer and subject as a federated credential on the app; add the service principal to the organization (access level Basic, Project Readers); limit the connection's pipeline permissions to the history pipelines; add the check "Branch control" with allowed branches `refs/heads/<default>`; on `refs/heads/xping-history` deny Contribute, Force push and Create branch to Contributors and to both build service identities, and allow Read, Contribute and Create branch to the service principal; after the first `record` run, deny the service principal Force push and Manage permissions on the ref. Lifetime: no secret; the federated credential doesn't expire.

**T8, for the docs** (contexts that run as the default branch and so can read the credential):

- GitHub: `pull_request_target` and `workflow_run` run on the default branch and pass the environment's branch rule (both got the secret). A workflow on either trigger that checks out PR code exposes the writer. `pull_request_target` is blocked on public repos unless an Actions policy allows it.
- GitLab: every protected branch and protected tag gets protected variables. Anyone allowed to push such a branch (here a Developer on `release/*`) or create such a tag can read the writer token. Untested mitigation for the docs to mention: a variable scoped to an environment.
- Azure DevOps: classic build pipelines ignore pipeline permissions; on the default branch they get the variable group (the branch control check does apply to them, contrary to this spec's earlier assumption). Editing one needs "Edit build pipeline", which Contributors lack by default, and linking the group needs a role on it. Keep "Disable creation of classic build pipelines" on. Other YAML pipelines need a pipeline permission an admin grants.
- T9 (GitLab): `CI_JOB_TOKEN` can't post an MR note (HTTP 401 `{"message":"401 Unauthorized"}`, recorded from a gitlab.com job, Spec 049 §16 check 3).

### 11.3 Triggers

| Provider | R1 plain message | R2 `[skip ci]` | R3 pipelines not defined in the branch |
|---|---|---|---|
| GitHub | no run (no workflow file in the orphan branch) | no run | none exist |
| GitLab | no pipeline | no pipeline (also `-o ci.skip`) | a CI/CD configuration file in another project applies to every branch: a plain push started a pipeline on `xping-history`, on a protected ref, so with protected variables; `[skip ci]` and `-o ci.skip` each made it `skipped` |
| Azure DevOps | YAML pipelines: no run | nothing ran | a classic pipeline with a `*` branch filter started on `xping-history` (stopped by the branch check); `[skip ci]` stopped it |

`[skip ci]` goes into Spec 026: every history commit message carries it. Confirmed on all three.

### 11.4 Read path

P1–P3 (phase 1):

| Provider | P1: the PR job's credential | P2: fork PR reads the target | P3: token forms |
|---|---|---|---|
| GitHub | the header `actions/checkout` persists (`http.https://github.com/.extraheader`) | public target: anonymous and job token; private target: job token, not anonymous | job token and app token as Basic `x-access-token` (job token: any user name); Bearer refused |
| GitLab | `CI_JOB_TOKEN` in `origin`'s URL | runs in the fork unless a parent member's pipeline runs in the parent. Public target: anonymous. Private target: the fork's job token is refused by default (the target's job token allowlist is on for new projects); with the fork allowlisted, it reads. The fork's own `xping-history` is a copy the fork controls, so read from the target (Spec 026) | job token: Basic `gitlab-ci-token` only (Bearer and other user names fail on a private target); project access token: Basic `oauth2` |
| Azure DevOps | `persistCredentials: true` leaves an extraheader; or `System.AccessToken` mapped into the step | fork PR runs in the target project with the target's job token, which reads the ref | `System.AccessToken`: Basic (any user) and Bearer; Entra token: Bearer |

F1–F5 (phase 2, 2026-12-07, against the generated year of §9.1: `spikes/010-history-ref/results/<provider>.json` and `phase2-log.md`). Each from 20 jobs of a same-repo PR pipeline (GitHub PR #4, GitLab MR !4, Azure DevOps PR 4 through build validation), reading with the PR job's own credential (P1):

| Check | GitHub | GitLab | Azure DevOps |
|---|---|---|---|
| F1 `--depth=1` fetch of the ref | works (20/20) | works (20/20) | works (20/20) |
| F2 blobless depth-1 fetch | honoured: 0 blobs, 0.11 MB (trees only) | honoured: 0 blobs, 0.11 MB | honoured: 0 blobs, 0.11 MB |
| F3 batch of named blobs, one `fetch --stdin` with the noop negotiation (Spec 026 §5.3) | works: 80 blobs, 4.1 MB, one request, p50 6.0 s | works: one request, p50 0.7 s |
| F3 lazy fetch through `cat-file --batch` | one request per blob: 21 blobs in 4.0–5.7 s | one per blob: 21 in 17.4 s | one per blob: 21 in 3.3 s |
| F4 five writers × four appends (the spike's loop: at most 5 tries, back-off 1–4 s without jitter) | 18 of 20 landed (15 at the first try, one at the fifth), 2 ran out of tries; no rate limit | 19 of 20 (11 at the first try, one at the fifth), 1 ran out; no rate limit | 19 of 20 (16 at the first try, one at the fifth), 1 ran out. The five writers ran in one job (one parallel job on the free tier). A lost race is `[remote rejected] … (TF401028: The reference … has already been updated by another client …)`, which Spec 026 §6.4 didn't list as a race: the first run counted it as refused and is discarded |
| F5 the CI's own checkout, default | `actions/checkout` depth 1: no history | runner fetch at the project's default depth 20: only the MR ref, no history | `checkout: self` with no `fetchDepth`, on a pipeline created through the REST API: a full fetch of every branch, **the whole history (1 003.7 MB)**. The UI's depth-1 default for new pipelines doesn't apply |
| F5 full checkout | `fetch-depth: 0` fetches every branch: **the whole history (1 002 MB)** | `GIT_DEPTH: 0` fetches every branch: **the whole history (1 002 MB, ~100 s)** | `fetchDepth: 0`: the same, 1 003.7 MB |

- **Batch method (Spec 026 §5.3) confirmed** on every provider: blobless depth-1 fetch, the tree listed locally, then one `git -c fetch.negotiationAlgorithm=noop fetch --filter=blob:none --stdin` of the blob IDs. Without the noop negotiation the client sends the tip as a "have" and the server leaves out every blob reachable from it. Lazy fetch costs one request per blob and is slower everywhere.
- **Writes on a blobless fetch** need trees from `mktree --missing` (Spec 026 §6.1): `write-tree` fetches every missing blob of the parent tree, one request each (seen: ~60 s per append, and a failed lazy fetch that left the commit empty). F4 used Spec 026's read; with the full 120 MB tip each try took ~50 s and five writers rarely won.
- **F4: 5 tries are too few** for five concurrent writers without jitter (1 or 2 of 20 lost on each provider; the slowest landed append took 31 s). Spec 026 §6.4 already allows 10 tries with exponential back-off and jitter; kept.
- **F5: a full-depth CI checkout downloads the history branch** on GitHub and GitLab; on Azure DevOps even the default `checkout: self` does when the pipeline was created through the API, as `init` creates it. Spec 043's templates now set depth 1 on GitHub and Azure DevOps (`fetchDepth: 1`, explicit) and keep the project default on GitLab, which don't download it. Spec 043's docs warn that a team's own `fetch-depth: 0` or `GIT_DEPTH: 0` job adds the whole history to every run.
- **Git floor (F6):** runners have 2.56.1 (GitHub, Azure DevOps) and the job image's git on GitLab (2.47.3 on `debian:trixie-slim`). Every method above works on 2.47; Spec 026's floor of 2.30 stays (`fetch --stdin` needs 2.29, negative refspecs 2.29).

### 11.5 Size

**History.** Spec 006 phase 4's generator, with the real writers and fold (`spikes/010-history-ref/generator/` compiles it from `tests/` unchanged and keeps its repo), not the throwaway generator §9.1 planned: it existed by the time this phase ran, and its files are the real format. The §9.1 scenario: 8 170 commits, 1 950 run files on the branch (30 pending: the tip is a Monday), 256 shards. **After `git repack -a -d -f --window=250 --depth=50` the year is 1 002 MB**, against Spec 006 §12.1's upper bound of 2 753 MB from fast-import's packing. That is the first step of FU-006-0001. The same repo was pushed to every provider in one push each.

Each measure from 20 jobs (§11.4; M4 also 20 times in a row in one job, "alone", to rule out the other jobs' clones as the cause), p50 / p95, bytes from the received packs:

| ID | Measure | GitHub | GitLab | Azure DevOps |
|---|---|---|---|---|
| M1 | Full clone with the history branch | 1 002.3 MB, 40 / 65 s | 1 002.3 MB, 98 / 105 s | 1 003.7 MB, 83 / 103 s |
| M1 | Without it (`--single-branch` of `main`) | 0.02 MB, 0.4 / 0.5 s | 0.02 MB, 1.1 / 1.2 s | 0.02 MB, 0.16 / 0.62 s |
| M2 | `git clone -c remote.origin.fetch=^refs/heads/xping-history` | **ignored**: 1 002.3 MB, history branch present, and a later `fetch` keeps it | **ignored**, the same | **ignored**, the same (1 003.7 MB) |
| M2 | `git init`, `remote add`, `config --add remote.origin.fetch ^refs/heads/xping-history`, `fetch`, `checkout` | 0.02 MB, 0.35 / 0.42 s, no history branch, default refspec applies | 0.02 MB, 1.2 / 1.4 s, the same | 0.02 MB, 0.19 / 0.67 s, the same |
| M2 | In an existing clone: add the refspec, `fetch --prune` | the remote-tracking ref stays | stays | stays |
| M2 | then `update-ref -d refs/remotes/origin/xping-history`, `reflog expire --expire=now --all`, `gc --prune=now` | `.git` 982 MB → 0.2 MB | the same | `.git` 983 MB → 0.2 MB |
| M3 | `--depth=1` fetch | 121.0 MB (shards and `state.json` 8.9 MB, run files 112.1 MB), **135 / 143 s** | 121.7 MB, 9.9 / 48 s | 123.0 MB (9.6 MB and 113.3 MB), 11.8 / 16.9 s |
| M4 | `check`'s read: blobless depth-1, tree, `state.json`, one batch (20 shards, 60 run files) | 4.3 MB, **6.7 / 7.3 s**; alone 7.0 / 7.2 s | 4.3 MB, **3.4 / 5.5 s**; alone 3.3 / 5.8 s | 4.4 MB, **1.3 / 5.6 s** (4 of 20 above 3 s: 4.5–5.7 s); alone **1.0 / 1.1 s** |
| M4 | … its steps, p50: blobless / `state.json` / batch | 0.4 / 0.3 / 6.0 s | 1.2 / 0.8 / 1.2 s | 0.26 / 0.19 / 0.69 s |
| M5 | Full fetch of the ref (`history verify`) | 1 002.3 MB, 44 / 49 s | 1 002.3 MB, 98 / 106 s | 1 003.7 MB, 85 / 106 s |

Where M4's time goes (five runs each, from a fresh blobless clone): GitHub sends 20 shards (0.68 MB) in 1.2 s and 60 run files (3.4 MB) in 5.9 s, and a one-request `--filter=blob:limit=300k` fetch of every shard (8.9 MB) in 7.3 s. It serves these packs at about 1 MB/s (M3 too), while a full clone reuses its stored pack. GitLab takes about 0.8 s per request whatever the size (`state.json`, 63 KB: 0.8 s); its floor for three requests is ~2.9 s. Azure DevOps is fast (20 shards 0.2 s, 60 run files 0.5 s) but four of the 20 jobs took 4.5–5.7 s; its jobs ran one at a time, so this is the server, not other jobs. It refuses `--filter=blob:limit=…` with HTTP 400: only `blob:none` works there.

**Pass bar (§9.3), as it was on 2026-12-07:**

| | GitHub | GitLab | Azure DevOps |
|---|---|---|---|
| S1 M4 p95 ≤ 3 s and ≤ 20 MB | **fails**: 7.3 s (4.3 MB) | **fails**: 5.5 s, alone 5.8 s (4.3 MB) | **fails** in the 20-job run: 5.6 s (four slow outliers); passes alone: 1.1 s |
| S2 growth ≤ 1 GB | **at the bar**: 1 002 MB (0.93 GiB) | at the bar, the same | at the bar: 1 003.7 MB |
| S3 negative refspec adds < 1 MB | passes with `init` + `fetch` (+1.3 KB); fails with `clone -c` | the same (+1.8 KB) | the same (+2.9 KB) |

**Decision (the maintainer's, 2026-12-07): record, and hand the fix to FU-006-0001.**

- The read path stays Spec 026's blobless fetch and one batch: plain depth 1 is 28 times the bytes and on GitHub 20 times the time (M3). Partial clone works on every provider (F2), so no provider gets a lower `history.retainDays` (Spec 043 §8, Spec 026 §11).
- S1 fails on latency, not bytes, so Spec 006 §12's fallbacks (which shrink bytes) don't fix it on their own. FU-006-0001 (Spec 026 phase 3) gets the measured levers: on GitHub the pending run files (80 % of the bytes `check` reads; fewer pending runs, through a shorter settle time with more frequent compaction, or leaner run lines); on GitLab the round trips (three today; `state.json` and the shards in one request would make two). Specs 038 and 006 keep their budgets; S1 stays an open risk there until FU-006-0001 measures a fix.
- S2: the year lands on the 1 GB line. FU-006-0001's shrink, already planned, takes it under; developer clones keep the branch out (S3) and CI reads blobless, so nobody downloads it by default.
- S3: Spec 043's hint must be the `init` form or the existing-clone form, never `git clone -c`, which every tested git (2.47, 2.50, 2.56) ignores for the initial fetch. Dropping a history branch already downloaded needs the three commands above.
- M5 (no bar): `history verify` downloads the whole gigabyte, 44–106 s on hosted runners.

**Remeasured (FU-006-0001, 2026-12-10).** The same scenario in the format after Spec 026 phase 3 (fold markers, so two requests; a 6 h settle time) and FU-006-0001's coarser durations (Spec 006 §12.1): 8 131 commits, tip `771336e1faf5`, a Monday with its 30 runs pending. The `xping-spike` organizations were deleted after this spec, so it ran in fresh private repositories (`results/fu006-runbook.md`), started by hand: 20 jobs with a shallow checkout, then M4 20 times in a row in one job. GitHub's was public the first time. Every read succeeded, and no pending run was hidden by a marker (one would cost a third request). Raw samples: `results/fu006-*.json`. p50 / p95:

| ID | Measure | GitHub | GitLab | Azure DevOps |
|---|---|---|---|---|
| M1 | Full clone with the history branch | 863.3 MB, 54 / 76 s | 863.3 MB, 86 / 88 s | 864.7 MB, 75 / 95 s |
| M3 | `--depth=1` fetch | 102.1 MB, 7.1 / 178 s | 102.6 MB, 42 / 50 s | 109.5 MB, 13 / 17 s |
| M4 | `check`'s read: blobless depth-1, tree, one batch (`state.json`, 20 shards, 30 run files) | 2.2 MB, **3.5 / 4.2 s** | 2.2 MB, **1.9 / 3.4 s** | 2.4 MB, **0.9 / 4.3 s** |
| M4 | … alone | **4.3 / 4.6 s** | **2.0 / 2.4 s** | **0.7 / 0.9 s** |
| M4 | … its steps in the 20 jobs, p50: blobless / batch | 0.4 / 3.0 s | 1.0 / 0.9 s | 0.2 / 0.5 s |
| M5 | Full fetch of the ref | 863.3 MB, 59 / 79 s | 863.3 MB, 87 / 91 s | 864.7 MB, 78 / 102 s |
| | **S1** p95 ≤ 5 s and ≤ 20 MB (≤ 3 s before) | **passes** (3 s: fails) | **passes** (3 s: fails in the 20 jobs, passes alone) | **passes** (3 s: fails in the 20 jobs, passes alone) |
| | **S2** growth ≤ 1 GB | **passes** | **passes** | **passes** |

- **GitHub is slow on nearly every read**, so it sets the bar: 17 of the 20 jobs and all 20 reads alone took over 3 s. In the 20 jobs, GitLab and Azure DevOps miss 3 s on outliers (2 and 3 of 20); the other reads took at most 2.1 s and 1.1 s.
- **Decision (the maintainer's, 2026-12-10): raise the bar, don't shrink more.** S1 is now p95 ≤ 5 s and Spec 038's history stage 7 s, so the stage targets sum to 29 s of the 30. The lever left is compacting more often, for fewer pending runs. Each compaction rewrites nearly every shard, already over half of the year, so it risks the 1 GB of S2; and it would not obviously help Azure DevOps, whose misses are stalls. Going over the budget never fails a check (Spec 038 §7.2).

### 11.6 Permissions

The least each job needs, with the setting's name. **Run** marks what this spike exercised; the comment and API rows come from the specs that own them (Specs 035, 047–049, 052–055) and the providers' docs, and those specs' real runs check them.

| Job | GitHub | GitLab | Azure DevOps |
|---|---|---|---|
| PR `check` | `permissions:` `contents: read` (reads the history ref through `GITHUB_TOKEN` as Basic `x-access-token`, **run** P1–P3, F1–F3), `pull-requests: write` (comment), `actions: read` (lookups, Spec 008 §6) | `CI_JOB_TOKEN` reads the ref as Basic `gitlab-ci-token` (**run**); a private project read from a fork pipeline needs the fork on the target's job token allowlist (CI/CD → Job token permissions, **run** P2). Comment: `XPING_GITLAB_TOKEN`, project access token, scope `api`, Reporter (Spec 049 §6). No API lookups | `System.AccessToken` mapped into the step reads the ref (Basic or Bearer, **run** P1–P3, F1–F3); "Contribute to pull requests" on the repository for the build service identity (comment, Spec 043 §10.3) |
| `record` | job: `contents: read`, `actions: read`; environment `xping-history`; the app token (below) | job token reads; `XPING_HISTORY_TOKEN` (protected variable) writes (**run** T1, F4) | `System.AccessToken` for the timeline lookup (Read builds, the default); the `xping` step in `AzureCLI@2` with the service connection writes (**run** T1, F4) |
| scheduled `history verify` + `compact` | as `record`, without `actions: read`; the full fetch (M5) reads with the job token or the app token | as `record` | as `record` |
| `backfill` | as `record`, plus `actions: read` for runs and artifacts (Spec 055) | as `record`, plus a `read_api` token for pipelines, jobs and reports (Spec 054) | as `record`; `System.AccessToken` reads builds and artifacts (Spec 052) |
| The writer itself | GitHub App: Repository → Contents: Read and write, nothing else (Metadata: Read is implied) (**run**) | project access token: scope `write_repository`, role Maintainer (**run**; Developer untested), Premium | the service principal: access level Basic, project Readers, and on the ref only Read, Contribute, Create branch (**run**); no PAT, no Azure role |

Never needed: GitHub `contents: write` on any job (the job token is refused on the ref anyway, T3); GitLab job-token Git push (keep it off, §11.2); Azure DevOps Contribute for the build service on the history ref (denied, §11.2).

### 11.7 Changes to other specs

Written in the same PR as this record:

- **Spec 006** §12 and §16: the repacked year is 1 002 MB (FU-006-0001's first step); partial clone on every provider, so no per-provider retention; `check`'s read misses its 3 s share on latency, and FU-006-0001's scope.
- **Spec 008** §7: GitHub: the app's ID and key in the environment, the job mints the token and hands it on as `XPING_HISTORY_TOKEN`; GitLab: the project access token in `XPING_HISTORY_TOKEN`; Azure DevOps: no stored secret, the token comes from the service connection; no deploy key anywhere, so no `XPING_HISTORY_SSH_KEY` and no SSH path.
- **Spec 026**: §6.4 treats Azure DevOps' `TF401028` as a lost race (F4), with a test; §10 and the risks carry the measured read time and FU-006-0001's scope; phase 3's line. Basic user per provider, Bearer for Entra tokens, `[skip ci]`, read from the target are as Spec 026 already says.
- **Spec 043**: setup steps above, the GitLab Free warning, the Azure post-run step, the T8 warnings, self-managed GitLab untested; `fetchDepth: 1` explicit on Azure DevOps (F5); no `retainDays` line; the developer-clone hint in its `init` form (S3); the full-checkout warning.
- **Spec 049**: T9, the job token can't post MR notes; self-managed GitLab untested.
- **Spec 058**: no writer token in a variable; the example checkout sets `fetchDepth: 1`.
- **Work breakdown**: Spec 010's scope (self-managed GitLab, the generator), the choice per provider, the size result; Spec 026's phase 3 line.

## 12. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| History ref | Not reopened: `xping-history` (Q15). |
| Token or deploy key | Picked per provider by the choice rule (§5): must checks first, then the most should checks, then a short-lived or secret-free credential, then setup steps, then token over HTTPS. Result: G1, L1 (Premium; Free unprotected), A2 (§11.2). |
| Threat model | PR authors with write rights, forks, non-default-branch pushers. Not repo admins (§3). |
| History content for the size test | Spec 006 phase 4's generator with the real fold, run from a spike console (§9.1). The throwaway generator first planned here was dropped: the real one existed by phase 2. |
| Providers and versions | GitHub.com, GitLab.com (Free settings and a Premium trial), Azure DevOps Services. Self-managed GitLab untested: none was available; Spec 043's docs say so. No GHES, no Azure DevOps Server (§4). |
| Where history is read from | The repository Spec 008 names, as a clone URL Spec 026 builds per provider from the context (on Azure DevOps `{collection}{project}/_git/{repo}`, project and repo percent-encoded), not the checkout's `origin`: a GitLab fork pipeline's `origin` is the fork (P2). Spec 026 updated. |
| CI trigger exclusion | Proposed: `[skip ci]` in every history commit message, plus the orphan branch carrying no pipeline file; R1–R3 confirm it. |
| Where the decision record lives | In this file (§11), as for Spec 009: AGENTS.md puts each spec's file in its section folder. |
| Pass bar | S1 from the history stage target (Spec 038), S2 from Spec 006 §12's 1 GB threshold (§9.3). Result: S1 fails on latency (GitHub, GitLab, and Azure DevOps at p95), S2 lands on the bar, S3 passes with the `init` form (§11.5). The maintainer chose to record it and hand the fix to FU-006-0001 (Spec 026 phase 3), keeping Spec 038's and Spec 006's budgets. After FU-006-0001's remeasure (2026-12-10) they raised S1 to 5 s; every bar now passes. |
| Time box order | Trust (§6) first, then triggers and the read path (§7, §8), then size (§9). If time runs out, the size items in §11 are marked `TODO(spec)`, with Spec 006 phase 4's local numbers if it has run and Spec 006 §12's estimate if not, and Spec 026 keeps the provisional read path until they are measured. |

## 13. Risks

- **Provider behaviour changes.** GitLab's job-token push setting and rulesets are recent and still moving. §11 records the date and versions; Spec 043's docs link the provider pages.
- **Plan tiers.** Some defences may need a paid plan (private-repo environments and rulesets on GitHub, project access tokens on gitlab.com). §11 says which; on a lower tier history still works but writes are unprotected, and Spec 043 warns.
- **Generated content is not real content.** The format and fold are real (§9.1), but durations and failures come from a model; real suites may compress differently.
- **Network noise.** Hosted runners vary. Each number is a p95 over at least 20 runs.
- **Three days is short.** Missing items in §11 are marked `TODO(spec)` with what is left.

## 14. Conflicts found while writing this spec

- **Spec 008 §7 left token vs deploy key to this spec**, but the breakdown's scope didn't say how to choose. §5 adds candidates and a choice rule.
- **Spec 008 §5 and Spec 049 cite this spec** for the GitLab job token not posting MR notes. Added as T9.
- **The read credential was missing.** Spec 026 fetches into a temp location, which doesn't inherit the checkout's credentials. Added as P1; Spec 026 updated.
- **GitLab fork pipelines run in the fork**, whose `origin` holds a history branch the fork controls. Added as P2; Spec 026 now reads from the repository Spec 008 names.
- **Spec 084 needs the full ref**, which the breakdown didn't measure. Added as M5.
- **CI checkouts may download the history branch** (Azure DevOps non-shallow checkouts fetch every branch). Added as F5.
- **The size test needs history files**, but Spec 006's generator needs the fold, and this spike has no dependency. §9.1 planned a throwaway generator; by phase 2 the fold existed and §9.1 uses Spec 006's.
- **`[skip ci]` and the trigger exclusion** had no owner. Proposed for Spec 026 (§7).
- **Spec 006 §12 put its size record in `docs/specs/decisions/`**, which AGENTS.md doesn't have. Spec 006 now keeps it in its own §12.

Done with this spec (doc only): work-breakdown Spec 010 scope and acceptance; Spec 026 read source, read credential, commit message, git floor (from 010); Spec 043 tier warning; Spec 006 §12 record location.

## 15. Implementation phases

Built on `feat/spec-010-history-ref-spike` off `main`, one branch per phase (`phase/spec-010-history-ref-spike/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Trust and triggers | `1-trust` | §4–§7, §8 P1–P3 and F6: test repos, candidate setups, pipeline files in `spikes/010-history-ref/pipelines/<provider>/`, the trust and trigger checks | §11 trust and trigger parts filled in; credential chosen per provider | — |
| 2. Read path, size and record | `2-size` | §8 F1–F5, §9, §10: the generator, measurement scripts, results as JSON in `spikes/010-history-ref/results/<provider>.json`, the decision record; status set to done | §11 filled in with every required item; Specs 006 §12, 008, 026, 043, 049 updated where the result changes them | 1 |
