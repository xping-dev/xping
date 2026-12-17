# Exit codes

`xping` exits with one of these codes. CI scripts can rely on them. Source: `src/Xping.Core/ExitCodes.cs`; a test keeps this page and the code in sync.

| Code | Name | Meaning |
|---|---|---|
| 0 | `Success` | The command ran and nothing reached a `block` policy. |
| 1 | `Blocked` | At least one finding reached a `block` policy in `.xping.yml`. |
| 2 | `InputError` | An input or the setup (test results, history, configuration, CI environment) is missing, unreadable or refused, or an output can't be written. |
| 3 | `FingerprintCheckFailed` | `fingerprint add --check` found a test without a fingerprint or a fingerprint on more than one test. |
| 4 | `HistoryVerificationFailed` | The history branch reads fine but failed verification: a commit broke its rules, or a file is invalid. |
| 64 | `UsageError` | The command line could not be parsed: unknown option, bad value, missing subcommand. |
| 69 | `NotImplemented` | The command exists but is not implemented yet. |
| 70 | `InternalError` | Xping failed unexpectedly. Please report it. |
| 126 | `CommandNotExecutable` | `capture` only: the test command was found but couldn't be started. |
| 127 | `CommandNotFound` | `capture` only: the test command was not found. |
| 130 | `Cancelled` | The run was cancelled with Ctrl+C. |

## `xping capture`

`capture` exits with the test command's code, exactly: a pass on re-run never changes it. A test command that itself exits 126, 127, 64 or 70 passes through as is.

- `n`: the command ran and exited with `n`. Killed by signal `n` (Unix): `128 + n` (Ctrl+C 130, SIGTERM 143).
- `64`: bad `capture` arguments, or no command after `--`.
- `127`: the program was not found. `126`: it was found but couldn't be started.
- `70`: `capture` failed unexpectedly before it started the command.

Anything that fails after the command started (reading results, re-runs, writing the group) is a warning (XPD068) and keeps the command's code. So is a config, git or CI-context problem before it: the command still runs.

## `xping check`

Only invalid input makes `check` exit 2. A missing token, history ref or result file is a note or a warning in the result, never an exit code.

Exit 2 means one of these:

- `.xping.yml` in the head commit is invalid (XPD009) or of another major `schemaVersion` (XPD003);
- the current directory is not in a git repository (XPD017);
- several CI providers are detected with `--provider auto` (XPD019);
- no diff base: a pull request or merge-queue run with no base, `--provider none` (or no CI detected) without `--base`, a base or head that isn't a commit, no merge base after deepening, or a base commit missing when its config is read (XPD024);
- `history.ref` is the default or the current branch (XPD043);
- a result file that matched or was named can't be read or imported;
- the `--format` output can't be written (XPD046).

When several codes apply, the first of these wins:

1. `130`: the run was cancelled. No result is written.
2. `64`: the command line can't be parsed. Nothing runs.
3. `2` when the `--format` output can't be written, even after an internal error.
4. `70` over `2`: a bug is reported as a bug.
5. Otherwise the result's own code: `1` for any `block` finding, else `0`.

Time never changes the code: a check over its 30 s budget only says so in `timing`.

## `xping check --local`

The same precedence and the same verdict as in CI: `1` for a `block` finding, else `0`. Exit 2 locally means one of these:

- `.xping.yml` in the working tree is invalid (XPD009) or of another major `schemaVersion` (XPD003);
- the current directory is not in a git repository (XPD017);
- no diff base: no `origin/HEAD` and no `--base`, a `--base` that isn't a commit, no merge base (a shallow clone or unrelated history; nothing is fetched), the base commit missing when its config is read, or a blob of a changed file missing from a partial clone (XPD024, with the `git fetch --refetch --no-filter origin` hint);
- `history.ref` is the default or the current branch (XPD043);
- a `--results` file can't be read or imported;
- the `--format` output can't be written (XPD046).

`64` also covers `--provider`, `--env` or `--no-comment` with `--local`, and `--agent` without `--local`. Results older than the changes (XPD054) and a missing local history branch (XPD055) never change the code.

## `xping record`

`record` never exits 1: it has no findings. Setup problems that won't fix themselves are exit 2, so the default branch goes red until someone fixes them. Exit 2 means one of these:

- the run may not write history (XPD056): no CI provider or `--provider none`, not a push, scheduled or manual run on the default branch, the default branch unknown, `XPING_HISTORY_TOKEN` not set, no history remote;
- a run file can't be written (XPD056): no run id, no full commit SHA, an empty job attempt, no start time, or over 64 MiB. The other environments are still recorded;
- the history on `history.ref` was written by a newer Xping or has an invalid `meta.json` (XPD056);
- the store refused the setup (XPD056): the writer credential was rejected, a server rule refused the push, or the branch exists and isn't Xping history;
- `.xping.yml` in `HEAD` is invalid (XPD009) or of another major `schemaVersion` (XPD003);
- the current directory is not in a git repository (XPD017);
- several CI providers are detected with `--provider auto` (XPD019);
- `history.ref` is the default or the current branch (XPD043);
- a result file that matched or was named can't be read or imported.

These are warnings and never change the code: nothing to record (XPD058), a run file already in history (XPD057), other jobs' results left out (XPD060), and a transient store failure, such as an unreachable remote, a timeout or 10 lost push races (XPD059). History is a sample: one lost run barely moves a baseline.

Precedence: `130` (cancelled) > `64` (the command line) > `70` > `2` > `0`.

## `xping compact`

`compact` never exits 1: it has no findings. It may run where `record` may: a push, scheduled or manual run on the default branch with `XPING_HISTORY_TOKEN`, `--dry-run` included.

