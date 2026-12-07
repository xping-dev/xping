# Spec 010 phase 2 log: read path, size, F4

Every number in Spec 010 §11.4–§11.5 comes from the runs below. Aggregates (nearest-rank p50 and p95) and every raw sample are in `github.json`, `gitlab.json` and `azure.json` next to this file; the generator's own report is `generator-report.md`.

## History

- Generator: `spikes/010-history-ref/generator/` runs Spec 006 phase 4's size generator (the real writers and fold, from `tests/Xping.History.Tests/Size/`, compiled as links) and keeps its bare repo. Scenario: 5 000 tests × 3 environments, 10 runs per weekday per environment, window 100, `retainDays` 90, 365 days from 2026-01-05, daily compaction at 02:00 with Spec 006's 24 h settle time.
- Run 2026-12-07 on an Apple Silicon Mac: 92 min (84 min compaction), plus the final `git repack -a -d -f --window=250 --depth=50`.
- Result: 8 170 commits, tip `388f1bf6d161` (a Monday, so that day's 30 runs are pending), 1 950 run files and 256 shards on the branch. **Repository after the full repack: 1 002.3 MB** (Spec 006 §12.1's upper bound, from fast-import's packing, was 2 753 MB). Every other number matches §12.1 (`generator-report.md`).
- The same bare repo was pushed to all three providers, as one push each (1.0 GB, under every provider's push limit): GitHub 396 s, GitLab 378 s (`-o ci.skip`), Azure DevOps 617 s.

## Provider changes for the push (all on the throwaway repos, all restored)

| Provider | Before the push | After |
|---|---|---|
| GitHub | rulesets 28763264 and 28763265 set to `disabled`, old branch deleted | both `active` again. Ruleset 28763264's bypass list still held the deploy key from the G2 runs of phase 1 (the first F4 run was refused: GH013 "Cannot update this protected ref"); set to the app (Integration 6060900, always), the G1 setup chosen in §11.2 |
| GitLab | protection of `xping-history` removed (it held phase 1's L2 setup: the deploy key and No one), old branch deleted | protected again as L1: push = the project access token's bot user only, merge = No one, force push off, unprotect = Maintainers |
| Azure DevOps | ref ACL saved; Contributors deny removed and admin allowed Force push on the ref; classic pipeline 3 disabled (its `*` trigger would start on the push); old branch deleted | ACL restored entry for entry from the saved copy (admin's creator entry removed); pipeline 3 enabled again; no classic build ran for `xping-history` |

GitHub queued every Actions event of `history-ref` for about 25 min after the 8 170-commit push: push events didn't appear in the repo's event feed, and the runs created in that window ended with `startup_failure` ("An unexpected error has occurred") or stayed queued. The other repo in the org ran normally at the same time. A note for Spec 043: the first `record` into an existing, large history is not affected (it pushes one commit), but importing a history by pushing it whole is.

## Runs

| What | Provider | Run | Result |
|---|---|---|---|
| F1–F3, F5, M1–M5 (20 jobs) | GitHub | [47903268378](https://github.com/xping-spike/history-ref/actions/runs/47903268378) (PR #4) | all 20 passed |
| M4 alone (one job, 20 in a row) | GitHub | [47905977103](https://github.com/xping-spike/history-ref/actions/runs/47905977103) | passed |
| Batch split, `blob:limit` (5 in a row) | GitHub | [47906669773](https://github.com/xping-spike/history-ref/actions/runs/47906669773) | passed |
| F4 (5 jobs × 4 appends, G1) | GitHub | [47907100113](https://github.com/xping-spike/history-ref/actions/runs/47907100113) | refused: bypass list held the deploy key (above) |
| F4 again | GitHub | [47907301001](https://github.com/xping-spike/history-ref/actions/runs/47907301001) | 18 of 20 landed, 2 ran out of tries |
| F1–F3, F5, M1–M5 (20 jobs) | GitLab | [3166060297](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166060297) | cancelled: `measure.sh checkout` required `HR_URL` (spike bug, fixed) |
| F1–F3, F5, M1–M5 (20 jobs) | GitLab | [3166064486](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166064486) (MR !4) | all 20 passed |
| M4 alone | GitLab | [3166103176](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166103176) | passed |
| F4 (5 jobs × 4, L1), full depth-1 fetch | GitLab | [3166113275](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166113275) | 17 of 20; each try fetched the 120 MB tip (~50 s), so writers kept colliding. Not Spec 026's read; discarded |
| F4, blobless with `read-tree`/`write-tree` | GitLab | [3166143935](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166143935) | spike bug: `write-tree` lazily fetched every blob of the tip (one request each, ~60 s); a failed lazy fetch left the commit empty and the script pushed `:xping-history`, a delete, which the protected branch refused twice. Fixed: trees from `mktree --missing` (as Spec 026), and an empty commit is never pushed. Discarded |
| F4, blobless with `mktree --missing` | GitLab | [3166165822](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166165822) | 19 of 20 landed, 1 ran out of tries |
| Batch split, `blob:limit` | GitLab | [3166188971](https://gitlab.com/xping-spike/history-ref/-/pipelines/3166188971) | passed (after F4, so the runs part includes F4's small files) |
| F1–F3, F5, M1–M5 (20 jobs, one at a time: one free parallel job) | Azure DevOps | [40](https://dev.azure.com/xping-spike/history-ref/_build/results?buildId=40) (PR 4, build validation) | all 20 passed |
| M4 alone | Azure DevOps | [41](https://dev.azure.com/xping-spike/history-ref/_build/results?buildId=41) (branch `measure-alone`) | passed |
| Batch split, `blob:limit` | Azure DevOps | [42](https://dev.azure.com/xping-spike/history-ref/_build/results?buildId=42) | passed; `blob:limit` refused with HTTP 400 |
| F4 (one job, 5 writer processes × 4, A2) | Azure DevOps | [43](https://dev.azure.com/xping-spike/history-ref/_build/results?buildId=43) | 6 landed, 14 "refused": the spike script didn't know `TF401028` ("already updated by another client") is a lost race. Discarded |
| F4 again, `TF401028` as a race | Azure DevOps | [44](https://dev.azure.com/xping-spike/history-ref/_build/results?buildId=44) | 19 of 20 landed, 1 ran out of tries |

## Lessons for Spec 026 (all but `TF401028` already in Spec 026's design; the spike tripped on each)

- `write-tree` on a partial clone fetches every missing blob, one request each: build trees with `mktree --missing`.
- A batch fetch by object ID needs `-c fetch.negotiationAlgorithm=noop`; otherwise the client sends the tip as a "have" and the server leaves out every blob reachable from it, and the fetch fails with "did not send all necessary objects".
- Never push an empty source: `:<ref>` is a delete. Only branch protection stopped it here.
- Azure DevOps reports a lost push race as `[remote rejected] … (TF401028: …)`, not as a ref-lock reason git knows. Spec 026 §6.4 now lists it.
- The append loop's fetch must be blobless: with the full depth-1 tip (120 MB) every try takes ~50 s and five writers rarely win.
