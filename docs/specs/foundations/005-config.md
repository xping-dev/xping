---
spec: "005"
status: draft
depends_on: ["004"]
---

# Spec 005: Configuration `.xping.yml` v1

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-005-configuration-xpingyml-v1) (Q14, Q15, Q17, Q18, Q19, Q20, Q22, Q25). This file says exactly what to build.
> Contract: `schema/config.schema.json` (public, `urn:xping:schema:config:v1`) and the C# model in `Xping.Core/Config`. Project: `Xping.Core`, plus CLI wiring in `Xping.Cli`.

## 1. Summary

One file at the repo root controls policy, suppressions, inputs and history. This spec fixes:

- where the file is and which files are ignored (§3);
- the YAML subset Xping reads and how scalars are typed (§4);
- versioning (§5);
- every key, its type, default and meaning (§6), including the meaning of policy keys that Spec 019 evaluates (§6.1);
- the glob dialect shared by every path list (§7);
- validation and error messages (§8);
- precedence between command line, file and defaults (§9);
- which side's file applies on a pull request (§10);
- the C# API (§11) and the schema (§12).

Rules of thumb behind every choice: **a typo must never silently disable blocking**, so unknown keys and values are errors. And **a pull request must not be able to weaken the check that runs on it**, so on a PR the policy is the stricter of base and head (§10).

## 2. Conventions

| Topic | Rule |
|---|---|
| Names | camelCase keys, as the other contracts. Rule IDs (`XP001`) and categories (`weakening`) are written as in Spec 004 §3. |
| Paths | Repo-relative, `/` separators (§7). |
| Levels | `off \| info \| warn \| block`, ordered, as Spec 004 §3.1. "Stricter" means higher in this order. |
| Absent | An absent key means its default (§6). Writing the default explicitly is allowed and means the same. |
| `null` | Never valid. An empty value (`policy:` with nothing after it) is an error, not "use the default". |
| Order | Diagnostics in line order, then column. |

## 3. File location

- **The file** is `<repo root>/.xping.yml`. The repo root is `git rev-parse --show-toplevel`; outside a git repo, the current directory.
- **No `--config` option.** The path can't be changed (Q25). With an option, a PR could edit its own workflow to pass `--config weak.yml`; the base side would then be read from `base:weak.yml`, which doesn't exist, and the repo's real policy would fall back to the defaults (§10). The existing `--config` option is removed from every command.
- **Missing file**: all defaults, no diagnostic.
- **Ignored files** (Q25): every other tracked `.xping.yml` or `.xping.yaml` in the repo, and a root `.xping.yaml`. Each gets `XPD011` (warning) naming the file: "ignored: Xping reads only the root `.xping.yml`; move per-folder policy into `overrides`". Ignored files are never parsed, so their content can't matter. The list of tracked files comes from `git ls-files`; outside a git repo there is no check.
- **Size**: text whose UTF-8 encoding is over 262,144 bytes (256 KiB) is an error. `Parse` checks it (§11), so it holds for base text from git as well as files.

## 4. YAML subset

Parsed with YamlDotNet's representation model (node tree with positions), not a typed deserializer, so every node keeps its line and column for messages.

- One document. A second document (`---` after content) is an error.
- Mappings, sequences, scalars. Flow style (`[a, b]`, `{a: b}`) is fine.
- **Refused**: anchors and aliases (`&a`, `*a`), merge keys (`<<`), explicit tags (`!!str`, `!foo`). Each is an error at its position. They add nothing a short config needs and aliases allow expansion attacks.
- **Duplicate keys** in one mapping are an error at the second key.
- **Keys** are plain or quoted scalars, compared ordinally (case-sensitive).
- **Scalar typing** (G8 in the review: YAML 1.1 reads `off` as `false`):
  - A **plain** scalar matching `^-?[0-9]+$` is an integer **only where the schema expects an integer** (in v1, `history.retainDays` and `history.window`). One outside the 32-bit signed range is a range error at its position, never an exception. Anywhere else it is a string with the text as written: `reason: 412` is the string `412`, and `ref: 0100` keeps its leading zero. The converter looks up the expected type at each path in the schema.
  - Every other scalar, plain or quoted, is a **string**. `off`, `no`, `yes`, `on`, `true`, `false` stay strings.
  - A plain empty scalar, `~` or `null` is null, which is never valid (§2).
  - A quoted number (`window: "100"`) is a string, so an integer key rejects it.
- Comments are ignored. Encoding UTF-8; a BOM is accepted.

