# Decision 006: History size, measured

> Spec 006 §12 asks phase 4 to measure the history size rather than trust the estimate, and to choose fallbacks from the numbers. This records the full-scale run and the choice.

## Run

`TheFullSizeEstimate` (`tests/Xping.History.Tests/Size/`), run once on 2026-12-01 on an Apple Silicon Mac (arm64, .NET 10, Release): 1 h 34 min. It builds the history in a local bare repo with the real writers and fold (one commit per run, daily compaction) and measures it with the local `git` CLI. No provider was involved; Spec 010 measures the same on real providers.

**The one-year repository size is an upper bound.** The generator writes commits with `git fast-import`, whose packs only delta a blob against the previous version at the same path, with no window search. This run measured the repository after a plain `git gc`, which reuses those deltas. Run files share most of their bytes across paths, so a full delta search could shrink the number a lot. The generator now runs `git repack -a -d -f --window=250 --depth=50` before measuring, as git-fast-import(1) recommends; the 1.5 h run was not repeated, so the 2 753 MB below is fast-import's packing. Every other number is unaffected.

Scenario: 5 000 tests × 3 environments, one target, 10 default-branch runs per weekday per environment, window 100, `retainDays` 90, 365 days, 20 declarations read by `check`.

| Measure | Value | §12 estimate |
|---|---|---|
| Run files written | 7 830, 4 566 MB plain, 583 KB each | ~7 800, ~2.7 GB, ~350 KB each |
| Run files on the branch at the end | 1 950 (30 pending), ~1 137 MB plain | ~1 900, ~670 MB |
| Entries | 15 000, 52.2 MB plain in shards, 3.5 KB each | ~55 MB, ~3.7 KB each |
| Fetch `--depth=1` (received pack) | 120.7 MB | 100+ MB |
| … shards and `state.json` alone | 8.9 MB | ~8 MB |
| … run files alone | 111.7 MB | |
| Blobless fetch `--depth=1 --filter=blob:none` | 0.1 MB | |
| Blobs `check` reads (`state.json`, 20 declarations' shards, pending runs) | 2.5 MB packed, 21.8 MB plain | |
| **Blobless total for `check`** | **2.6 MB** | |
| Load 20 declarations and pending runs (`HistoryView`, best of 3) | **1 360 ms** | |
| Load all shards and pending runs | 8 533 ms | well under 1 s (shards only) |
| **Repository after `git gc`, one year** (fast-import's packing; upper bound) | **≤ 2 753 MB** | open |
| Generation, of which compaction | 5 605 s, 5 122 s (≈ 14 s per daily compaction) | |

## Against the §12 budgets

| Budget | Measured | Verdict |
|---|---|---|
| `check` fetch ≤ ~20 MB | 2.6 MB blobless; 120.7 MB at plain `--depth=1` | Met with the blobless read path; missed without it. |
| `check` load ≤ 2 s | 1.36 s (20 declarations + pending runs) | Met. Loading everything takes 8.5 s, but only `compact`, `history verify` and `stats` do that, outside the PR budget. |
| A year adds ≤ 1 GB to a full clone | ≤ 2.75 GB (upper bound) | **Not shown met.** The upper bound misses by 2.75×; a repacked measurement may come in lower. |

Run files came out 1.7× the estimate (583 KB vs 350 KB). Shards matched it.

## Decision

1. **Read path: blobless partial fetch, confirmed by measurement.** `check` downloads 2.6 MB instead of 120.7 MB. §12 drops "provisional until phase 4"; it stays provisional on Spec 010's per-provider partial-clone check.
2. **Plain `--depth=1` fallback** (a provider without partial clone): shards cost ~9 MB and each retained day of runs ~1.2 MB, so staying under ~20 MB needs `history.retainDays` of about 7–10. Spec 026 lowers retention to that only for such a provider; the default stays 90.
3. **Clone growth (up to 2.75 GB/year): accepted for v1 (option a).** The options were:
   - **(a) Accept for v1.** Developer clones exclude the branch with the negative refspec (Q15, printed by `init`), and CI reads depth-1 blobless. The full history is fetched only by `history verify` (Spec 084) and by anyone who clones every branch. The number is recorded in `docs/reference/history.md` (Size).
   - **(b) Shrink before v1.** Run files are 1.7× the estimate, and the daily rewrite of every shard churns git. Candidates from §12: coarser duration rounding (0.01 ms → 1 ms), leaner run lines, a per-shard run table instead of a timestamp per sample, a smaller default window. Needs a second measurement to show which one pays, and the run doesn't record how the 2.75 GB splits between run files and shards.

   Chosen: (a). Follow-up `FU-006-0001` (target Spec 026, after Spec 010) first reruns `TheFullSizeEstimate` with the repack to replace the upper bound, then measures the split between run files and shards and shrinks whichever dominates, before the format becomes a public contract at first release.
