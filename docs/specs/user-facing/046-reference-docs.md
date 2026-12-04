---
spec: "046"
status: in-progress
depends_on: ["004", "005"]
---

# Spec 046: Generated Reference Docs

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-046-generated-reference-docs) (migration plan Q6; Q19). This file says exactly what to build.
> Contract: which reference pages are generated (§2), the rule metadata in code (§3), the help URL (§3.3), each page's layout (§4–§6), and how CI keeps them current (§7). Code: new fields on `RuleDescriptor`, `RuleGuides` and the guide files in `Xping.Core/Rules`; the generator in `tests/Xping.Cli.Tests/ReferenceDocs`, never shipped.
> No new command, option, config key, diagnostic, exit code or package. The JSON contract (Spec 007) doesn't change.

## 1. Summary

The docs site (`xping-dev/docs`, docs.xping.io) imports `docs/reference/*.md` and `schema/*.json` from this repo at the ref in its `xping-version.txt`: a release tag, or `main` until the first release (migration plan Q6). This spec makes three kinds of reference page come from code, so they can't drift:

- **Rule pages**: one per rule ID, plus an index grouped by category (Q19). From `RuleCatalog` and a guide per rule.
- **`.xping.yml` reference** (`config.md`): from `schema/config.schema.json` (Spec 005 G12).
- **Command reference** (`commands.md`): from the System.CommandLine tree `XpingApp` builds.

The rule metadata also gains a summary and a help URL, so SARIF (Spec 037), the PR comment (Spec 035) and Code Quality (Spec 036) can link and describe each rule.

Rules of thumb: **one source per fact.** A level, an option or a key is written once, in code or schema; the page is rendered from it. **Prose stays prose.** Pages whose content is mostly explanation stay hand-written, kept honest by sync tests where code has the same facts (§2). **Generated pages are checked in**, so the docs import needs no build. **The generator never ships**: it is test code.

## 2. Generated and hand-written

| Page | Kind | Source | Kept in sync by |
|---|---|---|---|
| `rules/index.md`, `rules/xpNNN.md` | generated | `RuleCatalog`, `RuleGuides` (§3) | `TheReferenceDocsAreCurrent` (§7) |
| `config.md` | generated | `schema/config.schema.json`, `samples/config/full.xping.yml`, `RuleCatalog` | same |
| `commands.md` | generated | `XpingApp.BuildRootCommand` | same |
| `exit-codes.md` | hand-written | `ExitCodes.cs` | `TheReferencePageListsExactlyTheDeclaredCodes` (exists) |
| `diagnostics.md` | hand-written | `DiagnosticCodes.cs` | `DiagnosticCodesMatchTheReferencePage` (exists) |
| `history.md`, `verifying-releases.md`, `ci.md` (Spec 043), `sarif.md` (Spec 037), `baselines.md` (Spec 025) | hand-written | — | their specs' tests, where they have one |

Paths are relative to `docs/reference/`.

- **Exit codes and diagnostics stay hand-written.** Their "meaning" and "when" columns exist only on the page, and Specs 040 and 041 add prose sections to `exit-codes.md`. Moving that text into code adds strings nothing else reads. Their sync tests already check every code, name and severity in CI, which is what the breakdown's acceptance asks.
- **`sarif.md` stays hand-written.** It is upload steps and a dry-run record (Spec 037 §10), not facts in code.
- **Data schemas get no generated page in v1.** `session`, `history` and `check-result` are imported raw to `/schema/`, every property carries a `description`, and the history schema's conditionals (`if`/`then`, `not`, `prefixItems`) don't render well as a table. Agents read Spec 044's skill, which names the fields they need.

## 3. Rule metadata

### 3.1 Descriptor fields

`RuleDescriptor` (Spec 004 §3.2) gains three fields, after `Inputs`:

```csharp
public sealed record RuleDescriptor(
    string Id, string Slug, RuleCategory Category, string Title,
    PolicyLevel DefaultLevel, bool LevelLocked, IReadOnlyList<RuleInputRequirement> Inputs,
    string Summary,                          // §3.2
    bool InlineSuppressible,                 // false: an xping:ignore comment can't reach its findings
    SuppressionTargetKind SuggestedSuppressionKey); // the config key docs and messages suggest

public enum SuppressionTargetKind { Test, Path }   // the YAML key of Spec 005's SuppressionTarget
```

