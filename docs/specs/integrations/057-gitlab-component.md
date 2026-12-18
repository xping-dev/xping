---
spec: "057"
status: on-hold
depends_on: ["056"]
---

# Spec 057: GitLab CI/CD Catalog Component (`xping-dev/xping-ci`)

> **On hold (2026-12-03): needs work outside spec-runner.** Phase 1's tests run `shellcheck`. Phase 2 creates the gitlab.com project with manual settings, needs the CLI's first release, and publishes to the CI/CD Catalog. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-057-gitlab-cicd-catalog-component) (pre-spec §9 "Distribution", Q5). This file says exactly what to build.
> Contract: one Catalog component, `install`, that defines a job `xping-install`. The job downloads one pinned Xping release, verifies it with the same checks as Spec 056 §4, and hands the binary to later jobs as an artifact. It runs no Xping command (§3). The install steps (§4), how other jobs use the binary (§5), the threat model (§6), the component project and its releases (§9). Code: `templates/install.yml`, `README.md`, `.gitlab-ci.yml`, `tests/`, `LICENSE.md` and `SECURITY.md` in `docs/specs/followups/gitlab-component/`, whose `check.yml`, `record.yml` and `compact.yml` are deleted (§11), copied to the new public gitlab.com project `xping-dev/xping-ci` (§11). One change in this repository: `release.yml` also publishes the provenance bundle as a release file (§4.1).
> No new diagnostic, exit code, config key, package or public schema. The CLI is not changed. The job's own failures are failed jobs with a last log line (§7), never Xping exit codes: the CLI never ran.
>
> **Outbound traffic decided by the user, 2026-12-03 (Spec 056 O1):** the install job reaches `github.com`, GitHub's release-asset storage and Sigstore's trust-root CDN, none of them GitLab, and downloads a pinned, checksummed `gh` from `github.com/cli/cli`. AGENTS.md's Hard rules allow exactly this for the install integrations, with no customer data sent. The host list is in §13.

## 1. Summary

GitLab users get Xping through this component. `init`'s GitLab pipeline (Spec 043 §7.3) includes it, pinned by commit SHA, and the jobs `xping-test`, `xping-check`, `xping-record` and `xping-compact` take the binary from it.

It does one thing: **install**. The work happens in one job, `xping-install`, which runs before every other stage. For an exact version and a Linux platform, the job:

1. downloads the release archive, `SHA256SUMS` and the release's provenance bundle from the `v<version>` GitHub release of `xping-dev/xping`;
2. checks the archive's checksum;
3. verifies its build provenance with `gh attestation verify`, using the same identity, tag and hosted-runner checks as Spec 056 (§4.2);
4. extracts the binary to `.xping/bin/xping` and uploads it as the job's artifact.

Each consuming job lists `needs: [xping-install]`, copies the binary into a fresh folder, checks it against the install job's digest, puts that folder on `PATH` (§5) and runs `xping` in its own `script`. So the pipeline shows what runs and which credential each job holds.

Rules of thumb are Spec 056's: **no logic in the wrapper** (it picks no command, reads no repository file, maps no token), **verify before using**, and **one source** (the GitHub release, no mirror, no `latest`, no cache).

## 2. Conventions

"The component" is `gitlab.com/xping-dev/xping-ci/install`. "The project" is `gitlab.com/xping-dev/xping-ci`. "The install job" is the `xping-install` job that the component defines. A "consuming job" is any job that runs `xping` with the binary from the install job. "Release" and "the CLI" have Spec 056 §2's meanings. Cells marked *(expected)* are checked by §10's pipeline against the first real release and recorded in §14.

## 3. The component

### 3.1 Shape

**One component, install only.** Spec 056 §3.1 has the reasons, and on GitLab they are stronger: `capture` runs inside the team's test job, on the team's toolchain image. So the binary has to cross from one job to another, and a run-mode component can't do that. The skeleton's `check`, `record` and `compact` components go. Their rules, environments, tokens and Code Quality artifacts are `init`'s jobs (Spec 043 §7.3), where the team can see them.

**A job with a handoff, not a Docker image.** A component can't add a step to someone else's job, so it defines its own job and passes the binary on as an artifact. The skeleton ran `ghcr.io/xping-dev/xping:<version>` instead. GitLab pulls a job's image before any script runs, so nothing in the job can verify that image. A tag can be moved, and a digest pin breaks the version rule:

- Pinning the image by digest in the component fixes the CLI version for each component release, so the component would need a release per CLI release.
- Pinning it in `init`'s `pins.json` is circular. The image contains the binary, and the binary contains `pins.json`, so a release can't know its own image's digest.

Downloading and verifying at run time needs neither. Any component version installs any CLI version, as in Spec 056.

**The script is inline.** GitLab releases only the component's `template.yml` (or the single `templates/<name>.yml`), and nothing else from the project. A separate `install.sh` would have to be downloaded at run time from somewhere that the include's pin doesn't cover. So the whole install is one `script:` block in `templates/install.yml`. It is written for POSIX `sh`, with no bashisms, and is shellcheck-clean with `-s sh` (§10 extracts it for testing).

### 3.2 Inputs

