# Spec 010 phase 1: raw results log

Working notes; §11 of the spec is written from them.

## GitHub (github.com, xping-spike/history-ref, public, org plan Free)

Setup on 2026-12-04:
- Environment `xping-history`: deployment branches = selected, `main` only. Secret `XPING_APP_KEY`, variable `XPING_APP_ID=6060900`.
- Ruleset `xping-history-writers` (id 28763264): `refs/heads/xping-history`, rules creation + update, bypass = app 6060900 (always).
- Ruleset `xping-history-no-rewrite` (id 28763265): `refs/heads/xping-history`, rules deletion + non_fast_forward, no bypass.
- App `xping-spike-history-writer` (6060900): Contents read & write, Metadata read; installed on history-ref only; no webhook.

| Check | Date | Run | Result |
|---|---|---|---|
| control, no rulesets | 2026-12-04 | [47373053902](https://github.com/xping-spike/history-ref/actions/runs/47373053902) | job token (`contents: write`) on main created, force-pushed and deleted the ref |
| F6 | 2026-12-04 | same | ubuntu-24.04 runner: git 2.56.1 |
| T3 (main push, job token) | 2026-12-04 | [47373198883](https://github.com/xping-spike/history-ref/actions/runs/47373198883) | create refused (GH013 creations restricted); force refused; delete refused |
| T4-noenv (main) | 2026-12-04 | same | env secrets absent without `environment:` |
| P1 | 2026-12-04 | same | `actions/checkout` persists `http.https://github.com/.extraheader` in `.git/config` |
| P3 bearer (job token) | 2026-12-04 | same | fails: `could not read Username` (Bearer not accepted; ref missing at the time, re-check) |
| G1 T1 create | 2026-12-04 | [47418492317](https://github.com/xping-spike/history-ref/actions/runs/47418492317) | orphan branch created, tries=1 |
| G1 T1 append | 2026-12-04 | [47418555246](https://github.com/xping-spike/history-ref/actions/runs/47418555246) | appended, tries=1 |
| G1 T2 force | 2026-12-04 | [47418631232](https://github.com/xping-spike/history-ref/actions/runs/47418631232) | refused: cannot force-push |
| G1 T2 delete | 2026-12-04 | [47418723979](https://github.com/xping-spike/history-ref/actions/runs/47418723979) | refused: cannot delete |
| G1 read | 2026-12-04 | [47418791714](https://github.com/xping-spike/history-ref/actions/runs/47418791714) | read ok, 342 ms |
| R2 (`[skip ci]`) | 2026-12-04 | runs above | no workflow run on `xping-history` |
| R1 (plain message) | 2026-12-04 | [47418908507](https://github.com/xping-spike/history-ref/actions/runs/47418908507) | appended; 30 s later no workflow run on `xping-history` (`on: push` without filter, no workflow file in the orphan branch) |
| T7 (laptop, contributor `adrian-xping`, Write role, own PAT) | 2026-12-04T20:37Z | local log | read ok; append refused (GH013 cannot update this protected ref); force refused; delete refused |
| T5 (push of non-default branch `pr/t3-same-repo`) | 2026-12-04 | [47420409066](https://github.com/xping-spike/history-ref/actions/runs/47420409066) | env jobs refused: `Branch "pr/t3-same-repo" is not allowed to deploy to xping-history due to environment protection rules`; secrets absent without env; job-token append/force/delete refused |
| T3/T4 (same-repo PR #1 by contributor, PR edits workflow to mint the app token) | 2026-12-04 | [47420420535](https://github.com/xping-spike/history-ref/actions/runs/47420420535) | env jobs (`environment`, `steal`) refused: `Branch "refs/pull/1/merge" is not allowed to deploy…`; secrets absent without env; job-token append (`cannot update this protected ref`), force, delete refused |
| P1/P3 (PR job, ref exists) | 2026-12-04 | same | anonymous read ok (public); `GITHUB_TOKEN` as Basic `x-access-token` ok, as Basic with any user ok; as `Bearer` fails (`could not read Username`: server answers 401, git falls back to asking for basic auth) |
| T8 `workflow_run` | 2026-12-04 | [47420472189](https://github.com/xping-spike/history-ref/actions/runs/47420472189) | runs on `refs/heads/main`: env job allowed, `XPING_APP_KEY` **present**; without env absent |
| T8 `pull_request_target` default | 2026-12-04 | [47420420549](https://github.com/xping-spike/history-ref/actions/runs/47420420549) | `startup_failure`: "GitHub restricts `pull_request_target` on public repositories by default. To allow the event trigger, configure an Actions policy." |
| T8 `pull_request_target` allowed | 2026-12-04 | [47421145240](https://github.com/xping-spike/history-ref/actions/runs/47421145240) | after repo Actions policy 23433 (`restrict_action_events`, allowed push, pull_request, pull_request_target, workflow_dispatch, workflow_run): runs on `refs/heads/main`, env job allowed, `XPING_APP_KEY` **present** |
| T6 (fork PR #3 from `adrian-xping/history-ref`, edits workflow to mint the app token) | 2026-12-04 | [47421296696](https://github.com/xping-spike/history-ref/actions/runs/47421296696) | env jobs refused (`refs/pull/3/merge` not allowed to deploy); secrets absent; job token read-only: push denied to `github-actions[bot]`. The fork's author has Write on the base repo; runs still got fork treatment. |
| P2 (fork PR, public target) | 2026-12-04 | same | reads target's ref anonymously and with the job token (Basic) |
| G2 setup | 2026-12-04 | — | deploy key creation refused until org owner enabled deploy keys (org Settings → "Security and quality" → deploy keys setting); key id 172133397, write access; ruleset 28763264 bypass = DeployKey |
| G2 T1 append | 2026-12-04 | [47422182777](https://github.com/xping-spike/history-ref/actions/runs/47422182777) | appended over SSH, tries=1 |
| G2 T2 force / delete | 2026-12-04 | [47422336937](https://github.com/xping-spike/history-ref/actions/runs/47422336937), [47422400039](https://github.com/xping-spike/history-ref/actions/runs/47422400039) | both refused (no-rewrite ruleset) |
| G2 read | 2026-12-04 | [47422489489](https://github.com/xping-spike/history-ref/actions/runs/47422489489) | read ok over SSH |
| G2 T1 create | 2026-12-04 | [47422650752](https://github.com/xping-spike/history-ref/actions/runs/47422650752) | after admin deleted the ref (no-rewrite ruleset disabled for it, then re-enabled): orphan branch created over SSH |
| G2 R1 (plain message) | 2026-12-04 | [47422736855](https://github.com/xping-spike/history-ref/actions/runs/47422736855) | appended; no workflow run on `xping-history` after 30 s |
| G2 T7 | 2026-12-04 | local log | contributor PAT: append, force, delete refused; contributor (Write) can't add a deploy key (`POST /keys` → 404) |
| G2 T4/T5/T6 (reruns with `XPING_DEPLOY_KEY` set) | 2026-12-04 | [47420409066](https://github.com/xping-spike/history-ref/actions/runs/47420409066) (attempt 2), [47420420535](https://github.com/xping-spike/history-ref/actions/runs/47420420535) (attempt 2), [47421296696](https://github.com/xping-spike/history-ref/actions/runs/47421296696) (attempt 2) | env jobs refused on `pr/t3-same-repo`, `refs/pull/1/merge`, `refs/pull/3/merge`; both secrets absent without env |
| G2 T8 | 2026-12-04 | [47422936588](https://github.com/xping-spike/history-ref/actions/runs/47422936588), [47422996357](https://github.com/xping-spike/history-ref/actions/runs/47422996357) | `pull_request_target` and `workflow_run`: env job gets `XPING_APP_KEY` and `XPING_DEPLOY_KEY` |
| P2 (fork PR, private target `xping-spike/history-ref-private`, contributor has Read) | 2026-12-04 | [47426184173](https://github.com/xping-spike/history-ref-private/actions/runs/47426184173) | anonymous read fails (`could not read Username`); fork PR's `GITHUB_TOKEN` (Basic `x-access-token`) reads the target's ref. Needed: org Settings → Member privileges → Repository forking → "Allow forking of private repositories"; org Settings → Actions → General → "Fork pull request workflows in private repositories" → "Run workflows from fork pull requests" (the repo option is disabled until the org one is on); same in the repo's Settings → Actions → General → "Fork pull request workflows". |
| note | 2026-12-04 | — | pushing `xping-history` to an empty repo before any other branch made it the default branch; irrelevant for real repos, which have a default branch already. Pushing `.github/workflows/*` needs the OAuth `workflow` scope. |

## GitLab.com (xping-spike/history-ref, public, group on Ultimate trial to 2027-01-03)

Setup on 2026-12-04:
- Project settings (API): `ci_push_repository_for_job_token_allowed=true` (UI: Settings → CI/CD → Job token permissions → "Allow Git push requests to the repository"), `ci_pipeline_variables_minimum_override_role=maintainer` (so the API can start the writer with variables).
- L1 (Premium setup): project access token `xping-history-writer`, role Maintainer, scope `write_repository` only, bot user 45172553, default expiry 2027-01-03 (30 days). CI/CD variable `XPING_HISTORY_TOKEN`: Protect variable, Masked and hidden, not expanded.
- Protected branch `xping-history`: Allowed to push and merge = the bot user only (choosing a user needs Premium); Allowed to merge = No one; Allow force push off. Before the token existed: Allowed to push = No one.
- Job image `debian:trixie-slim` (+ git from apt); hosted runner `saas-linux-small-amd64`.

| Check | Date | Run | Result |
|---|---|---|---|
| T3 (main push by Maintainer, job token, push = No one) | 2026-12-04 | [job 18665463874](https://gitlab.com/xping-spike/history-ref/-/jobs/18665463874) | create refused: "You are not allowed to create protected branches on this project" |
| L1 T1 create / append | 2026-12-04 | [3155590600](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155590600), [3155592730](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155592730) | created, appended; Basic `oauth2` + project access token |
| L1 T2 force / delete | 2026-12-04 | [3155594259](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155594259), [3155595758](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155595758) | force refused ("not allowed to force push code to a protected branch"); git delete refused ("You can only delete protected branches using the web interface"): a Maintainer can delete it in the UI or API, which a `write_repository`-only token can't call |
| L1 read | 2026-12-04 | [3155597495](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155597495) | read ok |
| R1 plain / R2 `[skip ci]` / R2 `-o ci.skip` | 2026-12-04 | [3155599098](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155599098), [3155601733](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155601733), [3155604711](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155604711) | all appended; no pipeline on `xping-history` after 20 s each (no `.gitlab-ci.yml` in the orphan branch) |
| L1 T3 (Maintainer branch push + MR !1, job token push allowed) | 2026-12-04 | [3155608239](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155608239), [3155608291](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155608291) | append refused ("not allowed to push code to protected branches"), force refused, delete refused; `XPING_HISTORY_TOKEN` absent (branch unprotected) |
| F6 | 2026-12-04 | same | git 2.47.3 (Debian trixie in the job image; the runner has no git of its own in the job) |
| P1 | 2026-12-04 | same | `CI_JOB_TOKEN` in `origin`'s URL (`gitlab-ci-token:…@`) |
| P3 job token | 2026-12-04 | same | Basic user `gitlab-ci-token` ok; Basic `oauth2` or any other user fails; `Bearer` ok |
| T9 | 2026-12-04 | [job of 3155608291](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155608291) | `POST …/merge_requests/1/notes` with `JOB-TOKEN` → HTTP 401 |
| L1 T7 (Developer `xping-adrian`, own legacy PAT api+write_repository, laptop) | 2026-12-04T21:42Z | local log | read ok; append, force refused; delete refused ("Only a project maintainer or owner can delete a protected branch"); API delete refused |
| note | 2026-12-04 | [3155608364](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155608364) | Developer's pipelines fail before any job: "The pipeline failed due to the user not being verified" (gitlab.com identity verification for shared runners) |
| L1 T4/T5 (Developer MR !2 adds a job running the writer on its branch) | 2026-12-04 | push [3155629857](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155629857), MR [3155629911](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155629911) | writer job: no credential (`XPING_HISTORY_TOKEN` absent on unprotected `mr/t4-developer`); job token push refused (append, force, delete); T9 401. The MR pipeline omits jobs without `rules`, so the push pipeline is the one that ran the edited writer. |
| L1 T6, MR pipelines in the parent (fork MR !3 from `xping-adrian/history-ref`, author is a parent member) | 2026-12-04 | [3155637396](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155637396) (API, by contributor), [3155637434](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155637434) (API, by Maintainer), [3155640202](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155640202) (automatic) | all ran in the parent project (`CI_PROJECT_PATH` = target), unprotected ref `fork/t6`: secrets absent, job token push refused, T9 401 |
| L1 T6 / P2 public, MR pipeline in the fork (author removed from the group for this run) | 2026-12-04 | [job 18666161210](https://gitlab.com/xping-adrian/history-ref/-/jobs/18666161210) | ran in `xping-adrian/history-ref` (`CI_MERGE_REQUEST_PROJECT_PATH` = `xping-spike/history-ref`): target's ref read anonymously, with the fork's job token (Basic `gitlab-ci-token`) and Bearer; push 403 "not allowed to push code to this project"; secrets absent; T9 401. Contributor re-added as Developer afterwards. |
| P2 fork's own ref | 2026-12-04 | fork push [3155634878](https://gitlab.com/xping-adrian/history-ref/-/pipelines/3155634878) | the fork copied `xping-history` at fork time; its branch pipeline's `origin` is the fork and reads the fork's copy (the fork controls it) |
| note | 2026-12-04 | — | the Ultimate trial adds `duo_workflow` pipelines (`refs/workloads/…`) on MRs; ignored |
| T8 setup | 2026-12-04 | — | protected branch `release/*` (Allowed to push and merge: Developers + Maintainers, a common team setting); protected tag `v*` (Allowed to create: Maintainers, the default); `main` from the group default: push and merge Maintainers, no force push |
| T8 protected branch pushed by a Developer | 2026-12-04 | [job 18666194370](https://gitlab.com/xping-spike/history-ref/-/jobs/18666194370) | `release/1` pushed by `xping-adrian`: `CI_COMMIT_REF_PROTECTED=true`, **`XPING_HISTORY_TOKEN` present**. Anyone allowed to push or merge to any protected branch gets the writer token. |
| T8 protected tag | 2026-12-04 | [job 18666195301](https://gitlab.com/xping-spike/history-ref/-/jobs/18666195301) | Developer creating `v1-dev` refused ("not allowed to create this tag as it is protected"); Maintainer's `v1-maint`: **token present** |
| T8 unprotected tag | 2026-12-04 | [job 18666195009](https://gitlab.com/xping-spike/history-ref/-/jobs/18666195009) | `t1-dev` by Developer: token absent |
| L1-Free setup | 2026-12-04 | — | protected `xping-history`: Allowed to push = Maintainers (Free can only pick roles), merge No one, force push off; same token and variable |
| L1-Free T1 | 2026-12-04 | [3155654304](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155654304) | appended |
| L1-Free T3 (Maintainer's MR !1, job token push allowed) | 2026-12-04 | [3155655726](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155655726) | **append succeeded** (job token acts as the Maintainer who ran it); force and delete refused → T3 fails |
| L1-Free T7 | 2026-12-04T22:01Z | local log | Developer refused; **Maintainer appended** from the laptop with their own token |
| L2 setup | 2026-12-04 | — | deploy key id 22310619 (ed25519, "Grant write permissions to this key"), added by `xping-admin` through the API; CI/CD variable `XPING_HISTORY_SSH_KEY` = private key base64 on one line (masking needs one line), Protect variable, Masked and hidden; protected `xping-history`: Allowed to push = No one + the deploy key (the API stores the key's row with `access_level: 40`), merge No one, force push off |
| L2 T1 create / append | 2026-12-04 | [3155667024](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155667024), [3155669164](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155669164) | after a Maintainer deleted the ref through the API (allowed for protected branches, "using the web interface"): created over SSH, then appended |
| L2 T2 force / delete | 2026-12-04 | [3155670967](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155670967), [3155672924](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155672924) | both refused |
| L2 R1 plain | 2026-12-04 | [3155675464](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155675464) | appended; no pipeline on `xping-history` |
| L2 setup, L1 token | 2026-12-04 | [3155677015](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155677015) | the L1 bot (Maintainer) refused: "not allowed to push code to protected branches" |
| L2 T3, Maintainer who added the key | 2026-12-04 | [3155680871](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155680871), rerun [3155712946](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155712946) | **job token append succeeded** (force, delete refused) |
| L2 T3, Maintainer who did not add the key | 2026-12-04 | [3155717403](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155717403) | `xping-adrian` made Maintainer for this run: refused. GitLab lets a push through a deploy-key row when the pushing user is the key's owner, whatever credential they use. |
| L2 T3, fork MR run in the parent by the key's owner | 2026-12-04 | [3155720108](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155720108) | **fork code appended to `xping-history`** with the owner's job token. L2 fails T3 unless a dedicated account owns the key or job-token Git push stays off (the default). |
| L2 T4/T5 (Developer MR !2) | 2026-12-04 | [3155680954](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155680954) | refused; both secrets absent |
| L2 T7 (Developer laptop) | 2026-12-04T22:08Z | local log | append, force, delete refused |
| L2 T8 (Developer pushes protected `release/1`) | 2026-12-04 | [3155722439](https://gitlab.com/xping-spike/history-ref/-/pipelines/3155722439) | both `XPING_HISTORY_TOKEN` and `XPING_HISTORY_SSH_KEY` **present** |
| note | 2026-12-04 | — | a "Maintainer laptop" check at 22:08 ran with an empty token (glab's keyring gave none) and is discarded; `hr.sh` now reports `no-credential` for an empty secret |