- `Summary`: what the rule reports, in one or two sentences. Plain text: no Markdown, no backticks, no line breaks. At most 200 characters. Ends with a period. Read by SARIF `fullDescription` and `help.text`, the rule index, and the rule page lead.
- `InlineSuppressible`: `false` for XP005 and XP010, whose findings aren't tied to a test's source (Spec 019 §6.1). `PolicyEngine.InlineUnreachableRuleIds` (Spec 019 §3) becomes `RuleCatalog.All.Where(r => !r.InlineSuppressible).Select(r => r.Id).ToFrozenSet(StringComparer.Ordinal)`, so the list lives in one place.
- `SuggestedSuppressionKey`: the `.xping.yml` suppression key that docs and messages suggest for the rule (Spec 005 §6.2). `Path` for XP010, whose findings are on files with no test; `Test` for the rest. It is advice, not matching: `PolicyEngine` matches a `path` entry against any finding with a location, as Spec 005 §6.2 says. Read by the rule pages (§4.2), SARIF `help.text` (Spec 037 §5.1) and XPD032's message (Spec 019 §6.5), instead of naming IDs.

### 3.2 Summaries

The starting text. The PR that adds them may polish wording; a change of meaning goes through the rule's spec.

| ID | Summary |
|---|---|
| XP001 | A test checks less than before: an assertion was removed, made weaker or looser, or moved where its failure is caught. |
| XP002 | A test gave itself more time: a timeout was raised at least twofold, made unlimited or removed. |
| XP003 | A test stopped running: it was skipped, disabled or deleted. A claim that it is flaky is checked against history. |
| XP004 | A test no longer tests the real class: the class under test is mocked, or the test asserts a value its own mock returns. |
| XP005 | Each failing test gets a verdict: flaky, likely real, order dependent, already broken on the default branch, or not enough evidence to say. |
| XP006 | A test in the change carries a fingerprint that another test also carries, so their histories would mix. |
| XP007 | A test kept its identity, but its fingerprint changed or was removed, so its history would be lost. |
| XP008 | A test added or changed in the change has no fingerprint, so renaming it would start a new history. |
| XP009 | An expected value or snapshot changed while the assertion kept its strength. A person should confirm the new value. |
| XP010 | A change to a pipeline, test config or build file makes failing tests stop failing the build. |

### 3.3 Help URL

```csharp
public static class RuleCatalog
{
    public const string DocsBaseUrl = "https://docs.xping.io/reference/rules/";
    public static Uri HelpUri(RuleDescriptor rule);   // DocsBaseUrl + Id.ToLowerInvariant() + ".html"
}
```

`https://docs.xping.io/reference/rules/xp001.html`. Keyed by ID, the only stable key (Q19): a slug or title change never breaks a link. A printed URL is not an outbound call (AGENTS.md hard rule): Xping never fetches it.

The path mirrors this repo (`docs/reference/rules/xp001.md`), so relative links between generated pages work both here and on the site (§8).

### 3.4 Guides

One Markdown file per rule, `src/Xping.Core/Rules/Guides/XP001.md`, embedded in `Xping.Core`. It holds what a descriptor can't: what the rule finds, why, examples, and how to fix. Exactly these level-2 sections, in this order, and nothing before the first:

| Section | Holds |
|---|---|
| `## What it finds` | The signals, in the words of the rule's spec §1. |
| `## Why it matters` | The weakening it catches, and the pre-spec §4 problem it answers when there is one. |
| `## Examples` | One `###` per signal: the old and new code (a fenced block each, with a language), then the finding message as a quote. XP005 reads test results, not code: its blocks show the run and its history as `text`. |
| `## Not flagged` | What looks similar but isn't reported, from the rule spec's rules of thumb (so precision is visible). |
| `## How to fix` | What to do: restore the check, or keep the change and say why (suppression is generated, §4.2). |

