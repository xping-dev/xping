---
spec: "005"
status: done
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
| Empty `{}` / `[]` | Allowed where it equals the default (`results: []`, `policy.categories: {}`). An error where it would mean nothing or switch something off: `overrides[].paths`, `suppressions[].rules` and the `analysis` lists (§6). `agents` and an override's `policy` need at least one **entry**: a `default`, or a non-empty `categories` or `rules` (`agents: {rules: {}}` is an error; as the last matching override, `policy: {rules: {}}` would mask an earlier one while setting nothing). |
| Order | Diagnostics in line order, then column. |

## 3. File location

- **The file** is `<repo root>/.xping.yml`. The repo root is `git rev-parse --show-toplevel`; outside a git repo (git says "not a git repository"), the current directory.
- **git failures**: any other failure of `git rev-parse` or `git ls-files` (for example "detected dubious ownership" in a container job), or git missing, is an error: exit 2 with git's message. Falling back to the current directory there would silently replace the repo's policy with the defaults.
- **No `--config` option.** The path can't be changed (Q25). With an option, a PR could edit its own workflow to pass `--config weak.yml`; the base side would then be read from `base:weak.yml`, which doesn't exist, and the repo's real policy would fall back to the defaults (§10). The existing `--config` option is removed from every command.
- **Missing file**: all defaults, no diagnostic.
- **Ignored files** (Q25): every other tracked `.xping.yml` or `.xping.yaml` in the repo, and a root `.xping.yaml`. Each gets `XPD011` (warning) naming the file: "ignored: Xping reads only the root `.xping.yml`; move per-folder policy into `overrides`". Ignored files are never parsed, so their content can't matter. The list of tracked files comes from `git ls-files`; outside a git repo there is no check.
- **Size**: text whose UTF-8 encoding is over 262,144 bytes (256 KiB) is an error. `Parse` checks it (§11), so it holds for base text from git as well as files.

## 4. YAML subset

