---
spec: "075"
status: on-hold
depends_on: ["004", "005", "007", "008", "011", "018", "019", "027", "038", "039", "046", "056", "057", "058", "061"]
---

# Spec 075: Offline License Validation

> **On hold (2026-12-03): waits on the first paid feature.** Phases 2 and 3 are in the private repository, and the spec isn't needed before Xping has a paid feature (PR #136). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#7-optional-future-enhancements) (pre-spec §10 "signed license file validated offline — no phone-home"; Q26). This file says exactly what to build. Optional: built only together with the first paid feature (§3), after about 10 active teams, and only once B1 (§17) is decided.
> Contract: the license file (§5), how the paid build `xping-pro` finds it (§6), binds it to a repository (§7), dates it (§8) and acts on it (§9); the reserved rule-ID range XP500–XP999 and what the MIT CLI does with it (§10); the OSS composition seam `XpingComposition` and `IRuleGate` (§11); how `xping-pro` is built and released (§12). Code: `Xping.App` (new, OSS, split out of `Xping.Cli`), `RuleCatalog` as a value in `Xping.Core/Rules`; in the private repository, `Xping.Licensing` and the `xping-pro` executable.
> Four new diagnostics: XPD095 `LicenseUnavailable` (warning), XPD096 `LicenseExpiresSoon` (info), XPD097 `LicenseInGracePeriod` (warning), all three emitted only by `xping-pro` (XPD097 also by Spec 076's `xping-org`); XPD098 `RuleNotInThisBuild` (info), emitted by both builds. One new exit code, 5 `LicenseNotValid`, used by `xping-pro license verify` and by Spec 076's `xping-org` (§10 there). One check-result value: `producer.name` may be `xping-pro` (Spec 007 §3.1), a minor bump of the check-result schema in phase 1 (Spec 007 §10, Q22). No new config key, no new package in an OSS shipped project, no history change.

## 1. Summary

Paid features ship in a separate build, `xping-pro`, composed in a private repository from this repository's projects (as NuGet packages) plus paid code, with its own composition root (Q26). `xping-pro` unlocks the paid parts with a license file signed by Xping and checked **offline**: no license server, no phone-home, no telemetry. The MIT CLI `xping` never reads, checks or asks for a license.

- **One line of text** (§5): a version tag, a key ID, a JSON payload and an ECDSA P-256 signature, base64url, dot-separated. It fits a CI secret.
- **Found** in `--license <path>`, the `XPING_LICENSE` or `XPING_LICENSE_FILE` variable, or `.xping-license` at the repository root, read from the base commit on a PR (§6).
- **Bound** to where the code lives: a provider host and a namespace (GitHub owner, GitLab top-level group, Azure DevOps organization), read from the provider context in CI and from `origin` locally (§7). Seats are not counted (§7.3).
- **Dated** by day, against the UTC date read once per command, with 30 days' grace after expiry (§8).
- **Fails open** (§9): without a usable license `xping-pro` behaves exactly like `xping` of the same version, plus one warning. A license problem never changes the exit code of `check`.
- **Honest about limits** (§13): .NET IL can be patched. The license keeps honest customers honest; it is not DRM, and nothing is obfuscated.

Rule of thumb: **`xping-pro` without a license is `xping`**. Every finding `xping` would give, `xping-pro` gives too, with or without a license.

## 2. Conventions

| Term | Meaning |
|---|---|
| OSS build | `xping`, built from this repository (MIT). |
| Paid build | `xping-pro`, built in the private repository `xping-dev/xping-pro` (§12). |
| Paid rule | A rule class in the private repository, ID in XP500–XP999 (§10). |
| Entitlement | A string a license grants and a paid feature needs, `<area>.<name>`, lowercase (`rules.mutation`, `reports.audit`). |
| Subject | A `{ host, namespace }` pair a license is bound to (§7). |
| Today | The UTC calendar date of the clock read once per command (§8). |

Dates are `YYYY-MM-DD`, compared as dates. Base64url is RFC 4648 §5 without padding.

## 3. What is paid, and when to build this

Pre-spec §10 lists the paid side. Where each candidate stands:

| Candidate | Spec | Needs this license check? | Status |
|---|---|---|---|
| Mutation-backed scoring (XP011) | 068 | Only if paid | Recommended free (068 O1) |
| Deep semantic C# | 071 | Only if paid | Recommended free (071 O2) |
| More languages (Java, Python, JS/TS) | 072–074 | Only if paid | Recommended free (072/073 O2) |
| Org-wide policy | 076 | No: config, read by `check` (Q26) | Specified: a floor read by the OSS `check` (Spec 076 §5, B1 there) |
| Self-hosted dashboard, audit reports | 076 | Yes: the separate executable `xping-org`, same `Xping.Licensing` library, fails closed (Spec 076 §10) | Specified |
| LTS, air-gapped images, SLA, support | — | No: a contract and a download, not a code path | Business |

So, with today's recommendations, **no paid rule exists**, and the only code that would check a license is Spec 076's tools. This spec is built in the same milestone as the first feature that needs it (B1), never on its own: a license with nothing to unlock is cost without value. Until then the only part that lands is §10's reservation of XP500–XP999, made in Spec 004 now so the OSS catalog never takes those IDs.

## 4. Where the code lives

| Part | Repository | Why |
|---|---|---|
| `Xping.App` (commands, pipelines, `XpingApp`, `XpingComposition`, `IRuleGate`) | this one, MIT | The command tree is shared; both executables are thin (§11). |
| `Xping.Cli` (the `xping` executable) | this one | `Program.Main` → `XpingApp.Run(args, XpingComposition.Oss, …)`. No gate, no license code. |
| Reserved range handling, XPD098 (§10) | this one | Needed by the OSS build itself. |
| Codes XPD095–XPD097 and exit code 5 | this one, in `DiagnosticCodes`, `ExitCodes` and `docs/reference/` | One numbering for both builds, so a code is never reused (AGENTS.md). Declared only; nothing in the OSS build emits them. |
| `Xping.Licensing` (file reader, verifier, keyring, binding, dates) | `xping-dev/xping-pro`, private | Used by `xping-pro` and Spec 076's tools. |
| Paid rules, `xping-pro` executable, `license verify` | `xping-dev/xping-pro` | Q26. |
| `xping-org` executable (collector, dashboard, audit) | `xping-dev/xping-pro` | Spec 076 §4. |
| The signing tool | `xping-dev/xping-pro` (`tools/license-issue`) | Vendor side; never shipped. |

The private repository copies AGENTS.md's hard rules unchanged: no outbound calls beyond the OSS build's, no LLM, deterministic, no SDK reference, not AOT or trimmed. For Spec 076's `xping-org` only, the outbound rule is read as allowing read-only git fetches of the history refs its manifest lists, and nothing else (Spec 076 §9); this reading awaits the user's confirmation (Spec 076 O1).

## 5. The license file

### 5.1 Envelope

One line of ASCII, at most 16 KiB, optionally followed by one `\n` or `\r\n`:

```
xpl1.<keyId>.<payload>.<signature>
```

- `xpl1`: the envelope version. Any other first part → `unsupportedFormat`.
- `keyId`: `[a-z0-9-]{1,32}`, names a public key in the keyring (§5.3).
- `payload`: base64url of the UTF-8 JSON in §5.2.
- `signature`: base64url of the ECDSA P-256 / SHA-256 signature, IEEE P1363 form (64 bytes: r ‖ s), over the ASCII bytes of `xpl1.<keyId>.<payload>`. The version and key ID are signed too.

The signature is over bytes, so there is no JSON canonicalization. The payload is parsed only after the signature verifies. Anything else (two lines, whitespace, a fifth part, bad base64url, a signature not 64 bytes) → `malformed`.

### 5.2 Payload

```json
{
  "licenseId": "lic-2027-0042",
  "licensee": "Acme Corp",
  "issued": "2027-03-01",
  "validFrom": "2027-03-01",
  "expires": "2028-02-29",
  "subjects": [
    { "host": "github.com", "namespace": "acme" },
    { "host": "gitlab.acme.internal", "namespace": "*" }
  ],
  "entitlements": ["rules.mutation"],
  "terms": "Up to 50 active committers."
}
```

| Field | Rules |
|---|---|
| `licenseId` | `[a-z0-9-]{1,64}`. Unique per license; the revocation list (§5.4) uses it. |
| `licensee` | 1–200 characters, shown only by `license verify`. Never in the check result, diagnostics included (§9.4). |
| `issued`, `validFrom`, `expires` | Dates; `issued ≤ validFrom ≤ expires`. |
| `subjects` | 1–100 entries. `host`: a lowercase DNS name; optional `pathPrefix`: the path segments a self-hosted server's URLs start with before the namespace (`tfs` for Azure DevOps Server at `https://host/tfs/<collection>/…`, `gitlab` for GitLab on a relative root), only used for `origin` URLs (§7.1); `namespace`: one path segment, compared ordinal-ignore-case, or `*` (every namespace on that host, for self-hosted servers only: the signing tool refuses `*` on `github.com`, `gitlab.com`, `dev.azure.com`). |
| `entitlements` | 1–50 distinct entitlement strings. Unknown ones are ignored (a newer license on an older build). |
| `terms` | Optional, ≤ 500 characters, shown only. The contract, not the file, says what it means (§7.3). |

Unknown properties are ignored, so later payloads can add fields within `xpl1`. A missing or invalid required field → `malformed`. The payload's JSON schema lives in the private repository (`schema/license.schema.json`); it is a contract between licenses already issued and every later `xping-pro`: a release reads every `xpl1` license until it expires.

### 5.3 Keys

- **Algorithm: ECDSA P-256 with SHA-256**, verified with the BCL's `ECDsa.VerifyData`. No new package. Ed25519 is not in the BCL as of .NET 10 *(expected; phase 2 confirms)*, and would need NSec (native libsodium) or BouncyCastle. P-256 verification runs on every RID `xping` ships (it uses the platform's crypto library, which the CLI already needs for TLS and hashing).
- **Keyring**: compiled into `xping-pro` as a list of `{ keyId, SubjectPublicKeyInfo }`. No key is read from disk, an environment variable or the license itself.
- **Private key**: in a cloud HSM-backed key (Azure Key Vault Premium, EC P-256 `ES256`) that only the signing tool's identity can use; never exported. A second, offline key (hardware token) is in the keyring as the recovery key.
- **Rotation**: a new key is added to the keyring one release before it signs anything; licenses carry their `keyId`, so old ones keep verifying. A key is removed only after the grace period of every license it signed has ended (`expires + 30` days; at most 426 days after signing, §8.3).
- **Compromise**: the next release drops the key and the signing tool reissues every live license with the new key. Releases already installed still accept the old key; that is the cost of having no phone-home (§13).

