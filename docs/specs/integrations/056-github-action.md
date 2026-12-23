---
spec: "056"
status: done
depends_on: []
---

# Spec 056: GitHub Action (`xping-dev/action`)

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-056-github-action) (pre-spec §9 "Distribution", R6, §11.10). This file says exactly what to build.
> Contract: a composite action that installs one pinned, verified Xping release and runs nothing (§3). Its inputs and outputs (§3.2), the install contract Specs 057 and 058 mirror (§4), the threat model (§5), its own repository and release (§8). Code: `action.yml`, `install.sh` and `verify.sh` in `docs/specs/followups/action/`, copied to the new public repository `xping-dev/action` (§10). One change in this repository: `release.yml` also publishes the provenance bundle as a release file (§8.2).
> No new diagnostic, exit code, config key, package or public schema. The CLI is not changed. The action's own failures are failed steps with an `::error::` annotation (§6), never Xping exit codes: the CLI never ran.
>
> **O1 decided by the user, 2026-12-03:** AGENTS.md's outbound rule governs the CLI at runtime. The install step may fetch Xping's own public release and its verification material from §12 O1's fixed hosts, and sends no customer data. AGENTS.md says so.

## 1. Summary

GitHub users get Xping through this action. It is the only way `init`'s templates (Spec 043 §7.2) and the fork relay (Spec 051 §7.2) put `xping` on a runner.

It does one thing: **install**. For an exact version it downloads the release archive for the runner from `xping-dev/xping`'s GitHub release, checks it against `SHA256SUMS`, verifies its build provenance (built by `release.yml` from the tag `v<version>` on a GitHub-hosted runner), extracts the binary, checks that it reports the version asked for, and puts it on `PATH`. Commands then run as plain `run:` steps, so the workflow shows what runs and with which credential.

Rules of thumb: **no logic in the wrapper** (pre-spec §9): it chooses no command, reads no repository file, maps no token for Xping. **Verify before running anything**: nothing from the archive runs before both checks pass. **One source**: the GitHub release of `xping-dev/xping` for the tag `v<version>`, no mirror, no `latest`, no cache.

## 2. Conventions

"The action" is `xping-dev/action`. "The CLI" is the `xping` binary. A "release" is a GitHub release of `xping-dev/xping` created by `.github/workflows/release.yml` (migration plan, Phase 4). "Runner" is the machine the job runs on, hosted or self-hosted. Cells marked *(expected)* are checked by §9's smoke workflow against the first real release and recorded in §13.

## 3. The action

### 3.1 Shape

**Composite**, `using: composite`, one bash step that runs `install.sh` from `$GITHUB_ACTION_PATH`. Not JavaScript: no Node runtime to follow through deprecations, no bundled `node_modules` to audit, and the scripts are readable in the repository as they run. Not Docker: Docker actions run only on Linux and can't put a binary on the job's `PATH`.

**Install only.** No `command` input, no `capture`, `check`, `record` or `compact` mode. The skeleton's run modes are removed:

