# `xping capture` samples

`fake-runner/` and `scenarios/` are described in [`samples/README.md`](../README.md); `groups/` too.

## A cancelled GitHub Actions run (Spec 080 §4.2)

Checked on 2026-12-16 in the private repo `xping-dev/xping-capture-check`, with a linux-x64 `xping` published from `phase/spec-080-capture/2-command` (`dotnet publish src/Xping.Cli -c Release -r linux-x64`), on `ubuntu-latest`. Two jobs per run:

- `first-run`: `xping capture -- ./slow.sh first-run`, cancelled while the test command sleeps;
- `rerun`: `xping capture -- ./fail.sh` (one failing JUnit test, exit 1), with `capture.rerunCommand: "./slow.sh rerun --only {fqn} --results {results}"`, cancelled while the re-run sleeps.

`slow.sh` logs each signal it gets (SIGINT, SIGTERM, SIGHUP) and exits 130, 143 or 129 on it. Each run was cancelled with `gh run cancel` about 20 s into the step. A step `if: cancelled()` listed the processes left and printed `summary.json`.

| Run | Step | What the child got | `capture` | Group |
|---|---|---|---|---|
| [49826074452](https://github.com/xping-dev/xping-capture-check/actions/runs/49826074452), [49826399504](https://github.com/xping-dev/xping-capture-check/actions/runs/49826399504) | `xping capture -- …` then `echo "capture exited $?"` | Nothing | Got nothing either. The step's shell ended 14 s after the cancel; `capture` and its child were still running, now children of pid 1, and the runner killed them at the end of the job ("Terminate orphan process: pid (…) (xping)"). No exit code. | `first-run`: none. `rerun`: left in `state: rerunning`. |
| [49826690890](https://github.com/xping-dev/xping-capture-check/actions/runs/49826690890) | `exec xping capture -- …` | SIGINT, 2 s after the cancel | Forwarded SIGINT: no terminal, so not in a foreground process group. Exited with the test command's code: 130 in `first-run`, 1 in `rerun`. | `first-run`: `state: cancelled`, `exitCode: 130`, no session. `rerun`: `state: cancelled`, `exitCode: 1`, the first run's session, the invocation `cancelled`, the test `notReRun` with `cancelled`. |

So GitHub sends SIGINT to the step's process only, as §4.2 expected, and that process is the shell unless the step `exec`s `capture`. `docs/reference/ci.md` says to use `exec`.
