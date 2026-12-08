# FU-006-0001: Spec 010 S1 and S2 again, on the new format

What to run, by hand, with provider access. It reuses phase 2's repos, pipelines and scripts (`phase2-log.md`). Only two things changed:

- **The history.** It was generated with the format after FU-006-0001: fold markers, the 6 h settle time, and durations to 0.1 ms / 1 ms. The bare repo is `/Users/adrian/Dev/xping/fu006-history/history.git`, and its report is `report.md` next to it. Generated 2026-12-08: tip `771336e1faf5ebbe34c26bc0a72943a660b6fcad`, 8 131 commits, 863.3 MB after the repack (the same as `TheFullSizeEstimate`'s 863.2 MB in Spec 006 §12.1).
- **`scripts/measure.sh m4`** now does `check`'s read as Spec 026 phase 3 does it, in two requests: a blobless depth-1 fetch, then one batch with `state.json`, 20 shards and every run file without a fold marker. It no longer reads `state.json` first or pads the batch to 60 runs: with the 6 h settle time the worst point is one day's 30 runs, and the tip (a Monday) has exactly those pending. `hiddenPending` counts pending runs the markers hid (it should be 0). `split` reads the pending runs only.

The bars (Spec 010 §9.3): **S1** M4 p95 ≤ 3 s and ≤ 20 MB on each provider; **S2** M1 growth ≤ 1 GB.

## 1. Replace the history branch on each provider

Do it as in `phase2-log.md` ("Provider changes for the push"): lift the protection, delete the old `xping-history`, push, then restore the protection exactly as it was (GitHub: rulesets 28763264 and 28763265 back to `active`, ruleset 28763264's bypass list as G1; GitLab: L1; Azure DevOps: the saved ref ACL, and classic pipeline 3 enabled again).

```sh
cd /Users/adrian/Dev/xping/fu006-history/history.git
git push <remote-url> +xping-history:refs/heads/xping-history              # GitHub, Azure DevOps
git push -o ci.skip <remote-url> +xping-history:refs/heads/xping-history   # GitLab
```

Check each provider has tip `771336e1faf5…` after the push. GitHub queued Actions events for ~25 min after the last big push, so wait until a test run starts normally before step 2.

## 2. Update the measure branches

In each test repo, copy `spikes/010-history-ref/scripts/measure.sh` (from this branch) over `scripts/measure.sh` on the `measure` branch (and on `measure-alone` on Azure DevOps). Nothing else changes.

## 3. Run

| Provider | 20 jobs (M1, M3, M4, M5) | M4 alone (20 in a row) |
|---|---|---|
| GitHub | push to `measure` (PR #4) runs `measure.yml` | `workflow_dispatch` of `measure`, action `m4` |
| GitLab | push to `measure` (MR !4) runs `measure` | a pipeline on `measure` with `M_ALONE=1` |
| Azure DevOps | PR 4's build validation | queue `measure-alone` (action `m4`, repeat 20) |

## 4. Collect

Download the job logs of each run into one folder per provider, then:

```sh
python3 -I spikes/010-history-ref/scripts/aggregate.py github   meta-github.json results/fu006-github.json   logs/github/*
python3 -I spikes/010-history-ref/scripts/aggregate.py gitlab   meta-gitlab.json results/fu006-gitlab.json   logs/gitlab/*
python3 -I spikes/010-history-ref/scripts/aggregate.py azure    meta-azure.json  results/fu006-azure.json    logs/azure/*
```

`meta-*.json` is the header object of `github.json` (provider, date, repository, tip, run URLs). Hand me the logs or the JSON and I record them in Spec 010 §11.5 and Spec 006 §12.1. The numbers that decide it: `M4.sequence` and `M4.sequence-alone` `ms` p95 and `bytes`, and `M1.full` `bytes` minus `M1.base` `bytes`.