- `capture` wraps the team's test command inside their test job (Spec 080); an action step can't wrap another step.
- A run mode needs the action to split arguments (the skeleton's `args`, split on spaces, breaks quoting), map tokens and forward exit codes: logic that belongs to the CLI and the workflow.
- `init`'s templates and the relay need the binary in several jobs with different credentials; one install step per job, then plain steps, keeps every credential visible on the step that uses it (Spec 043 §7.1).

A run mode can be added later without breaking anything (an optional input); not planned (§12, O2).

### 3.2 Inputs and outputs

| Input | Required | Default | |
|---|---|---|---|
| `version` | yes | | Exact version of the CLI without `v` or build metadata, matching `^[0-9]+\.[0-9]+\.[0-9]+(-[0-9A-Za-z.-]+)?$` (the shape of `release.yml`'s tags; looser than SemVer's grammar, which is harmless: a version with no release fails at the download). No `latest`, no ranges: the version is pinned in the workflow, and Dependabot or `init` changes it in a reviewed commit. |
| `token` | no | `${{ github.token }}` | Token `gh` uses for the release download (§4 step 3). The provenance check reads a release file, not the API, and runs without it. Read-only use; never passed to the CLI. |

| Output | |
|---|---|
| `version` | The installed version, equal to the input (§4 step 7 checks it). |
| `path` | Absolute path of the folder holding `xping` (`xping.exe` on Windows), also prepended to `PATH` for later steps. |

No other input: no checksum override, no skip-verification flag, no alternative repository or URL, no mirror. A switch that turns verification off would be the first thing an attacker who can edit the workflow uses; one that can't be turned off costs nothing to a team that can't reach github.com, since such a team can't download the release either.

Inputs reach the script only through `env:` (never `${{ }}` inside `run:`), so a value can't inject shell (zizmor `template-injection`).

### 3.3 Supported runners

| `runner.os` / `runner.arch` | Archive |
|---|---|
| `Linux` / `X64` | `xping-<version>-linux-x64.tar.gz` |
| `Linux` / `ARM64` | `xping-<version>-linux-arm64.tar.gz` |
| `Windows` / `X64` | `xping-<version>-win-x64.zip` |
| `macOS` / `ARM64` | `xping-<version>-osx-arm64.tar.gz` |

The names are `release.yml`'s. Any other pair fails (§6). The Linux builds need glibc. A stock Alpine `container:` job has no `bash` or `gh` and fails before step 1 or at its `gh` check; one that adds both fails at step 7, whose message names glibc.

Tools the runner needs: `bash`, `gh`, `tar` (Linux, macOS) or `pwsh` (Windows), and `sha256sum` or `shasum`. GitHub-hosted runners have them (§13). A self-hosted runner without `gh`, or with a `gh` older than the flags in §4 step 5 need, fails at step 1 with the minimum version: **`gh` 2.102.0**, the first release with every flag of §4 step 5 and no known security bug in the commands §4 uses. `--source-ref` came last, in 2.68.0, but up to 2.92.0 `gh attestation` sent the authorization header to the TUF hosts (GHSA-8xvp-7hj6-mcj9), which §5 rules out, and up to 2.101.0 `--source-ref` ignored case (GHSA-4mq3-hpgx-9cx8) and `gh release download` could write through symlinks (GHSA-39wj-f2f4-978v). A later advisory on these commands raises the minimum in the action's next release. Phase 2 confirms it on the runners and records it in §13.

## 4. The install contract

The steps, in order. Each failure stops the step with §6's message; nothing later runs. Specs 057 and 058 follow the same contract with their own tools (§11).

1. **Inputs and tools.** `GITHUB_SERVER_URL` is `https://github.com`, so a GHES or GHE.com job's token never goes to github.com (§12); `version` matches §3.2's pattern; the runner is in §3.3; `gh` is on `PATH` and reports at least the minimum version. `gh` is first called after step 2's folder exists, so even `gh --version` never uses the runner's home.
2. **Fresh folder.** `mktemp -d "$RUNNER_TEMP/xping-XXXXXX"`. Never a shared or earlier folder: a self-hosted runner's leftovers are not trusted. No `actions/cache` or tool cache either, so no earlier job can leave an `xping` binary for a later one. `gh`'s own state goes there too: the step sets `GH_CONFIG_DIR`, `XDG_CONFIG_HOME`, `XDG_CACHE_HOME` and `XDG_STATE_HOME` to subfolders of this folder, so its config and the Sigstore trust-root cache are neither read from nor left in the runner's home. `GH_TELEMETRY=false` and `GH_NO_UPDATE_NOTIFIER=1` turn off `gh`'s own telemetry and update check, and `GH_REPO`, `GH_DEBUG`, `DEBUG`, `GITHUB_TOKEN`, `GH_ENTERPRISE_TOKEN` and `GITHUB_ENTERPRISE_TOKEN` are unset. The cost is one download per job, about the size of one archive; GitHub's release download count then roughly tracks CI runs, the public adoption signal of pre-spec §11.10.
3. **Download.** `gh release download "v$VERSION" --repo xping-dev/xping --pattern "<archive>" --pattern SHA256SUMS --pattern "xping-$VERSION.intoto.jsonl" --dir "<folder>"`, with `GH_TOKEN` from `token` and `GH_HOST=github.com`, so a runner's `GH_HOST` or `GH_REPO` can't point it elsewhere. No release: `gh` fails. `gh` exits 0 when at least one pattern matched, so the step then checks that `<archive>`, `SHA256SUMS` and the bundle all exist in the folder; a missing one is the same download failure (§6), naming the missing file. This is the token's only use: `GH_TOKEN` is unset right after it.
4. **Checksum.** `SHA256SUMS` lists every release file, one per line; exactly one line must have `<archive>` as its name field (`<64 lowercase hex>  <archive>`), other lines are ignored; the archive's SHA-256 (`sha256sum`, else `shasum -a 256`) must equal it. This catches a corrupt or truncated download with a clear message. It doesn't prove origin: both files come from the same release.
5. **Provenance.** The proof of origin:
   ```sh
   gh attestation verify "<folder>/<archive>" \
     --bundle "<folder>/xping-$VERSION.intoto.jsonl" \
     --repo xping-dev/xping \
     --cert-identity "https://github.com/xping-dev/xping/.github/workflows/release.yml@refs/tags/v$VERSION" \
     --cert-oidc-issuer https://token.actions.githubusercontent.com \
     --source-ref "refs/tags/v$VERSION" \
     --deny-self-hosted-runners
   ```
   It reads the SLSA build provenance attestation that `release.yml` made for every file in `SHA256SUMS` (`actions/attest-build-provenance` with `subject-checksums`) from the bundle the release ships (§8.2), checks that the bundle names the archive's digest, and checks it was signed for that workflow, at that tag, on a GitHub-hosted runner. The bundle is a Sigstore bundle: `gh` checks its signature, certificate chain and transparency-log entry against the Sigstore trust root, so a forged or edited one fails, and a missing one fails step 3. With `--bundle`, `gh` makes no API call and needs no token (Spec 057 §4.2), so the attestations API and the storage it links to are not contacted (§12 O1). An archive uploaded by hand, built by another workflow, built from another tag or on a self-hosted runner fails. The identity is the one `docs/reference/verifying-releases.md` gives for cosign (the flag set is accepted together: phase 1 ran it with `gh` 2.106.1 on alpha.1's four archives, and phase 2 again with `--bundle`, against alpha.1's attestation fetched with `gh attestation download`, with no token and no login; §9 repeats it on every OS). `gh`, not cosign: `gh` is on every hosted runner and verifies the same Sigstore-backed attestation (migration plan, Phase 5 deviation). The bundle, not the API, since the user's decision of 2026-12-22 (§12): one fewer host, and the same check Specs 057 and 058 make.
6. **Extract.** Only the binary entry (`xping`, or `xping.exe` from the zip), into `<folder>/bin`. Not `LICENSE` or `README.md`, and never every entry: a verified archive is trusted, but naming the one entry costs nothing and leaves no path a crafted entry could reach. `tar -xzf <archive> -C <folder>/bin xping`; on Windows a `pwsh` one-liner that opens the zip with `System.IO.Compression.ZipFile` and extracts the `xping.exe` entry alone.
7. **Self-check.** `<folder>/bin/xping --version`, with one trailing `\r` removed (the Windows binary may end lines with CRLF), must print exactly `$VERSION` (`release.yml`'s smoke test checks the same for linux-x64 and osx-arm64 only; §9's `windows-latest` and `ubuntu-24.04-arm` jobs are the first run of the win-x64 and linux-arm64 builds). This catches a binary that doesn't run on this runner (musl, wrong architecture) before a later step fails less clearly. `GH_TOKEN` was unset after step 3, so the binary never sees it, and `DOTNET_BUNDLE_EXTRACT_BASE_DIR` points into the folder, so .NET unpacks nothing elsewhere.
8. **Publish.** Append `<folder>/bin` to `$GITHUB_PATH`; write the outputs `version` and `path`; print one line: `xping <version> installed and verified (<archive>, sha256 <digest>)`.

What the install step never does: run anything from the archive before step 7, read the workspace or any repository file, write outside `$RUNNER_TEMP` except the two `GITHUB_*` files (`gh`'s config and cache included, step 2), call any host other than §12 O1's list, or send anything about the repository or job.

## 5. Threat model

| Threat | Defence |
|---|---|
| A tampered or substituted archive in the release (a stolen maintainer token uploads a new asset) | Provenance bound to `release.yml` at `refs/tags/v<version>` on a hosted runner (§4 step 5). A hand upload has no such attestation, and a hand-edited bundle fails its Sigstore signature. Immutable releases on `xping-dev/xping` (§8.2) also stop asset swaps and tag moves after publishing. |
| A moved tag or a re-cut release | `--source-ref` binds the attestation to the tag; immutable releases forbid moving it. A re-cut from another commit at the same tag needs the release workflow itself to run again, which only a maintainer with the `release` environment can. |
| A compromised action (`xping-dev/action` itself) | Users pin it by commit SHA (`init` writes the SHA, Spec 043 §7.6). The action's repository is protected like the CLI's (§8.1); its releases are immutable. |
| An earlier job or step plants a binary | Fresh `mktemp` folder, no cache (§4 step 2). The checking tools (`gh`, `tar`, `sha256sum`/`shasum`, `pwsh`, `bash`) are the runner's and are trusted, not verified: an install can't be safer than the runner it runs on. A persistent self-hosted runner that also runs PR jobs lets PR code replace them, so such runners are outside this model; the README recommends GitHub-hosted or ephemeral runners for `record` and `compact`, the jobs that hold the writer credential. Within one job, steps before the install can change `PATH` or `gh`; the templates put the install right after checkout and before any step that runs repository code (§7). After the install, a later step in the same job can replace the binary; in `init`'s layout only the test job runs repository code after the install, and the writer credential and the comment token never share a job with it (Spec 043 §7.1). |
| Input injection | Inputs via `env:` only (§3.2); `version` shape-checked before use; archive names built from the fixed table (§3.3). |
| The token leaks | It goes to `gh` only, as `GH_TOKEN` in the install step's env, for the download alone (§4 step 3); never to `$GITHUB_ENV`, the CLI or the log. The calls need no permission on a public repository; a job with `permissions: {}` installs (§13). In the relay's privileged job (Spec 051 §7.2) the token has `pull-requests: write`, which `gh` doesn't use for these reads. |
| Zip slip, oversized entries | One named entry extracted (§4 step 6), after verification. |
| Telemetry | None. `gh`'s own telemetry and update check are turned off (§4 step 2). The only traffic is §12 O1's list, for the pinned version. |

## 6. Failures

Each is a failed step: an `::error title=xping install::<message>` annotation, then `exit 1`. These are the action's, not Xping's: `docs/reference/exit-codes.md` describes the CLI, which never ran, and a workflow reads the step's outcome, not a code. No `exit-code` output.

| When | Message |
|---|---|
| `version` empty or not matching §3.2's pattern | `version must be an exact Xping version such as 2.0.0; there is no 'latest'.` The value is not echoed: a newline in it would start a workflow command. Every annotation is built from fixed text and values already checked (§3.3, the pattern), plus `gh`'s message with `%`, `\r` and `\n` escaped as `%25`, `%0D`, `%0A`. |
| Job not on github.com (`GITHUB_SERVER_URL`) | `This action installs only in jobs on github.com. On GitHub Enterprise, install Xping by hand: https://github.com/xping-dev/xping/blob/main/docs/reference/verifying-releases.md` |
| Runner not in §3.3 | `No Xping build for <os>/<arch>. Builds: Linux X64, Linux ARM64, Windows X64, macOS ARM64.` |
| `gh` missing or too old | `The GitHub CLI (gh) <minimum> or later is needed to verify the download; it is preinstalled on GitHub-hosted runners.` |
| Download fails | `Could not download <archive>, SHA256SUMS and xping-<version>.intoto.jsonl from the v<version> release of xping-dev/xping: <gh's message>` |
| Digest differs from its `SHA256SUMS` line | `<archive> does not match SHA256SUMS of v<version>; the download is corrupt. Re-run the job.` |
| No `SHA256SUMS` line for the archive, or several | `SHA256SUMS of v<version> has no single entry for <archive>. The release is malformed; report it at https://github.com/xping-dev/xping/issues.` |
| Attestation fails | `<archive> has no valid build provenance from xping-dev/xping's release workflow at v<version>. Do not use it; report it at https://github.com/xping-dev/xping/security.` |
| No binary entry | `<archive> has no <xping or xping.exe> entry.` |
| `--version` fails or differs | `The installed xping did not report version <version>; its output is in the log above. On Linux, Xping needs glibc; Alpine containers are not supported.` The binary's output and exit code are printed as plain log lines before the annotation, never inside it. |

`gh`'s own message is included only for the download, where it says which asset or release is missing; it holds no secret. The attestation failure keeps `gh`'s output in the log above the annotation.

## 7. Use in workflows

The action's README shows the install step and points at the full layout instead of repeating it: `xping init` writes it (Spec 043 §7.2), and `docs/reference/ci.md` documents it with the permissions per job. One source, so the two can't drift.

```yaml
      - uses: actions/checkout@<sha> # vX
        with:
          persist-credentials: false
      - uses: xping-dev/action@<sha> # v1.0.0
        with:
          version: '2.0.0'
      - run: xping capture -- dotnet test
```

Rules the templates follow and the README states:

- **Install early.** Right after checkout (and toolchain setup actions), before any step that runs repository code.
- **One install per job.** Jobs don't share `PATH`; each job installs its own.
- **Credentials on the `xping` step only.** `GITHUB_TOKEN`, `XPING_HISTORY_TOKEN` and others are mapped in the step that runs `xping`, never on the install step (Spec 043 §7.2). The `record` and `compact` examples use the writer credential from the `xping-history` environment, never `contents: write` with the job token (Q7). This replaces the skeleton README's `record` example.
- **History is the CLI's.** No step fetches the history branch: `check`, `record` and `compact` fetch it themselves (Spec 026 §5) with their own credentials.
- **SARIF upload** is the workflow's step (`github/codeql-action/upload-sarif`, `security-events: write`), shown in `docs/reference/sarif.md` (Spec 037 §10). The action doesn't upload.
- **Fork PRs** get the step summary from `check`; the comment comes through Spec 051's relay, which installs with this action in its trusted job.

## 8. Repositories and releases

### 8.1 `xping-dev/action`

- Public, MIT, `action.yml` at the root (the Marketplace needs it there). Files: `action.yml`, `install.sh`, `verify.sh` (step 3's file check and steps 4–5, callable alone for §9's tests), `tests/tamper.sh`, `.github/workflows/test.yml` and `lint.yml` (§9), `README.md`, `LICENSE`, `SECURITY.md` pointing at `xping-dev/xping`'s reporting, `.github/dependabot.yml`, `CODEOWNERS`, `.gitattributes` (LF line ends for `*.sh`, or a Windows checkout breaks them).
- Tests and lint (§9) live in the same repository, in `.github/workflows/`, and run the action at the commit under test as `uses: ./`. The spec first put them in a second repository because the Marketplace's publishing requirements forbade workflow files in an action's repository; phase 2 found that rule gone (GitHub's publishing page, 2026-12-18, only advises keeping the repository to what the action needs, and listed actions such as `zizmorcore/zizmor-action` carry workflows). The ruleset on `main` requires `test.yml`'s and `lint.yml`'s jobs, so every PR and every release candidate has them green.
- Workflows: `permissions: {}` at the top, each job asks for what it uses; every `uses:` pinned by SHA; checkouts with `persist-credentials: false`.
- Ruleset on `main`: PRs only, code-owner review, §9's jobs required. Ruleset on tags `v*`: no updates, no deletions.
- Releases: SemVer tags `vX.Y.Z` of the action, its own cadence (any action version installs any CLI version: the CLI version is an input). Immutable releases on. **No moving major tag** (`v1`): users pin by SHA, Dependabot proposes updates, and a moving tag is the kind of reference zizmor's `unpinned-uses` flags. First release `v1.0.0`, cut after the CLI's first release so the smoke test runs against it.
- Marketplace: listed from the first release as **"Xping test guard"** (`name:` in `action.yml`; §12, O3), category "Code quality" and "Testing", `branding` as the skeleton has it.

### 8.2 `xping-dev/xping`

`release.yml` already produced per-RID archives with the names in §3.3, `SHA256SUMS`, and one provenance attestation covering every file. **Change:** the "Attest provenance" step gets the id `provenance`, and a step after it copies its `bundle-path` output to `dist/xping-$VERSION.intoto.jsonl`, so `gh release create dist/*` publishes it. The file is the Sigstore bundle of that attestation. It is signed itself, so it comes after the checksums and the cosign loop: it isn't in `SHA256SUMS` and has no `.sigstore.json`. The release notes say so. This is the change Spec 057 §4.1 specified; it moved here when the action switched to the bundle (§12). `v2.0.0-alpha.1` predates it, so §9 runs against `v2.0.0-alpha.2`, the first release with the file. One repository setting is added: **immutable releases** on. It was meant to come before the first tag; it was found on when phase 1 started (2026-12-17), but `v2.0.0-alpha.1` predates it and stays mutable, since the setting isn't retroactive. `gh release create` with assets publishes the release only after the uploads: `v2.0.0-alpha.2` was published immutable with every asset (§13). The migration plan's Phase 4 setup list has the step.

## 9. Tests

`test.yml` (in `xping-dev/action`, §8.1), on PRs, pushes to `main`, `workflow_dispatch` and a weekly `schedule` (so a `gh` change on hosted runners shows between PRs), against the release named in one env value at the top (first: `2.0.0-alpha.2`, the first with the bundle):

- **Install, 4 OSes** (`ubuntu-latest`, `ubuntu-24.04-arm`, `windows-latest`, `macos-latest`): the action at the commit under test (`uses: ./`), then a separate step checks `xping --version` from `PATH` and both outputs.
- **No permissions:** the install in a job with `permissions: {}` (§5).
- **Bad inputs fail** (`continue-on-error`, then the outcome is checked): `version: latest`, `version: v2.0.0`, `version: 2.0`, `version: '2.0.0; id'`, and `version: 0.0.0` (no such release).
- **`tests/tamper.sh`** holds the next two items and also runs locally: `tests/tamper.sh <action folder> <version> [<release folder>]`. It runs `verify.sh` without a token.
- **Missing files:** the post-download check lives in `verify.sh` too (it takes the folder and the archive name, like the checksum step). With the archive, `SHA256SUMS` or the bundle missing, it fails with the download message naming that file.
- **Tamper tests** with `verify.sh` on the downloaded files: one byte flipped (checksum fails); one byte flipped and `SHA256SUMS` rewritten to match (checksum passes, provenance fails); an archive the bundle doesn't name; one character of the bundle's signature changed; an empty bundle. Each must fail in its own step, by message.
- **No outbound surprise** (Linux): the install runs under `strace`, and the job summary lists the host names it looked up (from its DNS queries, since `connect` shows only addresses) and the addresses it connected to, to compare with §12 O1's list. Informational, recorded in §13; a required check only if it proves stable.

`lint.yml`: `actionlint`, `zizmor --persona=auditor` and `shellcheck` on the scripts, all clean (breakdown acceptance). The release checklist requires both workflows green for the commit being tagged.

No test in `xping-dev/xping` runs the action. Spec 043's template tests check the `uses:` pin and the `version` input in the rendered YAML; Spec 051 phase 3's real run uses the action.

## 10. Code changes

| Where | Change |
|---|---|
| `docs/specs/followups/action/action.yml` | Install only (§3): inputs `version`, `token`; outputs `version`, `path`; one step running `install.sh` with inputs in `env`. The `command`, `results` and `args` inputs, the run step and the `exit-code` output go. |
| `docs/specs/followups/action/install.sh`, `verify.sh` | New: §4, §6. `set -euo pipefail`, shellcheck-clean. |
| `docs/specs/followups/action/README.md` | Rewritten for §7: install example, the rules, supported runners, what is verified and how to check it by hand (link to `verifying-releases.md`), link to `docs/reference/ci.md`. The `record` example with `contents: write` goes (Q7). |
| `docs/specs/followups/action/.github/dependabot.yml`, `CODEOWNERS`, `SECURITY.md`, `LICENSE`, `.gitattributes` | §8.1. The skeleton's `.github/workflows/test.yml` (the `--local` → 69 smoke step) is replaced by §9's: the action no longer runs commands. |
| `docs/specs/followups/action/.github/workflows/test.yml`, `lint.yml`, `tests/tamper.sh` | New: §9. |
| `.github/workflows/release.yml` | The bundle step and the release-notes sentence (§8.2). |
| `docs/reference/verifying-releases.md` | A short section: what the GitHub Action checks (§4 steps 4–5) and that it can't be turned off; verifying with the bundle, without a token. |
| `docs/specs/followups/README.md` | The `action/` row says "install-only action, Spec 056". |
| `docs/specs/migration-plan.md` Phase 4 setup list | One step: enable immutable releases (§8.2). |

Then, outside this repository: create `xping-dev/action`, copy the folder's contents to its root, apply §8.1's settings, cut `v1.0.0` once the CLI's first release exists, list it on the Marketplace. Spec 043's `pins.json` gets the action's SHA and version in the same release checklist.

## 11. Changes to other specs

- **Spec 057:** its install job (Spec 043 §7.3) follows §4 with GitLab's tools: the same source, version rule, checksum, one named entry, the `--version` check, no cache across pipelines. Neither `gh` nor cosign is on GitLab images, so the verifier comes from a pinned image digest (for example the `ghcr.io/xping-dev/xping` image's, or cosign's own image) or a pinned, checksummed download; Spec 057 picks one and names its hosts in its §13. With `cosign verify-blob` and the release's `.sigstore.json` bundle it binds the certificate identity (`release.yml` at `refs/tags/v<version>`) and issuer; `--deny-self-hosted-runners` has no flag there, so Spec 057 checks the certificate's runner-environment extension (`github-hosted`) itself or verifies the SLSA attestation instead (`cosign verify-blob-attestation`), and says which. It downloads from github.com, not from the CI provider, so §12 O1 applies to it too. Breakdown entry updated. *Settled in Spec 057 §4.2:* a pinned, checksummed `gh` with `gh attestation verify --bundle` on a provenance bundle that `release.yml` now publishes, with this section's exact flags; no cosign.
- **Spec 058:** the task follows §4 the same way (Node task runtime; cosign or `gh`, whichever the task can ship pinned). Same O1 note. Breakdown entry updated. *Settled in Spec 058 §3.1 and §4.2:* a Node 24 task with no runtime dependencies, using Spec 057's pinned `gh` with `--bundle` and §4 step 5's exact flags; hosts in its §13.
- **Specs 057 §4.3 and 058 §4.3:** both set `GH_TELEMETRY=false` and `GH_NO_UPDATE_NOTIFIER=1` for their `gh`, as §4 step 2 does.
- **Spec 039 §13:** its row for `docs/specs/followups/action/.github/workflows/test.yml` (the `--local` smoke step) is dropped; this spec replaces that file. The GitLab row went with Spec 057 (install only).
- **Spec 035 §17, Spec 047 §12 and its out-of-scope list, Spec 007 §10 and §17:** they named Spec 056 as the owner of the workflow templates, the `comment` job's permissions or the first release tag; those are Spec 043's, Spec 051's and the migration plan's. Reworded.
- **Spec 051 §7.2 and §10, Spec 043 §15:** the relay template passed `command: install`, and Spec 043 described an install mode selected by `command`. The action has no `command` input; the input is removed from the template and the wording updated.
- **Spec 043 §7.2:** the install step comes right after checkout and toolchain setup actions, before any step that runs repository code (§5), and §14's template tests check the order. Its install-mode wording becomes install-only (§16, §18, §19).
- **Spec 039 §15** and the migration plan's Phase 5 row: the action's smoke step and skeleton description. Updated.

## 12. Decisions, risks and open points

| Question | Decision |
|---|---|
| Composite, JavaScript or Docker | Composite bash (§3.1). |
| Run modes (`check`, `record`, …) | None; install only (§3.1). The breakdown's run modes and "history fetch step" are dropped: commands are plain steps, and the CLI fetches history itself. |
| How the binary is verified | `SHA256SUMS`, then `gh attestation verify --bundle` bound to workflow, tag and hosted runner (§4). No off switch. |
| Attestation source | **Decided by the user, 2026-12-22:** the bundle the release ships (§8.2), not the attestations API. §9's first trace showed that the API path also downloads the bundle from a storage host GitHub picks (`tmaproduction.blob.core.windows.net`), outside §12 O1's list. The bundle removes that host and the API lookup, and matches Specs 057 and 058. |
| Cache | None (§4 step 2). |
| Where it downloads from | The GitHub release of `xping-dev/xping` only; no input changes it. |
| Action versioning | Immutable `vX.Y.Z` releases, no moving major tag, users pin by SHA (§8.1). |
| GitHub Enterprise Server, GHE.com | Out of scope: `GH_HOST` is fixed to `github.com`, and such a job's token is not github.com's. Step 1 stops before any `gh` call, so the token never leaves for github.com. A GHES team installs by hand (`verifying-releases.md`) until asked. |
| `container:` jobs | Supported when the image has §3.3's tools and glibc; not tested. |
| New diagnostics or exit codes | None (§6). |

Open points:

- ~~**O1. The install step's outbound traffic**~~ **Decided by the user, 2026-12-03, as recommended (Q31):** AGENTS.md's outbound rule governs what the `xping` CLI does at runtime; this spec doesn't change the CLI. The install integrations (this spec, 057, 058) may download Xping's own public release and what verifying it needs, from fixed, pinned sources only, and send no customer data (no repository contents, results or tokens beyond the job token below); AGENTS.md's Hard rules say so. Same model as any `setup-*` action. The install step contacts `api.github.com` (the release lookup), `github.com` and GitHub's release-asset storage host (`gh` follows the download redirect), and the TUF repositories of the two Sigstore trust roots `gh` loads: the public-good one (`tuf-repo-cdn.sigstore.dev`) and GitHub's (`tuf-repo.github.com`). With step 2's fresh cache folder these are fetched on every install; §13 lists the hosts §9's trace saw. Only requests for public files of the pinned version are sent; the job token (§3.2) goes only to GitHub, the CI provider. Unlike Spec 055's O1, no Xping code follows a redirect here: `gh` does, for GitHub's own download. Shipping a fixed Sigstore trust root in the action instead (`--custom-trusted-root`) avoids the CDN but goes stale when Sigstore rotates keys, breaking every install; rejected.
- **O2. No one-step mode on the Marketplace.** Marketplace users expect `uses: xping-dev/action` with a `command`. Recommended: install only (§3.1); `xping init` writes the full workflow, so the extra lines cost the user nothing. A run mode can be added later as an optional input.
- ~~**O3. Marketplace name.**~~ **Decided by the user, 2026-12-18: "Xping test guard".** "Xping" is free as an action name, but the Marketplace refuses a name that matches a GitHub user or organization, and `github.com/xping` is an unrelated user. "Xping test guard" matched no listing or account on 2026-12-18.

Risks:

- **The release becomes a dependency of every CI run.** A GitHub outage or a missing release fails the job before tests run. Accepted: GitHub is already the CI; a team that wants independence installs the `dotnet tool` or the image.
- **`gh` behaviour changes.** A `gh` update could change `attestation verify`'s flags. The minimum version and the weekly smoke test (§9) catch it.
- **Self-hosted runners** may lack `gh` or have an old one; §6 says what to install. A persistent one shared with PR jobs can have its tools replaced (§5).
- **A binary replaced later in the same job** (§5). Inherent to any install step; the job layout keeps credentials away from such jobs.
- **Smoke test needs a release with the bundle.** §9 can't pass against `v2.0.0-alpha.1`; phase 2 waits for `v2.0.0-alpha.2`.

## 13. Results

Filled in by phase 2, 2026-12-22, from `xping-dev/action` PR #1's `test.yml` run 51096533857 (commit `3f458f5`) against `v2.0.0-alpha.2`.

- **Runners:** `ubuntu-latest` is `ubuntu-26.04`; `ubuntu-24.04-arm`; `windows-latest` is `windows-2025-vs2026`; `macos-latest` is `macos-26-arm64`. Each has `bash`, `gh`, `tar` or `pwsh`, and `sha256sum` or `shasum` (§3.3), and all four install and pass the self-check. This was also the first run of the win-x64 and linux-arm64 builds (§4 step 7).
- **`gh`:** 2.107.0 on every hosted runner, above the 2.102.0 minimum. §4 step 5's flag set with `--bundle` is accepted on all four OSes.
- **`permissions: {}`:** installs.
- **Bad inputs:** `latest`, `v2.0.0`, `2.0` and `2.0.0; id` fail with the version message; `0.0.0` fails with the download message (`release not found`).
- **Tamper cases:** all 13 of `tests/tamper.sh` fail at their own step, with the token unset.
- **Hosts (§12 O1):** the trace's DNS lookups were `api.github.com`, `release-assets.githubusercontent.com`, `tuf-repo-cdn.sigstore.dev` and `tuf-repo.github.com`, all on O1's list. `github.com` itself wasn't looked up: `gh` asks the API for the asset and follows its redirect to the asset storage. The first run (50315405777, against alpha.1 with the attestations API) also looked up `tmaproduction.blob.core.windows.net`, where `gh` fetches the attestation bundle the API links to; the user's decision to verify from the release's bundle (§12) removed it.
- **Immutable releases:** `v2.0.0-alpha.1` predates the setting (`isImmutable: false`). `v2.0.0-alpha.2` is immutable, a prerelease, and has all 25 assets, including `xping-2.0.0-alpha.2.intoto.jsonl`. Its release run had to be re-run once: GitHub didn't find a macOS arm64 runner within the job's limit and cancelled the job before anything was published.
- **Marketplace:** the rule against workflow files in an action's repository is gone (§8.1); the name "Xping test guard" was free (§12 O3).
- **`v1.0.0`:** tagged on `9e4fc90c7897d7237ef5ee2fcdf60740302a700e` (PR #1's merge into `main`, where Lint and Test, run 51336086606, are green) and released on 2026-12-23: immutable, not a prerelease, listed at https://github.com/marketplace/actions/xping-test-guard ("Code quality", "Testing"), with security contact `admin@xping.io`. Handed to Spec 043 §7.6's pins.
- **macOS capacity:** GitHub's hosted macOS arm64 runners were short during phase 2. Four jobs (the alpha.2 release run, PR #354's dry run twice, the action's `main` Test run) were cancelled unstarted with "not acquired by Runner of type hosted" and passed on re-run. A re-run is the fix; nothing in the workflows changed.

## 14. Conflicts found while writing this spec

- **The breakdown's scope** listed `capture`/`check`/`record`/`compact` modes and a "history fetch step". Spec 043 §7.2 and Spec 051 §7.2 use only the install mode, `capture` can't run as a separate step, and the CLI fetches history itself (Spec 026 §5). Install only; entry updated.
- **The skeleton** (`followups/action/`) maps the token to `GITHUB_TOKEN` for the CLI, splits `args` on spaces, outputs an exit code, extracts every archive entry with `--clobber` into a reused folder, uses `--signer-workflow` without a tag binding, and its README's `record` example uses `contents: write` with the job token (Q7). §3, §4 and §7 replace each.
- **Spec 039 §13** changes the skeleton's smoke step to `--no-such-option`; that step goes. Spec 039 updated.
- **Specs 035 and 047** named Spec 056 for the templates and the `comment` job's permissions. Updated (§11).
- **Breakdown dependencies** (038, 040, 041 working) don't apply to an install-only action: it needs the first release and a CLI that prints `--version`. Updated.

## 15. Implementation phases

Built on `feat/spec-056-github-action` off `main`, one branch per phase (`phase/spec-056-github-action/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Action | `1-action` | §3–§7 and §10 in `docs/specs/followups/action/`; `verifying-releases.md`; the migration-plan step | `actionlint`, `zizmor --persona=auditor`, `shellcheck` clean on the folder, run locally and noted in the PR; `verify.sh`'s tamper cases run against a local fixture archive and `SHA256SUMS`, and the provenance cases against alpha.1's archive | — (O1 decided first) |
| 2. Publish | `2-publish` | `xping-dev/action` created with §8.1's settings; §9 green on 4 OSes against the first release; §13 filled in; `v1.0.0` released and listed; the SHA handed to Spec 043's `pins.json` | §9 | 1 (and CLI `v2.0.0-alpha.2` released with the bundle file and immutable releases on) |

Done when: `dotnet build` is clean and `dotnet test` passes in this repository (unchanged code), §9 is green in `xping-dev/action` for the released SHA, and §13 has a result for every *(expected)*.
