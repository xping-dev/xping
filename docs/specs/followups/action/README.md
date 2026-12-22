# xping-dev/action

Installs [Xping](https://github.com/xping-dev/xping) in a GitHub Actions job: one exact version, verified, on `PATH`. It runs nothing. Your workflow runs `xping` in its own steps, so each step shows its command and its credentials.

```yaml
      - uses: actions/checkout@<sha> # vX
        with:
          persist-credentials: false
      - uses: xping-dev/action@<sha> # v1.0.0
        with:
          version: '2.0.0'
      - run: xping capture -- dotnet test
```

Don't write the whole workflow by hand: `xping init` does it. [CI setup](https://github.com/xping-dev/xping/blob/main/docs/reference/ci.md) describes the jobs and the permissions each one needs.

## Inputs and outputs

| Input | Required | |
|---|---|---|
| `version` | yes | Exact Xping version, without `v`. No `latest` and no ranges. |
| `token` | no | Token `gh` uses to download the release. Default: the job token. It needs no permission and is never passed to `xping`. |

| Output | |
|---|---|
| `version` | The installed version. |
| `path` | The folder that holds `xping`, also added to `PATH`. |

## Rules

- **Pin the action by commit SHA.** There is no moving `v1` tag. Dependabot proposes updates.
- **Install early:** right after checkout and toolchain setup, before any step that runs repository code.
- **Install once per job.** Jobs don't share `PATH`.
- **Put credentials on the `xping` step only**, never on the install step. `record` and `compact` use the history writer credential from the `xping-history` environment, not `contents: write` on the job token.
- **Don't fetch the history branch.** `check`, `record` and `compact` fetch it themselves.
- **SARIF upload is your workflow's step.** See [SARIF](https://github.com/xping-dev/xping/blob/main/docs/reference/sarif.md).
- **Fork pull requests** have a read-only token, so `check` writes the step summary instead of a comment.

## Supported runners

| Runner | Build |
|---|---|
| Linux X64, Linux ARM64 | glibc only; Alpine containers are not supported |
| Windows X64 | |
| macOS ARM64 | |

GitHub-hosted runners have every tool the action needs. A self-hosted runner needs `bash`, `gh` 2.102.0 or later, `sha256sum` or `shasum`, and `tar` (Linux, macOS) or `pwsh` (Windows). Run `record` and `compact` on GitHub-hosted or ephemeral runners: on a persistent runner that also runs pull requests, their code could replace those tools.

## What is verified

Before anything from the download runs, the action checks that:

1. the archive matches the release's `SHA256SUMS`;
2. its build provenance, from the release's signed provenance bundle, says that `xping-dev/xping`'s release workflow built it, from the tag `v<version>`, on a GitHub-hosted runner.

Then it checks that the binary reports the version you asked for. Verification can't be turned off. To check a release by hand, see [Verifying a release](https://github.com/xping-dev/xping/blob/main/docs/reference/verifying-releases.md).

The action downloads only from `xping-dev/xping`'s GitHub release, and fetches the Sigstore and GitHub trust roots that the provenance check needs. It sends nothing about your repository. Nothing is cached between jobs.

## Development

`.github/workflows/test.yml` installs the action at the commit under test on four runners and checks that bad versions and tampered downloads fail. `lint.yml` runs `actionlint`, `zizmor` and `shellcheck`. A release needs both green for the commit being tagged. `tests/tamper.sh . <version>` also runs locally; it needs an authenticated `gh` to download the release, or a folder that already holds the files as a third argument.