### 5.4 Revocation

A list of revoked `licenseId`s is compiled into each release. A revoked license → `revoked`. Like key removal, it works only from the release that carries it. Short terms (§8.3) bound how long a revoked license keeps working on old releases.

## 6. Finding the license

First match wins; later sources are not read. A variable that is unset, empty or whitespace only counts as absent (a fork PR's pipeline gets empty secrets), as Spec 008 treats empty provider variables:

1. `--license <path>`, a global option of `xping-pro` (not of `xping`, whose parser keeps returning 64 for it).
2. `XPING_LICENSE`: the file's content (one line), from a CI secret.
3. `XPING_LICENSE_FILE`: a path.
4. `.xping-license` at the repository root (Spec 038's root). Which commit, case by case:
   - `check` in CI on a PR or merge-queue run (any CI run whose diff base comes from the provider's target branch, Spec 011): the **base commit** M, with `GitChangeSource.ReadFile` (as Spec 005 reads base config);
   - batch mode: each analyzed change's base;
   - `check` in CI on a push or a schedule: HEAD's commit;
   - `check --local`: the working tree (a developer's own machine gates nothing; the file there is what they committed or are about to).

Why base: a PR can't turn paid rules off by deleting or replacing the file, as it can't turn a rule off by head config alone (Spec 019 §5). A license added in a PR applies from the merge on.

That guarantee covers **source 4 only**. Sources 1–3 come from the pipeline definition, and on every provider a same-repository PR can edit the pipeline file that runs for it (a `pull_request` workflow, `.gitlab-ci.yml`, `azure-pipelines.yml`), so it can point `XPING_LICENSE_FILE` at nothing and fail open (§9.2). That is the same reach a PR already has over the whole `check` step (it can delete it), which only review rules on the pipeline files address, outside Xping's reach; it is no weaker than the OSS build. `XPING_LICENSE_FILE` and `--license` are paths in the job's file system, read as they are: a relative path resolves against the working directory, which on a PR is the PR's checkout.

Every source, the repository file included, is capped at 16 KiB. A path is read as a regular file only (no FIFO or device); larger, unreadable or missing at an explicit path → `unreadable`. No source at all → `missing`.

Guidance (reference docs): use the secret for public repositories, since a committed license is copyable (its binding still holds, §7). The file suits private repositories and developer machines, where `check --local` (Spec 039) and agents have no CI secrets. Fork PRs on GitHub get no secrets, so the file (read from base) is the way paid rules run there.

`XPING_LICENSE` is registered with Spec 008's `Redaction` at startup, for every command, through `XpingComposition.RedactedVariables` (§11): a license is not secret in the cryptographic sense, but it is a customer's commercial document and stays out of logs.

## 7. Binding

### 7.1 This repository's subject

| Where | Host | Namespace |
|---|---|---|
| CI (Spec 008 context), repository on the provider | `ServerUrl`'s host, lowercase | The first segment of `Repository` (GitHub owner, GitLab top-level group, Azure DevOps organization). Azure DevOps on `*.visualstudio.com`: the organization, as Spec 008 derives it, with host `dev.azure.com`. |
| Local, batch, and CI when Spec 008's `RepositoryOnProvider` is false (Azure Pipelines building a GitHub or Bitbucket repository) | `origin`'s URL, with any user and password part removed first, as Spec 011 does (`https://org@dev.azure.com/…`, `https://gitlab-ci-token:…@host/…`) (`git remote get-url origin`, Spec 011): `https://host/ns/…`, `ssh://[user@]host[:port]/ns/…`, `user@host:ns/…`; Azure DevOps `https://dev.azure.com/org/…`, `https://org.visualstudio.com/…`, `org@vs-ssh.visualstudio.com:v3/org/…`, `git@ssh.dev.azure.com:v3/org/…`, all mapped to host `dev.azure.com` and namespace `org`. When a subject for that host has a `pathPrefix` and the URL's path starts with it, the prefix is removed before the first segment is read, so `https://tfs.acme/tfs/DefaultCollection/Proj/_git/r` gives namespace `DefaultCollection`, as Spec 008 does in CI | as left |

Any other shape, no `origin`, or a CI context without `ServerUrl` or `Repository` → no subject → `unbound`. Reading the URL is local; nothing is fetched.

### 7.2 Match

The license is bound when some subject has the same host and either the same namespace (ordinal-ignore-case) or `*`. Otherwise → `notBound`, naming this repository's subject (host and namespace, no repository name).

### 7.3 What binding is not

- **Not a seat count.** Xping can't count users offline without collecting identities, which it never does. Seats (active committers, teams) are a term of the contract, stated in `terms`, on trust. `xping stats` (Spec 083) gives the team numbers it can share by hand if the contract asks.
- **Not proof.** Environment variables and `origin` are set by whoever runs the binary. Binding stops a license being used by accident in the wrong organization; it doesn't stop someone who sets `GITHUB_REPOSITORY` by hand (§13).

## 8. Dates

### 8.1 The clock

`Today` is `TimeProvider.GetUtcNow()` truncated to the UTC date, read **once per command** by the composition root and passed to the gate, so a command never sees two dates. Tests inject a `FakeTimeProvider`.

Rejected sources: the commit's committer date (set by the PR's author, and old for any re-run of an old commit) and provider variables (no common one exists for "run started"). Day granularity makes clock skew irrelevant except at midnight UTC of a boundary day.

### 8.2 States

| Today | State | Paid features | Diagnostic |
|---|---|---|---|
| before `validFrom` | `notYetValid` | off | XPD095 |
| `validFrom` … `expires − 30` | `valid` | on | none |
| `expires − 29` … `expires` | `expiresSoon` (the last 30 days) | on | XPD096 (info) |
| `expires + 1` … `expires + 30` | `grace` | on | XPD097 (warning) |
| after `expires + 30` | `expired` | off | XPD095 |

The grace period is so an invoice paid a week late never turns a team's CI different overnight. Its length is a business decision (B4); 30 days is the recommendation.

### 8.3 Terms

The signing tool issues terms of at most 396 days **counted from `issued`** (`expires − issued ≤ 396`, so a license can't be signed years before its term starts): annual contracts plus a month's overlap for renewal. With grace, a license works at most 426 days after it was signed. Longer terms would weaken revocation and key removal (§5.3, §5.4). The tool also refuses to issue an envelope over 16 KiB (§5.1), whatever the field limits allow.

### 8.4 Determinism

AGENTS.md: deterministic. The license state is an **input**, like the config: the same inputs and the same `Today` give the same output, byte for byte. Two runs of the same commit on either side of a boundary date can differ; that is accepted and visible, because every change of paid behaviour comes with XPD095–XPD097 in the result. No finding from an OSS rule ever depends on the date. Golden tests fix `Today`.

## 9. What `xping-pro` does

### 9.1 Where the gate runs

Only where rules run: Spec 027's `CheckEvaluation`, so `check` (CI, `--local`) and batch `analyze`. `record`, `compact`, `capture`, `backfill`, `history`, `stats`, `init`, `fingerprint` and `skills` never read a license: no paid feature lives there.

`IRuleGate.Evaluate` (§11) is called once per `CheckEvaluation`, before the rules engine, after config is loaded (it needs the base commit and the provider context, which are already there). It reads the license (§6), verifies it (§5), binds it (§7), dates it (§8), and returns the IDs of the paid rules whose entitlement isn't granted, plus at most one diagnostic. The rule → entitlement map is a table inside `xping-pro`'s gate, in the private repository; `RuleDescriptor` gains no field. Each evaluation finds, binds and dates the license again (a batch manifest's entries can name different repositories and bases); only the envelope check (§5.1–§5.4) is cached per process, keyed by the license text. XPD095–XPD097 appear once per result, as any per-run diagnostic.

### 9.2 Results

| Outcome | Paid rules | Diagnostic |
|---|---|---|
| Usable (`valid`, `expiresSoon`, `grace`) | those whose entitlement is granted run; the others don't | XPD096 or XPD097 when the state says so |
| Not usable (`missing`, `unreadable`, `malformed`, `unsupportedFormat`, `unknownKey`, `badSignature`, `revoked`, `unbound`, `notBound`, `notYetValid`, `expired`) | none run | XPD095 with the reason |

- A paid rule that doesn't run is **left out of the rule list** passed to the engine (Spec 018 §3), exactly as if `xping-pro` didn't have it. It produces no XPD029 and no finding. Its descriptor stays in the catalog, so config naming it stays valid (§10.2).
- **Fail open.** A license problem never changes `check`'s exit code: no exit 2, no exit 5, no block. A paid rule set to `block` that no longer runs can't block; XPD095 says so in the PR comment and summary (warnings show there, Spec 035). Teams that want a fail-closed control run `xping-pro license verify` as its own step (§9.3). Whether `check` itself should offer fail-closed is B2.
- The verify order is fixed (format, key, signature, payload, revocation, binding, dates); the first failure is the reason. No exception escapes the gate: anything unexpected is `malformed` with the exception type in the verbose log only.

### 9.3 `xping-pro license verify`

Prints the license's state, reason, `licenseId`, `licensee`, dates, subjects, entitlements and this repository's subject, from the same sources as `check` (§6). The repository file comes from where `check` would read it: in CI on a PR or merge queue, the diff base that Spec 011 resolves from the provider context (fetched as Spec 011 fetches it); in CI on a push or schedule, `HEAD`; with no CI context, the working tree, as `check --local`. Options: `--license`, `--base <ref>` (read `.xping-license` from that commit instead). Text only.

| Exit | When |
|---|---|
| 0 | `valid` or `expiresSoon` |
| 5 `LicenseNotValid` | any other state, `missing` and `unreadable` included, and `grace`, so a scheduled job turns red before paid features stop |
| 2, 64, 70 | as everywhere (a git error reading the repository, bad arguments, crash); never for the license itself |

Exit code 5 is new: 1 means "blocked" and 2 "an input is missing or unreadable", and an expired but readable license is neither. It is declared in `src/Xping.Core/ExitCodes.cs` and `docs/reference/exit-codes.md` (marked "`xping-pro` and `xping-org` only", Spec 076 §10) so no OSS command ever takes the number.

### 9.4 Output

- `producer.name` is `xping-pro` in the check result (Spec 007 §3.1); `producer.version` is the OSS version it was built from (§12.2). The schema doesn't change otherwise.
- Paid rules' findings use the same model, ordering and policy as any rule. Their `slug`, `category` and help link come from their descriptors.
- `--version` prints the version; `--help`'s description starts with `xping-pro`.
- No license detail is in the check result except through XPD095–XPD097's messages, which name the state, the reason, the `licenseId` and the dates, never the `licensee`: a check result may be uploaded as an artifact on a public repository (Spec 051).

## 10. Rule IDs across the two builds

### 10.1 The reserved range

XP500–XP999 are for paid rules (Spec 004 §3.3). The OSS catalog never takes them; a paid rule never takes an ID below XP500. `RuleCatalog.IsPaidRange(id)` says which. Paid rules:

- use an existing category (Spec 004); a new category is an additive OSS schema change first;
- are never `LevelLocked`, so config that names them is valid in both builds;
- follow Spec 004's descriptor rules otherwise.

### 10.2 What each build does with a paid ID

| Where it's named | `xping` (OSS) | `xping-pro`, rule in its catalog (licensed or not) | `xping-pro`, ID unknown to it |
|---|---|---|---|
| `policy.rules`, `agents.rules`, an override's `rules`, `suppressions[].rules` | Accepted and ignored; one XPD098 per command naming the first such ID and the count | As any rule | As the OSS column (an older `xping-pro`) |
| `xping:ignore XP5nn: …` | Ignored, no XPD032 | As any rule | As the OSS column |
| Any other unknown ID (`XP099`, `XP012`) | Unchanged: config error, exit 2 (Spec 005); inline XPD032 (Spec 019 §6.5) | Unchanged | Unchanged |

So the same `.xping.yml` works with `xping` on a developer's machine and `xping-pro` in CI. The cost: a typo inside XP500–XP999 is not an error. In config, XPD098 names it (info: in the JSON result and the verbose log, not the PR comment). In an inline comment nothing reports it, as with any comment naming a rule that has no finding there; a suppression that does nothing leaves the finding in place, so the failure mode is noise, never a hidden finding.

## 11. The composition seam (OSS)

`Xping.Cli` today is the executable and the command tree. This spec splits it:

```csharp
// Xping.App (new library; references what Xping.Cli references today)
public sealed record XpingComposition(
    string ProductName,                              // "xping" | "xping-pro": help, producer.name
    RuleCatalog Catalog,                             // descriptors this build knows, in ID order
    IReadOnlyList<IRule> Rules,                      // in ID order; each Descriptor is Catalog's
    IReadOnlyList<Func<CliContext, Command>> Commands, // added after the OSS commands
    IReadOnlyList<Option<string>> GlobalOptions,     // recursive options added to the root (`--license`)
    IReadOnlyList<string> RedactedVariables,         // registered with Redaction at startup (`XPING_LICENSE`)
    IRuleGate? Gate)                                 // null in the OSS build
{
    public static XpingComposition Oss { get; }
}

public interface IRuleGate
{
    // Called once per CheckEvaluation, before the engine. Reads only through RuleGateInput.
    RuleGateResult Evaluate(RuleGateInput input, CancellationToken cancellationToken);
}

public sealed record RuleGateInput(
    CheckMode Mode,
    ProviderContext? Provider,              // Spec 008
    string? OriginUrl,                      // Spec 011, local and batch
    IReadOnlyDictionary<string, string> Options, // values of GlobalOptions given on the command line, by name
    Func<string, string?> Variable,         // IEnvironmentVariableProvider
    Func<string, int, byte[]?> ReadFile,    // a path in the job's file system, regular files only, up to a byte cap; null when absent
    Func<string, int, byte[]?> ReadRepositoryFile, // a repository path where §6 source 4 says, up to a byte cap; null when absent
    string? RepositoryFileCommit,           // that commit's SHA, null for the working tree (named in XPD095)
    DateOnly Today);                        // §8.1

public sealed record RuleGateResult(IReadOnlySet<string> DisabledRuleIds, IReadOnlyList<Diagnostic> Diagnostics);
```

- `RuleCatalog` becomes a value (`RuleCatalog.Oss` holds XP001–XP010; `RuleCatalog.Create(descriptors)` checks Spec 004's rules plus §10.1's). Config checks (Spec 005), SARIF (Spec 037), docs (Spec 046) and `CheckEvaluation` take the composition's catalog instead of a static.
- `CheckRules.All` (Spec 018 §4) becomes `XpingComposition.Oss.Rules`. Still a static list, no reflection, no assembly loading: `xping-pro` builds its composition in its own `Program.Main`, at compile time.
- `Xping.Cli` keeps `Program.cs` only. The `InternalsVisibleTo Include="xping"` grants in `Xping.Core` and the four provider projects move to `Xping.App` (and the test projects' grants follow the code they test). Module boundaries (AGENTS.md table) gain `Xping.App`: may reference everything `Xping.Cli` does; only `Xping.Cli` references it in this repository.
- Everything the seam exposes is public in `Xping.App`: `XpingComposition`, `XpingApp.Run(args, composition, …)`, `CliContext` and what a command needs from it. `xping-pro` gets no `InternalsVisibleTo` grant; it uses only public types.
- The gate is an interface the OSS build never implements. It is not a plugin point: nothing is discovered or loaded at run time (Q26).
- `IRuleGate`, `RuleGateInput` and `XpingComposition` are public API of `Xping.App` with **no compatibility contract** (AGENTS.md): the private repository pins the exact OSS version (§12.2) and changes with it.

## 12. Building and releasing `xping-pro`

### 12.1 Packages

The release workflow packs every `src/` project `xping-pro` needs (`Xping.Session`, `Xping.Core`, `Xping.Evidence`, `Xping.History`, the analyzers, `Xping.Reporters`, the provider projects, `Xping.App`) at the release's version and pushes them to **GitHub Packages** under `xping-dev`, not nuget.org. Only `Xping.Session` and the `Xping.Cli` tool go to nuget.org, as today's `release.yml` pushes them (Spec 061 O1 for `Xping.Session`). The internal packages are not a public API, and nuget.org would make them look like one. Publishing waits for the first release that has a paid feature.

### 12.2 Versions

`xping-pro` X.Y.Z is built from OSS packages X.Y.Z exactly (`[X.Y.Z]` in its `Directory.Packages.props`) and released after each OSS release. A pro-only fix waits for, or triggers, an OSS patch release. One version number answers "which OSS code is this", for support and for the wrappers.

### 12.3 Release

- Built by `release.yml` in the private repository on a tag, same RIDs and archive layout as Spec 056 §3.3, with `SHA256SUMS`, a CycloneDX SBOM and an OCI image `ghcr.io/xping-dev/xping-pro`.
- **Binaries are public**: release assets on a public, source-free repository `xping-dev/xping-pro-releases` with immutable releases on. Without a license the binary is `xping` (§9.2), so there is nothing to protect by hiding it, and the wrappers download it exactly as Spec 056 does: no customer credential, no new host. The paid rules' IL is then public too (§13).
- **Provenance**: a Sigstore bundle per archive, signed keyless by the private repository's release workflow (`actions/attest-build-provenance` needs GitHub Enterprise Cloud for private repositories; otherwise `cosign sign-blob` with the workflow's OIDC identity, *expected, phase 3 picks*), published as a release asset. The wrappers verify with `gh attestation verify --bundle`, bound to `xping-dev/xping-pro`'s `release.yml` at the tag, as Spec 057 §4.2 does. Rekor's public log then names the private repository and workflow path; that is accepted.
- **Wrappers**: Specs 056–058 gain one input, `edition: oss | pro` (default `oss`), which only switches the release repository, archive name and signer identity. `XPING_LICENSE` is passed by the team's own pipeline, never by the wrapper. Specs 056 §12 O1's hosts are unchanged.

## 13. What the license doesn't protect against

Stated in the reference docs as plainly as here:

- **Patching.** `xping-pro` is IL, not obfuscated (obfuscation would hurt Spec 056's security review and stack traces). Anyone can remove the gate with a decompiler. The license is a commercial agreement made checkable, not DRM.
- **Copying.** A license file can be copied; binding (§7) is checked against values the runner controls.
- **Clock and environment.** Setting the clock back extends a license; setting `GITHUB_REPOSITORY` by hand moves it.
- **Revocation and key loss** reach only new releases (§5.3, §5.4).
- **Public IL** of paid rules (§12.3): a competitor can read them. The paid value is the maintained rule pack, support and the org layer, not the secrecy of ~200-line rules.

What it does guarantee: a license can't be forged without the private key, a PR can't remove or replace a license committed on the base branch without also editing the pipeline (§6), and nothing about the customer ever leaves the machine.

## 14. Diagnostics

| Code | Name | Severity | Build | When |
|---|---|---|---|---|
| XPD095 | `LicenseUnavailable` | warning | `xping-pro` | Once per `check`, when no usable license was found (§9.2). Names the reason, the source (`--license`, `XPING_LICENSE`, `XPING_LICENSE_FILE`, `.xping-license@<base-sha>`), the `licenseId` and dates when the payload was read, and for `notBound` this repository's subject. Hint: ``paid rules are off; run `xping-pro license verify` `` |
| XPD096 | `LicenseExpiresSoon` | info | `xping-pro` | Once per `check`, in `expiresSoon`: the `licenseId`, `expires`, days left. |
| XPD097 | `LicenseInGracePeriod` | warning | `xping-pro`, `xping-org` (Spec 076 §10) | Once per `check` (in `xping-org`, once per command), in `grace`: the `licenseId`, `expires`, the date paid features stop. |
| XPD098 | `RuleNotInThisBuild` | info | both | Once per command that loads config, when config names an ID in XP500–XP999 this build's catalog doesn't have (§10.2): the first ID and the count. Hint: ``that rule belongs to xping-pro, or to a newer xping-pro than this one`` (one text for both builds) |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers them. XPD095–XPD097 are declared in the OSS code only for numbering.

## 15. Tests

**This repository** (phase 1):

- `Xping.Core.Tests`: `ThePaidRangeIsXP500ToXP999` / `TheOssCatalogHasNoPaidId` / `ACatalogRejectsAPaidRuleBelowXP500` / `ACatalogRejectsALockedPaidRule` / `APaidIdInConfigIsAcceptedWithXPD098` / `ATypoOutsideThePaidRangeIsStillAnError` / `AnInlinePaidIdIsIgnoredWithoutXPD032`.
- `Xping.Cli.Tests` (or `Xping.App.Tests`): `TheOssCompositionHasNoGate` / `AGateCanDisableARule` (a test gate disables XP001: no finding, no XPD029, config naming XP001 still valid) / `TheGateRunsOnceBeforeTheEngine` / `TheGateIsNotCalledByRecord` / `ProducerNameComesFromTheComposition` / `XpingRejectsTheLicenseOption` (exit 64).
- `Xping.Cli.IntegrationTests/ModuleBoundaryTests`: `Xping.App`'s row; nothing in this repository references a licensing type (by name: no `License` type in any OSS assembly, a guard on "the MIT CLI never checks licenses").

**Private repository** (phases 2–3), with a test keyring and fixture licenses signed by a test key in its `samples/`; the production private key is never in a test:

- Envelope: `AValidLicenseVerifies` / `ATamperedPayloadFails` / `ATamperedKeyIdFails` / `AnUnknownKeyIsUnknownKey` / `ARevokedIdIsRevoked` / `TwoLinesAreMalformed` / `A16KiBLimitIsUnreadable` / `UnknownPayloadFieldsAreIgnored` / `UnknownEntitlementsAreIgnored`.
- Sources: one test per row of §6, `TheBaseCommitsFileIsReadOnAPullRequest` / `AHeadOnlyLicenseDoesNotApply` / `TheVariableIsRedacted`.
- Binding: one test per URL shape of §7.1; `AWildcardMatchesOnlyItsHost` / `NoOriginIsUnbound`.
- Dates: each boundary of §8.2 (day before, day of, day after), `TheClockIsReadOncePerCommand`.
- Gate: `NoLicenseGivesTheOssFindingsByteForByte` (the same fixture through `xping` and unlicensed `xping-pro`: identical results apart from `producer`, XPD095, XPD098 when config names a paid ID, and SARIF's `tool.driver.rules`, which lists the build's catalog) / `AnUngrantedEntitlementDisablesOnlyItsRules` / `ALicenseProblemNeverChangesTheExitCode`.
- `license verify`: exit 0, 5 per state; `GraceIsExit5`.
- No network: the whole suite runs with `HttpClient` construction forbidden by a test guard.

## 16. Decisions

| Question | Decision |
|---|---|
| Signature | ECDSA P-256 / SHA-256 via the BCL (§5.3). Ed25519 would need a package; RSA gives long one-line licenses. |
| Format | One line, signature over bytes (§5.1). No JSON canonicalization, fits a secret. |
| Where it's checked | Only `xping-pro`, only before rules run (§9.1). The OSS build has a null gate. |
| PR safety | The repository file is read from the base commit (§6); pipeline-set sources are as safe as the pipeline file. |
| Binding | Host plus namespace, from the provider or `origin` (§7). No seat counting. |
| Clock | Wall clock, UTC date, once per command; 30 days' grace (§8). |
| Invalid license | Fail open to OSS behaviour with a warning; never an exit code in `check` (§9.2). |
| Exit code | New 5: in `xping-pro`, `license verify` only (§9.3); also every `xping-org` command without a usable license (Spec 076 §10). |
| Paid IDs in OSS config | Reserved range XP500–XP999, accepted and ignored with XPD098 (§10). |
| Composition | `Xping.App` + `XpingComposition`; compile-time only (§11, Q26). |
| Internal packages | GitHub Packages, exact version pin (§12.1–§12.2). |
| Distribution | Public binaries in a source-free releases repository, Sigstore bundle from the private workflow (§12.3). |
| Obfuscation | None (§13). |

## 17. Open points

Business (the user decides):

- **B1. What is paid at all?** Specs 068, 071, 072 and 073 each recommend free, and Spec 076's org policy is config. If all hold, the first paid features are Spec 076's dashboard and audit reports, and `xping-pro` has no paid rule yet. Recommended: build this spec together with Spec 076's first tool, and keep `xping-pro` (the executable, §11–§12) until a paid rule pack exists; reserve the range now either way.
- **B2. Fail open or fail closed?** Recommended: open (§9.2), with `license verify` as the opt-in closed control. The alternative, a `check --require-license` that exits 5, suits compliance buyers but lets a billing lapse redden every PR.
- **B3. Binding granularity and seats.** Recommended: per namespace, seats on trust (§7). Per repository is tighter but makes every new repository a support ticket.
- **B4. Term and grace.** Recommended: at most 396 days from issue, 30 days' grace, 30 days' warning (§8).
- **B5. Public binaries?** Recommended: yes (§12.3). The alternative, downloads behind a customer token, needs a download service (a host Xping runs, which pre-spec R2 discourages) and new wrapper inputs.
- **B6. License of the paid code.** Proprietary EULA, or FSL-1.1-MIT (pre-spec §10)? Affects only the private repository's `LICENSE` and the release notes.

Technical:

- **O1. Provenance for a private repository** (§12.3): attestations need GitHub Enterprise Cloud; cosign keyless works on any plan. Phase 3 picks; the verifying wrappers change only their signer identity.

## 18. Changes to other specs

Now (this PR):

- **Spec 004** §3.3: XP500–XP999 reserved for paid rules.
- **Spec 005** §16 and **Spec 019** §6.5: a pointer to §10.2 (paid IDs are the one exception to "unknown IDs are errors" and to XPD032 for unknown IDs, once this spec is built).
- **Spec 007** §3.1: `producer.name` may be `xping-pro` once this spec is built, with a check-result minor bump then (Spec 007 §10, Q22).
- **Spec 068** O1: a paid XP011 would take an ID in XP500–XP999 instead.

When built, in the PR that changes the behaviour (AGENTS.md):

- **Specs 004, 005, 018, 027, 037, 046**: `RuleCatalog` as a value from the composition (§11); `CheckRules.All` → `XpingComposition.Oss.Rules`; the gate in `CheckEvaluation`.
- **AGENTS.md** module table: `Xping.App`.
- **Spec 008**: `Redaction` takes the composition's `RedactedVariables`.
- **Spec 038** §6 and **039**: the gate step and its diagnostics; exit codes unchanged.
- **Specs 056–058**: the `edition` input (§12.3).
- **Spec 061**: internal packages on GitHub Packages (§12.1).
- **Spec 046**: reference pages for licensing (§13's limits, §6's sources) and the paid range.

## 19. Implementation phases

Built on `feat/spec-075-offline-license-validation` off `main` for the OSS part; the private repository follows its own copy of the workflow.

| Phase | Branch suffix | Covers | Tests from §15 | Depends on |
|---|---|---|---|---|
| 1. Seam | `1-seam` | §10, §11, §14 (codes, XPD098), exit code 5 declared, `Xping.App` split, `RuleCatalog` value, §18's "when built" OSS spec updates | This repository's | — (B1 decided; Specs 018, 019, 027, 038 built) |

Phases 2 and 3 are in the private repository, not phases here:

- **2. Licensing** (private): §5–§9, `Xping.Licensing`, the gate, `license verify`, the signing tool, the first key in the HSM. Tests: the private ones, all but release. After phase 1 and §12.1's packages are published.
- **3. Release** (private and the wrappers): §12.2–§12.3, O1, Specs 056–058's `edition` input. Tests: the release smoke test on four RIDs. After phase 2 and the first paid feature.

Write `NoLicenseGivesTheOssFindingsByteForByte` first in phase 2: it is the property every customer relies on.

## 20. Acceptance criteria

This repository's part (phase 1). Phases 2 and 3 are checked in the private repository.

- Every test of §15 for this repository passes.
- No OSS assembly holds a licensing type, and `xping` composes no gate (`TheOssCompositionHasNoGate`).
- XP500–XP999 is the paid range: the OSS catalog has no ID in it, and a paid ID in config is accepted with XPD098.
- Exit code 5 is declared in `ExitCodes.cs` and `docs/reference/exit-codes.md`, and the sync test passes.
- §18's "when built" changes to other specs are made.
- `dotnet build` is clean, and `dotnet test` and `dotnet format --verify-no-changes` pass.
