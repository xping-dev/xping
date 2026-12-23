---
spec: "058"
status: on-hold
depends_on: ["056", "057"]
---

# Spec 058: Azure DevOps Marketplace Task (`XpingInstall`)

> **On hold (2026-12-03): needs work outside spec-runner.** Phase 1's tests run `tsc`, `node --test`, `tfx`, `actionlint` and `zizmor`. Phase 2 creates and verifies the Marketplace publisher and a test organization, and needs the CLI's first release. spec-runner's agents only edit files and run the `dotnet` gates, so an unattended run would stall there or write up results it never got. Build it in an interactive session, not with spec-runner. Set `status: ready` only if that changes.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-058-azure-devops-marketplace-task) (pre-spec §9 "Distribution", §11.10). This file says exactly what to build.
> Contract: one Azure Pipelines task, `XpingInstall`, in one Marketplace extension. The task downloads one pinned Xping release, verifies it with the same checks as Spec 056 §4, and puts `xping` on the job's `PATH`. It runs no Xping command (§3). The install steps (§4), how pipelines use it (§5), the threat model (§6), the extension, its repository and releases (§9). Code: the skeleton in `integrations/azure-devops/` is replaced by a draft in `docs/specs/followups/azure-devops-task/`, copied to the new public repository `xping-dev/azure-pipelines-task` (§11).
> No new diagnostic, exit code, config key, package or public schema. The CLI is not changed. The task's own failures are failed steps with an error issue (§7), never Xping exit codes: the CLI never ran.
>
> **Outbound traffic decided by the user, 2026-12-03 (Spec 056 O1):** the task reaches `github.com`, GitHub's release-asset storage and Sigstore's trust-root CDN, none of them Azure DevOps, and like Spec 057 downloads a pinned, checksummed `gh` from `github.com/cli/cli`. AGENTS.md's Hard rules allow exactly this for the install integrations, with no customer data sent. The host list is in §13.

## 1. Summary

Azure DevOps users get Xping through this task. `init`'s Azure pipelines (Spec 043 §7.4) reference it, pinned to an exact version, in each of the jobs `test`, `check`, `record` and `compact`, and then run `xping` in plain `script` steps.

It does one thing: **install**. For an exact version, on the agent that runs the job, the task:

1. downloads a pinned `gh` and checks it against a digest compiled into the task;
2. downloads the release archive for the agent, `SHA256SUMS` and the release's provenance bundle from the `v<version>` GitHub release of `xping-dev/xping` (Spec 056 §8.2 adds the bundle, as Spec 057 §4.1 specified);
3. checks the archive's checksum and verifies its build provenance with `gh attestation verify --bundle`, using Spec 056 §4 step 5's exact flags;
4. extracts the binary, checks that it reports the version asked for, and prepends its folder to `PATH`.

Rules of thumb are Spec 056's: **no logic in the wrapper** (it picks no command, reads no repository file, maps no token), **verify before running anything**, and **one source** (the GitHub release, no mirror, no `latest`, no cache).

## 2. Conventions

"The task" is `XpingInstall`. "The extension" is the Marketplace extension that contains it (§9.2). "The repository" is `xping-dev/azure-pipelines-task`. "Agent" is the machine that runs the job, Microsoft-hosted or self-hosted. "Release" and "the CLI" have Spec 056 §2's meanings. `<publisher>` is the Marketplace publisher ID (§13, O3). Cells marked *(expected)* are checked by §10's tests against the first real release and recorded in §14.

## 3. The task

### 3.1 Shape

**A Node task with no runtime dependencies.** Azure Pipelines runs a custom task through an execution handler in `task.json`. Only the Node handlers run on Linux, macOS and Windows; `PowerShell3` is Windows-only, and there is no bash handler. So the task is one `index.js`, compiled by `tsc` from `index.ts`, with **no** `node_modules` in the package: no `azure-pipelines-task-lib`, no tool lib. It uses Node's built-ins (`fs`, `path`, `crypto`, `child_process`) and prints the agent's logging commands itself (§3.4). Spec 056 §3.1 chose composite bash to avoid a bundled dependency tree to audit; with zero runtime dependencies that reason holds here too. The reading of inputs, proxy settings and logging commands that the task library would do is about 60 lines, covered by §10's unit tests.

**Install only.** No `command` input, no `check`, `record` or `compact` mode. The skeleton's run modes are removed for Spec 056 §3.1's reasons: `capture` wraps the test command inside the team's test job, and each Xping job holds its own credential, mapped on the step that uses it (Spec 043 §7.1, §7.4).

