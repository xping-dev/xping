# SARIF

`xping check --format sarif` writes one [SARIF 2.1.0](https://docs.oasis-open.org/sarif/sarif/v2.1.0/sarif-v2.1.0.html) log for code-scanning UIs: GitHub code scanning and GitLab's vulnerability report (Ultimate). It is a secondary output: the PR comment and the CI summary are what reviewers read. The log's shape is fixed in Spec 037 §4–§9.

Xping never uploads the log. Your workflow does, with the provider's own step. Xping makes no extra call and needs no extra token.

Write the log to a file with `--output`. Stdout then keeps the readable job-log section, and the file is what the upload step reads:

```sh
xping check --format sarif --output xping.sarif
```

## What is in the log

- One result per finding with a location, then one per suppressed finding. A finding without a location (XP005 on a JUnit test with no source file) is left out; the comment and the summary still show it.
- `level`: `block` → `error`, `warn` → `warning`, `info` → `note`. A suppressed finding is always `note`, so it never fails a code-scanning check. No security severity: these are not security findings.
- The primary location is the first line of the finding's span. GitHub annotates a PR only when every line of an alert changed, so a one-line region shows more often. A finding on the base side points at line 1 of the file as head names it.
- `partialFingerprints.primaryLocationLineHash` is the finding ID, so an alert survives line moves and findings that share a line stay apart.
- Suppressions: `inSource` for an `xping:ignore` comment, `external` for a `.xping.yml` entry. A suppression added by the change is `underReview`, so it stays visible until it is on the default branch.
- An error run (exit 2 or 70) has no `results` at all, only `executionSuccessful: false` and the diagnostics as notifications. Don't upload it (see below).

## GitHub

Run `check`, keep its exit code, upload when it is 0 or 1, then fail the job if it wasn't 0. A block still fails the job, and an error log is never uploaded.

```yaml
jobs:
  xping:
    runs-on: ubuntu-latest
    permissions:
      contents: read          # checkout; a job-level block drops everything unlisted
      security-events: write  # upload-sarif
      actions: read           # private repositories: upload-sarif reads the workflow run
    steps:
      - uses: actions/checkout@v4
        with:
          fetch-depth: 0
      # … build, run the tests, install xping …
      - name: xping check
        id: xping
        run: |
          set +e
          xping check --format sarif --output xping.sarif
          echo "exit=$?" >> "$GITHUB_OUTPUT"
      - name: Upload SARIF
        # Not after an error, and not on fork PRs: their token is read-only, so the upload fails.
        if: >-
          (steps.xping.outputs.exit == '0' || steps.xping.outputs.exit == '1')
          && (github.event_name != 'pull_request' || github.event.pull_request.head.repo.full_name == github.repository)
        uses: github/codeql-action/upload-sarif@v3
        with:
          sarif_file: xping.sarif
      - name: Fail if xping did not pass
        if: steps.xping.outputs.exit != '0'
        run: exit ${{ steps.xping.outputs.exit }}
```

- The token is the workflow's, and the upload goes to GitHub's own API. Xping itself calls nothing.
- Code scanning on a private repository needs GitHub Code Security.
- GitHub tells analyses apart by tool name, so Xping never replaces CodeQL's alerts. A repository that runs two `check`s sets `category` on each upload step.
- Fork PRs get no upload. The CI summary covers them.

## GitLab

Ultimate only. GitLab ingests a SARIF report only from a job that **succeeds**, and a blocked `check` exits 1. So the report comes from a separate job that maps exit 1 to 0 for this report only, next to the gating `check` job:

```yaml
xping:
  stage: test
  script:
    - xping check

xping-sarif:
  stage: test
  script:
    - |
      code=0
      xping check --format sarif --output xping.sarif || code=$?
      # 1 is a block: the gating job fails for it. 2 and 70 are errors: no report.
      if [ "$code" -gt 1 ]; then exit "$code"; fi
  artifacts:
    reports:
      sarif: xping.sarif
  rules:
    - if: $CI_PIPELINE_SOURCE == "merge_request_event"
```

The Code Quality report (written by the gating job) stays the MR widget's source on every tier.

## Azure DevOps

No built-in viewer. The file is plain SARIF 2.1.0; publish it as a build artifact if another tool reads it.

## Default-branch baseline

GitHub and GitLab compare a PR's analysis with the target branch's. Without one, GitHub's code-scanning check warns that the base has no analysis, and GitLab's widget has nothing to compare with. Xping's findings are about the diff only, so the right baseline is empty.

`xping record --sarif xping.sarif` writes that empty log (the same tool and rules, `results: []`) on every run it accepts. A failure to write it is XPD052 `SarifBaselineNotWritten` (a warning; `record`'s exit code doesn't change). Upload it from the default-branch job with the same step and `category` as the PR job.

<!-- TODO(spec 040): record --sarif is wired by Spec 040; until then nothing writes the baseline. -->

The GitHub Action and the GitLab component don't upload SARIF: the upload step needs a permission you grant, so it stays in your workflow.

## Verified

<!-- TODO(spec 037 §10): the dry run is not recorded yet. -->

Not recorded yet. One real upload per provider will be recorded here: the date and the `upload-sarif` (or GitLab) version; the `problem2-hollowed` and `hostile-claim` logs and a log for a test file whose path holds a space and `#`; the permissions used on a public and a private repository; whether each upload was accepted; whether the hostile log shows any link; how `accepted` and `underReview` suppressions and the error log were treated; whether `message.markdown` is rendered; and what each provider shows on a PR with and without the default-branch baseline.