| Input | Type | Default | |
|---|---|---|---|
| `version` | string, `regex: ^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$` | none (required) | Spec 056 §3.2's rule: an exact version, without `v`, with no `latest` and no range. GitLab rejects any other value when it creates the pipeline. |
| `platform` | string, `options: [linux-x64, linux-arm64]` | `linux-x64` | The build for the **consuming** jobs' runners, not for the install job's runner. A team whose tests run on arm64 runners sets `linux-arm64`. |
| `stage` | string | `.pre` | `.pre` always exists, even when the team's `stages:` don't list `test`, and it runs before every other stage. |

There is no other input. There is no checksum override, no switch to skip verification, no alternative URL, mirror or image, and no token. Spec 056 §3.2 gives the reasons. The release and the provenance bundle are public files, so the install needs no GitHub token (§4.2), and a GitLab user never has to create one.

**Inputs are interpolated into the script directly**, after GitLab has checked them against `regex` and `options`. A value that passes can only contain `[0-9A-Za-z.-]`. Each is interpolated exactly once, at the top of the script, as the body of a quoted heredoc, and used only through the shell variable after that:

```sh
VERSION=$(cat <<'XPING_INPUT'
$[[ inputs.version ]]
XPING_INPUT
)
```

The shell expands nothing inside a quoted heredoc, so quotes, `;` or `$(` in a value stay text, and step 1 rejects them. A single-quoted assignment would not hold: a value with `'` closes the quote. GitLab's check stops such values first; the heredoc covers paths that skip it (an `include: remote:` copy on an instance without input validation, §10's harness). A value with a line break could end the heredoc early, so step 1 also rejects any `VERSION` or `PLATFORM` that spans more than one line, and the regex forbids line breaks anyway. They are not passed through job `variables:`, because a project, group or pipeline variable with the same name takes precedence over a job's YAML variable. That would let anyone who can set such a variable pick a different version without editing the YAML. The script checks both values again before using them (§4.3 step 1).

### 3.3 Platforms

| `platform` (the consuming jobs) | Archive |
|---|---|
| `linux-x64` | `xping-<version>-linux-x64.tar.gz` |
| `linux-arm64` | `xping-<version>-linux-arm64.tar.gz` |

| Install job's `uname -m` (independent of `platform`) | `gh` tarball |
|---|---|
| `x86_64` | `gh_<gh>_linux_amd64.tar.gz` |
| `aarch64` | `gh_<gh>_linux_arm64.tar.gz` |

The install job itself runs on either architecture. Its `gh` follows the install job's own machine, and its archive follows `platform`. Any other `uname -m` fails (§7).

Windows and macOS consuming jobs are out of scope. `init` writes Linux jobs only (Spec 043 §5.3), and a release's Windows and macOS archives need a different extraction and `PATH` step. A team that asks for them gets new `options` values in a minor release.

Every consuming job's image must provide glibc, ICU, `git` (§5's install block runs `git ls-files`; `check`, `record` and `compact` also use it, Spec 011 §4.3) and CA certificates. `mcr.microsoft.com/dotnet/sdk` images have all four *(expected)*. Alpine images (musl) don't run the binary.

### 3.4 The job

```yaml
xping-install:
  stage: $[[ inputs.stage ]]
  image: docker.io/library/buildpack-deps:bookworm-curl@sha256:<index digest>
  needs: []
  inherit:
    default: [tags]
  variables:
    GIT_STRATEGY: none
  rules:
    - if: $CI_PIPELINE_SOURCE == "merge_request_event"
    - if: $CI_PIPELINE_SOURCE == "push" && $CI_COMMIT_BRANCH == $CI_DEFAULT_BRANCH
    - if: $CI_PIPELINE_SOURCE =~ /^(schedule|web|api|trigger)$/ && $CI_COMMIT_BRANCH == $CI_DEFAULT_BRANCH && $XPING_COMPACT == "1"
  interruptible: true
  timeout: 10 minutes
  script:
    - |
      # §4.3, inline (§3.1)
  artifacts:
    paths: [.xping/bin/xping]
    reports:
      dotenv: .xping/bin/install.env
    expire_in: 1 day
```

- **Image.** The image is Docker's official `buildpack-deps:bookworm-curl` (Debian, glibc), pinned by its multi-arch index digest, so the job runs on amd64 and arm64 runners. It provides `sh`, `curl`, `tar`, `gzip`, `sha256sum` and CA certificates. It is not an input (§3.2): the image's tools are trusted in the same way as a hosted runner's in Spec 056 §5. The digest is bumped by hand in the release checklist (§9.2).
- **`GIT_STRATEGY: none`.** The install job never fetches the repository, so no repository code can run before or during the install. That is Spec 056 §7's "install early" rule, met by the job's design.
- **`inherit: default: [tags]`.** The job keeps the team's runner `tags`, which choose the runner, and drops the rest of `default:`. A team's `default: before_script` or `image:` never runs in the install job.
- **Rules.** The rules are the union of Spec 043 §7.3's consuming jobs, so the install job runs exactly when one of them can. A team with a different layout (child pipelines, other branches) redefines `xping-install: rules:` in its own YAML, which GitLab merges over the included job. The README shows how. A `needs: [xping-install]` in a pipeline where the install job didn't run is a pipeline error that names the job, which is GitLab's own message for this case.
- **Artifact.** The artifact is the binary, plus a dotenv report with one line, `XPING_SHA256=<the binary's SHA-256>`, kept for 1 day. GitLab passes dotenv variables only from a job that succeeded, to the jobs that `need` it, so a consuming job can tell a verified binary from a missing one or one the checkout brought (§5). Consuming jobs in the same pipeline read it within minutes. A retry of a consuming job more than a day later needs the install job retried first, and the README says so. GitLab's "keep latest artifacts" setting keeps the latest pipeline's artifact per ref beyond that day, which is about one archive's size per ref.
- **No `cache:`** and no tool cache (Spec 056 §4 step 2).
- **No `environment:`**, so no environment-scoped variable reaches the job: `XPING_HISTORY_TOKEN` and `XPING_GITLAB_TOKEN` are scoped to environments (Spec 043 §7.3). The job uses no secret.