**One handler, `Node24`.** `minimumAgentVersion` is `4.265.1`, the first agent with the Node 24 runner. No `Node20_1` fallback: Node 20 left support in April 2026, the `pipelines-agent` package dropped it in agent 283, and Azure Pipelines removes it on 1 February 2027. An agent older than 4.265.1 refuses the task before it starts, with the agent's own message. The next migration is due before Node 24's removal (October 2028 in Microsoft's table, §13 risks).

**Downloads and extraction use the agent's tools**, as Spec 057 does: `curl` for HTTPS downloads and `tar` for extraction. Node's `fetch` would need the task to implement proxy support and an HTTPS-only redirect policy itself, and Node has no zip reader. On Windows the task runs `%SystemRoot%\System32\curl.exe` and `%SystemRoot%\System32\tar.exe` by absolute path: the System32 `tar` is bsdtar and reads zip, while a Git for Windows GNU `tar` earlier on `PATH` can't. On macOS the task runs `/usr/bin/curl` and `/usr/bin/tar` (bsdtar, which reads the zip `gh` ships for macOS) by absolute path too, since a Homebrew GNU `tar` first on `PATH` can't. On Linux both come from `PATH`. The tools are trusted like the runner's tools in Spec 056 §5.

### 3.2 Input and outputs

| Input | Required | Default | |
|---|---|---|---|
| `version` | yes | | Spec 056 §3.2's rule and pattern: an exact version without `v`, no `latest`, no range. `task.json` declares the pattern as the input's `validation` (the classic editor shows it), and the task checks it again before anything else (§4.4 step 1). |

There is no other input: no token, no checksum override, no switch to skip verification, no alternative URL or mirror, no tool cache. Spec 056 §3.2 gives the reasons. The release, the bundle and `gh` are public files, so the task needs no GitHub token, and an Azure DevOps user never creates one.

| Output variable | |
|---|---|
| `xpingVersion` | The installed version, equal to the input. |
| `xpingPath` | Absolute path of the folder holding `xping` (`xping.exe` on Windows), also prepended to `PATH` for later steps. |

Both are declared in `task.json`'s `outputVariables` and set with `task.setvariable` and `isOutput=true`, so a step with `name: install` exposes `$(install.xpingPath)` *(expected)*. Not `version` and `path`: Azure Pipelines variable names ignore case, so a `path` variable would be `PATH`, and a `version` variable would overwrite a team's own.

The input reaches the task as the environment variable `INPUT_VERSION`, after Azure Pipelines has expanded any macro in it. Only the checked value is used.

### 3.3 Platforms and tools

| `Agent.OS` / `Agent.OSArchitecture` | Archive | `gh` file |
|---|---|---|
| `Linux` / `X64` | `xping-<version>-linux-x64.tar.gz` | `gh_<gh>_linux_amd64.tar.gz` |
| `Linux` / `ARM64` | `xping-<version>-linux-arm64.tar.gz` | `gh_<gh>_linux_arm64.tar.gz` |
| `Windows_NT` / `X64` | `xping-<version>-win-x64.zip` | `gh_<gh>_windows_amd64.zip` |
| `Darwin` / `ARM64` | `xping-<version>-osx-arm64.tar.gz` | `gh_<gh>_macOS_arm64.zip` |

The archive names are `release.yml`'s (Spec 056 §3.3); the `gh` names are `cli/cli`'s release files *(expected; phase 1 copies them, with each file's entry path, from the pinned release)*. The task reads `AGENT_OS` and `AGENT_OSARCHITECTURE`. Any other pair fails (§7). The Linux builds need glibc and ICU.

Behind a TLS-inspecting proxy, `gh` (Go) reads `SSL_CERT_FILE` only on Linux; on Windows and macOS the proxy's root certificate must be in the machine's trust store, which the README says. Tools the agent needs: `curl` and `tar` (Windows 10 1803 and Windows Server 2019 and later ship both in System32), plus `gzip` on Linux (GNU `tar -z` runs it), CA certificates, and on Linux glibc and ICU for the self-check (§4.4 step 8). Microsoft-hosted images have them *(expected)*. `gh` on the agent is not used, even when one is installed (§4.2).

**Container jobs.** A Node task in a `container:` job runs inside the container. It works when the image has `curl`, `tar`, `gzip`, CA certificates, glibc and ICU; not tested. A step with `target: host` installs on the host instead, where the container's later steps can't see it; the README says so.

### 3.4 `task.json` and logging

- `name: XpingInstall`, `friendlyName: Install Xping`, `category: Tool`, `instanceNameFormat: Install xping $(version)`, `version` equal to the extension's (§9.3), the skeleton's task GUID (`1ccd307a-…`, never published).
- `restrictions`: `commands.mode: restricted` (the task needs only `issue`, `complete`, `setvariable` and `prependpath`), and `settableVariables.allowed: [PATH, xpingVersion, xpingPath]`, so the task can't set any other variable *(expected: `prependpath` counts as setting `PATH`; phase 1 confirms against the agent's docs)*.
- Logging commands are printed with the agent's escaping rules for property and message values (`%` as `%AZP25`, `;` as `%3B`, `]` as `%5D`, CR as `%0D`, LF as `%0A`), copied from `azure-pipelines-task-lib` with its MIT notice. An unchecked value is never put in a logging command (§7).
- A failure prints `##vso[task.issue type=error]<message>`, then `##vso[task.complete result=Failed;]<message>`, and exits 1.

## 4. The install

### 4.1 What the release provides

What Spec 057 §4.1 adds: the archives, `SHA256SUMS`, and the Sigstore bundle of the provenance attestation as the release file `xping-<version>.intoto.jsonl`. Reading the attestation through GitHub's API instead needs a GitHub token or hits the unauthenticated rate limit (Spec 057 §4.1); Azure DevOps jobs have neither a GitHub token nor GitHub's IP allowance, and hosted agents share addresses. No change to `release.yml` beyond Spec 057's.

### 4.2 The verifier

Spec 057 §4.2's choice, for the same reasons: **`gh attestation verify --bundle` from a pinned, checksummed `gh` download**, with Spec 056 §4 step 5's exact flags (identity, issuer, `--source-ref`, `--deny-self-hosted-runners`). cosign can't make the hosted-runner check without parsing the certificate in the wrapper.

The `gh` version and one SHA-256 per §3.3 file are constants in `src/index.ts`, so the four digests are part of the task's reviewed source. The pin is the same `gh` version as Spec 057's when both are bumped together; the release checklists say so, so GitHub's, GitLab's and Azure DevOps's installs make the same checks with the same tool. The maintainer who bumps it verifies `gh`'s own provenance once (`gh attestation verify <file> --repo cli/cli`) and records the digests from `gh`'s checksums file in the PR.

The `gh` preinstalled on Microsoft-hosted images is not used: its version moves with the image, and self-hosted agents may have none. The task always uses its pinned copy.

### 4.3 What the child processes see

The agent gives every Node task the job's secret variables (as `SECRET_<NAME>` environment variables) and the job's endpoints, including `SystemVssConnection` with the job's OAuth token (`ENDPOINT_AUTH_SYSTEMVSSCONNECTION`). In `init`'s `record` and `compact` jobs the writer token is in no variable: it exists only inside the `AzureCLI@2` step that runs `xping` (Spec 043 §7.4, Spec 010 A2). A team that stores a token in a variable group instead would hand it to the task this way. The task reads none of them. It starts `curl`, `tar`, `gh` and `xping --version` with an environment it builds from scratch, never `process.env`:

| Variable | Value |
|---|---|
| `PATH` | The agent's `PATH` (Linux, macOS) or `%SystemRoot%\System32;%SystemRoot%` (Windows). |
| `SystemRoot`, `windir` | Copied (Windows only; Windows processes need them). |
| `HOME`, `USERPROFILE`, `APPDATA`, `LOCALAPPDATA`, `XDG_CONFIG_HOME`, `XDG_CACHE_HOME`, `XDG_STATE_HOME`, `GH_CONFIG_DIR`, `TMP`, `TEMP`, `TMPDIR` | Subfolders of the fresh folder (§4.4 step 2), so `gh`'s config and its Sigstore trust-root cache start empty and are left nowhere else. |
| `GH_HOST` | `github.com`. |
| `GH_TELEMETRY`, `GH_NO_UPDATE_NOTIFIER` | `false` and `1`: `gh`'s own telemetry and update check are off (Spec 056 §4 step 2). |
| `HTTPS_PROXY`, `NO_PROXY`, `SSL_CERT_FILE` | From the agent's proxy and certificate settings, when set (below). |

Nothing else is set. So no `GH_TOKEN`, `GH_REPO`, `SECRET_*`, `ENDPOINT_*` or `SYSTEM_ACCESSTOKEN` reaches a child process.

**Proxy.** A self-hosted agent configured with a proxy exposes it to tasks as `AGENT_PROXYURL`, `AGENT_PROXYUSERNAME`, `AGENT_PROXYBYPASSLIST` and the secret `SECRET_AGENT_PROXYPASSWORD` *(expected; phase 1 confirms the names against the agent's source)*. The task builds `HTTPS_PROXY` from them (credentials percent-encoded into the URL) and passes it to `curl` and `gh`. The bypass list is a JSON array of regular expressions, which neither `curl` nor Go reads, so the task doesn't copy it: it tests `https://<host>` for each host of §13's list against the expressions itself, case-insensitively, as the agent does, and puts the literal names that match into `NO_PROXY`. JavaScript and .NET regular expressions differ in rare constructs; the task-lib accepts the same gap. A self-hosted agent behind a TLS-inspecting proxy has its root certificate in the machine's trust store, or in the file the agent names as its CA certificate (`AGENT_CAINFO` *(expected)*); when that file is set, the task writes a bundle into the fresh folder holding Node's root certificates (`tls.rootCertificates`) followed by that file, and passes the bundle to `curl` (`--cacert`) and, on Linux, to `gh` (`SSL_CERT_FILE`; Go ignores it on Windows and macOS, §3.3). A bundle, not the file alone: both options replace the default roots, and hosts that bypass the proxy present their public certificates. The proxy URL is never printed. Proxies are honoured on purpose, as in Spec 057 §6: TLS still authenticates github.com, and the provenance check doesn't depend on the network. That is the only secret the task reads.

### 4.4 Steps

In order. Each failure stops the task with §7's message, and nothing later runs.

1. **Input and platform.** `INPUT_VERSION` matches §3.2's pattern and is one line; `AGENT_OS` and `AGENT_OSARCHITECTURE` are in §3.3; `AGENT_TEMPDIRECTORY` is set. `curl` and `tar` exist (§3.1's paths), and `gzip` on Linux. `AGENT_TEMPDIRECTORY` is an absolute path on one line; it is still escaped like any value when it lands in a logging command (step 9).
2. **Fresh folder.** `fs.mkdtempSync(path.join(AGENT_TEMPDIRECTORY, 'xping-'))`, with `bin`, `tools` and the §4.3 subfolders inside it. `Agent.TempDirectory` is emptied by the agent after every job; the random name keeps a second install in the same job apart. Never `Agent.ToolsDirectory` and no tool cache: no earlier job can leave an `xping` or a `gh` for a later one (Spec 056 §4 step 2).
3. **Verifier.** Download the `gh` file for the agent (§3.3) from `https://github.com/cli/cli/releases/download/v<gh>/<file>`, check it against the pinned SHA-256, and extract only the `gh` entry into `<folder>/tools`, flattened: `gh_<gh>_linux_<arch>/bin/gh` and `gh_<gh>_macOS_arm64/bin/gh` with `--strip-components=2`, `bin/gh.exe` with `--strip-components=1` *(expected entry paths; phase 1 copies them from the pinned release)*, so it lands at `<folder>/tools/gh` (`gh.exe`).
4. **Download.** `curl` with the arguments `--fail`, `--silent`, `--show-error`, `--location`, `--proto`, `=https`, `--proto-redir`, `=https`, `--retry`, `3`, `--output`, `<file>`, `<url>` (array elements, no shell quoting: Spec 057's flags) for `<archive>`, `SHA256SUMS` and `xping-<version>.intoto.jsonl`, each from `https://github.com/xping-dev/xping/releases/download/v<version>/<file>`. Plain release downloads, not API calls: no token, no API rate limit. A missing file is a download failure that names the file.
5. **Checksum.** Spec 056 §4 step 4, unchanged: exactly one `SHA256SUMS` line has `<archive>` as its name field, and it equals the archive's SHA-256 (Node's `crypto`).
6. **Provenance.** Spec 057 §4.2's command, with `<folder>/tools/gh`: `--bundle "<folder>/xping-<version>.intoto.jsonl"` and Spec 056 §4 step 5's flags. Arguments are passed as an array (`execFile`), never through a shell. This is the proof of origin, the same check GitHub and GitLab installs make.
7. **Extract.** Only the binary entry: `tar -xzf <archive> -C <folder>/bin xping`, or on Windows `tar.exe -xf <archive> -C <folder>\bin xping.exe`.
8. **Self-check.** `<folder>/bin/xping --version`, with one trailing line break (`\r\n` or `\n`) removed, must print exactly `<version>` (Spec 056 §4 step 7). The agent is the machine that will run `xping`, so the check always runs. It is the first run of the win-x64 build on Azure DevOps (`release.yml` smoke-tests linux-x64 and osx-arm64 only).
9. **Publish.** `##vso[task.prependpath]<folder>/bin`, the output variables `xpingVersion` and `xpingPath`, and one line: `xping <version> installed and verified (<archive>, sha256 <digest>)`.

What the task never does: run anything from the archive before step 8, read the workspace or any repository file, read a secret variable other than the proxy password, write outside `<folder>`, call a host outside §13's list, or send anything about the repository or job.

## 5. Use in pipelines

`init` writes this (Spec 043 §7.4); the extension's README shows it and links to `docs/reference/ci.md`, as Spec 056 §7 does:

```yaml
  - job: test
    steps:
      - checkout: self
        fetchDepth: 1
      - task: UseDotNet@2
        inputs:
          useGlobalJson: true
      - task: <publisher>.xping.xping-install.XpingInstall@1.0.0
        displayName: Install xping
        inputs:
          version: '2.0.0'
      - script: xping capture -- dotnet test --logger trx
```

Rules the README states and `init` follows:

- **Fully qualified name, exact version.** `<publisher>.<extension>.<contribution>.<task>@<major>.<minor>.<patch>`. The qualified name can't be taken by another extension's task called `XpingInstall` (a bare name that matches a built-in task even resolves to the built-in). The exact version stops Azure Pipelines from moving a pipeline to a newer minor version on its own, which it does for `@1`: the Marketplace updates an installed extension in every organization as soon as a new version is published, and a major-only reference runs the newest task in it. Azure DevOps has no SHA pin for tasks; an exact version is the closest, like Spec 056 §8.1's "no moving major tag". Whether an organization keeps running `@1.0.0` after the extension moves to `1.0.1`, and whether a version's content can be replaced under the same number, are checked in phase 2 *(expected: yes and no; §10)*. The YAML form `Task@major.minor.patch` is documented (`GoTool@0.3.1`); whether an organization keeps older versions of a Marketplace task is not, and Microsoft's own tasks ship each major as its own folder. If older versions aren't kept, an exact pin breaks on every update: then `init` writes `@<major>`, §6's compromised-extension row loses its pin defence, and §13 O2 is decided again with that fact. Spec 043's template uses whichever form this check settles.
- **Install early.** Right after checkout and toolchain setup tasks (`UseDotNet@2`), before any step that runs repository code (Spec 056 §5, Spec 043 §7.2's order rule).
- **One install per job.** Jobs don't share `PATH`; each job installs its own. Same-job install means the binary never travels through an artifact or the checkout, so Spec 057 §5's handoff checks (tracked files in `.xping/bin/`, a digest from another job) have nothing to guard: the binary lives in `Agent.TempDirectory`, outside the checkout, from the moment it's verified.
- **No `env:` on the install step.** `SYSTEM_ACCESSTOKEN`, `XPING_HISTORY_TOKEN` and others are mapped on the step that runs `xping` (Spec 043 §7.4).
- **No `continueOnError`** on the install step: a failed install must fail the job before `xping` steps run. Spec 043 §7.4's `check` and `record` jobs still run when the test job failed; their own install step succeeds or fails on its own.
- **History is the CLI's.** As Spec 056 §7.
- **SARIF and test results.** The task publishes nothing.

**Organization setup** (an org admin, once, in `init`'s setup steps, Spec 043 §10.3): install the extension from the Marketplace, and leave **Organization settings → Pipelines → Settings → Task restrictions → Disable Marketplace tasks** off. With that switch on, or without the extension, the pipeline fails before it starts with Azure DevOps's "A task is missing" message; the README's troubleshooting section names both causes.

## 6. Threat model

Spec 056 §5 holds, with these changes:

| Threat | Defence |
|---|---|
| A tampered or substituted archive | The same provenance check (§4.2): `release.yml` at `refs/tags/v<version>`, on a GitHub-hosted runner. |
| A tampered provenance bundle | As Spec 057 §6: `gh` checks the bundle's signature, certificate chain and transparency-log entry, then identity, tag and runner. |
| A tampered `gh` | The SHA-256 compiled into the task (§4.2). |
| **A compromised extension** (a stolen publisher credential publishes a new version) | The Marketplace pushes it to every organization that installed the extension. Pipelines that pin an exact version keep the version they reviewed (§5, *expected*). A malicious task would run in jobs that hold secrets: every Node task gets the job's secret variables and token (§4.3), so in `record` and `compact` it could read `XPING_HISTORY_TOKEN`. So publishing is locked down (§9.3): only the repository's release workflow publishes, from a protected environment with a required reviewer, preferably without a stored credential; the publisher has two members, both with MFA. Any Marketplace task in those jobs has the same reach; the README says so and names the vendored-template alternative (§13, O2). |
| An earlier step plants a binary or changes `PATH` | Fresh `mkdtemp` folder in `Agent.TempDirectory`, no cache (§4.4 step 2); `curl` and `tar` by absolute path on Windows. The install comes before any step that runs repository code (§5). A persistent self-hosted agent that also runs PR jobs is outside this model, as in Spec 056 §5. |
| A later step replaces the binary | As Spec 056 §5. In `init`'s layout only `test` runs repository code after the install, and it holds neither the writer credential nor a mapped job token (Spec 043 §7.4). |
| Secrets reach the downloaded tools | Child processes get §4.3's environment, never the task's own. |
| A variable redirects the install | One input, shape-checked. URLs are fixed. `GH_*` variables are not passed through (§4.3). |
| Input injection | `version` is checked before use; archive names come from §3.3's table; processes start with argument arrays, no shell; logging commands escape their values (§3.4). |
| Zip slip | One named entry, extracted after verification (§4.4 step 7). |
| Telemetry | None. The only traffic is §13's list. Marketplace install counts are the Marketplace's own, not the task's. |

## 7. Failures

Each failure ends the task as §3.4 says. These are the task's failures, not Xping's (Spec 056 §6). Messages are Spec 056 §6's where the case is the same, built from fixed text and checked values only; `curl`'s, `gh`'s and `xping --version`'s output goes to the log above the error, never into a logging command. The agent treats `##vso[` anywhere in a line of the task's output as a command, and restricted mode still allows `prependpath` and the task's own variables, so child output is captured, never inherited: each relayed line is printed with every `vso[` (any case) replaced by `vso [`, which no run of `#` characters can turn back into a command.

| When | Message |
|---|---|
| `version` empty or not matching §3.2's pattern | Spec 056 §6's message. The value is not echoed. |
| Platform not in §3.3 | `No Xping build for <os>/<arch>. Builds: Linux X64, Linux ARM64, Windows X64, macOS ARM64.` (`<os>` and `<arch>` only when they are one of the agent's documented values, else `unknown`.) |
| `AGENT_TEMPDIRECTORY` missing | `The task must run on an Azure Pipelines agent (Agent.TempDirectory is not set).` |
| `curl`, `tar` or `gzip` missing | `<tool> was not found; the task needs curl and tar on the agent (built into Windows 10 1803 and Windows Server 2019 and later), and gzip on Linux.` |
| The `gh` download or its checksum fails | Spec 057 §7's message. |
| A release download fails | `Could not download <file> from the v<version> release of xping-dev/xping. curl's message is in the log above; behind a TLS-inspecting proxy, the agent needs its root certificate (see the README).` |
| Checksum differs, no single `SHA256SUMS` line, provenance fails, no binary entry | Spec 056 §6's messages. |
| `--version` fails or differs | Spec 056 §6's message. |

## 8. Fork pull requests

Builds of pull requests from forks (Azure Repos forks, or GitHub repositories built in Azure Pipelines) get no secrets unless the pipeline's settings allow it (Spec 048). The task holds no secret of its own (§3.2), so it installs the same way in a fork build. There is no relay on Azure DevOps (Q8).

## 9. Extension, repository and releases

### 9.1 `xping-dev/azure-pipelines-task`

- Public, MIT. Files: `vss-extension.json`, `vss-extension.dev.json` (§9.2), `overview.md` (the Marketplace page), `images/icon.png` (128×128), `src/index.ts` (compiled to `tasks/XpingInstallV1/index.js`, which is not committed), `tasks/XpingInstallV1/task.json` and `icon.png`, `package.json` with dev dependencies only (`typescript`, `@types/node`, exact versions, `package-lock.json`), `test/`, `azure-pipelines.yml` (§10), `.github/workflows/`, `.github/dependabot.yml`, `CODEOWNERS`, `LICENSE`, `SECURITY.md` pointing at `xping-dev/xping`'s reporting.
- Its own repository for the same reasons as Spec 056: its own cadence, and the publishing credential (§9.3) kept away from the CLI's release workflow. Unlike GitHub's Marketplace for actions, nothing forbids workflow files here, so tests live in the repository itself.
- Rulesets and workflow hygiene as Spec 056 §8.1: PRs only on `main`, code-owner review, tags `v*` neither updated nor deleted, `permissions: {}` at the top of every workflow, every `uses:` pinned by SHA, checkouts with `persist-credentials: false`. Immutable GitHub releases on.

### 9.2 Publisher and extensions

- **Publisher** `<publisher>` (§13, O3), with two members using MFA. A public listing needs a **verified** publisher; verification is requested when the publisher is created and must be granted before phase 2's public release.
- **Two extensions**, as Microsoft recommends: `<publisher>.xping` (public, `vss-extension.json`) and `<publisher>.xping-dev` (private, `vss-extension.dev.json`, shared only with the test organization, §10). Same source, different manifests. The dev build also rewrites the packaged copy of `task.json` (a second fixed GUID, name `XpingInstallDev`) before `tfx extension create`, so both extensions can be installed in one organization; §10 checks that the two `.vsix` files carry different task IDs and names.
- `vss-extension.json`: `id: xping`, `name: Xping`, categories `Azure Pipelines`, tags (`testing`, `pull-request`, `code-review`), `content.details: overview.md`, `repository` → the repository, `public: true`, `icons.default: images/icon.png`, `files: [tasks/XpingInstallV1, images/icon.png]`, the task folder holding only `task.json`, `index.js` and the task's `icon.png` (no `node_modules`, no tests), one contribution `xping-install` of type `ms.vss-distributed-task.task`. The listing name avoids "Azure DevOps" as a brand in the name (Marketplace rule).
- `overview.md`: what the task does and doesn't do, §5's example and rules, the organization setup, platforms, what is verified (link to `verifying-releases.md`), troubleshooting ("A task is missing", proxy, Node runner), and the link to `docs/reference/ci.md`.

### 9.3 Versions and publishing

- SemVer `X.Y.Z`; the extension's version and the task's version are equal (`vss-extension.json` `version`, `task.json` `version.Major/Minor/Patch`), set from the tag for the public extension. The dev extension has its own sequence, `0.<run number>.0` from the dispatching workflow run, so it only grows and never collides with a release version. Its own cadence: any task version installs any CLI version. The first release is `1.0.0`, cut after the CLI's first release that has the bundle file. A new major (`XpingInstallV2`) ships as a second task folder in the same extension, as Microsoft's own tasks do.
- **Publishing** runs only from the repository's GitHub workflow `release.yml`: on a `v*` tag it publishes the public extension, in an environment `marketplace` with a required reviewer; on `workflow_dispatch` it publishes only the dev extension, in an environment `marketplace-dev`. Each run: `npm ci`, `tsc`, `tfx extension create`, then `tfx extension publish` of that channel's `.vsix`. Credential: Marketplace **Trusted Publishing** (OIDC from that workflow and environment, no stored secret) if `tfx` can publish an Azure DevOps extension with it *(expected; phase 2 checks — Microsoft documents it for `vsce` and `VsixPublisher`)*; otherwise a PAT with only the Marketplace (publish) scope, of a dedicated publisher member, as an environment secret with the shortest expiry Microsoft allows and a calendar reminder to rotate it. The tag run also uploads the public `.vsix` to the repository's GitHub release and attests it with `actions/attest-build-provenance`, so anyone can check what was published; dispatch runs attest the dev `.vsix` and keep it as a workflow artifact.
- The release checklist: bump the `gh` pin with Spec 057's (§4.2), publish the candidate to the dev extension (`workflow_dispatch` of `release.yml`), run §10's Azure pipeline green on it, tag, approve the environment, and hand the version to Spec 043's `pins.json`.
- A broken release is fixed by a new patch version, never by republishing a version (§5's pin).

### 9.4 Azure DevOps Server

Not supported in v1, not refused. Azure DevOps Server can install Marketplace extensions (connected) or a `.vsix` upload (disconnected), and runs the task on agents 4.265.1 and later. But the task needs github.com, which disconnected servers can't reach, and no test covers Server. The README says: it may work on a connected server with current agents; teams that can't reach github.com install the `dotnet tool` from their own feed. Spec 048's risks already limit Server to 2022.1 and later for the CLI.

## 10. Tests

**In GitHub Actions** (`ci.yml` on PRs and `main`, weekly `schedule`), on `ubuntu-latest` and `windows-latest`:

- `tsc --strict --noEmit`, then `node --test` (Node 24) on `test/`, no network. The task's tool paths, `gh` digests and process runner are passed into its `run` function by the module's entry point; tests import the module and pass fakes (`curl`, `tar`, `gh`) and the fixture's digests, with a fixture archive and its `SHA256SUMS`. The seam is a function argument only: no environment variable or input can change a tool path, URL or digest, since pipeline variables reach the task as environment variables (§6). Cases:
  - bad inputs (`latest`, `v2.0.0`, `2.0`, `2.0.0; id`, `2.0.0` followed by a line break and `##vso[task.setvariable variable=PATH]x`): each fails at step 1, runs no tool, and prints no logging command other than the error;
  - each §3.3 platform builds the right file names, and an unknown one fails;
  - **tamper cases**: one byte flipped (checksum fails); one byte flipped and `SHA256SUMS` rewritten (the fake `gh` is called and its failure is the provenance message); a tampered `gh` file (fails at step 3); each case fails at its own step, told apart by message;
  - **environment**: with `SECRET_X`, `ENDPOINT_AUTH_SYSTEMVSSCONNECTION`, `GH_TOKEN` and `SYSTEM_ACCESSTOKEN` set, the fakes record their environment, which holds none of them and equals §4.3's table;
  - with a CA file and a bypass list matching `github.com`, the bundle holds the public roots and the CA file;
  - the proxy variables become `HTTPS_PROXY`; a bypass list of expressions gives `NO_PROXY` with exactly the matching literal host names; the URL appears in no output; a CA file setting reaches `--cacert` and `SSL_CERT_FILE`;
  - the packaged `task.json` of the dev and public `.vsix` differ in ID and name;
  - logging-command escaping round-trips every character of §3.4's list;
  - a fake `gh` that prints `##vso[task.prependpath]x`, `###vso[task.prependpath]x`, `##VSO[task.prependpath]x` and `##vso[task.setvariable variable=xpingPath;isOutput=true]x` while failing: the task's stdout holds no `##vso[` except its own error and `complete`.
- `tfx extension create` for both manifests (breakdown acceptance), and a check that each `.vsix` holds exactly the files `tfx` always adds (`[Content_Types].xml`, `extension.vsixmanifest`, `extension.vsomanifest`) plus `overview.md`, `images/icon.png` and the task folder's `task.json`, `index.js` and `icon.png`, and nothing else.
- `actionlint` and `zizmor --persona=auditor` on the workflows.

**In Azure Pipelines** (`azure-pipelines.yml`, in a test organization that has the dev extension installed; run on demand for a candidate, on `main`, and weekly), against the release named in one variable (first: `2.0.0-alpha.1`):

- **Install, each platform**: Microsoft-hosted `ubuntu-latest` and `windows-latest`, and a macOS arm64 image if Microsoft hosts one, each with the dev task then a `script` that checks `xping --version` from `PATH`, both output variables, and that `PATH` still finds `dotnet` and `git`. Releases have no osx-x64 build, so an Intel macOS image can't run the task (§3.3); if no hosted arm64 macOS image exists, macOS is tested on a self-hosted Apple silicon agent or left untested, and §14 says which. Linux arm64 runs on a self-hosted or Managed DevOps Pools agent if the test organization has one *(expected; otherwise untested and §14 says so)*.
- **No secrets leak**: with a secret variable defined in the pipeline, a `script` step after the install checks that the installed folder holds only `xping` and that the task's log shows no proxy URL; the child environment itself is covered by the unit tests.
- **Pinning** (once in phase 2, recorded in §14): publish dev `0.N.0`, run a pipeline pinned `@0.N.0`, publish `0.M.0` with a changed log line, run again: the pinned pipeline still runs `0.N.0`'s content, and a pipeline pinned `@0` runs `0.M.0`'s. Then try to publish a `.vsix` whose task keeps `0.N.0` with changed content: the Marketplace or the organization must refuse it or keep serving the original.
- **No outbound surprise**: on `ubuntu-latest`, the task under `strace -f -e trace=connect` (or `curl --write-out '%{url_effective}'` and `GH_DEBUG=api`), and the hosts match §13's list. Informational, recorded in §14.

No test in `xping-dev/xping` runs the task. Spec 043's template tests check the task reference (qualified name, exact version from `pins.json`), its `version` input and its place in each job.

## 11. Code changes

| Where | Change |
|---|---|
| `integrations/azure-devops/` | Deleted; the README's `integrations/` row goes. Its successor is the draft below. |
| `docs/specs/followups/azure-devops-task/` | New draft of §9.1's files: `vss-extension.json`, `vss-extension.dev.json`, `overview.md`, `src/index.ts` (§3, §4, §7), `tasks/XpingInstallV1/task.json` and `icon.png`, `package.json`, `test/`, `azure-pipelines.yml` (§10), `.github/workflows/ci.yml` and `release.yml` (§9.3, §10), `.github/dependabot.yml`, `CODEOWNERS`, `LICENSE`, `SECURITY.md`. A row in `followups/README.md`. |
| `docs/reference/verifying-releases.md` | A short section: what the Azure DevOps task checks and that it can't be turned off (after the offline-bundle section). |
| `docs/specs/migration-plan.md` Phase 2 open items | The publisher ID item points to §13 O3. |

Then, outside this repository: create the publisher and request verification, create `xping-dev/azure-pipelines-task` with §9.1's settings and the draft at its root, set up the test organization, cut `1.0.0`, and hand the version to Spec 043's `pins.json`.

## 12. Changes to other specs

- **Spec 043 §7.4:** the install step is `<publisher>.xping.xping-install.XpingInstall@<exact version>` with `version`, right after checkout and `UseDotNet@2`, before any repository code, in each of `test`, `check`, `record` and `compact`, with no `env:`. §7.6's `pins.json` holds the task's qualified name and exact version, not its major. §10.3 gains a first step: an org admin installs the extension, and "Disable Marketplace tasks" stays off. §14 gains `TheAzureInstallTaskIsPinnedAndFirst`.
- **Spec 056 §11:** the Spec 058 bullet is settled: a Node 24 task with no runtime dependencies, using Spec 057's pinned `gh` and bundle with §4's exact flags.
- **Migration plan, Phase 2:** the open item about the Marketplace publisher ID in `integrations/azure-devops/vss-extension.json` points here; the skeleton goes (§11).
- **Breakdown entry:** scope, dependencies (056, 057 §4.1) and acceptance updated; the Distribution row no longer names `integrations/`.

## 13. Decisions, risks and open points

| Question | Decision |
|---|---|
| Task kind | Node 24, one handler, no runtime dependencies (§3.1). |
| Run modes | None; install only (§3.1). |
| Verifier | Pinned, checksummed `gh` with `--bundle` and Spec 056's flags, as Spec 057 (§4.2). Not the agent's `gh`, not cosign. |
| GitHub token | None (§3.2). |
| Secrets in the task's process | Never read (except the proxy password) and never passed to child processes (§4.3). |
| Cache | None; `Agent.TempDirectory`, fresh per job (§4.4 step 2). |
| Pin in pipelines | Fully qualified name and exact version (§5) if phase 2 shows older versions stay available; otherwise the major, and O2 is decided again. |
| Platforms | Linux x64 and arm64, Windows x64, macOS arm64 (§3.3). |
| Where the source lives | Its own repository, drafted under `followups/` (§9.1); `integrations/` goes. |
| Extensions | Public `xping` and private `xping-dev` (§9.2). |
| Publishing | Only from the tag workflow in a protected environment, Trusted Publishing if `tfx` supports it (§9.3). |
| Azure DevOps Server | Not supported, not refused (§9.4). |
| New diagnostics or exit codes | None (§7). |

Hosts the task contacts (allowed by Spec 056 O1 and AGENTS.md): `github.com` (release downloads of `xping-dev/xping` and `cli/cli`); GitHub's release-asset storage host that it redirects to *(expected, as Spec 057 §13)*; Sigstore's TUF repositories `tuf-repo-cdn.sigstore.dev` and, if `gh` loads it, `tuf-repo.github.com` *(expected)*. No `api.github.com`. The task itself reaches the agent from Azure DevOps, the CI provider.

Open points:

- ~~**O1. Spec 056 O1**~~ **Decided by the user, 2026-12-03 (Q31):** the install integrations may fetch `xping-dev/xping`'s release, the Sigstore trust roots, and the pinned, checksummed `gh`, sending no customer data and no GitHub token. That covers this task as written; the hosts are the list above.
- **O2. Marketplace task or a template `init` writes (user decision).** The pre-spec names a Marketplace task. Its costs on Azure DevOps: an org admin must install it; some organizations disable Marketplace tasks; the Marketplace pushes updates to every organization, so the publisher account becomes a way into every customer's `record` job (§6), held off only by the exact pin; and no Dependabot for Azure tasks, so the pin is bumped by hand or by `init --force`. The alternative: `init` writes `.azure-pipelines/xping-install.yml`, a step template with §4.4 as a `bash` and a `pwsh` script, pinned by being in the repository and reviewed like any file. It needs no admin, no Marketplace and no publisher, but puts ~100 lines of install logic in each customer repository, and a stale `gh` pin is fixed repository by repository. **Recommended: the Marketplace task with the exact pin**, as specified: it matches the pre-spec, keeps the logic in one reviewed place, gives a Marketplace listing and install counts (pre-spec §11.10), and the exact pin removes the auto-update path. If phase 2 finds exact pins don't hold, decide again before `init` ships.
- **O3. Publisher ID and repository name.** Recommended: publisher `xping` (else `xping-dev`), repository `xping-dev/azure-pipelines-task`. The publisher must be created and verified by the owner of the Xping brand; check availability then.

Risks:

- **GitHub becomes a dependency of every Azure pipeline.** Accepted, as in Specs 056 and 057.
- **Node runner churn.** Node 24 is removed from agents around October 2028; the task moves to the next runner before then. A new handler is a task release that pinned pipelines pick up only when they bump the pin, so the README and release notes announce it early.
- **Publisher verification and Marketplace review** take time; the public release waits for them (phase 2).
- **Exact pins may not hold** (§5, §10). Then O2 is reopened.
- **Self-hosted agents** may lack `curl`, have an old agent, or sit behind a proxy whose settings the task reads wrongly; §7 says what is missing, and the proxy path is tested (§10).
- **The `gh` pin goes stale**, as Spec 057 §13; the weekly pipeline catches it, and every pinned pipeline needs a bump.
- **Smoke tests need a release that has the bundle file** (Spec 057 §4.1).

## 14. Results

Filled in by phase 2 against the first release: the hosts §10's trace saw, the asset storage host, whether `prependpath` needs `PATH` in `settableVariables`, the proxy and CA variable names, the hosted macOS architecture, whether Linux arm64 was tested, whether exact pins hold and whether a version's content can be replaced, and whether `tfx` publishes with Trusted Publishing. Until then every *(expected)* is open.

## 15. Conflicts found while writing this spec

- **The skeleton** (`integrations/azure-devops/`) ran `check`, `record` and `compact` with `command`, `results` and `arguments` inputs, planned cosign verification and exit-code mapping, and showed `Xping@0` with a major-only reference. §3, §4 and §5 replace each. It lived in this repository; it moves to its own (§9.1).
- **Spec 056 §11** left "cosign or `gh`, whichever the task can ship pinned" open. Settled as Spec 057's pinned `gh` with `--bundle` (§4.2).
- **Spec 043 §7.6** pinned the Azure task by its major, which Azure Pipelines updates without a review. Changed to the exact version (§5).
- **Spec 043 §7.4** maps the writer credential "on the `xping` step only", which holds for scripts but not for Node tasks: the agent hands every task in the job the job's secret variables (§4.3). The task doesn't read them, and §6 records the residual risk; 043's layout is unchanged.
- **Breakdown dependencies** said "none among specs"; the task needs Spec 056's contract and Spec 057's bundle file. Updated.

## 16. Implementation phases

Built on `feat/spec-058-azure-devops-task` off `main`, one branch per phase (`phase/spec-058-azure-devops-task/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Task | `1-task` | §3–§10 in `docs/specs/followups/azure-devops-task/`; `integrations/azure-devops/` and its README row removed; `verifying-releases.md`; the migration-plan pointer | `tsc --strict`, `node --test` with the fakes and tamper cases, `tfx extension create` for both manifests, `actionlint` and `zizmor` on the workflows, run locally and noted in the PR | — (O1 decided; O2 decided; Spec 056 §8.2 [the bundle step]) |
| 2. Publish | `2-publish` | Publisher created and verified (O3); the repository and test organization set up; §10's Azure pipeline green against the first release with the bundle file; the pinning check; §14 filled in; `1.0.0` published; the version handed to Spec 043's `pins.json` | §10 | 1 (CLI `v2.0.0-alpha.2`, the first release with the bundle file) |

Done when `dotnet build` is clean and `dotnet test` passes in this repository (unchanged code), §10 is green for the released version, and §14 has a result for every *(expected)*.