Parsed from YamlDotNet's event stream (`Parser`: flat events with positions), not a typed deserializer and not the representation model (`YamlStream`), so every node keeps its line and column for messages. The representation model's loader recurses once per nesting level (200,000 `[` fit in 256 KiB and overflow the stack, a crash .NET can't catch, and the head file is written by the PR) and throws on the first duplicate key instead of reporting each.

- **One pass, pre-scan errors first.** `Parse` reads the events once and builds the tree with an explicit stack, no recursion. Every anchor, alias and tag is an error at its position. Reading stops at the first nesting deeper than 16 levels (one error there; nothing after it is read), at a YAML syntax error and at a second document. Any of these (the pre-scan errors) means the tree is not used: only they are reported. v1 nests at most 6 levels.
- One document. A second document (`---` after content) is an error.
- **Empty file**: a file with no content, or only comments, is a document without `schemaVersion`, so it is an error (§5), not "use the defaults". Only a missing file means the defaults (§3).
- Mappings, sequences, scalars. Flow style (`[a, b]`, `{a: b}`) is fine.
- **Refused**: anchors and aliases (`&a`, `*a`), merge keys (`<<`), explicit tags (`!!str`, `!foo`). Each is an error at its position. They add nothing a short config needs and aliases allow expansion attacks.
- **Duplicate keys** in one mapping are an error at the second key.
- **Keys** are plain or quoted scalars, compared ordinally (case-sensitive). A complex key (`? [a, b]`, a mapping or sequence as key) is an error at its position.
- **Scalar typing** (G8 in the review: YAML 1.1 reads `off` as `false`):
  - A **plain** scalar matching `^-?[0-9]+$` is an integer **only where the schema expects an integer** (in v1, `history.retainDays`, `history.window`, `badge.window` and `badge.failAt`, Spec 087 §7). One outside the 32-bit signed range is a range error at its position, never an exception. Anywhere else it is a string with the text as written: `reason: 412` is the string `412`, and `ref: 0100` keeps its leading zero. The converter looks up the expected type at each path in the schema.
  - Every other scalar, plain or quoted, is a **string**. `off`, `no`, `yes`, `on`, `true`, `false` stay strings.
  - A plain empty scalar, `~` or `null` is null, which is never valid (§2).
  - A quoted number (`window: "100"`) is a string, so an integer key rejects it.
- Comments are ignored. Encoding UTF-8; a BOM is accepted.

The node tree is converted to a JSON node tree with a side table from each JSON pointer to its YAML position. Schema validation (§8) runs on the JSON tree; messages use the side table.

## 5. Versioning

```yaml
schemaVersion: "1.0"
```

- Required, a string matching `^[0-9]+\.[0-9]+$` (ASCII digits: .NET's `\d` also matches other scripts' digits), as every `schema/*.json` contract (Q22). Missing → error. A plain `1.0` is a string under §4 (it doesn't match the integer pattern), so quoting is optional.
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

badge:
  mode: on
  window: 30
  failAt: 3
```

Every mapping is closed: an unknown key is an error (§5). The root keys are `schemaVersion`, `policy`, `overrides`, `suppressions`, `results`, `history`, `analysis`, `capture`, `badge` (§6.8, Spec 087 §7).

### 6.1 `policy`, `overrides`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `policy.default` | level | absent | Level for every non-locked rule not named more specifically. Absent: each rule's catalog default (Spec 004 §3.3). |
| `policy.categories` | map category → level | `{}` | Per category (Q19). Keys from the closed category set. |
| `policy.rules` | map rule ID → level | `{}` | Per rule. Keys must be rule IDs in `RuleCatalog.All`. |
| `policy.agents` | `{ default?, categories?, rules? }` | absent | Overlay for agent PRs (Q18). Same shape as the base, without `agents`; at least one entry (§2). |
| `overrides` | list of `{ paths, policy }` | `[]` | Path-scoped policy (Q25). `paths`: a non-empty glob list (§7). `policy`: `{ default?, categories?, rules? }`, at least one entry (§2); no `agents`. |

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
  The message names the entry and why the rule is locked: `XP005 can't be configured: its level is fixed at info (failure triage never gates)`, or for a category `category 'triage' can't be configured: XP005's level is fixed at info (…)`.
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
| `test` | string | A test: `fp:<value>` for a fingerprint, otherwise the test's **declaring name** (below). Exact match. |
| `path` | glob (§7) | A file or files, matched against the finding's policy path (Spec 004 §4.2). |
| `reason` | string | Required. Non-empty after cleaning (control and format characters and whitespace runs collapsed, trimmed; Spec 019 §6.6), at most 500 characters. |

- **Matching a `test` target** against a finding's `TestSubject` (Spec 004 §4.1); a finding with a `FileSubject` never matches one:
  - `fp:<value>`: the value after `fp:`, trimmed, equals the subject's `Fingerprint` (ordinal, Spec 002).
  - Otherwise the value equals the subject's `DeclaringName` (ordinal): the test's name in its declaring class, with no parameters and no case ID. For a facts finding that is the facts `name` (Spec 003 §3.2; a Jest test's `name` is its `describe` titles and title joined by spaces, Spec 003 §9); for a results finding it is `identity.fullyQualifiedName` (Spec 002), not the run name. A results finding also matches on its run name (`TestSubject.Name`): without a source lookup Spec 002 can't recover the declaring class (§6.3 there), so `fullyQualifiedName` is the concrete class's name and only `Derived.M` matches. With a lookup, one entry covers every case of a parameterized test and every concrete class of an inherited one, whether the finding comes from the diff or from results. `DeclaringName` is added to Spec 004's `TestSubject` by this spec (§15).
- A `path` target matches the finding's policy path; a finding without a location never matches one.
- Exactly one of `test` and `path` (G7). A suppression with neither would equal `off` for the whole repo; that is what `policy` is for.
- A missing or empty `reason` is an error (exit 2) (C5). An inline `xping:ignore` without a reason is a diagnostic instead (Spec 019), because one bad comment shouldn't stop the whole check.
- A `test` value works for deleted tests (Spec 003 §7: the only way to suppress XP003 for a deletion).
- Suppressing a locked rule is allowed: suppression isn't a level, and suppressed findings stay in the result (Spec 019).
- Each suppression keeps its line, so Spec 019 can report where it came from and spot suppressions added in the PR (§10).
- **Suppression key**: the set of rule IDs (order and duplicates ignored) plus the target (`test` value, or `path` pattern, compared ordinally). The reason is not part of it, so editing a reason changes nothing. Every comparison between sides uses this key: matching a wide suppression in both sides and reporting suppressions new in head (§10).
- A suppression is **narrow** when it has a `test`; every `path` suppression is **wide**, with or without `*`. On a PR, a narrow suppression applies from head, while a wide one applies only once merged (§10). A narrow suppression reaches no further than an inline `xping:ignore` on that test, which a PR can always add, **as long as the test still exists on head**. A deleted test has no head version to carry an inline comment, so a `test` suppression new in head doesn't apply to a finding whose test is gone (`TestSubject.OnHead` false, §15): otherwise a PR could delete a test and silence XP003 in one go. It applies once merged, like a wide one. One exception reaches further than an inline comment: results findings (XP005) take no inline comment (Spec 019 §6.1), yet a new `test` entry applies to them from head. Accepted: XP005 is locked at `info` and never gates (Q20), so this hides noise, never a block. A `path` suppression has no inline equivalent: findings on files that aren't tests (XP010 on a workflow, a test config or `.xping.yml` itself; XP009 on a snapshot) can only be suppressed here (Spec 003 §7). Applied from head, `rules: [XP010], path: .xping.yml` would hide the finding that reports the PR's own policy change (Spec 086), and a PR could weaken its pipeline and silence the finding in one go.

### 6.3 `results`

A list of globs (§7) for test result files, used when the command line gives no `--results` (§9). Default `[]`: the command's own discovery applies: the local session store (Spec 022 §8), with run assembly by Spec 023. Matched against files on disk under the repo root.

### 6.4 `history`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `ref` | string | `xping-history` | The history branch (Q15). A short branch name, no `refs/` prefix, valid under `git check-ref-format --branch`, which means all of: no component starts with `.` or ends with `.lock`; no `..`; no control characters (below U+0020, U+007F), space, `~ ^ : ? * [ \`; doesn't start or end with `/`, no `//`; doesn't end with `.`; no `@{`; not `@`; doesn't start with `-`. Also refused, though git allows them: names matching `^[A-Z_]*HEAD$` (`HEAD`, `FETCH_HEAD`, `ORIG_HEAD`), which git resolves as pseudo-refs. The default or current branch can't be known while parsing; Spec 026 §3.2 refuses a ref equal to either at run time (the current branch only where it is the branch being built, not a PR's head branch). |
| `retainDays` | integer 1–3650 | 90 | Raw run files older than this are deleted by `compact` (Spec 041) (C3). |
| `window` | integer 10–10000 | 100 | Rolling window per test per environment (Q14, Spec 006). |
| `failureMessages` | `none \| excerpt` | `none` | Opt-in failure message excerpt in run files (Spec 006). |

### 6.5 `analysis`

| Key | Type | Default | Meaning |
|---|---|---|---|
| `tests` | non-empty glob list | absent: Spec 011's built-in classification only | Extra test files, **added** to Spec 011's built-in classification (role order below). Also widens the identity scan (Spec 012). |
| `production` | non-empty glob list | absent: every file with no other role | Production files among those with no other role (role order below). The roles are Spec 004 §7.3's `FileRole`. |
| `snapshots` | non-empty glob list | `**/*.verified.*`, `**/__snapshots__/**`, `**/*.snap` | Snapshot files for XP009 (Spec 085, Q17). |

**Role order.** Spec 011 gives each file one role (Spec 004 §7.3). These keys fit into its order, first match wins:

1. `Test` by the built-in classification. No key can change it, except that a path matching `snapshots` is never a built-in test (Spec 011 §6.2: `*.verified.cs`): otherwise a glob, merged once, would let any later PR move a test outside it and weaken it unseen. The built-in rule only ever names **source files in a language an analyzer reads** (Spec 011), never by folder alone, so `tests/__snapshots__/cart.test.js.snap` or `tests/A.verified.txt` is never a built-in test.
2. `Pipeline`, `TestConfig`, `Build` by the built-in classification. Globs never take these from XP010: `tests: ["tests/**"]` keeps `tests/xunit.runner.json` a test config, `snapshots: ["tests/**"]` keeps `tests/Directory.Build.props` a build file, and `production: ["src/**"]` keeps `src/Directory.Build.props` one.
3. `Snapshot` by `snapshots`. A snapshot is data next to its test, usually under the test folder, so it must win over a `tests` glob such as `tests/**`, or XP009 would never see it.
4. `Test` by `tests`.
5. `Production`: by `production` when present, otherwise every file left.
6. `Other`: what is left when `production` is present.

So `tests` and `production` only reclassify files that would otherwise be `Production` or `Other`. `snapshots`, when present, replaces its default. An empty list is an error: it is either meaningless (`tests`, `production`) or switches XP009 off by accident (`snapshots`).

### 6.6 `capture`

| Key | Type | Meaning |
|---|---|---|
| `rerunCommand` | string, 1–1000 characters | Re-run template (`npm test -- -t {name}`). It wins over Spec 081's built-in builders. Placeholders, splitting (no shell) and validation: Spec 081 §7. The loader checks only the length; `capture` checks the rest and warns (XPD048) rather than failing, so a bad template never changes `capture`'s exit code. |

### 6.7 Not in v1

Each can be added later as an optional key (minor bump, §5).

| Not a key | Why |
|---|---|
| Environment key override (G9) | One key in the root file would merge every job and matrix leg into one environment. `--env` on the command line only (Spec 024). |
| `--policy` / policy on the command line (G11) | Policy comes from the file only, so XP010 has one place to watch. One exception once Spec 076 is built: an org policy floor from `XPING_ORG_POLICY` or `XPING_ORG_POLICY_FILE`, which can only raise levels (Spec 076 §5). |
| Extra test attribute names (Spec 012), custom assertion libraries (Spec 013), extra agent patterns (Spec 050) | Not needed for the first rules; add when a team asks. |
| Baseline confidence thresholds (Spec 025) | Fixed in code and documented, so verdicts mean the same everywhere. |
| Gating `medium` findings (XP004, XP001, XP002, XP003; Spec 004 §4.5) | The ceiling stays hard. |
| Similarity thresholds (Spec 017) | Constants in code. |

### 6.8 `badge`

The README badge (Spec 087 §7). Added to 1.0 without a bump: nothing is released (Spec 087 §7).

| Key | Type | Default | Meaning |
|---|---|---|---|
| `mode` | `on \| off` | `on` | `off` skips the badge stage of `record` and `compact` (Spec 087 §6). Existing badge files stay until removed by hand. |
| `window` | integer 1–3650 | 30 | Days of changes the unreviewed count covers (Spec 087 §3.2). |
| `failAt` | integer 1–1000 | 3 | Unreviewed weakenings from which the badge is red. `warn` is 1 to `failAt` − 1, so `failAt: 1` has no yellow (Spec 087 §4). |

- `mode` is an enum, not a boolean: the subset has no booleans (§4), so `true` is a string and an error here (Spec 087 §7).
- A `window` longer than `history.retainDays` is not a config error. It is shortened to `retainDays` at run time, with XPD104 (Spec 087 §3.3).
- No command-line flag (§9).
- Only `record` and `compact` read it (Spec 087 §7). `check` ignores it.

## 7. Globs

One dialect for every path list in the file: `overrides[].paths`, `suppressions[].path`, `results`, `analysis.*`. Matching via Microsoft.Extensions.FileSystemGlobbing (G6), with `StringComparison.Ordinal`. Patterns given on the command line (`--results`) aren't config: they may be absolute or relative to the current directory, and Spec 023 owns them.

- Repo-relative, `/` separators, anchored at the repo root: `*.yml` matches only root files; `**/*.yml` matches at any depth.
- Supported: literal segments, `*` (within one segment), `**` (any number of segments, including none). A trailing `**` matches every file below (`legacy/**` matches `legacy/a.cs` and `legacy/x/a.cs`, not a file named `legacy`).
- Dot names aren't special: `*` and `**` match `.github`, `.hidden` and other names starting with `.`, unlike a shell.
- `[` and `]` are literal characters, as the library reads them, so route folders such as `app/[id]/page.test.tsx` can be written as they are.
- Refused, each an error at the pattern: a leading `/`, a drive letter, `\`, a `..` or `.` segment, a trailing `/` (with the hint "write `legacy/**`"), and `?`, `{`, `}`, `!`. The library reads these literally (`{a,b}.cs` matches only a file named `{a,b}.cs`), but they look like glob syntax, and a pattern must not mean something other than it looks like.
- Case-sensitive on every OS, so a pattern behaves the same on a Windows runner and a Linux runner.
- `GlobPattern.IsMatch(string repoRelativePath)` matches in memory; `results` also lists matches on disk.

## 8. Validation and errors

Two passes. Every error is a `Diagnostic` with `File`, `Line` and `Column`; `Parse` returns them in line order, at most 20, then one "and N more errors" diagnostic without a line, and the command exits 2 (`InputError`).

1. **Structure**: the JSON tree from §4 against `schema/config.schema.json` (JsonSchema.Net), embedded in `Xping.Core` from the `schema/` file so the two can't drift. Covers keys, types, enums, ranges, patterns, required keys, `test`/`path` exclusivity, empty lists. The schema states `test`/`path` exclusivity (`oneOf`) and the non-empty `agents` and override `policy` (`anyOf`, §2), but JsonSchema.Net's list output reports only the failing branches of a combinator, not the combinator, so Xping checks those two rules on the tree itself for the message and ignores branch failures. Then the checks the schema can't express and that need no catalog: globs (§7), the history ref (§6.4), and the anchored patterns again (`schemaVersion`, rule IDs), because .NET Regex's `$` also matches before a final `\n`, so `"2.0\n"` or `"XP001\n"` passes the schema; each such value is an error.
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
- The location is not part of the message. `Diagnostic` gains an optional `Column` (§15), next to `File` and `Line`; the CLI prints `file:line:column: message` as above, and Spec 007 serializes the three fields. `Message` for the first example is `unknown key 'polcy' at the root; did you mean 'policy'?`.

New diagnostic codes, added to `DiagnosticCodes` and `docs/reference/diagnostics.md`:

| Code | Name | Severity | When |
|---|---|---|---|
| XPD009 | `ConfigInvalid` | error | Any error in this section, §3 (size), §4 or §5 (except a major other than 1). One diagnostic per error. |
| XPD010 | `ConfigKeyIgnored` | warning | A key unknown to this Xping in a file of a newer minor (§5). |
| XPD011 | `ConfigFileIgnored` | warning | A nested or misnamed config file (§3). |
| XPD012 | `BaseConfigUnusable` | warning | The base side's file is invalid; defaults are used for that side (§10). One per error the base file has, with the base label as `File` and the same message the error would have. |

A major other than 1 reuses `XPD003 SchemaVersionUnsupported`. No new exit codes.

**Base-side errors are never errors.** Any `error` diagnostic makes a command exit 2. On a PR, every error in the base file (XPD009, XPD003) is returned as an `XPD012` warning instead (§10), so a broken base file never blocks the PR that fixes it.

## 9. Precedence

Command-line option > file > default, per setting:

| Setting | Command-line option | File key |
|---|---|---|
| History branch | `--history-ref` (`record`, `compact`, `backfill`, `history verify`, `history repair`, `stats` only) | `history.ref` |
| Retention | `--retain-days` (`compact`) | `history.retainDays` |
| Result files | `--results` (`check`, `record`, `capture`; non-empty, replaces the list) | `results` |
| Badge (`badge.*`) | none: config file only (Spec 087 §7) | `badge` |

`check` has no `--history-ref`: a PR controls its own workflow, so the option would let it point the check at a branch it controls, the hole §10 closes by taking `history` from base. The commands that keep it run on the default branch or on a schedule. `--history-ref` loses its hard-coded default in `CommonOptions`; the default lives in `XpingConfig.Default` only. Everything else has no command-line option.

**Command-line values are checked like file values.** `--history-ref` passes the §6.4 ref check and `--retain-days` the 1–3650 range. A bad value is a usage error (exit 64), with the same message text as the file's error. `--results` patterns are Spec 023's.

```csharp
public static class ConfigPrecedence
{
    // Each returns the command-line value when given (already validated), else the config's.
    public static string HistoryRef(string? option, HistoryConfig history);
    public static int RetainDays(int? option, HistoryConfig history);
    public static ResultPatterns Results(IReadOnlyList<string>? option, IReadOnlyList<GlobPattern> config,
        string repoRoot, string currentDirectory);
        // the option's raw patterns, relative to currentDirectory, when non-empty; else the config's,
        // relative to repoRoot (§6.3, §7). Spec 023 resolves them against BaseDirectory.
    public static Diagnostic? ValidateHistoryRef(string value);   // null when valid; the CLI turns it into exit 64
    public static Diagnostic? ValidateRetainDays(int value);
    // Each error is an XPD009 without a file, its message the file's exact text for the same value
    // (`history.ref 'HEAD' is not a valid branch name: …`, `history.retainDays is 0; use a number from 1 to 3650`).
}

public sealed record ResultPatterns(IReadOnlyList<string> Patterns, string BaseDirectory, bool FromCommandLine);
// Keeps the anchor: config globs are repo-root relative and must not be read from the current directory.
```

## 10. Pull requests: base vs head

Every `check` with a diff base reads two files: a PR or merge request, a merge-queue run (its base is the target branch), and `--local` mode (the merge base, Spec 039). Spec 008 says which kind of run it is. The two files are the base commit's and the head's (the working tree, locally) (G1). `ConfigSides.Single` is only for runs without a diff base. Each side is parsed with the same `Parse` (§11), from text the caller reads with `git show <base>:.xping.yml` (G2). Spec 086 (XP010) parses both sides the same way to report policy changes.

| Section | Side | Why |
|---|---|---|
| `policy`, `overrides` | **both**: Spec 019 resolves the level under each and takes the stricter | A PR can't lower the policy that checks it; lowering takes effect once merged. Raising takes effect at once. |
| `suppressions` | narrow (`test`): head. Wide (every `path`): only those whose key (§6.2) is in **both** sides, as head writes them (head's `reason` and `line`) | A reasoned suppression for one test has to be addable in the PR it is for, as an inline one is. A `path` one added in the PR would switch rules off for that PR on files no inline comment can reach, so it takes effect once merged; one removed in the PR stops applying at once. Spec 019 reports suppressions whose key is new in head. |
| `results` | head | The paths of this pipeline's own artifacts. `--local` doesn't read it: locally the globs would match every earlier run's reports (Spec 039 §4.4). |
| `history` | base | A PR must not point the check at a branch it controls. For the same reason `check` has no `--history-ref` (§9). |
| `analysis` | base | A PR must not reclassify files to escape rules. Since `tests` only adds (§6.5), a test moved anywhere is still a test. |
| `badge` | not read | `check` ignores it. Only `record` and `compact` read it, on the default branch, where both sides are the same file (Spec 087 §7). |
| `capture` | head | `xping capture` wraps the PR's own test step (Spec 080) and has no base to read. Head can't weaken anything: a pass on re-run never changes the exit code (Q30), XP005 is locked at `info`, and the PR already controls the test code and the wrapped command. |

- A **missing** base file means the defaults for the base side. The first PR that adds Xping is checked at least at the default policy. "Missing" means the base commit is present and has no `.xping.yml` (`git cat-file -e <base>:.xping.yml` fails on a commit that exists). A base commit that isn't there (a shallow checkout) is not a missing file: the caller fails with exit 2 (Spec 038), because reading it as missing would drop the base policy to the defaults.
- An **invalid** base file means the defaults for the base side and `XPD012` (§8). The PR that fixes it isn't blocked by it.
- An **invalid** head file is exit 2: the PR broke it. Except in `capture`: its exit code is the test command's (Q29), so a config or git error there is an XPD068 warning and the command still runs (Spec 080 §4.1).
- On default-branch and scheduled runs (`record`, `compact`, `backfill`, `history verify`, `history repair`, `stats`) and runs without a diff base, both sides are the same file. Exception: `record`'s change stage reads the base side at P and the head side at H, as a PR check (Spec 083 §5.2).
- **Batch mode** (Spec 027) reads both sides from commits, never the working tree: base from the merge base, head from the head commit, through `ForPullRequest`.
- **The commands that read config**: `check` (all of it), `record` (`results`, `history`, `analysis`, `badge`; its change stage also reads both sides at P and H as `check` does, Spec 083 §5.2), `compact` (`history`, `badge`, Spec 087 §7), `backfill` (`history`), `history verify` and `history repair` (`history.ref`), `stats` (`history`, from the working tree, Spec 083 §4.1), `capture` (`capture` and `results`, both from head: it imports the first run's results to pick the tests to re-run, Spec 080), `fingerprint add` (`analysis`, from the working tree, Spec 042 §4.2). Each loads the root file before it runs (§15), except `check` in CI mode, `record`, `compact`, `backfill` and `history repair`, which read it from commits (Specs 038 §4.3, 040 §4.3, 041 §4.3, 052 §4.3, 084 §6); `check --local` reads the head side from the working tree (Spec 039 §4).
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
    CaptureConfig Capture,
    BadgeConfig Badge)                          // §6.8; defaults when the section is absent
{
    public static XpingConfig Default { get; }
}

public sealed record PolicyLayer(
    PolicyLevel? Default,
    IReadOnlyDictionary<RuleCategory, PolicyLevel> Categories,
    IReadOnlyDictionary<string, PolicyLevel> Rules);          // rule ID → level

public sealed record PolicyConfig(PolicyLayer Base, PolicyLayer? Agents);
public sealed record PolicyOverride(IReadOnlyList<GlobPattern> Paths, PolicyLayer Policy, int Line);
public sealed record Suppression(IReadOnlyList<string> Rules, SuppressionTarget Target, string Reason, int Line)
{
    public bool IsNarrow { get; }                 // a TestTarget (§6.2)
    internal string Key { get; }                  // the suppression key (§6.2)
    public bool Matches(Finding finding);         // rule listed and target matches; ignores sides (§6.2)
}
// SuppressionTarget: TestTarget(string Value) | PathTarget(GlobPattern Pattern), each with
// bool Matches(FindingSubject subject, string? policyPath)   (§6.2)
public sealed record HistoryConfig(string Ref, int RetainDays, int Window, FailureMessages FailureMessages);
public sealed record AnalysisConfig(
    IReadOnlyList<GlobPattern>? Tests,          // added to Spec 011's classification; null: nothing added
    IReadOnlyList<GlobPattern>? Production,     // among non-tests; null: not test, pipeline, test-config, build or snapshot
    IReadOnlyList<GlobPattern> Snapshots);
public sealed record CaptureConfig(string? RerunCommand);
public sealed record BadgeConfig(BadgeMode Mode, int Window, int FailAt);   // §6.8; default (On, 30, 3)
public enum BadgeMode { On, Off }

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
        // Parses both sides itself. null text: no file (defaults); for base, only when the base commit
        // is present and lacks the file (§10). baseLabel names the base file in diagnostics
        // (`<base-sha>:.xping.yml`). Base errors come back as XPD012 warnings (§8). Sides is null
        // when head is invalid (exit 2).
    public IReadOnlyList<AppliedSuppression> Suppressions { get; }   // narrow from head; wide only if in both, head's copy (§6.2, §10)
    public IReadOnlyList<GlobPattern> Results { get; }        // head
    public HistoryConfig History { get; }                     // base
    public AnalysisConfig Analysis { get; }                   // base
    public CaptureConfig Capture { get; }                     // head
    public IReadOnlyList<XpingConfig> PolicySides { get; }    // [base, head]; one when built by Single or when the two texts are equal (ordinal, both null included)
}

public sealed record AppliedSuppression(Suppression Suppression, bool InBase);
// InBase false: a narrow suppression new in head. Spec 019 applies it only to findings whose test is on head
// (TestSubject.OnHead, or a finding from results), never to a deleted test's (§6.2).

public static class ConfigPrecedence { /* §9 */ }

public sealed class GlobPattern
{
    public string Pattern { get; }
    public bool IsMatch(string repoRelativePath);
    public static GlobPattern? TryParse(string pattern, out string? error);   // §7; error is the message text
}
```

`PolicyLevel` and `RuleCategory` are Spec 004's. Rules never see any of this (Spec 004 §2): config reaches them already applied.

## 12. Schema and reference docs

- `schema/config.schema.json`: JSON Schema 2020-12, `$id` `urn:xping:schema:config:v1`, `additionalProperties: false` on every object, a `description` on every property, `default` where §6 has one. Listed in `schema/README.md`, with one rule that differs from the other schemas: config is read strictly (an unknown key is an error unless the file is of a newer minor, and an unknown value of a known key is always an error, §5), where data readers ignore unknown properties and read unknown optional enum values as absent. Becomes a public contract at the first release, like the other schemas.
- The schema is the source for the generated `docs/reference/config.md` (Spec 046) (G12). This spec makes the schema complete enough for that; Spec 046 writes the generator.
- `samples/.xping.yml` moves to `samples/config/full.xping.yml`, rewritten as a complete, commented file that validates (`init`, Spec 043, can start from it). Every fixture under `samples/config/` is named `<name>.xping.yml`, never `.xping.yml`, so none triggers `XPD011` when Xping checks this repo (§3). `samples/README.md` points at the new folder.

## 13. Decisions

| Question (breakdown or review) | Decision |
|---|---|
| YAML library | YamlDotNet, event stream (§4). Reason for the dependency: the only maintained .NET YAML parser with node positions; reflection is fine (not AOT). |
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
| Suppression target | `fp:<value>` or the declaring name, exact, matched against `TestSubject.DeclaringName` (§6.2) (G7). |
| Narrow vs wide suppressions | Only `test` suppressions apply from head, and not to a deleted test; every `path` suppression waits for merge, since non-test files and deleted tests have no inline suppression (§6.2, review of the spec). |
| `capture` side | Head (§10): `capture` has no base, and a re-run can't change the exit code (Q30). |
| Hostile YAML | The tree is built from the event stream without recursion, with a depth limit of 16; anchors, aliases and tags end parsing (§4). |
| Diagnostic location | `Diagnostic.Column` added; the message carries no location (§8). |
| YAML booleans | Every non-integer scalar is a string (G8). |
| Dropped or deferred keys | §6.7 (G9–G11). |
| Reference page | Schema descriptions here, generator in Spec 046 (G12). |

## 14. Tests

`Xping.Core.Tests/Config`:

- `AMissingFileGivesTheDefaults` / `AnEmptyOrCommentOnlyFileIsInvalid` / `TextOver256KiBOfUtf8IsRefused` (through `Parse`, not only `Read`; counted in UTF-8 bytes, so non-ASCII text hits it sooner)
- `DeepNestingIsRefusedNotCrashed` (200,000 `[`, and block mappings nested as deep as fit in 256 KiB: one error at depth 17, no stack overflow) / `AComplexKeyIsAnError`
- `TheFullSampleIsValid` (`samples/config/full.xping.yml`) / `EveryValidSampleLoads` (`samples/config/valid/`)
- `EveryInvalidSampleFailsWhereItSays` (theory over `samples/config/invalid/`; each file's first line is `# expect: <line>:<column> <message substring>`)
- `AFileWithoutSchemaVersionIsInvalid` / `ANewerMajorIsRefused` / `AnOlderMajorIsRefused` / `AnUnknownKeyIsAnErrorWithASuggestion` / `AnUnknownKeyInANewerMinorIsIgnoredWithAWarning` / `AnUnknownLevelIsAnErrorEvenInANewerMinor`
- `OffNoAndYesStayStrings` / `AQuotedNumberIsNotAnInteger` / `APlainNumberIsAStringWhereAStringIsExpected` (`reason: 412`, `ref: 0100`) / `AnEmptyValueIsAnError` / `AnOverflowingIntegerIsARangeError`
- `DuplicateKeysAreAnError` / `AnchorsAliasesAndTagsAreRefused` (found by the pre-scan, before the node tree; an anchor on line 3 and a tag on line 9 give two errors) / `ASecondDocumentIsRefused`
- `AnEmptyAgentsOrOverridePolicyIsAnError` (theory: `agents: {}`, `agents: {rules: {}}`, an override's `policy: {categories: {}}`) / `AnEmptyMappingOrListEqualToTheDefaultIsAllowed` (`results: []`, `policy.categories: {}`)
- `TheMessageCarriesNoLocation` (`File`, `Line`, `Column` set; `Message` starts with the problem)
- `ASuppressionWithoutAReasonIsAnError` / `ASuppressionNeedsExactlyOneOfTestOrPath`
- `AnEmptyAnalysisListIsAnError` / `APresentSnapshotsListReplacesTheDefault`
  (The role order itself, `TestGlobsAddToTheBuiltInClassification`, `ProductionGlobsNeverReclassifyATest`, `SnapshotsWinOverTestGlobs`, `GlobsNeverTakePipelineTestConfigOrBuildFiles` (including a `snapshots` glob over `tests/**`), `ABuiltInTestIsNeverASnapshotFile`, is tested in Spec 011, which applies it.)
- `TheBadgeSectionDefaults` (absent: `on`, 30, 3) / `BadgeModeAcceptsOnAndOffOnly` (`true` is an error: it's a string) / `BadgeWindowAndFailAtAreIntegers` (a quoted `"30"` is an error) / `BadgeRangesAreChecked` (`window` 0 and 3651, `failAt` 0 and 1001) (§6.8, Spec 087 §7)
- `AnUnknownRuleIdIsAnError` (`policy.rules`, `agents.rules`, an override's `rules`, `suppressions[].rules`)
- `AHistoryRefMustBeAShortBranchName` (theory, each refused: `HEAD`, `FETCH_HEAD`, `refs/xping/history`, `a..b`, `x.lock`, `a/.b`, `a//b`, `a@{b`, `@`, `-x`, `a.`, `/a`, `a b`, a tab)
- `UnsupportedGlobSyntaxIsAnError` (theory: `/abs`, `C:/x`, `a\b`, `../x`, `./x`, `dir/`, `a?`, `{a,b}`, `!x`) / `GlobsAreAnchoredAtTheRoot` / `DoubleStarMatchesAnyDepthIncludingNone` / `ATrailingDoubleStarMatchesEveryFileBelow` / `StarsMatchDotNames` / `BracketsAreLiteral` (`app/[id]/page.test.tsx`) / `GlobsAreCaseSensitive`
- `AllErrorsAreReportedInLineOrder` / `ErrorsStopAtTwentyWithACount`
- `TheSchemaDefaultsMatchTheDefaultConfig` / `EverySchemaPropertyHasADescription` / `TheEmbeddedSchemaIsTheSchemaFile`
- Phase 2:
  - `ALockedRuleCannotBeNamedAnywhere` (theory: `policy.rules`, `policy.categories.triage`, `agents.rules`, `agents.categories`, an override's `rules` and `categories`)
  - `AnOverlayEntryBelowTheRootIsAnError` (theory: `agents.rules.XP001: info` with root `XP001: warn`; `agents.default: info` with no root default; `agents.categories.weakening: info` with root `default: warn`)
  - `ABroadOverlayEntryIsNotHeldAgainstANarrowRootEntry` (`agents.default: warn`, root `XP001: block`: valid)
  - `OverridesAreNotPartOfTheOverlayCheck`
  - `ConfigSidesTakeHistoryAndAnalysisFromBase` / `ConfigSidesTakeSuppressionsResultsAndCaptureFromHead` / `PolicyComesFromBothSides`
  - `AnInvalidHeadGivesNoSides` / `AMissingBaseFileMeansDefaults` / `AnInvalidBaseFileMeansDefaultsWithAWarning` (each base error is an `XPD012` warning naming the base label; no `error` diagnostic) / `ABaseOfAnotherMajorIsAWarning` / `IdenticalTextGivesOnePolicySide`
  - `EditingAReasonKeepsAWideSuppression` (head's reason and line returned) / `RuleOrderDoesNotChangeTheKey` / `ANarrowHeadSuppressionApplies` / `AWideHeadSuppressionWaitsForMerge` / `APathSuppressionWithoutAStarIsWide` (`rules: [XP010], path: .xping.yml` added in head doesn't apply) / `ANewTestSuppressionIsMarkedNotInBase` (Spec 019 then skips it for a deleted test) / `AWideSuppressionRemovedInHeadStopsApplying`
  - `TheCommandLineWinsOverTheFile` (history ref, retain days, results) / `TheFileWinsOverTheDefault` / `CommandLineValuesAreCheckedLikeFileValues` (`--history-ref HEAD`, `--retain-days 0`) / `ConfigResultsAreAnchoredAtTheRepoRoot` (from `src/App` with no `--results`, the base directory is the repo root; with `--results`, the current directory)
  - `ATestSuppressionMatchesTheDeclaringName` (a results finding on an inherited test, run name `Derived.M`, matched by `Base.M`; a facts finding; `fp:` with spaces around the value) / `WithoutALookupAResultsFindingMatchesItsRunName` (`fullyQualifiedName` is `Derived.M`: `Derived.M` matches, `Base.M` doesn't) / `APathSuppressionNeverMatchesAFindingWithoutALocation`
- `ConfigLocation`: `TheDefaultFileIsAtTheRepoRoot` / `OutsideARepoTheCurrentDirectoryIsUsed` / `NestedAndMisnamedFilesAreReported`.

`Xping.Cli.IntegrationTests` (phase 3, against a temp git repo; no network):

- `AnInvalidConfigExitsWithInputError` (`check`; `record`, `compact` and `backfill` refuse outside CI first, Specs 040 §11.2, 041 §11.2, 052 §12.2)
- `ABadHistoryRefOrRetainDaysIsAUsageError` (`compact --history-ref HEAD`, `compact --retain-days 0`: exit 64)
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
| `Directory.Packages.props` | YamlDotNet, Microsoft.Extensions.FileSystemGlobbing (JsonSchema.Net is already there). A transitive pin of Humanizer 3.0.1: JsonSchema.Net needs Humanizer.Core 3, while WireMock.Net (provider tests) pulls Humanizer 2.14.1, whose language packs require Humanizer.Core 2.14.1 exactly. |
| `schema/config.schema.json`, `samples/config/full.xping.yml` | The `badge` section (§6.8, Spec 087 §7). |
| `Xping.Core/Config` (Spec 087) | `BadgeConfig`, `BadgeMode`, `XpingConfig.Badge`; `badge.window` and `badge.failAt` in the integer-key list (§4). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD009–XPD012 (XPD008 is Spec 003's); XPD003's text covers older majors. |
| `Xping.Core/Diagnostics/Diagnostic.cs`, `docs/specs/foundations/001-session-schema.md` | `Diagnostic` gains `int? Column = null` after `Line` (§8); `Create` takes it too. Spec 001's `Diagnostic` shape and Spec 007's serialization follow. |
| `Xping.Core/Findings/FindingSubject.cs`, `docs/specs/foundations/004-findings-and-rule-contract.md` §4.1 | `TestSubject.DeclaringName`: the facts `name` for a facts finding, `identity.fullyQualifiedName` for a results finding (§6.2). `TestSubject.OnHead`: false only for a deleted test's subject (`TestChange.New` is null). Neither is part of the key or ID. |
| `Xping.Cli/Commands/CommonOptions.cs`, commands | Remove `--config` (§3); remove `--history-ref` from `check`, and give it no default elsewhere (§9); check `--history-ref` and `--retain-days` with `ConfigPrecedence.Validate*` (exit 64). |
| `Xping.Cli` | Config resolution and loading before each command that reads config runs (§10; today the `check` and `backfill` stubs; `check` in CI mode, `record`, `compact` and `backfill` read it from commits instead, Specs 038 §4.3, 040 §4.3, 041 §4.3 and 052 §4.3, and `check --local` from the working tree, Spec 039 §4; `history verify` and `stats` load it the same way when Specs 084 and 083 build them; `capture` too, but warns instead of exiting 2, Spec 080 §4.1): diagnostics to stderr, exit 2 on error, `XPD011` from `git ls-files`. A small git helper (`rev-parse --show-toplevel`, `ls-files`); Spec 011 §9 moves it onto `GitRunner`. |
| `Xping.Session/Models/Environments/SessionEnvironment.cs`, `Xping.Providers.Abstractions/Environment/EnvironmentDetectorOptions.cs` | Comments: the override comes from `--env` only (§6.7). |
| `samples/.xping.yml` → `samples/config/full.xping.yml`, `samples/config/`, `samples/README.md` | Moved and rewritten sample; valid and invalid fixtures; README row. |
| `docs/specs/work-breakdown.md` | Spec 011: the role order (§6.5). Spec 038: an absent base commit is exit 2, not a missing file (§10). Spec 080: reads `capture` from head. Specs 083, 084: read `history.ref`, take `--history-ref`. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Resolving levels, applying suppressions, exit 1 (Spec 019). This spec defines what the keys mean (§6.1, §6.2), not the resolver.
- Reading the base file from git in `check` (Spec 038 calls `ConfigSides.ForPullRequest`).
- Detecting policy changes as findings (Spec 086).
- The reference page generator (Spec 046) and the `init` template (Spec 043).
- What `results`, `analysis`, `history` and `capture` values do once loaded (Specs 023, 011, 026/041, 081).

## 16. Open questions and risks

- **Older CLI, newer file.** A newer minor's unknown keys are only warnings; if a future key makes the check stricter, an old CLI silently runs less strictly. Accepted: the CI step pins the CLI version, and the warning names the key.
- **Unknown rule IDs are errors.** A file naming XP099 fails on a CLI that doesn't know XP099. Accepted for the same reason; it catches typos like `XP100` for `XP010` that the pattern can't. One exception once Spec 075 is built: IDs in the paid range XP500–XP999 that this build doesn't know are accepted and ignored with XPD098 (Spec 075 §10.2), so one `.xping.yml` serves `xping` and `xping-pro`.
- **First PR with a custom `history.ref`** reads the default ref until merged (§10). Harmless: there is no history yet.
- **Overlay check by scope** (§6.1) is a judgement call between Q18's "lower is an error" and usable broad entries. Revisit if teams find it confusing.
- **Changing `history.window`** (say 100 → 50) between compactions: defined in Spec 006 §7.5 (a smaller window cuts, a larger one grows from new runs).
- **Spec 087 (README badge)**: added the `badge` root key (§6.8), `badge.window` and `badge.failAt` to the integer keys (§4), a no-flag row (§9), `XpingConfig.Badge`, `BadgeConfig` and `BadgeMode` (§11), and their tests (§14). This spec has no conflicts section; the line is here.
- **JsonSchema.Net error shapes** change between majors; the message builder depends on keyword names only, and the invalid-sample theory pins every message.

## 17. Implementation phases

Built on `feat/spec-005-config` off `main`, one branch per phase (`phase/spec-005-config/<n>-<name>`), each with a PR into the feature branch (`AGENTS.md`, Workflow).

Every phase uses Spec 004's `PolicyLevel`, `RuleCategory` and `RuleCatalog`, which are in `main`. The "Depends on" column lists phases of this spec only.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Loader and schema | `1-loader` | §3 resolution (pure), §4, §5, §6 structure, §7, §8 pass 1 and messages, §8 pass 2's rule-ID check, §11 model and `Parse`/`Read`, §12 schema, samples, XPD009–XPD011, `Diagnostic.Column`. | All `Xping.Core.Tests/Config` tests not marked phase 2, `ConfigLocation` tests. | — |
| 2. Catalog checks and sides | `2-semantics` | §8 pass 2 (locked rules, overlay check), §6.2 suppression matching, `TestSubject.DeclaringName` and `OnHead`, `AppliedSuppression`, §9 `ConfigPrecedence`, §10 `ConfigSides`, XPD012. | Phase 2 tests. | 1 |
| 3. CLI wiring | `3-cli` | §3 in the CLI (repo root, `git ls-files`), removing `--config` and `check --history-ref`, `--history-ref` default, option validation (exit 64), loading before each command, exit 2. | `Xping.Cli.IntegrationTests` tests. | 2 |