The node tree is converted to a JSON node tree with a side table from each JSON pointer to its YAML position. Schema validation (§8) runs on the JSON tree; messages use the side table.

## 5. Versioning

```yaml
schemaVersion: "1.0"
```

- Required, a string matching `^\d+\.\d+$`, as every `schema/*.json` contract (Q22). Missing → error. A plain `1.0` is a string under §4 (it doesn't match the integer pattern), so quoting is optional.
- **Any other major** (newer, or older such as the pilot's `0.1`) → `XPD003 SchemaVersionUnsupported` (error), naming both versions. Its row in `docs/reference/diagnostics.md` widens from "newer" to "not this major".
- **Same major, known minor** → strict: an unknown key is an error.
- **Same major, newer minor** → an unknown key is `XPD010` (warning, "ignored: written for a newer Xping") and is dropped. Known keys are still validated in full. An **unknown value** of a known key (a level `critical`, a category `security`) is still an error: ignoring it would silently change the meaning of a key this version understands.
- Within a major, changes are additive (new optional keys, new enum values), as `schema/README.md`. v1 is `1.0`.

## 6. Keys

A complete file, every key shown:

```yaml
schemaVersion: "1.0"

policy:
  default: warn
  categories:
    fingerprint: info
  rules:
    XP001: block
    XP004: block
  agents:              # stricter policy for agent PRs; can only raise
    default: block

overrides:             # path-scoped policy; the last matching entry wins
  - paths: ["legacy/**"]
    policy:
      default: info

suppressions:
  - rules: [XP003]
    test: Shop.Tests.CheckoutTests.AppliesDiscount
    reason: moved to the integration suite, see #412
  - rules: [XP010]
    path: .github/workflows/nightly.yml
    reason: nightly job is allowed to continue on error

results:
  - "**/TestResults/*.trx"

history:
  ref: xping-history
  retainDays: 90
  window: 100
  failureMessages: none

analysis:
  tests: ["tests/**"]
  production: ["src/**"]
  snapshots: ["**/*.verified.*", "**/__snapshots__/**", "**/*.snap"]

capture:
  rerunCommand: "npm test -- -t {name}"
```

Every mapping is closed: an unknown key is an error (§5). The root keys are `schemaVersion`, `policy`, `overrides`, `suppressions`, `results`, `history`, `analysis`, `capture`.

### 6.1 `policy`, `overrides`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `policy.default` | level | absent | Level for every non-locked rule not named more specifically. Absent: each rule's catalog default (Spec 004 §3.3). |
| `policy.categories` | map category → level | `{}` | Per category (Q19). Keys from the closed category set. |
| `policy.rules` | map rule ID → level | `{}` | Per rule. Keys must be rule IDs in `RuleCatalog.All`. |
| `policy.agents` | `{ default?, categories?, rules? }` | absent | Overlay for agent PRs (Q18). Same shape as the base, without `agents`. |
| `overrides` | list of `{ paths, policy }` | `[]` | Path-scoped policy (Q25). `paths`: a non-empty glob list (§7). `policy`: `{ default?, categories?, rules? }`, at least one key; no `agents`. |

**What the keys mean.** Spec 019 implements resolution; this is the contract it implements. For a finding of non-locked rule `r`, category `c`, policy path `p` (the primary location's `headPath ?? path`, Spec 004 §4.2):

```
L = catalog default of r
L = policy.default            if set
L = policy.categories[c]      if set
L = policy.rules[r]           if set
o = the LAST entry in overrides whose paths match p   (none when the finding has no path)
L = o.policy.default          if o and set
L = o.policy.categories[c]    if o and set
L = o.policy.rules[r]         if o and set
                                                       ── L is the base level
A = agents.rules[r] ?? agents.categories[c] ?? agents.default
L = max(L, A)                 if the PR is agent-authored (Spec 050) and A is set
```

- **Flat order** (G4): an override's `default` beats a root per-rule entry. `legacy/**: default: info` turns a root `XP001: block` into `info` under `legacy/`. That is the point of an override; the root file is under CODEOWNERS.
- **Last match wins** (C4), as CODEOWNERS. Only one override applies to a finding. Write general entries first, specific ones after.
- **The overlay is a floor** (G5): `max(base, overlay)`, applied after overrides. It can never lower a level at run time.
- **Locked rules** (Q20, Spec 004 §3.2): a locked rule (XP005) always resolves to its catalog default. Any entry that names it or its category is an error: `policy.rules`, `policy.categories`, `policy.agents.rules`, `policy.agents.categories`, and the same inside an override. `default` keys don't name it and don't apply to it.
- **Overlay lower than base** (Q18) is an error, checked statically, scope by scope, against the root policy only (overrides are not consulted):

  | Overlay entry | Compared with, for each rule `r` the entry decides |
  |---|---|
  | `agents.rules[r]` | the root base level of `r` (catalog default → `default` → category → rule) |
  | `agents.categories[c]` | root `categories[c]` ?? root `default` ?? catalog default of `r` |
  | `agents.default` | root `default` ?? catalog default of `r` |

  An entry "decides" `r` when it is the most specific overlay entry for `r`. So `agents.default: warn` with root `XP001: block` is valid (a broad entry isn't held against a narrow one, and at run time `max` keeps `block`), while `agents.default: info` with no root default is an error (XP001's catalog default is `warn`). The error names the entry and the first rule it would lower.
- `off` is valid anywhere a level is, except where the overlay check refuses it.
- After this, Spec 004's `ceiling` applies (`min(L, ceiling)`), then suppressions (§6.2).

### 6.2 `suppressions`

| Key | Type | Meaning |
|---|---|---|
| `rules` | non-empty list of rule IDs | Rules suppressed. Each must be in the catalog. |
| `test` | string | A test: `fp:<value>` for a fingerprint (ordinal compare after trim, Spec 002), otherwise the method's fully qualified name as Spec 002's name builder writes it (no parameters, no case ID, declaring class). Exact match. |
| `path` | glob (§7) | A file or files, matched against the finding's policy path (Spec 004 §4.2). |
| `reason` | string | Required. Non-empty after trim, at most 500 characters. |

- Exactly one of `test` and `path` (G7). A suppression with neither would equal `off` for the whole repo; that is what `policy` is for.
- A missing or empty `reason` is an error (exit 2) (C5). An inline `xping:ignore` without a reason is a diagnostic instead (Spec 019), because one bad comment shouldn't stop the whole check.
- A `test` value works for deleted tests (Spec 003 §7: the only way to suppress XP003 for a deletion).
- Suppressing a locked rule is allowed: suppression isn't a level, and suppressed findings stay in the result (Spec 019).
- Each suppression keeps its line, so Spec 019 can report where it came from and spot suppressions added in the PR (§10).
- **Suppression key**: the set of rule IDs (order and duplicates ignored) plus the target (`test` value, or `path` pattern, compared ordinally). The reason is not part of it, so editing a reason changes nothing. Every comparison between sides uses this key: matching a wide suppression in both sides and reporting suppressions new in head (§10).
- A suppression is **narrow** when it has a `test`, or a `path` without `*`; otherwise it is **wide**. On a PR, a narrow suppression applies from head, while a wide one applies only once merged (§10). A narrow suppression reaches no further than an inline `xping:ignore`, which a PR can always add; a wide one such as `path: "**"` would switch rules off for the PR that adds it.

### 6.3 `results`

A list of globs (§7) for test result files, used when the command line gives no `--results` (§9). Default `[]`: the command's own discovery (Spec 023) applies. Matched against files on disk under the repo root.

### 6.4 `history`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `ref` | string | `xping-history` | The history branch (Q15). A short branch name, no `refs/` prefix, valid under `git check-ref-format --branch`, which means all of: no component starts with `.` or ends with `.lock`; no `..`; no control characters (below U+0020, U+007F), space, `~ ^ : ? * [ \`; doesn't start or end with `/`, no `//`; doesn't end with `.`; no `@{`; not `@`; doesn't start with `-`. Also refused, though git allows them: names matching `^[A-Z_]*HEAD$` (`HEAD`, `FETCH_HEAD`, `ORIG_HEAD`), which git resolves as pseudo-refs. The default or current branch can't be known while parsing; Spec 026 refuses a ref equal to either at run time. |
| `retainDays` | integer 1–3650 | 90 | Raw run files older than this are deleted by `compact` (Spec 041) (C3). |
| `window` | integer 10–10000 | 100 | Rolling window per test per environment (Q14, Spec 006). |
| `failureMessages` | `none \| excerpt` | `none` | Opt-in failure message excerpt in run files (Spec 006). |

### 6.5 `analysis`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `tests` | non-empty glob list | absent: Spec 011's built-in classification only | Extra test files, **added** to Spec 011's built-in classification. Also widens the identity scan (Spec 012). |
| `production` | non-empty glob list | absent: every file that isn't a test, pipeline, test-config, build or snapshot file | Production files among those that aren't tests (Spec 011). It never reclassifies a test. The roles are Spec 004 §7.3's `FileRole`. |
| `snapshots` | non-empty glob list | `**/*.verified.*`, `**/__snapshots__/**`, `**/*.snap` | Snapshot files for XP009 (Spec 085, Q17). |

No key can make a file stop being a test: a test file is one the built-in classification **or** `tests` says is a test. Otherwise a glob, merged once, would let any later PR move a test outside it and weaken it unseen. `snapshots`, when present, replaces its default. An empty list is an error: it is either meaningless (`tests`, `production`) or switches XP009 off by accident (`snapshots`).

### 6.6 `capture`

| Key | Type | Meaning |
|---|---|---|
| `rerunCommand` | string, 1–1000 characters | Re-run template for runners Spec 081 doesn't know (`npm test -- -t {name}`). Spec 081 owns placeholders and their validation. |

### 6.7 Not in v1

Each can be added later as an optional key (minor bump, §5).

| Not a key | Why |
|---|---|
| Environment key override (G9) | One key in the root file would merge every job and matrix leg into one environment. `--env` on the command line only (Spec 024). |
| `--policy` / policy on the command line (G11) | Policy comes from the file only, so XP010 has one place to watch. |
| Extra test attribute names (Spec 012), custom assertion libraries (Spec 013), extra agent patterns (Spec 050) | Not needed for the first rules; add when a team asks. |
| Baseline confidence thresholds (Spec 025) | Fixed in code and documented, so verdicts mean the same everywhere. |
| Gating XP004 `medium` findings (Spec 004 §4.5) | The ceiling stays hard. |
| Similarity thresholds (Spec 017) | Constants in code. |

## 7. Globs

One dialect for every path list: `overrides[].paths`, `suppressions[].path`, `results`, `analysis.*`. Matching via Microsoft.Extensions.FileSystemGlobbing (G6), with `StringComparison.Ordinal`.

- Repo-relative, `/` separators, anchored at the repo root: `*.yml` matches only root files; `**/*.yml` matches at any depth.
- Supported: literal segments, `*` (within one segment), `**` (any number of segments, including none).
- Refused, each an error at the pattern: a leading `/`, a drive letter, `\`, a `..` or `.` segment, a trailing `/` (with the hint "write `legacy/**`"), and `?`, `[`, `]`, `{`, `}`, `!` (the library doesn't support them, and a pattern must not mean something other than it looks like).
- Case-sensitive on every OS, so a pattern behaves the same on a Windows runner and a Linux runner.
- `GlobPattern.IsMatch(string repoRelativePath)` matches in memory; `results` also lists matches on disk.

## 8. Validation and errors

Two passes. Every error is a `Diagnostic` with `File` and `Line`; the command reports all of them (at most 20, then "and N more") and exits 2 (`InputError`).

1. **Structure**: the JSON tree from §4 against `schema/config.schema.json` (JsonSchema.Net), embedded in `Xping.Core` from the `schema/` file so the two can't drift. Covers keys, types, enums, ranges, patterns, required keys, `test`/`path` exclusivity, empty lists. Then the checks the schema can't express and that need no catalog: globs (§7) and the history ref (§6.4).
2. **Catalog**: needs the rule catalog (Spec 004): rule IDs exist; no entry names a locked rule or its category; the overlay check (§6.1). Spec 019 never sees a file that fails these; it doesn't repeat them.

Messages are built by Xping from the failing keyword and location, never JsonSchema.Net's text:

```
.xping.yml:3:3: unknown key 'polcy' at the root; did you mean 'policy'?
.xping.yml:6:12: 'warm' is not a level; use off, info, warn or block
.xping.yml:9:7: XP005 can't be configured: its level is fixed at info (failure triage never gates)
.xping.yml:12:5: agents.default 'info' is lower than XP001's root default ('warn', its catalog default); the agent policy can only raise levels
.xping.yml:20:7: suppression has no reason
```

- "Did you mean" lists a sibling key within edit distance 2, if exactly one exists.
- Diagnostic text puts the column in the message; `Diagnostic.Line` holds the line.

New diagnostic codes, added to `DiagnosticCodes` and `docs/reference/diagnostics.md`:

| Code | Name | Severity | When |
|---|---|---|---|
| XPD009 | `ConfigInvalid` | error | Any error in this section, §3 (size), §4 or §5 (except a major other than 1). One diagnostic per error. |
| XPD010 | `ConfigKeyIgnored` | warning | A key unknown to this Xping in a file of a newer minor (§5). |
| XPD011 | `ConfigFileIgnored` | warning | A nested or misnamed config file (§3). |
| XPD012 | `BaseConfigUnusable` | warning | The base side's file is invalid; defaults are used for that side (§10). |

A major other than 1 reuses `XPD003 SchemaVersionUnsupported`. No new exit codes.

## 9. Precedence

Command-line option > file > default, per setting:

| Setting | Command-line option | File key |
|---|---|---|
| History branch | `--history-ref` (`record`, `compact`, `backfill` only) | `history.ref` |
| Retention | `--retain-days` (`compact`) | `history.retainDays` |
| Result files | `--results` (any, non-empty, replaces the list) | `results` |

`check` has no `--history-ref`: a PR controls its own workflow, so the option would let it point the check at a branch it controls, the hole §10 closes by taking `history` from base. The commands that keep it run on the default branch only. `--history-ref` loses its hard-coded default in `CommonOptions`; the default lives in `XpingConfig.Default` only. Everything else has no command-line option. `ConfigPrecedence` holds these merges, so commands don't each reinvent them.

## 10. Pull requests: base vs head

On a PR (and in `--local` mode, where the base is the merge base, Spec 039) two files exist: the base commit's and the head's (the working tree, locally) (G1). Each side is parsed with the same `Parse` (§11), from text the caller reads with `git show <base>:.xping.yml` (G2). Spec 086 (XP010) parses both sides the same way to report policy changes.

| Section | Side | Why |
|---|---|---|
| `policy`, `overrides` | **both**: Spec 019 resolves the level under each and takes the stricter | A PR can't lower the policy that checks it; lowering takes effect once merged. Raising takes effect at once. |
| `suppressions` | narrow: head. Wide: only those whose key (§6.2) is in **both** sides | A reasoned suppression for one test or file has to be addable in the PR it is for, as an inline one is. A wide one added in the PR would switch rules off for that PR, so it takes effect once merged; one removed in the PR stops applying at once. Spec 019 reports suppressions whose key is new in head. |
| `results` | head | The paths of this pipeline's own artifacts. |
| `history` | base | A PR must not point the check at a branch it controls. For the same reason `check` has no `--history-ref` (§9). |
| `analysis` | base | A PR must not reclassify files to escape rules. Since `tests` only adds (§6.5), a test moved anywhere is still a test. |
| `capture` | base | Same reason; `capture` runs the command. |

- A **missing** base file means the defaults for the base side. The first PR that adds Xping is checked at least at the default policy.
- An **invalid** base file means the defaults for the base side and `XPD012`. The PR that fixes it isn't blocked by it.
- An **invalid** head file is exit 2: the PR broke it.
- On default-branch runs (`record`, `compact`, `backfill`) and outside a PR, both sides are the same file. The commands that read config are `check`, `record`, `compact` and `backfill` (§15).
- `max` over sides commutes with the ceiling, so Spec 019 may apply them in either order.

## 11. C# API (`Xping.Core/Config`)

```csharp
public sealed record XpingConfig(
    string SchemaVersion,
    PolicyConfig Policy,
    IReadOnlyList<PolicyOverride> Overrides,
    IReadOnlyList<Suppression> Suppressions,
    IReadOnlyList<GlobPattern> Results,
    HistoryConfig History,
    AnalysisConfig Analysis,
    CaptureConfig Capture)
{
    public static XpingConfig Default { get; }
}

public sealed record PolicyLayer(
    PolicyLevel? Default,
    IReadOnlyDictionary<RuleCategory, PolicyLevel> Categories,
    IReadOnlyDictionary<string, PolicyLevel> Rules);          // rule ID → level

public sealed record PolicyConfig(PolicyLayer Base, PolicyLayer? Agents);
public sealed record PolicyOverride(IReadOnlyList<GlobPattern> Paths, PolicyLayer Policy, int Line);
public sealed record Suppression(IReadOnlyList<string> Rules, SuppressionTarget Target, string Reason, int Line);
// SuppressionTarget: TestTarget(string Value) | PathTarget(GlobPattern Pattern)
public sealed record HistoryConfig(string Ref, int RetainDays, int Window, FailureMessages FailureMessages);
public sealed record AnalysisConfig(
    IReadOnlyList<GlobPattern>? Tests,          // added to Spec 011's classification; null: nothing added
    IReadOnlyList<GlobPattern>? Production,     // among non-tests; null: not test, pipeline, test-config, build or snapshot
    IReadOnlyList<GlobPattern> Snapshots);
public sealed record CaptureConfig(string? RerunCommand);

public sealed record ConfigLoadResult(XpingConfig? Config, IReadOnlyList<Diagnostic> Diagnostics);  // Config null iff an error

public static class ConfigLoader
{
    public static ConfigLoadResult Parse(string text, string path);   // pure: no IO, no clock, no env
    public static ConfigLoadResult Read(string path);                  // file IO; a missing file gives the defaults; then Parse
}

public static class ConfigLocation
{
    public static string Resolve(string? repoRoot, string currentDirectory);
    public static IReadOnlyList<Diagnostic> IgnoredFiles(IEnumerable<string> trackedPaths);  // XPD011
}

public sealed record ConfigSides(XpingConfig Base, XpingConfig Head)      // §10
{
    public static ConfigSides Single(XpingConfig config);
    public static (ConfigSides? Sides, IReadOnlyList<Diagnostic> Diagnostics) ForPullRequest(
        string? baseText, string baseLabel, string? headText, string headPath);
        // Parses both sides itself. null text: no file (defaults). baseLabel names the base file in
        // diagnostics (`<base-sha>:.xping.yml`). Sides is null when head is invalid (exit 2).
    public IReadOnlyList<Suppression> Suppressions { get; }   // narrow from head; wide only if in both (§6.2, §10)
    public IReadOnlyList<GlobPattern> Results { get; }        // head
    public HistoryConfig History { get; }                     // base
    public AnalysisConfig Analysis { get; }                   // base
    public CaptureConfig Capture { get; }                     // base
    public IReadOnlyList<XpingConfig> PolicySides { get; }    // [base, head]; one when built by Single or when the two texts are equal (ordinal, both null included)
}

public static class ConfigPrecedence { /* §9 merges */ }
public sealed class GlobPattern { public string Pattern { get; } public bool IsMatch(string repoRelativePath); }
```

`PolicyLevel` and `RuleCategory` are Spec 004's. Rules never see any of this (Spec 004 §2): config reaches them already applied.

## 12. Schema and reference docs

- `schema/config.schema.json`: JSON Schema 2020-12, `$id` `urn:xping:schema:config:v1`, `additionalProperties: false` on every object, a `description` on every property, `default` where §6 has one. Listed in `schema/README.md`. Becomes a public contract at the first release, like the other schemas.
- The schema is the source for the generated `docs/reference/config.md` (Spec 046) (G12). This spec makes the schema complete enough for that; Spec 046 writes the generator.
- `samples/.xping.yml` moves to `samples/config/full.xping.yml`, rewritten as a complete, commented file that validates (`init`, Spec 043, can start from it). Named so it doesn't trigger `XPD011` when Xping checks this repo (§3).

## 13. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| YAML library | YamlDotNet, representation model (§4). Reason for the dependency: the only maintained .NET YAML parser with node positions; reflection is fine (not AOT). |
| Schema validation | JsonSchema.Net at run time, against the embedded `schema/` file (§8). Already pinned for tests. |
| Globs | Microsoft.Extensions.FileSystemGlobbing (§7). Reason: maintained by the .NET team, in-memory matching. |
| Strict vs lenient | Strict; unknown keys in a newer minor are warnings (§5) (C1). |
| Version key | `schemaVersion: "1.0"` (C2). |
| Retention | `history.retainDays`, default 90 (C3). |
| Override choice | Last match wins (C4). |
| Suppression without reason | Config: exit 2. Inline: diagnostic (C5). |
| PR sides | §10 (G1, G2). |
| File location | Repo root only, no `--config`, nested files ignored with `XPD011` (G3; review of the spec). |
| Override vs root order | Flat (§6.1) (G4). |
| Overlay | Floor at run time; static check against root by scope (§6.1) (G5). |
| Suppression target | `fp:<value>` or method FQN, exact (G7). |
| YAML booleans | Every non-integer scalar is a string (G8). |
| Dropped or deferred keys | §6.7 (G9–G11). |
| Reference page | Schema descriptions here, generator in Spec 046 (G12). |

## 14. Tests

`Xping.Core.Tests/Config`:

- `AMissingFileGivesTheDefaults` / `TextOver256KiBOfUtf8IsRefused` (through `Parse`, not only `Read`; counted in UTF-8 bytes, so non-ASCII text hits it sooner)
- `TheFullSampleIsValid` (`samples/config/full.xping.yml`) / `EveryValidSampleLoads` (`samples/config/valid/`)
- `EveryInvalidSampleFailsWhereItSays` (theory over `samples/config/invalid/`; each file's first line is `# expect: <line>:<column> <message substring>`)
- `AFileWithoutSchemaVersionIsInvalid` / `ANewerMajorIsRefused` / `AnOlderMajorIsRefused` / `AnUnknownKeyIsAnErrorWithASuggestion` / `AnUnknownKeyInANewerMinorIsIgnoredWithAWarning` / `AnUnknownLevelIsAnErrorEvenInANewerMinor`
- `OffNoAndYesStayStrings` / `AQuotedNumberIsNotAnInteger` / `APlainNumberIsAStringWhereAStringIsExpected` (`reason: 412`, `ref: 0100`) / `AnEmptyValueIsAnError` / `AnOverflowingIntegerIsARangeError`
- `DuplicateKeysAreAnError` / `AnchorsAliasesAndTagsAreRefused` / `ASecondDocumentIsRefused`
- `ASuppressionWithoutAReasonIsAnError` / `ASuppressionNeedsExactlyOneOfTestOrPath`
- `AnEmptyAnalysisListIsAnError` / `TestGlobsAddToTheBuiltInClassification` / `ProductionGlobsNeverReclassifyATest` / `APresentSnapshotsListReplacesTheDefault`
- `AHistoryRefMustBeAShortBranchName` (theory, each refused: `HEAD`, `FETCH_HEAD`, `refs/xping/history`, `a..b`, `x.lock`, `a/.b`, `a//b`, `a@{b`, `@`, `-x`, `a.`, `/a`, `a b`, a tab)
- `UnsupportedGlobSyntaxIsAnError` (theory: `/abs`, `C:/x`, `a\b`, `../x`, `dir/`, `a?`, `{a,b}`, `!x`) / `GlobsAreAnchoredAtTheRoot` / `DoubleStarMatchesAnyDepthIncludingNone` / `GlobsAreCaseSensitive`
- `AllErrorsAreReportedInLineOrder` / `ErrorsStopAtTwentyWithACount`
- `TheSchemaDefaultsMatchTheDefaultConfig` / `EverySchemaPropertyHasADescription` / `TheEmbeddedSchemaIsTheSchemaFile`
- Phase 2:
  - `AnUnknownRuleIdIsAnError`
  - `ALockedRuleCannotBeNamedAnywhere` (theory: `policy.rules`, `policy.categories.triage`, `agents.rules`, `agents.categories`, an override's `rules` and `categories`)
  - `AnOverlayEntryBelowTheRootIsAnError` (theory: `agents.rules.XP001: info` with root `XP001: warn`; `agents.default: info` with no root default; `agents.categories.weakening: info` with root `default: warn`)
  - `ABroadOverlayEntryIsNotHeldAgainstANarrowRootEntry` (`agents.default: warn`, root `XP001: block`: valid)
  - `OverridesAreNotPartOfTheOverlayCheck`
  - `ConfigSidesTakeHistoryAnalysisAndCaptureFromBase` / `ConfigSidesTakeSuppressionsAndResultsFromHead` / `PolicyComesFromBothSides`
  - `AnInvalidHeadGivesNoSides` / `AMissingBaseFileMeansDefaults` / `AnInvalidBaseFileMeansDefaultsWithAWarning` (its diagnostics name the base label) / `IdenticalTextGivesOnePolicySide`
  - `EditingAReasonKeepsAWideSuppression` / `RuleOrderDoesNotChangeTheKey` / `ANarrowHeadSuppressionApplies` / `AWideHeadSuppressionWaitsForMerge` / `AWideSuppressionRemovedInHeadStopsApplying`
  - `TheCommandLineWinsOverTheFile` (history ref, retain days, results) / `TheFileWinsOverTheDefault`
- `ConfigLocation`: `TheDefaultFileIsAtTheRepoRoot` / `OutsideARepoTheCurrentDirectoryIsUsed` / `NestedAndMisnamedFilesAreReported`.

`Xping.Cli.IntegrationTests` (phase 3, against a temp git repo; no network):

- `AnInvalidConfigExitsWithInputError` (`check`, `record`, `compact`, `backfill`)
- `TheRootConfigIsReadFromASubdirectory`
- `ThereIsNoConfigOption` (`--config` is a usage error, exit 64)
- `CheckHasNoHistoryRefOption` (exit 64)
- `ANestedConfigIsReportedAndIgnored`

## 15. Code changes

| Where | Change |
|---|---|
| `schema/config.schema.json`, `schema/README.md` | New schema; README row. |
| `Xping.Core/Config` | New: the §11 types, YAML-to-JSON conversion with positions, message builder. |
| `Xping.Core/Xping.Core.csproj` | YamlDotNet, JsonSchema.Net, Microsoft.Extensions.FileSystemGlobbing; the schema as an embedded resource linked from `schema/`. |
| `Directory.Packages.props` | YamlDotNet, Microsoft.Extensions.FileSystemGlobbing (JsonSchema.Net is already there). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD009–XPD012 (XPD008 is Spec 003's); XPD003's text covers older majors. |
| `Xping.Cli/Commands/CommonOptions.cs`, commands | Remove `--config` (§3); remove `--history-ref` from `check`, and give it no default elsewhere (§9). |
| `Xping.Cli` | Config resolution and loading before each command that reads config runs (today `check`, `record`, `compact`, `backfill`): diagnostics to stderr, exit 2 on error, `XPD011` from `git ls-files`. A small git helper (`rev-parse --show-toplevel`, `ls-files`); Spec 011 may absorb it. |
| `Xping.Session/Models/Environments/SessionEnvironment.cs`, `Xping.Providers.Abstractions/Environment/EnvironmentDetectorOptions.cs` | Comments: the override comes from `--env` only (§6.7). |
| `samples/.xping.yml` → `samples/config/full.xping.yml`, `samples/config/` | Moved and rewritten sample; valid and invalid fixtures. |
| `docs/specs/work-breakdown.md`, `docs/specs/foundations/001-session-schema.md`, `docs/specs/foundations/004-findings-and-rule-contract.md` | Done with this spec: Spec 005 link; Spec 019 "last matching override wins" and config errors owned by Spec 005; Spec 004 §3.2 likewise; Spec 024 and Spec 001 `--env` only; Spec 025 fixed thresholds; Spec 086 no `--policy`. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Resolving levels, applying suppressions, exit 1 (Spec 019). This spec defines what the keys mean (§6.1, §6.2), not the resolver.
- Reading the base file from git in `check` (Spec 038 calls `ConfigSides.ForPullRequest`).
- Detecting policy changes as findings (Spec 086).
- The reference page generator (Spec 046) and the `init` template (Spec 043).
- What `results`, `analysis`, `history` and `capture` values do once loaded (Specs 023, 011, 026/041, 081).

## 16. Open questions and risks

- **Older CLI, newer file.** A newer minor's unknown keys are only warnings; if a future key makes the check stricter, an old CLI silently runs less strictly. Accepted: the CI step pins the CLI version, and the warning names the key.
- **Unknown rule IDs are errors.** A file naming XP011 fails on a CLI that doesn't know XP011. Accepted for the same reason; it catches typos like `XP011` for `XP001` that the pattern can't.
- **First PR with a custom `history.ref`** reads the default ref until merged (§10). Harmless: there is no history yet.
- **Overlay check by scope** (§6.1) is a judgement call between Q18's "lower is an error" and usable broad entries. Revisit if teams find it confusing.
- **Changing `history.window`** (say 100 → 50) between compactions: how stats already folded with the old N are trimmed or regrown isn't defined here. Owned by Spec 006 (format) and Spec 041 (compact).
- **JsonSchema.Net error shapes** change between majors; the message builder depends on keyword names only, and the invalid-sample theory pins every message.

## 17. Implementation phases

Built on `feat/spec-005-config` off `main`, one branch per phase (`phase/spec-005-config/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow).

Every phase uses Spec 004's `PolicyLevel`, `RuleCategory` and `RuleCatalog`, so the model uses its types from the start. `depends_on: ["004"]` makes the runner start this spec only once Spec 004 is in `main`; the "Depends on" column below lists phases of this spec only. Phase 1 checks rule IDs by pattern only; phase 2 checks them against the catalog.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Loader and schema | `1-loader` | §3 resolution (pure), §4, §5, §6 structure, §7, §8 pass 1 and messages, §11 model and `Parse`/`Read`, §12 schema, samples, XPD009–XPD011. | All `Xping.Core.Tests/Config` tests not marked phase 2; `ConfigLocation` tests. | — |
| 2. Catalog checks and sides | `2-semantics` | §8 pass 2 (rule IDs, locked rules, overlay check), §9 `ConfigPrecedence`, §10 `ConfigSides`, XPD012. | Phase 2 tests. | 1 |
| 3. CLI wiring | `3-cli` | §3 in the CLI (repo root, `git ls-files`), removing `--config` and `check --history-ref`, `--history-ref` default, loading before each command, exit 2. | `Xping.Cli.IntegrationTests` tests. | 2 |
