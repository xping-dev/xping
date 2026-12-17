# Running `xping check` in CI

`xping check` runs once per pull request, after the tests. It reads the diff, the test results and the history branch, then posts one PR comment and writes the job summary.

## One check per pull request

The PR comment has one marker per pull request. Two `check` jobs on the same PR overwrite each other's comment. Use one of these layouts:

- **One job** runs the tests, then `xping check`.
- **A fan-in job** runs one `xping check` over the results of several test jobs (matrix legs, shards), uploaded as artifacts and downloaded into the fan-in job's checkout.

Session files (written by the SDK or `xping capture`) carry their own job and environment, so each leg keeps its own history. JUnit and TRX files carry neither: in a fan-in job they all get the fan-in job's environment, results for the same test from different legs can't be told apart (XPD038), and those results add no history for that run. For matrix legs with JUnit or TRX, either:

- write sessions in each leg with `xping capture`, then fan in; or
- run `xping check` in each leg, with `--no-comment` on every leg but one.

## What `check` needs

| Input | Without it |
|---|---|
| The full history of both commits (`fetch-depth: 0`, or let `check` deepen a shallow clone) | Exit 2 when the merge base can't be found. |
| Test results (`--results`, or the `results` patterns in `.xping.yml`) | Rules that need results are skipped (XPD029). |
| The history branch (`history.ref`, default `xping-history`) | Verdicts from the diff only; `inputs.history.state: missing`. |
| The provider token (`GITHUB_TOKEN`, `XPING_GITLAB_TOKEN`, `SYSTEM_ACCESSTOKEN`) | No PR comment and no PR title or description; an info note (XPD053) says why. Never an error. |

A history ref that names the default branch or the branch being checked is refused (XPD043, exit 2): `check` would read the project's code as history.

A fork pull request gets the job summary and a note instead of a comment: its token can't write to the base repository.

## Running the tests through `xping capture`

`xping capture -- <test command>` runs the tests, re-runs the ones that failed and exits with the test command's code. Make it the step's process, so a cancelled run reaches it:

```yaml
- run: exec xping capture -- dotnet test
```

A runner sends the cancel signal to the step's shell only. Without `exec`, the shell gets it and `capture` and the tests don't: the shell is killed after a few seconds, and the runner ends `capture` without warning, so it writes no cancelled group and a re-run in progress leaves its group in `rerunning`. With `exec`, `capture` passes the signal to the running test command, records the run as cancelled and exits with the command's code. On GitHub Actions the signal reached `capture` 2 s after the cancel (`samples/capture/README.md`). Put `exec` on the step's last line: nothing after it runs.