## 4. The install

### 4.1 What the release provides

`release.yml` already publishes the archives (Spec 056 §3.3's names) and `SHA256SUMS`, and attests their provenance with `actions/attest-build-provenance` and `subject-checksums`. That attestation is stored in GitHub's attestation API. It is not a release file, and reading it through the API (`gh attestation verify` without `--bundle`) needs a GitHub token. Without a token, it hits the unauthenticated rate limit of 60 requests per hour per IP, which shared gitlab.com runners would reach quickly.

**Change:** `release.yml` copies the action's `bundle-path` output into `dist/` as **`xping-<version>.intoto.jsonl`** after the "Attest provenance" step, so `gh release create dist/*` publishes it. The file is the Sigstore bundle of the single provenance attestation that covers every file in `SHA256SUMS`. It is signed itself, so it isn't listed in `SHA256SUMS` and has no `.sigstore.json` of its own. With Spec 056 §8.2's immutable releases, it can't be swapped after publishing. `docs/reference/verifying-releases.md` documents it for verifying offline.

Spec 056's action is unchanged: it reads the attestation through the API with the job token.

### 4.2 The verifier

Spec 056 §11 left the choice between cosign and `gh`, and noted that cosign can't make the hosted-runner check. That is confirmed: `cosign verify-blob` (v3.1) has flags for the identity, the issuer and the GitHub workflow claims (`--certificate-github-workflow-*`), but none for the certificate's runner-environment extension (OID `1.3.6.1.4.1.57264.1.11`). Checking that extension by hand would mean parsing the bundle's JSON and the DER certificate in `sh`, which is fragile verification code inside the wrapper.

**`gh`, from a pinned and checksummed download.** `gh attestation verify --bundle <file>` verifies offline against a bundle on disk, and needs no authentication. In `gh`'s source the `--bundle` flag turns the auth check off (`cmdutil.DisableAuthCheckFlag`), and no attestation is fetched from the API. It takes Spec 056 §4 step 5's exact flags, so GitHub and GitLab make the same checks:

```sh
gh attestation verify "<folder>/<archive>" \
  --bundle "<folder>/xping-$VERSION.intoto.jsonl" \
  --repo xping-dev/xping \
  --cert-identity "https://github.com/xping-dev/xping/.github/workflows/release.yml@refs/tags/v$VERSION" \
  --cert-oidc-issuer https://token.actions.githubusercontent.com \
  --source-ref "refs/tags/v$VERSION" \
  --deny-self-hosted-runners
```

`gh`'s Linux release tarball (`gh_<gh>_linux_<amd64|arm64>.tar.gz` from `github.com/cli/cli/releases/download/v<gh>/`) is pinned in the template: the version and one SHA-256 per architecture, as constants at the top of the script. Phase 1 picks a version with `--bundle`, `--source-ref`, `--deny-self-hosted-runners` and `--cert-identity` *(expected: `gh` 2.106.0 or the newest release when phase 1 starts)*. The maintainer who bumps it checks `gh`'s own provenance once (`gh attestation verify <tarball> --repo cli/cli`) and records the digests from `gh`'s checksums file in the MR. After that, the install job trusts the pinned digest and nothing else.

Rejected options:

- **cosign plus our own extension check.** The parsing is fragile and would be logic in the wrapper.
- **cosign without the runner check.** It is weaker than GitHub's install, for no gain.
- **`gh` reading the API.** It needs a GitHub token on every GitLab project, and runs into the rate limit without one.
- **A verifier image.** No official `gh` image exists, and cosign's image has the gap described above.

### 4.3 Steps

In order. Each failure stops the job with §7's message, and nothing later runs.

1. **Inputs and tools.** `version` matches §3.2's pattern and `platform` is in §3.3 (checked again, §3.2). `uname -m` is `x86_64` or `aarch64`. `curl`, `tar`, `gzip` and `sha256sum` are on `PATH`.
2. **Fresh folders.** `folder=$(mktemp -d)`, with `bin` and `tools` inside it. `HOME`, `GH_CONFIG_DIR`, `XDG_CONFIG_HOME`, `XDG_CACHE_HOME` and `XDG_STATE_HOME` point to subfolders of it, so `gh`'s config and its Sigstore trust-root cache start empty. `GH_HOST=github.com`, and `GH_TELEMETRY=false` and `GH_NO_UPDATE_NOTIFIER=1` turn off `gh`'s own telemetry and update check (Spec 056 §4 step 2). `GH_TOKEN`, `GITHUB_TOKEN`, `GH_ENTERPRISE_TOKEN` and `GH_REPO` are unset, so a variable the team defines can't change what `gh` does. Then `rm -rf "$CI_PROJECT_DIR/.xping/bin"`: with `GIT_STRATEGY: none`, a shell or persistent runner may keep an earlier job's files there.
3. **Verifier.** Download the `gh` tarball for `uname -m` (§3.3), check it against the pinned SHA-256, and extract only the entry `gh_<gh>_linux_<arch>/bin/gh` with `--strip-components=2`, so it lands at `<folder>/tools/gh`.
4. **Download.** `curl --fail --silent --show-error --location --proto '=https' --proto-redir '=https' --retry 3 --output <file>` for `<archive>`, `SHA256SUMS` and `xping-<version>.intoto.jsonl`, each from `https://github.com/xping-dev/xping/releases/download/v<version>/<file>`. These are plain release downloads, not API calls, so no token is needed and the API rate limit doesn't apply. `curl` follows GitHub's redirect to its asset storage, over HTTPS only. A missing file is a download failure that names the file.
5. **Checksum.** Spec 056 §4 step 4, unchanged: exactly one `SHA256SUMS` line has `<archive>` as its name field, and it must equal `sha256sum <archive>`.
6. **Provenance.** §4.2's command. This is the proof of origin, the same check GitHub installs make.
7. **Extract.** Only the `xping` entry: `tar -xzf <archive> -C <folder>/bin xping`.
8. **Self-check, when possible.** When `platform` matches the install job's own machine (`x86_64` with `linux-x64`, `aarch64` with `linux-arm64`), the job runs `DOTNET_SYSTEM_GLOBALIZATION_INVARIANT=1 <folder>/bin/xping --version`, and the output must be exactly `<version>` (Spec 056 §4 step 7). The invariant mode is only there because the install image has no ICU. Otherwise the job logs `Self-check skipped: the install job runs on <uname -m>, the binary is for <platform>.` A binary that doesn't run on the consuming image fails at that job's first `xping` call. The version is still bound, because the archive name, its `SHA256SUMS` line and the provenance's tag all carry it.
9. **Publish.** `mkdir -p "$CI_PROJECT_DIR/.xping/bin"`, copy the binary there with mode `0755`, write `XPING_SHA256=<its SHA-256>` to `.xping/bin/install.env` (the dotenv report, §3.4), and print one line: `xping <version> installed and verified (<archive>, sha256 <digest>)`, followed by the `PATH` line to use (§5).

The install job never fetches the repository, runs nothing from the archive before step 8, writes only `<folder>` and `.xping/bin/`, calls no host outside §13's list, and sends nothing about the project or the job.

## 5. Using the binary

`init` writes this (Spec 043 §7.3). The README shows it and links to `docs/reference/ci.md`, as Spec 056 §7 does:

```yaml
include:
  - component: gitlab.com/xping-dev/xping-ci/install@<commit sha> # 1.0.0
    inputs:
      version: 2.0.0

xping-test:
  image: mcr.microsoft.com/dotnet/sdk:10.0
  needs: [xping-install]
  script:
    - |
      : "${XPING_SHA256:?xping-install did not succeed in this pipeline}"
      tracked="$(git ls-files -- .xping/bin)" || { echo "xping: git ls-files failed; the image needs git" >&2; exit 1; }
      test -z "$tracked" || { echo "xping: the repository tracks files in .xping/bin/; remove them" >&2; exit 1; }
      XPING_DIR="$(mktemp -d)"
      cp .xping/bin/xping "$XPING_DIR/xping"
      echo "$XPING_SHA256  $XPING_DIR/xping" | sha256sum -c --quiet -
      chmod 0755 "$XPING_DIR/xping"
      export PATH="$XPING_DIR:$PATH"
    - |
      xping capture -- dotnet test --logger trx
```

Rules the README states and `init` follows:

- **Pin by commit SHA**, with the version in a comment. GitLab resolves a SHA before a tag or a branch, and its docs recommend SHA pins. Partial versions (`@1`) and `~latest` exist in GitLab but aren't used, as with Spec 056 §8.1's "no moving major tag".
- **`needs: [xping-install]` in every consuming job**, together with the job's other `needs` (for example `[xping-install, xping-test]` for `check` and `record`). `needs` downloads only the artifacts of the jobs it lists.
- **The install block comes first** in `script`. It refuses a checkout that tracks files in `.xping/bin/`, copies the binary into a fresh folder, checks it against the install job's `XPING_SHA256`, and puts only that folder on `PATH`. The reasons:
  - `.xping/bin/` is inside the checkout, so an MR can commit files there (`git add -f`). Putting it on `PATH` would let a committed `.xping/bin/git` shadow the image's `git` in a job that holds a token, and a committed `xping` would run when the install failed and no artifact overwrote it. The `git ls-files` check refuses both; GitLab's default clean (`git clean -ffdx`) removes untracked leftovers before artifacts are restored. The fresh folder holds only `xping`.
  - `xping-check` and `xping-record` run `when: always`, also when `xping-install` failed. Then no dotenv variable arrives, and the block's first line stops with `xping-install did not succeed in this pipeline` instead of a `cp` or `xping: not found` error.
  - The digest check catches a stale `.xping/bin/xping` on a runner configured not to clean (`GIT_CLEAN_FLAGS: none`). It is not the defence against the checkout: GitLab ranks project, group, instance and pipeline variables above dotenv variables, so whoever can set an `XPING_SHA256` variable can pass it. Such a person can already change the pipeline; the `git ls-files` check doesn't depend on any variable.
  - `chmod` makes the block independent of whether GitLab's artifacts keep the executable bit.
- GitLab restores artifacts after its own checkout and clean, and before `before_script`. A team's `default: before_script` still runs before the block. Spec 043 §7.3 keeps that `default:` out of the jobs that hold credentials.
- **Credentials only on the consuming job.** The install job holds none (§3.4).
- **History belongs to the CLI.** As Spec 056 §7.
- **SARIF** is not uploaded (Spec 037 §10).

**Self-managed GitLab.** A component can only be referenced from the instance the pipeline runs on. GitLab's documented path is to mirror `xping-dev/xping-ci` into the instance and publish it there as a Catalog project. The include then reads `$CI_SERVER_FQDN/<group>/xping-ci/install@<sha>`. On GitLab 17.9 and later, the alternative is `include: remote:` for the raw `templates/install.yml` at a commit SHA, with `integrity:` set to its SHA-256 and with the same `inputs`. `docs/reference/ci.md` gives both. Either way, the install job still downloads from github.com (§13).

## 6. Threat model

Spec 056 §5 holds, with these changes:

| Threat | Defence |
|---|---|
| A tampered or substituted archive | The same provenance check (§4.2): `release.yml` at `refs/tags/v<version>`, on a GitHub-hosted runner. |
| A tampered provenance bundle | It is a Sigstore bundle. `gh` checks its signature, certificate chain and transparency-log entry against the Sigstore trust root, then the identity, the tag and the runner. A forged bundle fails. A deleted one fails the download. |
| A tampered `gh` | The SHA-256 pinned in the template (§4.2). |
| A compromised component (`xping-dev/xping-ci`) | Users pin it by commit SHA (§5). The project is protected (§9.1). |
| An earlier job plants a binary | The job doesn't fetch the repository, uses a fresh `mktemp` folder and no cache (§4.3 step 2), and removes `.xping/bin/` before writing it. Consuming jobs read only this pipeline's artifact, through `needs`. |
| The checkout plants files in `.xping/bin/` | Consuming jobs refuse a checkout that tracks files there, never put `.xping/bin/` on `PATH`, and copy `xping` into a fresh folder (§5). A committed `xping` or `git` there is never run. `XPING_SHA256` adds a check against stale files but can be overridden by a higher-precedence variable, so it isn't relied on for this. |
| A later script replaces the binary | As Spec 056 §5. In `init`'s layout, only `xping-test` runs repository code, and it holds no credential. The jobs that hold credentials take only `tags` from `default:` (Spec 043 §7.3). |
| A variable redirects the install | Inputs are interpolated, not read from variables (§3.2). `gh`'s environment is reset (§4.3 step 2). URLs are fixed. Proxy variables (`HTTPS_PROXY`) are honoured on purpose: TLS still authenticates github.com, and the provenance check doesn't depend on the network. |
| The install image is changed | It is pinned by digest (§3.4). Its tools are trusted, like a runner's. A shell executor ignores `image:` and uses the host's tools. That works when the host has them, but it isn't tested. |
| Zip slip | One named entry, extracted after verification (§4.3 step 7). |
| Telemetry | None. The only traffic is §13's list. |

## 7. Failures

Each failure ends the job with `exit 1`, after one last line on stderr: `xping install: <message>`. GitLab has no annotations, so the job log is where users look. No value from outside the script is echoed except the checked inputs (§3.2) and the output of `curl` and `gh`. Neither prints credentials, because none are set. These are the job's failures, not Xping's (Spec 056 §6).

| When | Message |
|---|---|
| `version` or `platform` fails the script's own check | `version must be an exact Xping version such as 2.0.0 (there is no 'latest'), and platform one of linux-x64, linux-arm64.` GitLab's input check usually catches this first, when it creates the pipeline. |
| Unknown `uname -m` | `The install job needs an x86_64 or aarch64 runner.` (Fixed text; `uname -m`'s output is not echoed.) |
| A tool is missing | `<tool> is not on PATH; the install job needs the pinned image (shell executors need curl, tar, gzip and sha256sum).` |
| The `gh` download or its checksum fails | `Could not get the pinned GitHub CLI <gh> (<reason>). Re-run the job; if it persists, report it at https://github.com/xping-dev/xping/issues.` |
| A release download fails | `Could not download <file> from the v<version> release of xping-dev/xping: <curl's message>` |
| The checksum differs | Spec 056 §6's message. |
| No single `SHA256SUMS` line | Spec 056 §6's message. |
| Provenance fails | Spec 056 §6's message. `gh`'s output stays in the log above it. |
| No `xping` entry | `<archive> has no xping entry.` |
| `--version` fails or differs | `The installed xping did not report version <version>; its output is in the log above.` |

## 8. Fork merge requests

GitLab runs a fork MR's pipeline in the fork by default, with the fork's configuration (Spec 049 §4.3). The fork includes the same public component and installs the same verified binary. A member of the target project can run the pipeline in the parent instead. The install job then still holds no secret, and the consuming jobs follow Spec 049 §4.3. There is no relay on GitLab (Q8), so the component has nothing to do for forks. That settles the skeleton's `TODO(spec)` "fork merge requests".

## 9. The project and releases

### 9.1 `gitlab.com/xping-dev/xping-ci`

- Public, MIT. Files: `templates/install.yml`, `README.md` (with `## Components` and a `### install` subsection, as GitLab's Catalog expects), `LICENSE.md`, `SECURITY.md` pointing at `xping-dev/xping`'s security reporting, `.gitlab-ci.yml`, and `tests/` (§10; not released with the component).
- Tests live in the project itself. GitLab's documented pattern includes the component at `$CI_COMMIT_SHA` in the project's own pipeline, and the Catalog doesn't forbid it, unlike Spec 056 §8.1's Marketplace rule. So there is no second project.
- Settings: "CI/CD Catalog project" on, and a project description (the Catalog requires both). `main` is protected: MRs only, and pushes allowed for no one. Protected tags `*`: only Maintainers can create them. Merge requests need one approval and a green pipeline. Code-owner approval needs Premium. GitLab for Open Source gives that tier to public projects, and if the project gets it, `CODEOWNERS` covers `templates/`. Maintainers use 2FA.
- Every image in the project's pipeline is pinned by digest. The pipeline includes nothing remote and no other project: only local child-pipeline files under `tests/` and, in them, its own component at `$CI_COMMIT_SHA`.

### 9.2 Versions

- SemVer tags `X.Y.Z` without `v`, as the Catalog expects. The component has its own cadence, and any version of it installs any CLI version (§3.1). The skeleton's "same SemVer as the xping release" is dropped. The first release is `1.0.0`, cut after the CLI's first release so that §10 can run against it.
- A tag pipeline runs §10 and then a `release` job: `registry.gitlab.com/gitlab-org/cli@sha256:<digest>` with the `release:` keyword, `rules: - if: $CI_COMMIT_TAG =~ /^\d+\.\d+\.\d+$/`. The job needs every test job. GitLab publishes a Catalog version only from a `release:` job.
- GitLab releases and tags can't be made immutable the way GitHub's can (Spec 056 §8.2). Tags are protected, and users pin the SHA, which is immutable.
- The release checklist covers: bump the `gh` pin and the image digests when they are out of date (§4.2, §3.4), run §10 green on the candidate SHA, tag, and then hand the SHA and version to Spec 043's `pins.json`.

## 10. Tests (the project's `.gitlab-ci.yml`)

These run on MRs, on `main`, on tags, and weekly from a schedule (so a change on gitlab.com's runners shows up between MRs). They test against the release named in one variable (first: `2.0.0-alpha.1`). Each case that needs an install job runs in its own child pipeline (`trigger: include:` of a local file under `tests/`, `strategy: depend`): `linux-x64`, `linux-arm64` and cross-architecture, three children. Each child is expected to pass, so `strategy: depend` keeps the parent's result honest. Each child includes the component at `$CI_SERVER_FQDN/$CI_PROJECT_PATH/install@$CI_COMMIT_SHA` once, with its own inputs, because one pipeline can't hold two `xping-install` jobs. A child pipeline's source is `parent_pipeline`, which §3.4's rules don't match (nor do tag and plain schedule pipelines), so each child redefines `xping-install: rules: [{ when: on_success }]`, the override §3.4 documents for other layouts.

- **Install and use, both platforms.** `linux-x64` on `saas-linux-small-amd64`, and `linux-arm64` on `saas-linux-small-arm64`, each with a consuming job on `mcr.microsoft.com/dotnet/sdk:10.0@sha256:…` that runs §5's install block and checks that `xping --version` equals the version.
- **Consumer block harness**, on `mcr.microsoft.com/dotnet/sdk:10.0@sha256:…`. Expected failures are tested in a shell, not as failing jobs, so the pipeline stays green. A job extracts §5's install block from the README's example and runs it with `sh` in temporary git repositories: without `XPING_SHA256` it stops with `xping-install did not succeed`; with a tracked `.xping/bin/xping` and `XPING_SHA256` set to that file's digest it stops at the `git ls-files` check; with `git` missing from `PATH` it stops with the `git` message; with a valid binary and digest it puts a fresh folder holding only `xping` on `PATH`. Spec 043's template test checks that `init`'s block is the same text.
- **Cross-architecture.** An amd64 install job with `platform: linux-arm64`, and an arm64 consuming job: the self-check is skipped, and the consuming job runs the binary.
- **Script harness**, on the install image. A job extracts the template's `script` block (`yq` from an image pinned by digest), replaces the two `$[[ inputs.* ]]` placeholders, and runs it with `sh` under test conditions:
  - bad inputs (`latest`, `v2.0.0`, `2.0`, `2.0.0; id`, `2.0.0'; id; '`, platform `win-x64`): each fails with step 1's message, and none runs `id`;
  - no such release (`0.0.0`): fails with the download message;
  - **tamper cases**: a fake `curl` first on `PATH` delegates to the real one and then changes the downloaded archive. With one byte flipped, the checksum fails. With one byte flipped and `SHA256SUMS` rewritten to match, the checksum passes and the provenance check fails. A deleted bundle line fails the provenance check. Each case must fail at its own step, which the test tells apart by message;
  - **a tampered `gh`**: the fake `curl` changes the `gh` tarball, and the job fails at step 3.
- **Lint.** `shellcheck -s sh` on the extracted script (pinned `koalaman/shellcheck-alpine` image). GitLab validates `templates/install.yml` when the children include it.
- **No outbound surprise.** The install runs under `strace -f -e trace=connect`, where the runner allows it *(expected: gitlab.com's runners may deny ptrace; if so, the hosts come from `curl --write-out '%{url_effective}'` and `gh`'s debug log, `GH_DEBUG=api`)*. The connected hosts must match §13's list. This test is informational in phase 2 and recorded in §14.

No test in `xping-dev/xping` runs the component. Spec 043's template tests check the include's SHA pin, the `version` input, `needs: [xping-install]` and §5's install block in the rendered YAML.

## 11. Code changes

| Where | Change |
|---|---|
| `docs/specs/followups/gitlab-component/templates/install.yml` | New: §3, §4, §7. |
| `docs/specs/followups/gitlab-component/templates/check.yml`, `record.yml`, `compact.yml` | Deleted (§3.1). Their contents are `init`'s jobs (Spec 043 §7.3). |
| `docs/specs/followups/gitlab-component/.gitlab-ci.yml` | Rewritten for §10 and §9.2. The `xping-check` smoke job (Spec 039 §13's `--no-such-option` change) goes, because the component runs no command. |
| `docs/specs/followups/gitlab-component/tests/` | New: the three child-pipeline files (§10), the script harness with its fake `curl`, the consumer block harness, and the fixture archive and `SHA256SUMS` for the local tamper cases. |
| `docs/specs/followups/gitlab-component/README.md` | Rewritten for §5: the include, the rules, platforms, overriding `rules` and `tags`, self-managed (§5), what is verified (link to `verifying-releases.md`), and the link to `docs/reference/ci.md`. The `XPING_GITLAB_TOKEN`/`GITLAB_TOKEN` sections go: tokens are `init`'s and `docs/reference/ci.md`'s. The `TODO(spec)` list is settled (image: §3.1; forks: §8). Plus `LICENSE.md` and `SECURITY.md`. |
| `.github/workflows/release.yml` | The "Attest provenance" step gets an `id`. A step after it copies `steps.<id>.outputs.bundle-path` to `dist/xping-$VERSION.intoto.jsonl` (§4.1). The release notes' sentence "Every file has a cosign bundle" is reworded: every file but `xping-<version>.intoto.jsonl`, which is itself a Sigstore bundle. |
| `docs/reference/verifying-releases.md` | Verifying offline with the bundle (`gh attestation verify <file> --bundle xping-<version>.intoto.jsonl --repo xping-dev/xping`, no token needed), and a short section on what the GitLab component checks and that it can't be turned off. |
| `docs/specs/followups/README.md` | The `gitlab-component/` row says "install-only component, Spec 057". |

Then, outside this repository: create the gitlab.com project, copy the folder's contents to its root, apply §9.1's settings, cut `1.0.0` once the CLI's first release has the bundle file, and publish it in the Catalog. Spec 043's `pins.json` gets the component's SHA and version in the same release checklist.

## 12. Changes to other specs

- **Spec 043 §7.3:** `xping-check`, `xping-record` and `xping-compact` run on an explicit .NET SDK image (§5.3's) with the installed binary. The `ghcr.io/xping-dev/xping` image is no longer used (§3.1). Every Xping job has `needs: [xping-install]` and starts its `script` with §5's install block (fresh folder, `XPING_SHA256` check, `PATH`). The jobs that hold credentials (`check`, `record`, `compact`) set `inherit: default: [tags]`, so a team's `default: before_script` (which may run repository code) never runs next to the writer or comment token. §7.6's `pins.json` holds the component's SHA and version, with no image. §14 gains a test for the include, `needs` and `inherit`. §15, §17 and §18 are reworded.
- **Spec 036 §4, §6.4, its decisions table and its conflicts:** the Code Quality artifact is declared by `init`'s `xping-check` and `xping-record` jobs (Spec 043 §7.3), not by a component. The breakdown's Spec 036 entry is updated too.
- **Spec 039 §13 and its conflicts:** the GitLab skeleton's smoke step goes too (§11). Its row is reworded.
- **Spec 041 §7:** the `compact.yml` fixes it listed live in `init`'s `xping-compact` job (Spec 043 §7.3), which already has them. The component has no `compact.yml`.
- **Spec 056 §11:** the cosign question is settled as `gh` with `--bundle` from a pinned download (§4.2). Its O1, decided 2026-12-03, allows the pinned `gh` download.
- **Migration plan, Phase 5:** the `gitlab-component/` row and the "three components" deviation are superseded by this spec.

## 13. Decisions, risks and open points

| Question | Decision |
|---|---|
| Components | One, `install`. No run modes (§3.1). |
| How the binary reaches the jobs | An artifact of the install job, read through `needs` (§3.4, §5). |
| Image for `check`, `record`, `compact` | A .NET SDK image that `init` writes on each job (Spec 043 §7.3), not `ghcr.io/xping-dev/xping`: that image can't be verified before it is pulled, and a digest pin is version-coupled or circular (§3.1). |
| Verifier | A pinned, checksummed `gh` with `--bundle`, making Spec 056's exact checks (§4.2). Not cosign. |
| Provenance without a GitHub token | `release.yml` publishes the attestation bundle as `xping-<version>.intoto.jsonl` (§4.1). |
| Verification off switch | None (§3.2). |
| Cache | None. The artifact lives for 1 day, within one pipeline (§3.4). |
| Platforms | `linux-x64`, `linux-arm64` (§3.3). |
| Self-managed | Mirror the project, or use `include: remote:` with `integrity:` (§5). |
| Versioning | `X.Y.Z` tags, independent of the CLI, pinned by SHA (§9.2). |
| Tests | In the project, using the component at `$CI_COMMIT_SHA` (§10). |
| New diagnostics or exit codes | None (§7). |

Hosts the install job contacts (allowed by Spec 056 O1 and AGENTS.md):

- `github.com`, for the release downloads of `xping-dev/xping` and `cli/cli`;
- GitHub's release-asset storage host that `github.com` redirects to *(expected: `release-assets.githubusercontent.com` or `objects.githubusercontent.com`; §10 records it)*;
- Sigstore's TUF repositories, which `gh` loads into the fresh cache: `tuf-repo-cdn.sigstore.dev` and, if `gh` also loads GitHub's own root, `tuf-repo.github.com` *(expected)*.

There is no `api.github.com`. Besides that, the runner pulls the pinned image from Docker Hub (or from its configured mirror). That is the runner's own traffic, as with any job image, and not the script's.

Open points:

- ~~**O1. Spec 056 O1**~~ **Decided by the user, 2026-12-03 (Q31):** the install integrations may fetch `xping-dev/xping`'s release, the Sigstore trust roots, and the pinned, checksummed `gh` from `github.com/cli/cli`, sending no customer data and no GitHub token. That covers this spec as written; the hosts are the list above.
- **O2. Project path.** Recommended: `gitlab.com/xping-dev/xping-ci`, as in the skeleton. It needs the `xping-dev` group on gitlab.com, which hasn't been created yet. Check it when the project is created.

Risks:

- **GitHub becomes a dependency of every GitLab pipeline.** If GitHub is down, Xping's jobs fail before the tests run. Accepted, as in Spec 056: a team that wants independence installs the `dotnet tool` in its toolchain image.
- **The `gh` pin goes stale.** If the pinned `gh` can't read a newer bundle format or trust root, every install fails. The weekly schedule (§10) catches this, and the fix is a pin bump. `gh`'s TUF client follows root rotations itself.
- **Docker Hub limits.** Anonymous pulls are rate-limited per IP. gitlab.com's runners use a mirror *(expected)*. A self-managed runner without one may hit the limit, and its admin configures a mirror.
- **The artifact expires** after 1 day (§3.4). A late retry needs the install job retried first, and the README says so.
- **A consuming image without glibc, ICU or `git`** fails at its first `xping` call (§3.3). `docs/reference/ci.md` lists what the image needs.
- **Smoke tests need a release that has the bundle file** (§4.1). Until one exists, phase 2 waits.

## 14. Results

Filled in by phase 2 against the first release: the hosts that §10's trace saw, whether `gh attestation verify --bundle` runs with no token and makes no API call,  the exact asset storage host, and whether the gitlab.com runners use a Docker Hub mirror. Until then every *(expected)* is open.

## 15. Conflicts found while writing this spec

- **The breakdown's scope** listed three components, a pinned image digest, a `compact.yml` rule, Code Quality artifacts and an MR comment token input. The component installs only (§3.1). The rest are `init`'s jobs (Spec 043 §7.3), which already have them. The entry is updated.
- **Spec 043 §7.3** ran `check`, `record` and `compact` on "Spec 057's pinned `ghcr.io/xping-dev/xping` image". A digest pin of that image can't follow the `version` input (§3.1). Updated: they use an explicit .NET SDK image and the installed binary.
- **Spec 056 §11** offered cosign with a runner check made "itself", or `cosign verify-blob-attestation`. The first is parsing logic in the wrapper. The second needs the attestation as a file, and that file is what §4.1 adds, after which `gh --bundle` reads it with Spec 056's exact flags. `gh` was chosen.
- **The skeleton** mapped the token to `GITLAB_TOKEN`, split `args` on spaces, ran an unverified image by tag, ran `compact` on `schedule` only, and tagged the component with the CLI's version. §3, §5 and §9.2 replace each of these.
- **Specs 036, 039 and 041** named the component as the owner of Code Quality artifacts, a smoke step and `compact.yml`. Updated (§12).
- **Breakdown dependencies** (038, 040, 041, 049) don't apply to an install-only component. It needs Spec 056's contract and the first release. Updated.

## 16. Implementation phases

Built on `feat/spec-057-gitlab-component` off `main`, one branch per phase (`phase/spec-057-gitlab-component/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Component | `1-component` | §3–§10 in `docs/specs/followups/gitlab-component/`; the `release.yml` bundle step (§4.1); `verifying-releases.md`; the `followups/README.md` row | `shellcheck -s sh` on the extracted script and a YAML parse of every file, run locally and noted in the PR; the harness's bad-input and tamper cases run locally against a fixture archive (the provenance case needs phase 2); `release.yml`'s dry run still green | — (O1 decided) |
| 2. Publish | `2-publish` | The gitlab.com project created with §9.1's settings; §10 green against the first release that has the bundle file; §14 filled in; `1.0.0` released in the Catalog; the SHA handed to Spec 043's `pins.json` | §10 | 1 (CLI `v2.0.0-alpha.1` released with the bundle file) |

Done when `dotnet build` is clean and `dotnet test` passes in this repository (unchanged code), §10 is green in the gitlab.com project for the released SHA, and §14 has a result for every *(expected)*.