- Headings below level 2 are free inside a section. No level-1 heading: the page renders its own.
- Links in a guide are absolute `https://docs.xping.io/` URLs: "Why it matters" and "How to fix" ship in SARIF `help.markdown`, where a relative link is dead.
- XP003's guide lists every `FlakinessClaims.Keywords` entry, and XP005's names each verdict, each reason and `FlakyRateFloor` (Specs 030, 032). Tests check both (§10).
- XP009's and XP010's guides are written from Specs 085 and 086, which are not built yet; those specs update them when they are built.
- Shipped on purpose: SARIF puts "Why it matters" and "How to fix" in `help.markdown`, which code scanning shows next to each alert with no network (§9). About 3 KB per rule.

```csharp
public enum RuleGuideSection { WhatItFinds, WhyItMatters, Examples, NotFlagged, HowToFix }

public static class RuleGuides
{
    // The section's Markdown, trimmed, without its heading. Throws for a rule with no guide (a bug).
    public static string Section(string ruleId, RuleGuideSection section);
}
```

The parser splits on lines starting with `## ` outside fenced code blocks. A file with a missing, extra or out-of-order section throws on first read; a test reads every guide (§10), so that never reaches a user.

## 4. Rule pages

### 4.1 `rules/xpNNN.md`

```markdown
<!-- generated marker (§7.1) -->
# XP001: Assertion removed or weakened

A test checks less than before: an assertion was removed, made weaker or looser, or moved where its failure is caught.

| | |
|---|---|
| ID | `XP001` |
| Name | `assertion-removed` |
| Category | weakening |
| Default level | warn |
| Reads | test changes |

<guide: the five sections of §3.4, verbatim>

## Configure

<§4.2>

## Suppress

<§4.2>
```

- **Default level** for a locked rule: `info (locked: .xping.yml can't change it)`.
- **Reads**: required inputs, then `; optional:` and the rest, in descriptor order (`test changes; optional: history, test results`). Names from a fixed table: `TestChanges` "test changes", `ChangedFiles` "changed files", `Results` "test results", `Baselines` "history", `PullRequestText` "pull request title, description and commit messages", `FingerprintSearch` "fingerprints across the repository". An input without a name throws.
- File name is the ID in lowercase.

### 4.2 Configure and suppress

Generated from the descriptor, so the words match what `.xping.yml` validation and `PolicyEngine` do.

**Configure**, unlocked rule:

````markdown
Set its level in [`.xping.yml`](../config.md) (`off`, `info`, `warn`, `block`). Add to an existing file:

```yaml
policy:
  rules:
    XP001: block
```

Or for its whole category, with `policy.categories.weakening`. `overrides` sets it per path.
````

Locked rule: ``Always `info`. Naming XP005 or its category in `policy` or `overrides` is an error (XPD009).`` (Spec 004 §3.2, Spec 005 §8), with the ID and level from the descriptor.

**Suppress**, `InlineSuppressible` rule: the inline form first, then the config form.

````markdown
On the test, with a reason:

```csharp
// xping:ignore XP001: requirement changed, see #123
```

Or in `.xping.yml`:

```yaml
suppressions:
  - rules: [XP001]
    test: Shop.Tests.CheckoutTests.AppliesDiscount
    reason: "requirement changed, see #123"
```

A `test` entry applies from the pull request that adds it, unless the test was deleted; a `path` entry (a file pattern) applies only once merged. A suppressed finding stays in the report, and one added in the change is shown to the reviewer.
````

- The config example's key follows `SuggestedSuppressionKey`: `test:` with a test name, or `path:` with a file (`.github/workflows/ci.yml` for XP010). The closing line names both keys for every rule, so XP009 on a snapshot file is covered. Its wording follows Spec 005 §6.2 and `samples/config/full.xping.yml`.
- The YAML `reason` is quoted: unquoted, ` #123` would be a YAML comment.
- Not `InlineSuppressible`: only the config form, preceded by ``An `xping:ignore` comment can't reach this rule's findings. Suppress them in `.xping.yml`:``. The page adds ``(it gives XPD032)`` once Spec 019 phase 2 adds that code to `DiagnosticCodes` (a `TODO(spec)` in `RulePages`): a code is never typed into a page by hand.
- Snippets show only the keys they set. Tests load them under `schemaVersion: "1.0"` (§10); the page says to add them to an existing `.xping.yml`.

