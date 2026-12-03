---
spec: "076"
status: on-hold
depends_on: ["005", "006", "007", "019", "026", "027", "038", "040", "069", "075", "083"]
---

# Spec 076: Paid Org Layer

> **On hold (2026-12-03): optional, open decisions.** It is optional (work-breakdown section 7) and waits on the business decisions B1–B5 and on O1, whether reading other repositories' history refs fits the rule that no data leaves the customer environment (PR #139). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §10 "the line is the organization"; Q26). This file fixes contracts, components, phases and gates; it leaves page layout to the phase that builds it. Optional and size XL: built only after about 10 active teams (pre-spec §10, §12 item 8) and only once Spec 075 B1 and this spec's B1 (§15) are decided.
> Contract: the **org policy** file and how `check` reads it as config (§5, OSS); the **collector** manifest and snapshot (§6), the **static dashboard** (§7) and **audit reports** (§8), all in one paid executable `xping-org` in the private repository; exactly which outbound calls each part makes (§9); how `xping-org` uses Spec 075's license (§10).
> New diagnostics: XPD099 `OrgPolicyInvalid` (error), XPD102 `OrgPolicyRuleUnknown` (warning) and XPD103 `OrgPolicyNotAvailable` (warning), all three in both CLI builds; XPD100 `OrgRepositoryUnavailable` (warning) and XPD101 `OrgLicenseRequired` (error), `xping-org` only. No new exit code: `xping-org` exits 5 `LicenseNotValid` with Spec 075's meaning. Two additive public-schema changes when phase 1 is built: `policy.org` in the check result (Spec 007 §5) and `orgPolicy` in a history change file (Spec 083 §5.3); one new public schema, `schema/org-policy.schema.json`.

## 1. Summary

Pre-spec §10 draws the paid line at the organization: org-wide policy, a self-hosted dashboard over many `xping-history` refs, audit reports. Q26 fixes how: no runtime plugins; the dashboard and reports are **separate tools over public contracts**; org policy reaches `check` **as config, not code**.

- **Org policy** (§5) is a small YAML file, a policy **floor**: `check` takes the stricter of org, base and head for every finding. The pipeline hands it to Xping through `XPING_ORG_POLICY` or `XPING_ORG_POLICY_FILE`; Xping reads a value or a path, never fetches it. Read by the MIT `xping` (recommended free, B1).
- **`xping-org collect`** (§6) reads the history ref of every repository listed in a manifest, with the customer's own credential, and writes one **snapshot** JSON: per repository, the same totals as `xping stats --format json`, the change files, the flakiest tests.
- **`xping-org site`** (§7) turns snapshots into a **static HTML site** with no JavaScript. The customer hosts it wherever they host internal pages. There is no server, database or login to run, and no Xping service.
- **`xping-org audit`** (§8) writes a deterministic report for a date range: who runs Xping, under which org policy, and what weakening reached default branches, with detail from archived check results when the customer keeps them.

Rules of thumb: **a floor only raises**. **The CI moves files, Xping reads paths** (as Specs 051, 068, 069, 082). **`xping-org` speaks git to the customer's own hosts and nothing else** (§9). **Same input files, same bytes**.

## 2. Conventions

As Spec 075 §2. Also:

| Term | Meaning |
|---|---|
| Org policy | The file of §5. Not `.xping.yml`; never in the checked repository. |
| Floor | The level the org policy gives a rule (§5.3). |
| Manifest | `xping-org`'s input listing repositories (§6.1). |
| Snapshot | One `collect` output (§6.4). |
| Archive | A folder of check-result JSON files (Spec 007) the customer's pipelines kept (§8.2). |
| Digest | `OrgPolicy.Digest` (`Xping.Core/Config`): lowercase hex SHA-256 of the whole parsed document as an untyped tree (Spec 005 §4's nodes, every scalar as its source text, before anything unknown is dropped or typed, so every `xping` version gets the same digest for the same file) written as canonical JSON (keys sorted ordinal, no whitespace, UTF-8), so line endings, comments, key order and a trailing newline lost in a CI variable don't change it. `check`, `record` and `collect` use the same code. |

## 3. Gates

| Gate | Condition | Why |
|---|---|---|
| G0 | About 10 teams run the free CLI actively (pre-spec §10). There is no telemetry: teams say so, optionally with `xping stats` output shared by hand (Spec 083). | Pre-spec §10, §12 item 8. |
| G1 | Spec 075 B1 decided. | What is paid decides whether `xping-org` is the first licensed feature (then Spec 075 phases 1–2 are built with this spec's phase 2). |
| G2 per phase | At least two organizations asked for that phase's component. | XL total; each phase ships alone (§17), so build only what is asked for. |

## 4. Components

| Part | Repository | License check | Reads | Writes |
|---|---|---|---|---|
| Org policy reader and floor (Specs 005, 019) | this one, MIT | none (B1) | `XPING_ORG_POLICY` / `XPING_ORG_POLICY_FILE` | `policy.org` in the check result, `orgPolicy` in change files |
| `schema/org-policy.schema.json` | this one | — | — | public contract at first release (AGENTS.md exception) |
| `xping-org` executable: `collect`, `site`, `audit`, `license verify` | `xping-dev/xping-pro`, private | yes, fail closed (§10) | manifest, history refs or bundles, snapshots, archives | snapshot, site folder, report |
| Manifest, snapshot and audit-report schemas | `xping-dev/xping-pro` | — | — | versioned as `schema/README.md`; not public contracts of this repository |

`xping-org` is a separate executable, not a command of `xping-pro`: it never runs in a PR check, needs none of the command tree, and an org's scheduled pipeline installs it alone. It references the OSS packages at the exact version (Spec 075 §12.1–§12.2): `Xping.History` (history reader, fold, `HistoryTotals`), `Xping.Core` (config parsing, catalog titles), `Xping.Reporters` (check-result reader, Spec 007 §9). Its **inputs** are only files of the public schemas (history, check result, stats shape) and its own manifest, so a snapshot of a repository written by an older or newer `xping` of the same major reads as `stats` would read it (Spec 006 §4). It never references `IRule`, facts or analyzers.

Released as Spec 075 §12.3 releases `xping-pro`: public binaries in `xping-dev/xping-pro-releases`, the same RIDs, `SHA256SUMS`, SBOM, Sigstore bundle, and an OCI image `ghcr.io/xping-dev/xping-org`.

## 5. Org policy (OSS)

### 5.1 File

```yaml
schemaVersion: "1.0"
name: acme-baseline          # [a-z0-9-]{1,64}; shown in results
policy:
  default: warn
  categories:
    weakening: warn
  rules:
    XP004: block
  agents:
    default: block
```

- Root keys: `schemaVersion`, `name` (both required), `policy` (required, at least one entry). `policy` takes exactly Spec 005 §6.1's `policy` keys (`default`, `categories`, `rules`, `agents`) with their values and checks (locked rules named → error; overlay below root → error). No `overrides` (paths belong to a repository), no `suppressions`, `results`, `history`, `analysis` or `capture`.
- Parsed by Spec 005's YAML subset and validation (§4, §5, §8 there), against `schema/org-policy.schema.json` (`$id` `urn:xping:schema:org-policy:v1`, `x-xping-version` `1.0`, under Spec 007 §10's compatibility test). A newer minor's unknown key is XPD010 naming the source; another major is XPD099. Paid-range IDs follow Spec 075 §10.2 (XPD098).
- **Unknown rule IDs and categories are not errors here**, unlike Spec 005 §16. One org file serves repositories pinned to different `xping` versions; when the org adds `XP011: block`, an older CLI must not exit 2 on every PR. An ID matching `^XP[0-9]{3}$` outside XP500–XP999 (the paid range keeps XPD098 only), or a category this build doesn't know, is ignored, with one XPD102 per command naming the first and the count. The cost: a typo in the org file is a warning, not an error; the org catches it by running the newest `xping` with the file in its policy repository's own CI (XPD102 shows there).
- At most 64 KiB.

### 5.2 Sources

The first variable with content wins; an empty or whitespace-only one is skipped when picking, so an empty content variable never hides a valid path:

1. `XPING_ORG_POLICY`: the file's content.
2. `XPING_ORG_POLICY_FILE`: a path in the job's file system, read as a regular file only; relative to the working directory.

No command-line option and no repository file. An org sets the variable at org level (a GitLab group variable, an Azure DevOps variable group, a GitHub organization variable mapped in the workflow) or in a shared pipeline template that checks out the org's policy repository with the CI's own checkout step. Xping fetches nothing (§9).

| Case | Result |
|---|---|
| Neither variable set | No org policy, no diagnostic; exactly today's behaviour. |
| At least one set, none with content (a template mapping an org variable the run can't see: a fork PR, a protected variable on an unprotected branch) | No floor; XPD103 (warning) naming the variables, so the PR comment and summary say the floor is off. Unlike Spec 075 §6, never silent. |
| The path doesn't exist, on a PR whose `PullRequest.IsFork` is `true` or unknown (Spec 008) | As the row above: the template's checkout of a private policy repository fails on fork PRs, and the author can't fix it. |
| Otherwise: the path missing, unreadable or not a regular file; over 64 KiB; invalid; another major | **XPD099, exit 2** in `check` (CI, `--local`) and batch `analyze`. An org that wired a floor meant it; a silent fallback would lower blocking (Spec 005 §1: "a typo must never silently disable blocking"). |

The reference docs tell template authors to skip the policy checkout on fork PRs rather than fail the job. In `record`'s change stage (Spec 083 §5.2) XPD099 is reported through XPD072 and the change isn't counted, so `record` never fails on it.

Read by every command that resolves policy: `check`, batch `analyze`, `record`'s change stage. Nothing else reads it.

### 5.3 Floor

Spec 019 §4.2 gains a third side:

```
org   = OrgFloor(orgPolicy, rule, agentRun)                     (unset when no org key decides)
repo  = max over repository sides s of LevelOn(s, rule, policyPath, agentRun)
level = org is set ? max(org, repo) : repo
level = PolicyLevels.ApplyCeiling(level, finding.Ceiling)
```

`OrgFloor` walks Spec 019 §4.1's steps **without** the catalog default: `policy.default`, then `policy.categories[c]`, then `policy.rules[r]`, then the `agents` overlay on agent runs, each if set in the org file; no key set → unset, and the rule has no floor. So an org file with only `rules: { XP004: block }` floors XP004 and leaves every other rule to the repository, which can still turn it `off`. A locked rule returns unset.

- **Only raises.** A repository's `overrides`, `policy` or a lower agent overlay can't go below the floor. A locked rule ignores it, as it ignores every key (Q20).
- Without a diff base (`ConfigSides.Single`) the floor still applies.
- `Decide`'s entry path is `org.policy.…` (the org key `OrgFloor` used last) when the org floor strictly raised the level; a tie keeps the repository's entry.
- `PolicySummary.Applied` is `agent` also when only the org policy has `agents` (Spec 019 §7).
- Suppressions apply to floored findings as to any other (O2). Suppressed findings stay in `suppressed[]`, so the audit sees them (§8).
- Rules off on every repository side and without an org floor above `off` still don't run (Spec 019 §5): a floor can turn a rule on, and a rule the org doesn't name can still be turned off.

### 5.4 PR safety and enforcement

The floor is pipeline input, like the license sources 1–3 (Spec 075 §6): a same-repository PR can edit its own pipeline file and drop the variable, which also lets it delete the `check` step. Xping can't close that; the provider can. Reference docs recommend running the org's `check` from a pipeline definition the repository can't edit: GitHub rulesets' required workflows, GitLab pipeline execution policies, Azure DevOps required templates or a build-validation policy pointing at a central pipeline. Which provider tiers offer these is checked when phase 1 is built *(expected)*. Xping does not verify how it was run. A change file's `orgPolicy` records the floor the default-branch `record` job applied, not the PR check's; evidence that a PR's own check ran under the floor comes only from archived check results' `policy.org` (§8).

### 5.5 Output

- Check result (Spec 007 §5): `policy.org: { name, digest }` when an org policy applied; absent otherwise. Additive, a check-result minor bump.
- Change file (Spec 083 §5.3): optional `orgPolicy: { name, digest }`, same values, when the change stage applied one. Additive, a history minor bump (Spec 006 §4). `history verify` (Spec 084) checks only its shape. `name` matches §5.1's pattern, so Spec 083 §7's privacy rule is kept by `stats`, which doesn't print it.
- Text, PR comment, summary: one line under the policy summary, `org policy: acme-baseline (3f2b9c1)` (digest cut to 7, Spec 034 §2). Reporters show the entry path for raised findings as they do for overlays.

## 6. `xping-org collect`

```
xping-org collect --manifest <file> --output <snapshot.json> [--cache <dir>] [--license <path>] [--verbose]
```

### 6.1 Manifest

```yaml
schemaVersion: "1.0"
orgPolicy: policies/baseline.yml        # optional, relative to the manifest: the floor repositories should carry
repositories:
  - id: shop-api                        # [a-z0-9-]{1,64}, unique
    group: payments                     # optional label for the site
    url: https://github.com/acme/shop-api.git
    ref: xping-history                  # default xping-history; Spec 005 §6.4's ref check
    window: 100                         # optional: the repository's history.window (Spec 005 §6.4)
    credential: { variable: ORG_GITHUB_READ, user: x-access-token }   # optional
  - id: legacy-billing
    bundle: /mnt/xping/legacy-billing.bundle   # a Spec 069 history file the pipeline put there
    subject: { host: github.com, namespace: acme }   # required with bundle: what the license binds (§10)
```

- Exactly one of `url` and `bundle` per entry. `subject` is required with `bundle` and an error with `url` (whose subject comes from the URL, §10). `window`: `collect` reads only the history ref, so it uses the window of the last compaction (`stats/state.json`'s `window`, Spec 006 §6.1); `window` in the manifest is the fallback for a history never compacted, default Spec 005's default. A manifest `window` that differs from `state.json`'s is XPD100 (warning, the repository still collected) so the mismatch with the team's `xping stats` is visible. `url`: `https://` (or `http://` for a self-hosted server), `ssh://` or scp form. A password part is an error everywhere, and any user part on `http(s)` (secrets never in a file); the SSH forms' user (`git@host:…`) is allowed and, for binding, removed as Spec 075 §7.1 removes it. Duplicate `id`s or URLs are errors.
- `credential`: the name of an environment variable holding a read token, and optionally `user` for Spec 026 §4.2's Basic form; a value in JWT form is sent as Bearer, detected as Spec 026 §4.2 does. Only with `https`: with `http` it is a manifest error, since the token would cross the network in clear. Absent: git's own configuration (a developer's credential helper, the runner's SSH key). Recommended: one read-only token per host (GitHub fine-grained `contents: read`, GitLab `read_repository`, Azure DevOps Code (Read)).
- Same YAML subset and error style as Spec 005; any error is exit 2 before any fetch.

### 6.2 Fetch

Per entry, in manifest order, one at a time (bounded load on the customer's git host):

- `url`: one bare cache repository per `id` under `--cache` (default a temp folder, deleted at exit), with Spec 026 §5.1's hook and housekeeping settings only (`core.hooksPath` an empty folder, `gc.auto=0`, `maintenance.auto=false`) and none of its partial-clone settings (no `promisor`, `partialclonefilter` or `extensions.partialClone`, no `--filter`), since this fetch needs every blob at the tip; its `config` file is rewritten from scratch on every run (only these keys and the remote), so a reused `--cache` folder can't bring its own hooks, `core.sshCommand`, `include.path`, helper or partial-clone settings; a cache folder is trusted no more than its config is. Its one remote, `history`, is the URL; then `git fetch --depth=1 --no-tags history +refs/heads/<ref>:refs/xping-org/<id>`. Full blobs at the tip: the fold reads every shard, change file and pending run (as `stats`, Spec 083 §4.3). With a `credential`, Spec 026 §4.3 applies as written for that remote: header through the environment scoped to the URL, helpers and askpass off, inherited environment config dropped, and `git ls-remote --get-url history` compared with the URL, so an `insteadOf` rewrite is refused (XPD100 `fetchFailed`).
- `bundle`: unpacked as Spec 069 §5.2 reads it; nothing fetched.
- Then the tree at that commit is read with `Xping.History`'s reader, with the entry's `window`, and `HistoryTotals.Compute` (Spec 083 §4.3–§4.4). History is untrusted (Spec 006 §9.3): the same limits and skip rules apply.

A repository that can't be fetched, isn't Xping history (no `meta.json`), is unreadable or of a newer major, or isn't covered by the license (§10) is one XPD100 with the reason; the others go on. Exit 0 when the snapshot was written, even if every entry is unavailable (the site shows it); exit 2 when the manifest is invalid or `--output` can't be written.

### 6.3 Clock

`collectedAt` is read once per `collect` (Spec 075 §8.1); the same inputs and clock give the same bytes.

### 6.4 Snapshot

```json
{
  "schemaVersion": "1.0",
  "kind": "orgSnapshot",
  "producer": { "name": "xping-org", "version": "2.3.0" },
  "collectedAt": "2027-06-01T03:00:00.000Z",
  "orgPolicy": { "name": "acme-baseline", "digest": "3f2b…" },
  "repositories": [
    {
      "id": "shop-api", "group": "payments",
      "source": { "url": "https://github.com/acme/shop-api.git", "ref": "xping-history" },
      "state": "available",
      "tip": "a1b2…",
      "stats": { "…": "exactly Spec 083 §4.5's JSON" },
      "changes": [ { "commitSha": "…", "recordedAt": "…", "orgPolicy": { "name": "…", "digest": "…" }, "findings": [ { "ruleId": "XP001", "count": 1, "suppressed": 0 } ] } ],
      "flaky": [ { "key": "…", "environmentKey": "…", "runs": 100, "flakyRuns": 7, "finalFailures": 1, "lastFailure": "…" } ]
    },
    { "id": "legacy-billing", "source": { "bundle": "/mnt/xping/legacy-billing.bundle" }, "state": "unavailable", "reason": "unreadable" }
  ]
}
```

- `stats` is byte-for-byte the object `xping stats --format json` would print for that history with the same `window` (minus `producer`), so the org's numbers are the sum of what each team can check themselves.
- `changes`: every change file on the tip (about `retainDays` of commits, Spec 083 §5.4), sorted by `recordedAt`, then `commitSha`. Lifetime counts are in `stats.findings`.
- `flaky`: the 50 entries with the most `flakyRuns + finalFailures` in their window, ties by `key`, then `environmentKey`, then `target` (absent first), ordinal; test keys and environment keys as stored. Names reach the site, which the org hosts for itself (§11).
- `reason`: `fetchFailed | notHistory | unreadable | newerMajor | notLicensed`. Never git's stderr (it could hold a URL with a host the org doesn't want in a report); that goes to the verbose log, redacted.
- Schema in the private repository (`schema/org-snapshot.schema.json`), versioned as `schema/README.md`. Snapshots are the long-term audit store: the customer keeps them (an artifact, a folder, a repository of their own), since change files leave history after `retainDays`.

## 7. `xping-org site`

```
xping-org site --snapshots <dir> --output <dir> [--archive <dir>] [--license <path>]
```

- Reads every snapshot in `--snapshots` (`*.json`, `kind: orgSnapshot`); the latest by `collectedAt` is "now", the others give trends. A repository unavailable in the latest snapshot shows its last available data, marked stale with that snapshot's date. Change files are merged across snapshots by `commitSha`, so trends outlive retention.
- Writes a folder of static HTML files and their JSON: an org page (one row per repository: last run, runs, tests, failed-first-time rate, changes analyzed and with findings, share of recent changes under the manifest's org policy digest), one page per repository (Spec 083's totals, findings per rule over time, flakiest tests) and one per rule (repositories by findings). Layout is the phase's call; the contract is the files and their data.
- **No JavaScript, no external resource.** Charts are inline SVG generated at build time; styles inline. Each page carries `<meta http-equiv="Content-Security-Policy" content="default-src 'none'; style-src 'unsafe-inline'; img-src data:">`. Every string from history, a snapshot or an archive is HTML-escaped: they are untrusted (Spec 006 §9.3, Spec 007 §9), and a test name is the obvious injection path.
- Pure over its inputs: no network, and the clock is read only for the license check (§10), never written to output, so the same files give the same bytes whenever the license is usable. Hosting is the customer's (an internal static host, a private Pages site, a file share); the org pipeline that runs `collect` runs `site` after it and publishes the folder with its own steps.

## 8. `xping-org audit`

```
xping-org audit --snapshots <dir> --from <date> --to <date> [--archive <dir>] [--format json|html] [--output <file>] [--license <path>]
```

### 8.1 Content

For `[from, to]` (UTC dates, inclusive), per repository and summed for the org:

| Section | From |
|---|---|
| Coverage: in the manifest, history available, runs recorded in the period, last run, last compaction | snapshots |
| Org policy on default branches: merged changes in the period whose `record` job applied the manifest's digest, another digest, none | change files' `orgPolicy` (the `record` job's floor, not the PR check's, §5.4) |
| Org policy in PR checks (only with `--archive`): checks in the period with the manifest's digest, another, none | archived results' `policy.org` |
| Weakening reached the default branch: per rule, findings and suppressed findings on changes merged in the period | change files (merged across snapshots by `commitSha`) |
| Blocked and suppressed in PR checks (only with `--archive`): each check result in the period with outcome `block`, and each suppressed finding with its rule, subject, source and reason | archive |

- **Dates.** A change file is in the period by the UTC date of its `recordedAt` (the `record` job's time, which approximates the merge date; the report says so). Runs in the period are the difference of `stats.runs` between the last snapshot collected on or before `from` and the last on or before `to`; when no snapshot is on or before `from`, the column is the latest count with "since <first snapshot date>". Last run and last compaction are those of the last snapshot on or before `to`.
- Counts from change files are a lower bound, as Spec 083 §5.1 says; the report says so.
- Pure, as `site` (§7): the clock only for the license check; the latest snapshot's `collectedAt` is "as of"; same inputs, same bytes. `json` against `schema/audit-report.schema.json` (private, versioned); `html` with §7's rules.

### 8.2 Archive

`--archive <dir>`: `<dir>/<repository id>/**/*.json`, check results (Spec 007) the customer's pipelines saved with `--output` and moved there with their own steps (provider artifact download, a shared volume). Read with `CheckResultReader` (Spec 007 §9: hostile input, 8 MiB, XPD015/XPD016 per file). A file is in the period by `timing.startedAt` (Spec 007 §3.4), which every written result carries; a file without it is skipped with XPD016. `xping-org` never downloads artifacts itself (§9, O3).

## 9. Outbound calls and the hard rules

| Program | Outbound call | To | Inside the customer's environment? |
|---|---|---|---|
| `xping`, `xping-pro` (§5) | none new; the org policy is a variable or a local path | — | yes |
| `xping-org collect` | `git fetch`, read only, of one ref per manifest `url` | the git hosts the customer lists, with the customer's credential or git config | yes: the customer's own repositories on their own provider account (SaaS or self-hosted), read by a program they run on their own runner or machine |
| `xping-org site`, `audit`, `license verify` | none | — | yes |

No HTTP client in `xping-org`, no provider API, no Xping host, no download of anything, no push. The private repository's tests forbid `HttpClient` construction, as Spec 075 §15.

**How AGENTS.md applies.** AGENTS.md governs this repository: `xping` and, through Spec 075 §4, `xping-pro`. Its rule "git fetch/push with the repository the job runs for" is written for a CI step checking one repository. `xping-org` exists to read many repositories, so its rule in the private repository's AGENTS.md is: **read-only git fetch of the history refs (or local bundles) the customer's manifest lists, nothing else**. Data still moves only between the customer's git hosts and the customer's machine. This is a reading of "no data leaves the customer environment", not a change to this repository's hard rules; O1 asks the user to confirm it before phase 2.

Deterministic and no LLM, as everywhere: every number comes from Spec 006's fold and Spec 083's totals; every `xping-org` command reads the clock once, for the license check (§10); only `collect` writes a time (`collectedAt`, §6.3).

## 10. Licensing

`xping-org` uses Spec 075's `Xping.Licensing` unchanged: same envelope, keyring, sources 1–3 (`--license`, `XPING_LICENSE`, `XPING_LICENSE_FILE`; there is no repository, so no `.xping-license`), dates and grace.

- **Fails closed.** `xping-org` is the paid feature; without a usable license there is no OSS behaviour to fall back to. Every command except `license verify` checks it first: not usable → XPD101 with Spec 075 §9.2's reason, **exit 5** (`LicenseNotValid`, the meaning Spec 075 §9.3 gave it). `grace` works and warns (XPD097), so a late invoice doesn't stop a scheduled pipeline. Spec 075 B2 (fail open) is about `check`; it doesn't apply here.
- **Entitlements**: `org.dashboard` for `site`, `org.audit` for `audit`; `collect` needs either. An ungranted command is XPD101, exit 5.
- **Binding**: each manifest repository's subject is read from its `url` by Spec 075 §7.1's `origin` rules. One not covered by any subject is XPD100 `notLicensed` and isn't fetched. A `bundle` entry has no URL: it needs `subject: { host, namespace }` in the manifest, checked the same way. A bundle carries no repository identity, so that subject is taken on trust; the reference docs list it beside Spec 075 §13's limits.
- `xping-org license verify [--manifest <file>]`: Spec 075 §9.3's output and exits, plus which manifest repositories are covered.

## 11. Privacy and security

- A snapshot and the site hold repository URLs, test keys and environment keys, which `stats` never prints (Spec 083 §7). They stay with the org: written to local files, published only by the customer's own steps. The reference docs say so and recommend the same access as the repositories themselves.
- No credential is ever written to a snapshot, site, report or log; manifest credentials are variable names, and their values are registered with `Redaction`.
- Untrusted input everywhere: history (Spec 006 §9.3), check results (Spec 007 §9), snapshots (written by `collect`, but stored where others can write): `site` and `audit` validate snapshots against their schema and skip an invalid one with XPD100 `unreadable` naming the file.

## 12. Diagnostics

| Code | Name | Severity | Build | When |
|---|---|---|---|---|
| XPD099 | `OrgPolicyInvalid` | error | `xping`, `xping-pro` | §5.2: an org policy source is set and can't be used. Names the source (`XPING_ORG_POLICY`, `XPING_ORG_POLICY_FILE=<path>`), the reason and, for invalid content, Spec 005's message with line and column. Exit 2; in `record` reported through XPD072. |
| XPD100 | `OrgRepositoryUnavailable` | warning | `xping-org` | §6.2, §10, §11: a manifest repository or a snapshot left out; names the `id` (or file) and the reason. |
| XPD101 | `OrgLicenseRequired` | error | `xping-org` | §10: no usable license or entitlement; Spec 075's reason and the hint ``run `xping-org license verify` ``. Exit 5. |
| XPD102 | `OrgPolicyRuleUnknown` | warning | `xping`, `xping-pro` | §5.1: the org policy names a rule ID or category this build doesn't know; ignored. Names the first and the count; hint ``the org policy was written for a newer xping``. |
| XPD103 | `OrgPolicyNotAvailable` | warning | `xping`, `xping-pro` | §5.2: an org policy variable is set but nothing with content was found (empty variables, or a missing file on a fork PR); no floor applies. Names the variables and the reason. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md` when phase 1 is built (XPD100–XPD101 declared only, for numbering, as Spec 075 §14 does for XPD095–XPD097).

## 13. Tests

**This repository** (phase 1): `Xping.Core.Tests` `TheOrgFloorRaisesALevel` / `AnOverrideCantGoBelowTheFloor` / `ALockedRuleIgnoresTheFloor` / `AFloorCanTurnAnOffRuleOn` / `ARuleTheOrgDoesNotNameCanStillBeTurnedOff` / `ATieKeepsTheRepositoryEntry` / `AnOrgPolicyWithOverridesIsInvalid` / `AnOrgOverlayMakesTheRunAgentPolicy`; config `TheContentVariableWinsOverThePath` / `AMissingOrgFileIsXPD099` / `AnotherMajorIsXPD099` / `AnEmptyVariableIsXPD103AndNoFloor` / `AnUnknownRuleIdIsXPD102AndIgnored` / `TheDigestIgnoresLineEndingsAndATrailingNewline` / `TheDigestKeepsUnknownRuleIds` / `AnEmptyContentVariableDoesNotHideThePath` / `AMissingFileOnAForkPullRequestIsXPD103`; `Xping.Cli.IntegrationTests` `AnInvalidOrgPolicyIsExit2` / `RecordCountsTheChangeWithoutAnOrgPolicyOnlyWhenUnset` / `TheResultNamesTheOrgPolicy` / `TheChangeFileCarriesTheDigest`; schema compatibility covers `org-policy.schema.json`.

**Private repository**: manifest validation per rule of §6.1; `collect` over local bare repositories and bundles in `samples/` (no network: `file://` remotes; the HTTP guard of Spec 075 §15), `TheSnapshotStatsEqualXpingStats` (the same history and window through `xping stats --format json` and `collect`) / `AnUnreachableRepositoryIsXPD100AndTheRestGoOn` / `AnUnlicensedRepositoryIsNotFetched` / `ABundleNeedsASubject` / `ACredentialOnHttpIsRefused` / `AnScpUrlWithAUserIsAccepted` / `TheCacheIsNotAPartialClone` / `TheCredentialHeaderIsScopedToItsUrl` / `AnInsteadOfRewriteIsRefused` / `AHookInAReusedCacheDoesNotRun`; `site` and `audit` goldens over fixed snapshots, `AScriptInATestNameIsEscaped`, `TheSiteLoadsNothingExternal` (every page parsed, no `src`/`href` outside the folder), `ChangesMergeAcrossSnapshotsByCommit`; licensing `NoLicenseIsExit5` / `GraceWarnsAndRuns` / `AnUngrantedEntitlementIsExit5`.

## 14. Decisions

| Question | Decision |
|---|---|
| How org policy reaches `check` | A config file through a variable, read as a floor (§5); no code, no plugin (Q26). |
| Org policy delivery | Pipeline variable or path; Xping fetches nothing (§5.2, §9). Enforcement is the provider's (§5.4). |
| Broken org policy | Exit 2 in `check` (§5.2); an empty variable or an unknown rule ID is a warning (§5.1–§5.2); never silent. |
| Digest | Over the whole parsed document as canonical JSON (§2), so CI variables and files, and old and new CLIs, agree. |
| Org policy keys | `policy` only; no overrides or suppressions (§5.1, O2). |
| Where the tools live | One private executable `xping-org` over public schemas and exact-version OSS packages (§4). |
| Dashboard | Static, no-JavaScript site built from snapshot files; hosted by the customer (§7). No server, no database, no login. |
| History beyond retention | Snapshots the customer keeps (§6.4); history stays as it is. |
| Audit detail | Change-file counts always; per-finding detail only from archived check results (§8). History gains no finding text (Q23). |
| Outbound calls | `collect`: read-only git fetch of listed refs; nothing else in any tool (§9). |
| Tools' license | Fail closed, exit 5 (§10); `check` stays fail open (Spec 075 §9.2). |

## 15. Open points

Business (the user decides):

- **B1. Is org policy free?** Recommended: yes. It is a few dozen lines in `check` with no license check (Spec 075 §3 already says so), and gating it behind `xping-pro` would make a lapsed license (fail open) silently drop an org's `block` floors. The paid part is `xping-org`. Alternative: only `xping-pro` reads it.
- **B2. Pricing unit for `xping-org`.** Recommended: per licensed namespace, as Spec 075 B3, with repositories counted on trust. Alternative: a repository count in `terms`.
- **B3. Static site or hosted app.** Recommended: static (§7). A served app with SSO, filtering and drill-down is what some buyers expect, but it is a product to operate and secure; it can come later over the same snapshots.
- **B4. Which component first** (G2). Recommended: org policy, then collector plus site, then audit (§17). Audit first if the first buyers are compliance-led.
- **B5. "Setup/audit as a paid service"** (pre-spec §10): a service contract, no code here.

Technical:

- **O1. Hard rule for `xping-org`** (§9). Confirm that reading listed repositories' history refs with the customer's credential satisfies "no data leaves the customer environment", and that the private repository's AGENTS.md states the rule as §9 does. Recommended: yes.
- **O2. Restricting suppressions of floored rules.** An org may want "no config suppression of XP004". Recommended: not in v1; the audit lists suppressions. Adding it is an additive key (`suppressions.configAllowed: false` per rule) and a Spec 019 change.
- **O3. Provider API in `xping-org`.** Listing an org's repositories and downloading check-result artifacts would save the customer two pipeline steps, but adds an HTTP client and provider tokens with wider scopes. Recommended: no; manifest and archive are files.
- **O4. A pipeline dropping the org variable** could be an XP010 row (Spec 086). Recommended: decide when phase 1 is built, with real pipeline templates in hand.

## 16. Changes to other specs

Now (this PR):

- **Spec 075** header, §3, §4, §9.3, §14 and its work-breakdown row: org policy and the tools point here; the private repository copies AGENTS.md's hard rules unchanged except `xping-org`'s fetch rule (§9); exit 5 and XPD097 are also used by `xping-org` (§10).
- **Spec 005** §6.7 (G11) and **Spec 019** §1: a pointer that the org floor (§5) is the one policy source outside `.xping.yml`, once built.

When built, in the PR that changes the behaviour (AGENTS.md):

- **Spec 005**: org policy parsing (§5.1–§5.2), `docs/reference/config.md` section, `schema/org-policy.schema.json`.
- **Spec 019** §4.2, §7: the floor (§5.3).
- **Spec 007** §5: `policy.org`, check-result minor bump.
- **Spec 083** §5.2–§5.3, **Spec 006** §4: `orgPolicy` in change files, history minor bump; **Spec 084**: its shape check.
- **Specs 034–036**: the org policy line (§5.5).
- **Spec 046**: reference pages for org policy and enforcement (§5.4), and for `xping-org`.

## 17. Implementation phases

Each phase ships alone and has its own G2 gate (§3). Built on `feat/spec-076-paid-org-layer` off `main` for the OSS part; the private repository follows its own copy of the workflow.

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Org policy | `1-org-policy` | §5, §12 (XPD099, XPD102, XPD103; XPD100–XPD101 declared), §16's OSS changes | This repository's | — (G0, B1 decided; Specs 005, 019, 038, 083 built) |

Phases 2 to 4 are in the private repository, not phases here. Each ships alone, after its G2 gate:

- **2. Collector** (private, M): §6, §9, §10, `license verify`. Tests: the private manifest, `collect` and licensing ones. After Spec 075 phases 1–2 and O1; phase 1 is needed only for `orgPolicy` in change files, not to read history.
- **3. Site** (private, L): §7, §11. Tests: the `site` goldens and escaping. After phase 2 and B3.
- **4. Audit** (private, M): §8. Tests: the `audit` goldens. After phase 2 (3 for `html`).

Write `TheSnapshotStatsEqualXpingStats` first in phase 2: it is what lets a team trust the org's numbers.

## 18. Acceptance criteria

This repository's part (phase 1). Phases 2 to 4 are checked in the private repository.

- Every test of §13 for this repository passes.
- With no org policy variable set, every check result and change file is byte for byte what it was before this spec.
- An org floor raises levels and never lowers them; a rule the org file doesn't name can still be turned off.
- XPD099, XPD102 and XPD103 are emitted as §5 says; XPD100 and XPD101 are declared; `DiagnosticCodes` and `docs/reference/diagnostics.md` stay in sync.
- `schema/org-policy.schema.json` exists with a baseline, and the check-result and history minor bumps pass the compatibility test.
- §16's "when built" changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
