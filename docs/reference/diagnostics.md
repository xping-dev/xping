# Diagnostics

Diagnostics say something about Xping's inputs: a file it couldn't read, part of a file it had to skip, or tests it can only key coarsely. They are not findings. They never block and can't be suppressed. An `error` on an input makes the command exit with code 2 (`InputError`, see [exit codes](exit-codes.md)).

Source: `src/Xping.Core/Diagnostics/DiagnosticCodes.cs`; a test keeps this page and the code in sync. Codes are never reused.

| Code | Name | Severity | When |
|---|---|---|---|
| XPD001 | `InputFormatUnknown` | error | No importer can read the file. |
| XPD002 | `InputUnreadable` | error | Malformed or truncated XML or JSON, an invalid `schemaVersion`, or a file that can't be opened. |
| XPD003 | `SchemaVersionUnsupported` | error | The file's major schema version is not this Xping's major: newer, or older such as the pilot's `0.1`. The message names both versions. |
| XPD004 | `ExecutionSkipped` | warning | One execution is unusable (for example, no test name or an outcome from a newer schema). The rest of the file is read. |
| XPD005 | `TestsWithoutFingerprint` | info | Once per imported file: N tests have no fingerprint and are keyed by their name, so a rename starts a new history. Names the first five. |
| XPD006 | `CaseIdUnsafe` | warning | Once per method whose cases can't be told apart: a display name cut short, an argument shown only as its type name, an unbalanced argument list, or two cases that printed alike. All its cases share one history; when even that can't split them, they get none. Names the test, the reason and an example display name. |
| XPD007 | `FingerprintConflict` | warning | A test's fingerprint markers disagree (an attribute and a `// xping:fp` comment, or two comments, with different values). Names the file and line and which value was kept. |
| XPD008 | `FileNotAnalyzed` | warning | One side of a changed test file wasn't analyzed (it doesn't parse, it is over the file cap or too large, no analyzer reads its language, or the analyzer failed). Names the file, the side and the reason. Its tests get no findings. |
| XPD009 | `ConfigInvalid` | error | An error in `.xping.yml`: over 256 KiB, outside the YAML subset Xping reads, a missing or malformed `schemaVersion`, an unknown key or value, a wrong type or range, a bad path pattern or history branch, an unknown rule ID, an entry naming a locked rule (XP005) or its category, or an agent policy entry lower than the root policy. One diagnostic per error, with line and column. |
| XPD010 | `ConfigKeyIgnored` | warning | A key this Xping doesn't know, in a `.xping.yml` of a newer minor. The key is ignored; its value is not read. |
| XPD011 | `ConfigFileIgnored` | warning | A tracked `.xping.yml` or `.xping.yaml` other than the root `.xping.yml`. Xping reads only the root file; the ignored one is never parsed. |
| XPD012 | `BaseConfigUnusable` | warning | On a pull request, the base commit's `.xping.yml` is invalid, so the defaults are used for the base side. One per error the base file has, naming the base file (`<base-sha>:.xping.yml`) with the message the error would have. A broken base file never blocks the pull request that fixes it. |
| XPD013 | `HistoryFileInvalid` | warning | A file on the history branch is invalid: over 64 MiB, not JSON, against `schema/history.schema.json`, or with inconsistent counters (for example `flakyRuns + finalFailures` over `runs`). Names the path. An invalid run file is skipped and an invalid shard dropped; an invalid `stats/state.json` or `meta.json` means no history. The check goes on without that history. |
| XPD014 | `HistoryVersionUnsupported` | warning | A file on the history branch has a newer major `schemaVersion` than this Xping reads. Reported once: the whole history is unavailable and the check goes on without it. `record` and `compact` refuse to write. Upgrade Xping. |