The inline example is C#: the only analyzed language in v1. When a second language ships, the generator shows its comment form too (`InlineSuppressions` accepts `//`, `#`, `--`; Spec 003 §7).

### 4.3 `rules/index.md`

```markdown
<!-- generated marker -->
# Rules

<one paragraph: what a rule is, that the ID is the only key, IDs are never reused, levels and config link>

## Weakening

Changes that make a test check less or run less.

| Rule | Title | Default |
|---|---|---|
| [XP001](xp001.md) | Assertion removed or weakened | warn |
```

One section per `RuleCategory`, in enum order, with rules in ID order. A category with no rule is left out. The one-line category descriptions are a table in the generator; a category without one throws:

| Category | Line |
|---|---|
| `weakening` | Changes that make a test check less or run less. |
| `triage` | Verdicts on failing tests: flaky or real. |
| `fingerprint` | Test identity, which history is keyed by. |
| `review` | Changes a person should look at, not weakenings. |
| `pipeline` | Weakening outside test code: CI, test config and build files. |

## 5. `config.md`

```markdown
<!-- generated marker -->
# .xping.yml reference

<root schema description>
<fixed lines: the schema's absolute URL, https://docs.xping.io/schema/config.schema.json (a relative link can't work in both repos);
 on a pull request, policy is the stricter of base and head (Spec 005 §10). "Root file only" and "mappings are closed" are in the root description.>

## Example

<samples/config/full.xping.yml, verbatim, in a yaml block>

## Keys

### schemaVersion
...

## Rule IDs and categories

<table from RuleCatalog: ID (linked), title, category, default, locked>
```

One `###` section per key path, depth-first in schema order: `policy`, `policy.default`, `policy.categories`, … Array items use `[]` (`overrides[].paths`), map values `<name>` from the map's `propertyNames` title (`policy.rules.<rule ID>`). Each section:

- **Type**: from `type`, with the node's `title` when it has one, `$ref` resolved: `level (string)`, `mapping from category to level (string)`, `list, each item a path pattern (string)`. Keys of a map and items of a scalar list get their own `Keys:` and `Each item:` lines.
- Schema descriptions are user text: they name no spec. The page prints them as they are.
- **`oneOf`/`anyOf`** in the schema today are constraints, not alternative types: each branch has only `required`, and maybe `properties` that add `minProperties` to a key already declared. They render as one line on the parent: `oneOf` "Exactly one of `test`, `path`."; `anyOf` "At least one of `default`, non-empty `categories`, non-empty `rules`." Branch-local `properties` add no key sections. A branch with a `type` (a real alternative) throws until someone decides how to show it.
- **Required**: only when the parent's `required` lists it.
- **Default**: from `default`, as YAML flow (`{}`, `[]`, `warn`).
- **Values**: `enum` as a list of code spans; `pattern`, `minimum`/`maximum`, `minLength`/`maxLength`, `minItems`, `minProperties` as one plain line ("1 to 3650", "at least 1 item").
- **Description**: the use site's `description`, else the `$ref` target's.

Supported keywords are the ones the schema uses today (`$schema`, `$id`, `$ref`, `$defs`, `title`, `description`, `type`, `properties`, `additionalProperties`, `propertyNames`, `required`, `items`, `oneOf`, `anyOf`, `enum`, `default`, `pattern`, `minimum`, `maximum`, `minLength`, `maxLength`, `minItems`, `minProperties`), plus `x-xping-version`, which Spec 007 adds at the root and the page leaves out (it is metadata, not a key). Any other keyword throws, naming it and its path. A schema change the page can't show fails the test, and whoever made it decides how to render it. `additionalProperties: false` isn't repeated per key; the root description and the fixed lines say mappings are closed.

## 6. `commands.md`

```markdown
<!-- generated marker -->
# Command reference

<fixed lines: exit codes link; text output is for people and may change in any release,
 agents use --format json (Spec 034 §14)>

## Global options

| Option | Description |
|---|---|
| `--verbose` | Write diagnostics to standard error. |
| `--help`, `-h`, `-?` | Show help and usage information. |
| `--version` | ... (root only) |

## xping check

<description>

```
xping check [options]
```

| Option | Value | Default | Description |
|---|---|---|---|
| `--format` | `text`, `json`, `sarif` | `text` | ... |
```