- `0`: the compaction was committed; there was nothing to compact; there is no history yet; another compaction landed first; a dry run; or a transient store failure in the snapshot fetch, the plan's reads or the push (XPD059: the next `compact` retries).
- `4`: the history failed verification, or the branch was deleted while `compact` ran (XPD061): nothing is written until the history is repaired. The same code as `xping history verify`.
- `2`: the run may not write history (XPD056): no CI provider or `--provider none`, not a default-branch run, the default branch unknown, `XPING_HISTORY_TOKEN` not set, no history remote, the writer credential rejected, a push refused by a server rule, or a branch that isn't Xping history; a history or a file written by a newer Xping (XPD014, XPD056); a damaged history the plan refuses, or a stats file over 64 MiB (XPD056); the full fetch for verification failed (XPD061); several CI providers detected with `--provider auto` (XPD019); `.xping.yml` in `HEAD` invalid (XPD009) or of another major `schemaVersion` (XPD003); not in a git repository (XPD017); `history.ref` the default or the current branch (XPD043).

Precedence: `130` (cancelled) > `64` (the command line) > `70` > `4` > `2` > `0`.

## `xping backfill`

`backfill` never exits 1: it has no findings. It may run where `record` may: a push, scheduled or manual run on the default branch with `XPING_HISTORY_TOKEN`, `--dry-run` included.

- `0`: done; nothing to backfill; stopped early by `--max-runs`, the provider's rate limit, an unreachable provider or a lost push (XPD081: run it again to continue); runs skipped for a failure (XPD080: the next backfill tries them again).
- `2`: the run may not write history (XPD056): no CI provider or `--provider none`, not a default-branch run, the default branch unknown, `XPING_HISTORY_TOKEN` not set, no history remote, the writer credential rejected, a push refused by a server rule, or a branch that isn't Xping history; a history written by a newer Xping (XPD014, XPD056), or an invalid `meta.json` or `stats/state.json` (XPD013, XPD056); no backfill source for the provider, no provider API token, an unsupported repository, a source option for another provider, or the provider refused the token (XPD079; runs already added stay); several CI providers detected with `--provider auto` (XPD019); `.xping.yml` in `HEAD` invalid (XPD009) or of another major `schemaVersion` (XPD003); not in a git repository (XPD017); `history.ref` the default or the current branch (XPD043).
- `64`: a bad `--since` date, `--max-runs` below 1, or a bad `--history-ref`.

Precedence: `130` (cancelled: the pending batch is not written) > `64` (the command line) > `70` > `2` > `0`.

## `xping stats`

`stats` never exits 1: it has no findings. It reads only the local copy of the history branch and makes no network call, so it behaves the same on a laptop and in CI.

- `0`: the totals were printed, including an empty history (a branch with `meta.json` and nothing else) and history files skipped for bad content (XPD013).
- `2`: no usable history (XPD071): no local copy of the history branch (the message gives the `git fetch` that makes one), a branch that isn't Xping history, or a history it can't read (after XPD042 for a blob a blobless clone lacks, XPD013 for an invalid `meta.json` or `stats/state.json`, or XPD014 for a file written by a newer Xping); `.xping.yml` in the working tree invalid (XPD009) or of another major `schemaVersion` (XPD003); not in a git repository (XPD017); `history.ref` the default or the current branch (XPD043); `--output` not written (XPD046).
- `64`: a bad `--history-ref`, or a `--format` other than `text` or `json` (`sarif` included).

Precedence: `130` (cancelled) > `64` (the command line) > `70` > `2` > `0`.

## `xping history verify`

`history verify` never exits 1: it has no findings. It writes nothing, so it may run on any CI job that can read the history branch, pull requests included.

- `0`: the history passed, or there is no history yet.
- `4`: the history failed verification: one XPD073 per mismatch, then XPD061 with the last good commit.
- `2`: no CI provider or `--provider none` (XPD061); several CI providers detected with `--provider auto` (XPD019); `.xping.yml` in the working tree invalid (XPD009) or of another major `schemaVersion` (XPD003); not in a git repository (XPD017); `history.ref` the default or the current branch (XPD043); no history remote, or the full fetch failed (XPD061); a history written by a newer Xping (XPD014, XPD061).

Precedence: `130` (cancelled) > `64` (the command line) > `70` > `4` > `2` > `0`.

## `xping history repair`

`history repair` runs where `compact` runs: a push, scheduled or manual run on the default branch with `XPING_HISTORY_TOKEN`. It never exits 1.

- `0`: the rollback was pushed; the history verifies, so there is nothing to repair; there is no history yet; or a dry run.
- `4`: no rollback is possible (XPD074): the first commit is bad, or the last good commit has no valid `meta.json`. Reset the branch; the job stays red until then.
- `2`: the run may not write history (XPD056): no CI provider or `--provider none`, not a default-branch run, the default branch unknown, `XPING_HISTORY_TOKEN` not set, no history remote, the writer credential rejected, or a push refused by a server rule; the full fetch or the push failed, 10 pushes lost the race, or the branch was deleted meanwhile (XPD074); a history written by a newer Xping (XPD014, XPD061); several CI providers detected with `--provider auto` (XPD019); `.xping.yml` in `HEAD` invalid (XPD009) or of another major `schemaVersion` (XPD003); not in a git repository (XPD017); `history.ref` the default or the current branch (XPD043).
- `70`: the rollback it built didn't pass verification (XPD018): a bug; nothing was pushed.

Precedence: `130` (cancelled) > `64` (the command line) > `70` > `4` > `2` > `0`.
