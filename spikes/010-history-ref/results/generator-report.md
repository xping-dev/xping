Scenario: 5000 tests × 3 environments, 10 runs per weekday per environment, window 100, retainDays 90, 365 days, 20 declarations read.

| Measure | Value |
|---|---|
| Run files written | 7830, 4566.4 MB plain, 583.2 KB each |
| Run files on the branch at the end | 1950 (30 pending), ~1137.2 MB plain |
| Entries | 15000, 52.2 MB plain in shards, 3.5 KB each |
| Fetch `--depth=1` (received pack) | 120.7 MB |
| … of which shards and `state.json` (packed alone) | 8.9 MB |
| … of which run files (packed alone) | 111.8 MB |
| Blobless fetch `--depth=1 --filter=blob:none` | 0.1 MB |
| Blobs `check` reads (`state.json`, 20 declarations' shards, pending runs) | 2.5 MB packed, 21.8 MB plain |
| Blobless total for `check` | 2.6 MB |
| Load all shards and pending runs (`HistoryView`, best of 3) | 8380 ms |
| Load 20 declarations and pending runs | 1371 ms |
| Repository after `git repack -a -d -f --window=250 --depth=50` (every commit of the period) | 1002.3 MB |
| Generation (all), of which compaction | 5521287 ms, 5040767 ms |