- Commands depth-first in declaration order: `check`, `record`, …, `skills install`. A command with subcommands lists them as links before its own options.
- The root name is always `xping`, never `RootCommand.Name`: in tests it is the test host's name.
- **Arguments** get their own table (name, arity as "one", "zero or more", …, description) before the options.
- **Value**: allowed values from `GetCompletions(CompletionContext.Empty)` when there are any (`AcceptOnlyFromAmong`, enums), in the order it gives them (System.CommandLine sorts them), else `<HelpName>`, else `<value>`. Empty for `bool` flags.
- **Default**: when `HasDefaultValue`, `GetDefaultValue()` formatted with the invariant culture, shown as the allowed value it names when there is one (`Text` → `text`, `AzureDevOps` → `azure-devops`); empty for `bool` flags. A default factory must be pure (no environment, clock or working directory); a default that depends on them is said in the description and has no factory.
- **Required** options say so in the Default column (`required`).
- Recursive options (`--verbose`) and the built-in `--help` and `--version` are listed once, under Global options, and not per command; System.CommandLine's built-in descriptions get a final period, and `--version` says it is only on `xping` itself. Hidden commands and options are left out.
- The page opens with the root description and a table of the top-level commands; each command's usage line is a `text` block.
- `--verbose` is built today inside `XpingApp.Run` and passed to `BuildRootCommand`. It moves to `CommonOptions.Verbose()`, which `Run` and the generator both call, so its row can't drift.
- Aliases: every alias from the tree, except those starting with `/` (System.CommandLine's `/h`, `/?`), in the tree's order after the name.
- Rendering runs with `CurrentCulture` and `CurrentUICulture` set to the invariant culture, because System.CommandLine localizes its built-in descriptions.

## 7. Keeping pages current

### 7.1 Marker

Every generated page starts with one line:

```markdown
<!-- Generated by RegenerateReferenceDocs (tests/Xping.Cli.Tests/ReferenceDocs). Do not edit; see docs/specs/user-facing/046-reference-docs.md. -->
```

docfx and GitHub don't render HTML comments. The docs import takes each page's title from its first `# ` line, which the marker doesn't affect.

### 7.2 Tests and regeneration

- **`TheReferenceDocsAreCurrent`** renders every page in memory and compares each with its file, byte for byte. A difference fails with the stale paths and the command below. It runs in `dotnet test`, so in CI on both OSes, like the exit-code sync test.
- **`NoGeneratedPageIsLeftOver`**: every file under `docs/reference/` whose first line is the marker is one the generator renders. A dropped rule's page doesn't linger.
- **`RegenerateReferenceDocs`** (`[Fact(Explicit = true)]`) writes the pages and deletes leftover marked files. Run by hand:

```sh
dotnet test --project tests/Xping.Cli.Tests -- --filter-method "*.RegenerateReferenceDocs" --explicit only
```

- Generated pages and their inputs are LF on every OS. `.gitattributes` gets `text eol=lf` for `docs/reference/rules/**`, `docs/reference/config.md`, `docs/reference/commands.md`, `src/Xping.Core/Rules/Guides/**` and `samples/config/full.xping.yml`. `RuleGuides` and the renderer also turn any CRLF into LF, so SARIF `help.markdown` is the same on every OS. The renderer writes `\n` only, no trailing spaces, one final newline.
- AGENTS.md "CLI contract" gains one line: a change to a command, option, rule or config key runs `RegenerateReferenceDocs` and commits the pages. Not a hard rule.

No separate CI step and no `--verify` option: the test is the check, and nothing in the shipped CLI knows the pages exist.

### 7.3 Escaping

Schema descriptions, command and option descriptions, and guide-free fields (titles, summaries) are plain text. Before they go into Markdown, one helper escapes `\`, `` ` ``, `*`, `_`, `[`, `]`, `<`, `>`, `&` and `|` with a backslash (`&` as `&amp;`), and a leading `#` or `-`. So `fp:<value>`, `**` in the glob description and `\` survive. Placeholders the generator writes itself go in code spans: headings `` `policy.rules.<rule ID>` ``, values `` `<HelpName>` ``. Guides are Markdown already and are not escaped.

### 7.4 Determinism

No version, date, commit or machine path in any page: a page changes only when its source does. Output is ordinal-sorted where order isn't the source's declaration order, and cultures are invariant. Same inputs, same bytes (AGENTS.md hard rule).

## 8. The docs site

Changes in `xping-dev/docs`, one PR there after phase 2 is in `main` (the site imports `main` until the first release):

- `scripts/import-reference.sh` also copies `docs/reference/rules/*.md` to `reference/rules/` and writes `reference/rules/toc.yml` from their titles, index first.
- The top-level "Rules" entry in `toc.yml` points at `reference/rules/`. The placeholder `rules/` folder is deleted; it was never linked from a released package.
- `README.md`'s table names the rule pages' new path.

This repo doesn't depend on that PR: the pages are correct Markdown here either way. Until it merges, the help URLs return 404; nothing is released before then.

## 9. Consumers

Specs 019 phase 2 and 035–037 are not built yet. Phase 1 here is small and needs nothing, so it comes first: Spec 019 phase 2 and Spec 037 depend on it (they read `InlineSuppressible` and `SuggestedSuppressionKey`). Specs 035 and 036 only add a link; if one is built first, it leaves a `TODO(spec)` and phase 1 wires it.

| Consumer | Uses |
|---|---|
| SARIF (Spec 037 §5.1) | `fullDescription.text` = `Summary`; `help.text` = `Summary` + the suppression sentence; `help.markdown` = "Why it matters" + "How to fix" + the suppression sentence; `helpUri` = `HelpUri`. `shortDescription` stays `title`. |
| PR comment (Spec 035 §5.3) | The rule group line links the ID: `**[XP001](<HelpUri>) <title>**`. The URL comes from the catalog, never the result; a rule not in the catalog gets no link. |
| Code Quality (Spec 036 §6.1) | The description ends with ``See <HelpUri>.``, appended after `CodeQualityText.Plain`, so the URL gets no word joiners and stays a working link. |
| Text output (Spec 034) | Nothing: no links in a log. |
| JSON (Spec 007) | Nothing: an agent maps the rule ID to the URL itself; the contract doesn't change. |

## 10. Tests

**`Xping.Core.Tests/Rules`**

- `EverySummaryIsPlainAndShort` (≤ 200 characters, ends with `.`, no `` ` ``, `*`, `[`, `<`, `#` or line break)
- `EveryRuleHasAGuideWithTheFixedSections` / `EveryGuideIsARule` (embedded resource names equal the catalog IDs) / `AGuideWithAMissingSectionThrows` / `AHeadingInsideAFenceIsNotASection`
- `GuideLinksAreAbsolute` (every Markdown link in a guide starts with `https://docs.xping.io/`)
- `EachExampleHasCodeAndAMessage` (each `###` under Examples has at least one fenced block with a language and one quote line)
- `TheHelpUriIsTheLowercaseIdPage`
- `OnlyXP005AndXP010AreNotInlineSuppressible` / `OnlyXP010SuggestsAPath`

**`Xping.Cli.Tests/ReferenceDocs`**

- **Breakdown acceptance:** `TheReferenceDocsAreCurrent` / `NoGeneratedPageIsLeftOver`
- `RegenerateReferenceDocs` (explicit)
- `PlainTextIsEscaped` (a description with `fp:<value>`, `**`, `\`, `|` renders literally; a heading with `<rule ID>` is a code span)
- `RenderingIsTheSameUnderAnyCulture` (`de-DE`, `tr-TR`: same bytes as invariant)
- `EveryRelativeLinkResolves` (every relative link in a generated page names a file under `docs/reference/` after regeneration; links to other places are absolute `https://docs.xping.io/` URLs)
- Rules: `EachRuleHasAPage` / `TheIndexGroupsByCategoryInEnumOrder` / `ALockedRulesPageSaysConfigCantChangeIt` / `AnInlineUnreachableRuleShowsOnlyTheConfigForm` / `TheXP010PageSuggestsAPath` / `TheSuppressionExampleLoads` (per rule: the inline line through `InlineSuppressions.Parse`; the YAML, with `schemaVersion: "1.0"` put first, through `ConfigLoader.Parse` with no diagnostics) / `TheConfigureExampleLoads` (per unlocked rule, the same way)
- Config: `EverySchemaKeyHasASection` (every property path, through `$ref`, `items` and maps; not `oneOf`/`anyOf` branches) / `ConstraintBranchesRenderAsOneLine` (`suppressions[]`, `policy.agents`) / `AnUnknownSchemaKeywordThrows` (a schema with `if`) / `TheExampleIsTheFullSample`
- Commands: `EveryCommandAndOptionIsListed` / `HiddenOptionsAreLeftOut` / `GlobalOptionsAreListedOnce` / `AllowedValuesComeFromTheOption` (`check --format`)
- Guide facts: `TheXP003GuideListsEveryFlakinessKeyword` / `TheXP005GuideNamesEveryVerdictReasonAndTheFloor`. Each waits for its rule's code: `TODO(spec)` until Specs 030 and 032 are in `main`.

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/RuleDescriptor.cs`, `RuleCatalog.cs`, `SuppressionTargetKind.cs` | `Summary`, `InlineSuppressible`, `SuggestedSuppressionKey` (§3.1, §3.2); `DocsBaseUrl`, `HelpUri` (§3.3). |
| `Xping.Core/Rules/Guides/XP001.md` … `XP010.md`, `RuleGuides.cs`, `RuleGuideSection.cs` | §3.4; `<EmbeddedResource>` in `Xping.Core.csproj`. |
| `Xping.Core/Policy` (Spec 019, when built) | `InlineUnreachableRuleIds` derived from the catalog (§3.1). |
| `Xping.Cli/Commands/CommonOptions.cs`, `XpingApp.cs` | `CommonOptions.Verbose()` (§6). |
| `tests/Xping.Cli.Tests/ReferenceDocs/` | `ReferenceDocs.Render() → IReadOnlyList<GeneratedPage(string Path, string Content)>`, `RulePages`, `ConfigPage`, `CommandPage`, `MarkdownTable`; the tests of §10. Reads the schema and the sample through `RepositoryPaths`. |
| `docs/reference/rules/*.md`, `config.md`, `commands.md` | Generated, checked in. |
| `.gitattributes`, `AGENTS.md` | §7.2. |

Module rule: the generator is test code in `Xping.Cli.Tests`, which already sees `XpingApp` (`InternalsVisibleTo`). No new project, no reference from a shipped project; `Xping.Cli` gains only the `Verbose()` factory.

### Out of scope

- Generated pages for the data schemas (§2), exit codes and diagnostics (§2).
- Versioned docs per release. The site shows the release in `xping-version.txt` (§12).
- Running the examples through the rules. They are reviewed in the PR (§12).
- Localized pages.

## 12. Decisions

| Question | Decision |
|---|---|
| What is generated | Rule pages and index, `config.md`, `commands.md`. Exit codes and diagnostics stay hand-written with their sync tests; their prose has no other reader (§2). |
| Where rule prose lives | Summary on the descriptor; long form in a Markdown guide per rule, embedded in `Xping.Core`. Markdown reviews better than C# strings, and SARIF ships the help offline (§3.4). |
| Where the generator lives | `tests/Xping.Cli.Tests`. It needs the command tree (internal) and must not ship. A `tools/` project would need its own `InternalsVisibleTo` and CI wiring for the same result. |
| How CI checks | A byte-for-byte test in `dotnet test`, and an explicit test to regenerate, as the fixture specs do (Specs 013–016). No `--verify` option in the CLI. |
| Command reference source | The command tree, not `--help` text: help wraps to the terminal width and localizes; the tree is the same metadata, stable. |
| URL | `docs.xping.io/reference/rules/xpNNN.html`, by ID; the site mirrors `docs/reference/` so relative links work in both places (§3.3, §8). |
| Inline-suppressibility and config key | Descriptor fields; `PolicyEngine`'s list derives from the first, the pages and SARIF help read both (§3.1). |
| Links in output | SARIF, PR comment and Code Quality link; text and JSON don't (§9). |

## 13. Risks

- **Old binaries link the latest page.** The site describes the release in `xping-version.txt`, so an older CLI's link may show newer wording. IDs are never reused (Q19), so the page is always about the same rule. A rule that is dropped keeps no page; its old links 404. Accepted while nothing is released.
- **Regeneration churn.** Every spec that touches a command, option, rule or config key now regenerates pages. The failing test names the command, and the diff shows exactly what readers will see.
- **Examples drift from the rule.** Guides are prose. The rule specs' own fixtures pin behaviour; a reviewer checks the guide in the same PR as a rule change. Running examples through the rules would need every analyzer in a docs test; revisit if they drift.
- **Unimplemented commands are listed.** Stubs (`NotImplemented`) appear with their options. Until the first release the site imports `main` (`xping-version.txt`), so docs.xping.io shows them too. Accepted: nothing is released, and each command's spec builds it before `v2.0.0-alpha.1`. After that the site imports release tags only.

## 14. Changes to other specs

- **Spec 004 §3.2:** "Docs fields are added by Spec 046" now names `Summary`, `InlineSuppressible`, `SuggestedSuppressionKey` and the guides.
- **Spec 019 §3, §6.1, §6.5, phases:** `InlineUnreachableRuleIds` is derived from `RuleDescriptor.InlineSuppressible`; XPD032 has one reason clause for every such rule and names the key from `SuggestedSuppressionKey`. Phase 2 needs this spec's phase 1.
- **Spec 034:** the Out item "rule page links" is decided: text output has none. The "agents parsing text" risk points at `commands.md`'s preamble.
- **Spec 035 §2, §5.3, §11:** rule group lines link `HelpUri` (§9); the Links row and §11 allow that one catalog-built link; removed from Out of scope.
- **Spec 036 §6.1:** the Code Quality description ends with ``See <HelpUri>.``; the `TODO(spec)` names phase 1 of this spec. Its pointers to "the docs (Spec 046)" for CI layout go to Spec 043's `docs/reference/ci.md`; so does Spec 038's.
- **Spec 037 §5.1, §10, §18:** `fullDescription`, `help` and `helpUri` from §9, in the table and the example; the suppression key from `SuggestedSuppressionKey`, not by ID; `sarif.md` stays hand-written. It now waits for this spec's phase 1.
- **Spec 043 §10.4 scope of `ci.md`:** gains the CI notes Specs 036 and 038 sent to Spec 046: `--output` when `failOnStderr` is on, one `check` per GitLab job, and the fan-in `--no-comment` layout.
- **Specs 028–033:** "rule pages are Spec 046's" now points at the guide files they feed; a PR that changes a rule's behaviour updates its guide.
- **Work breakdown, Spec 046:** link, scope and decisions folded in; Specs 085 and 086 write their guides.

## 15. Conflicts found while writing this spec

- **The docs import copies `docs/reference/*.md` only**, flat, and the site has a top-level `rules/` placeholder. Rule pages in a subfolder need the import changed. The site mirrors `reference/rules/` instead, so relative links work in both repos (§8).
- **Breakdown dependencies said "CLI commands".** The command tree exists now (stubs included) and the page follows it as commands are built, so it blocks nothing. Dependencies are 004 and 005.
- **Spec 036 sent CI-layout docs to Spec 046.** They are prose for Spec 043's hand-written `ci.md`; Spec 036 updated.
- **Specs 019 and 037 kept the inline-unreachable list in `PolicyEngine`**, and both named `test` for XP005 and `path` for XP010 by ID. The docs need the same facts; they move to the descriptor (§3.1).

## 16. Implementation phases

Feature branch `feat/spec-046-reference-docs` off `main`. Phase branches `phase/spec-046-reference-docs/<suffix>`. Can start now: Specs 004 and 005 are in `main`.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Rule metadata | `1-metadata` | §3: descriptor fields, summaries, `HelpUri`, the ten guides, `RuleGuides`; wires any of §9's consumers already in `main`. Lands before Spec 019 phase 2 and Spec 037. | `Xping.Core.Tests/Rules` (§10). | — |
| 2. Generator | `2-generator` | §4–§7: the three renderers, the generated pages, `.gitattributes`, AGENTS.md line. Then the `xping-dev/docs` PR (§8). | `Xping.Cli.Tests/ReferenceDocs` (§10). | 1 |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, and `docs/reference/` holds the generated pages with the sync test green.
