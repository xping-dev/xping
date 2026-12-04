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
