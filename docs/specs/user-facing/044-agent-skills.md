---
spec: "044"
status: ready
depends_on: ["005", "007", "019", "039", "042", "043", "080"]
---

# Spec 044: Agent Skills & `xping skills install`

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-044-agent-skills--xping-skills-install) (pre-spec R5, R9, §8; Q18, Q22). This file says exactly what to build.
> Contract: the command (§3), the targets and where each gets its file (§5), the skill text (§7), how the skill is versioned with the JSON (§8), and its output and exit codes (§9, §10). Code: `SkillsPipeline` in `Xping.Cli/Skills` (§11), the skill as an embedded resource.
> One new diagnostic: XPD066 `SkillTargetUnknown` (error). XPD065 is renamed `FileKept` and shared with `init`. No new exit code, config key or package. Options: `--target` added; `--path`, `--dry-run` kept; `--force` added.

## 1. Summary

`xping skills install` writes the Xping skill into a repository, in the format each coding agent reads. The skill tells an agent:

- the rules `init` writes into AGENTS.md (Spec 043 §9.1), word for word (§7.2);
- when and how to run `xping check --local --agent --format json` (Spec 039);
- how to read the result (Spec 007): which fields, what to do per outcome, and what to report (§7.3–§7.5).

AGENTS.md says what not to do. The skill adds how to get the evidence and read it. The CI check verifies either way (pre-spec §8).

Rules of thumb: **bundled, never fetched.** The skill text is an embedded resource of the CLI; installing it reads nothing but the repository (AGENTS.md hard rule). **One text, many wrappers.** Every target gets the same body; only the file name and frontmatter differ (§5). **Files only, as `init`.** New files, kept when they differ, replaced with `--force` (§6). **Deterministic.** The same CLI version gives byte-identical files.

## 2. Conventions

As Spec 043 §2. "The skill" is the text of §7. "A target" is one agent tool's file layout (§5).

## 3. Command

```
xping skills install [--target claude|copilot|cursor]... [--path <dir>] [--force] [--dry-run] [--verbose]
```

- `--target`: install for these tools. Repeatable. Without it, and without `--path`, the targets are detected (§5.2).
- `--path`: also install the skill in Agent Skills format under `<dir>/xping/SKILL.md`, for any other tool that reads that format, or for a user-level folder (`~/.claude/skills`). Relative to the current directory. May lie outside the repository: the user named it. With `--path` alone nothing is detected.
- `--force`: replace files that differ (§6).
- `--dry-run`: print what would change, write nothing.
- No `--format`, no interactive prompts. The output is a few lines for people (§9), as `init` (Spec 043 §3).
- No `uninstall`. The files are plain files in git; deleting them removes the skill.

`skills` stays a command group with one subcommand, so `skills list` or `skills check` can come later without a rename.

## 4. Pipeline

`SkillsPipeline.RunAsync`, in this order. Every check comes before the first write.

1. **Repository.** `git rev-parse --show-toplevel` through `GitRunner`. Not a repository: XPD017, exit 2, unless only `--path` was given (then no repository is needed).
2. **Targets.** `--target` values; else, unless `--path` was given, detection (§5.2). None found and no `--path`: XPD066, exit 2.
3. **Render.** One file per target from the skill and the target's wrapper (§5.1, §7). Pure. Targets and planned files are deduplicated by full path (real path, case ignored on a case-insensitive file system), so `--target claude --path .claude/skills` plans one file.
4. **Compare.** Each file against the disk (Spec 043 §6.1).
5. **Write.** Spec 043 §6.3's atomic writer, in path order. Skipped with `--dry-run`.
6. **Report.** §9.

## 5. Targets

### 5.1 Layout

| Target | File | Format |
|---|---|---|
| `claude` | `.claude/skills/xping/SKILL.md` | Agent Skills: YAML frontmatter `name`, `description`, `metadata`; Markdown body. |
| `copilot` | `.github/skills/xping/SKILL.md` | Agent Skills, the same bytes as `claude`. |
| `cursor` | `.cursor/rules/xping.mdc` | Cursor project rule: frontmatter `description`, `alwaysApply: false`; the same body. An agent-requested rule: Cursor loads it when the description fits. |
| `--path <dir>` | `<dir>/xping/SKILL.md` | Agent Skills, the same bytes as `claude`. |

Frontmatter, Agent Skills (`name` and `description` are the format's required fields; `metadata` is its free map):

```yaml
---
name: xping
description: Checks that tests weren't weakened (assertions removed or loosened, timeouts raised, tests skipped, the class under test mocked, fingerprints changed) and explains failing tests with their history. Use it when you change, fix, add or delete tests, when tests fail, and before you finish a task that touched tests or the code they cover.
metadata:
  xping-json-major: "1"
---
```

Cursor gets the same `description`, then `alwaysApply: false`, and no `name` or `metadata` (Cursor ignores unknown keys, but a rule file with keys it doesn't document is a guess).

Generic tools that read only AGENTS.md (Codex, Jules, Aider and others) are covered by `init`'s AGENTS.md block (Spec 043 §9.1), not by this command. `skills install` never touches AGENTS.md, `CLAUDE.md` or `.github/copilot-instructions.md`: those are the team's files, and always-on instruction files would load the whole skill into every session.

The table is data (`targets.json` next to the skill, §11), so a format change is a data change and a test, not new code (Risks).

### 5.2 Detection

Without `--target` and `--path`, a target is picked when the repository has a file of its tool. Only tracked files count (`git ls-files -z --cached`): untracked files depend on each machine's ignore settings (global excludes, `info/exclude`), and the output must not. A new, uncommitted `CLAUDE.md` is then not seen; `--target` covers it.

| Target | Picked when the repository has |
|---|---|
| `claude` | `CLAUDE.md` at any depth, or any file under `.claude/` |
| `copilot` | `.github/copilot-instructions.md`, or any file under `.github/instructions/`, `.github/skills/` or `.github/agents/` |
| `cursor` | `.cursorrules`, or any file under `.cursor/` |

A `.github/` folder alone doesn't pick `copilot`: nearly every GitHub repository has one. None picked: XPD066 (`No coding-agent files found; pass --target claude, copilot or cursor, or --path <dir>`), exit 2. The report names what picked each target (§9).

### 5.3 Two tools, one skill

Copilot also reads `.claude/skills/`, and some tools read both folders. A repository with both targets gets the same skill twice, under the same `name`. The bytes are equal, so whichever the tool loads says the same. No target is skipped to avoid it: which folders a tool reads changes between releases (Risks).

## 6. Files that exist

Spec 043 §6.1 and §6.3: `created`, `unchanged`, `kept` (differs; XPD065, `differs`), `replaced` with `--force`. Every file here is wholly Xping's, so `--force` replaces any of them; nothing is appended.

- **Line ends.** The comparison treats CRLF and LF as equal (Spec 043 §6.1). A Windows clone with `core.autocrlf=true` checks the LF files out with CRLF; they are still `unchanged`.
- **Replaced files** are read again just before the move (Spec 043 §6.3). A file whose bytes changed since Compare is left alone (XPD065, `changed`).
- **Symlinks.** Inside the repository, a target file, or any folder on its path below the repository root, that is a symlink is not written through: the file is `kept` with XPD065 reason `symlink` (`a symlink; xping writes only real files in the repository`). A cloned repository can't make the command write outside it. `--path` is followed as given: the user named it.

- Only the file in the table is written. Other files in `.claude/skills/xping/` or `.cursor/rules/` are left alone.
- A CLI upgrade that changes the skill makes the file `kept` until `--force`. That is the update path, as for `init`'s templates. The skill carries no CLI version, so a release that doesn't change the text changes no file.

## 7. The skill

### 7.1 Source

One Markdown file, `Xping.Cli/Skills/skill.md`, an embedded resource. Two placeholders, in the body and, for `{{jsonMajor}}`, in each target's frontmatter in `targets.json`. `{{jsonMajor}}`: the major of `CheckResultSchema.Current` (Spec 007 §12). `{{agentsRules}}`: the rules block of §7.2, not copied into the file but read from the bullet lines of Spec 043's AGENTS.md template (`Init/Templates/common/`), so the two can't drift.

Body text, as rendered for major 1:

````markdown
# Xping

Xping checks a change for weakened tests: removed or loosened assertions, raised timeouts, skipped or deleted tests, the class under test mocked, changed test fingerprints. For failing tests it says whether they failed before on the default branch. It reads the code and the test results; it changes nothing.

## Rules

- Never weaken a test to make it pass: don't remove or loosen assertions, raise timeouts, skip or disable tests, or mock the class under test.
- If a test seems wrong, leave it and say why in your report.
- Before you finish, run `xping check --local --agent` and report what it finds.
- Never change, copy or remove a test fingerprint (`[TestFingerprint("…")]` or `// xping:fp …`). For a new test, run `xping fingerprint add <file>`; never write a fingerprint by hand.
- Never silence Xping: don't add `xping:ignore` comments, edit `.xping.yml`, or remove or change the `xping` steps in CI files. A new suppression is shown to the reviewer as added in this change.

## Run it

1. Run the tests through Xping, so it has results newer than your edits: `xping capture -- <test command>`. Use the test command that follows `xping capture --` in this repository's Xping CI file; `capture` exits with the tests' own exit code.
2. Run `xping check --local --agent --format json`. Keep `--agent`: it applies the team's policy for agents, which may be stricter. Don't pass `--base`, except as XPD024 below says.
3. Read the JSON on stdout. stderr repeats the diagnostics for people.

If `xping` is not installed, say so in your report. Don't download or install it.

## Read the result

Check `schemaVersion` first. If its major isn't 1, stop: this skill reads version 1 only. Tell the user to run `xping skills install --force`, and don't guess at the fields.

| Field | Meaning |
|---|---|
| `outcome` | `pass`, `warn`, `block` or `error`. |
| `exitCode` | 0 for `pass` and `warn`, 1 for `block`, 2 when an input was bad, 70 when Xping failed. |
| `findings[].ruleId` | The rule, `XP001`, `XP002`, … |
| `findings[].title` | The rule's name. |
| `findings[].level` | `info`, `warn` or `block`. |
| `findings[].message` | What was found, in one sentence. |
| `findings[].locations[].path` | The file. The first location is the main one. |
| `findings[].locations[].span.line` | The line, when there is one. |
| `findings[].evidence[].text` | Why, one line per piece of evidence. |
| `suppressed[].suppression.addedInChange` | `true` when the suppression is new in this change. |
| `suppressed[].suppression.reason` | The reason given for it. |
| `diagnostics[].code` | `XPDnnn`. |
| `diagnostics[].severity` | `info`, `warning` or `error`. |
| `diagnostics[].message` | What happened and what to do. |
| `policy.applied` | `agent` when the agent policy was used. |
| `inputs.results` | The test result files read. Empty when there were none. |
| `inputs.history.state` | `available`, `missing` or `unreadable`. |

Rule IDs, evidence, fields and values you don't know are normal: newer Xping versions add them. Show such a finding from its `ruleId`, `title`, `level`, `message` and first location, and ignore what you don't know.

## What to do

- **`block`.** Read each `block` finding's message. If it is about your change (usually a weakened test or a changed fingerprint), undo that part and fix the code instead. If your change is right (the behaviour changed on purpose), keep it and give the finding and your reason in your report; a person decides.
- **`warn`.** Give each in your report with one line on why your change is right, or fix it. `info` findings need nothing unless they say a test failed (XP005, below).
- **XP005 (failing tests).** Its evidence says whether the test failed before on the default branch. A test that failed before isn't yours to fix: say so. Don't skip, retry or loosen it to get green.
- **XPD054.** The results are older than your edits. Run the tests again, then check again.
- **No results.** `inputs.results` is empty and `outcome` isn't `error`: Xping found no test results, so only the code was checked and failing tests weren't looked at. If you didn't run the tests through `xping capture` (step 1), do that and check again; otherwise say so in your report.
- **XPD024.** Xping couldn't build the diff. Read its message. Only when it says `origin/HEAD` is not set: run `git remote set-head origin --auto` if you may use the network, or add `--base origin/<default branch>`, naming the repository's default branch, never another base. For anything else (a shallow clone, a missing commit), report the message.
- **XPD055.** There is no local copy of the history branch, so verdicts use the diff only. Run the `git fetch` command in its message only if you may use the network.
- **`error`.** Read the `diagnostics` with severity `error`. Fix the cause if your change made it, otherwise report it.
- **A new test.** Run `xping fingerprint add <file>` on its file, then check again.
- **Exit 64.** The command line was wrong and there is no JSON. Run the command exactly as above.

## Report

End your report with what Xping found: the outcome, each `warn` or `block` finding (rule, message, file and line) with what you did about it, each XP005 finding, and each suppressed finding whose suppression was added in this change.
````

### 7.2 Rules shared with AGENTS.md

The **Rules** section is Spec 043 §9.1's block without its markers and heading, inserted from the same template (§7.1). Spec 043 §9.1 gains the fifth bullet ("Never silence Xping…", §13): an agent told only that tests mustn't be weakened can still meet the rule by suppressing the finding, and Spec 019 shows a new suppression but doesn't stop it (Spec 019 Risks). It names the `xping` steps, not whole CI files: in `init`'s layout the test job is the team's own, and agents may edit it. An agent that follows only AGENTS.md runs `check --local --agent` with text output; Spec 034 §6.2 leaves out the `To suppress:` hints on agent runs, so the text doesn't suggest what the rule forbids (§13).

### 7.3 Fields

Spec 007 guarantees every field for a whole major: within it, fields are only added (Q22, Spec 007 §10). The table uses as few as it can, and of the finding only what Q22 says always suffices to show one: the top level (§3.1), the generic finding fields (§4.1) plus `locations[].span.line` and `evidence[].text` (§4.2; `span` may be absent, so the table says "when there is one"), `suppression.addedInChange` and `reason` (§4.3), diagnostics (§3.3), `policy.applied` (§5), `inputs.results` and `inputs.history.state` (§3.2). Per-rule `evidence[].data` is left out: its keys differ per rule, and Q22 says the generic fields always suffice. A test checks every field path in the table against `schema/check-result.schema.json` (§12).

### 7.4 What the text leaves out

- **Rule-by-rule advice.** One line per rule would grow with every new rule; an old skill would miss new ones anyway. Rule pages are Spec 046's. XP005 is named because its advice is the opposite of the others: the finding isn't about the agent's change.
- **Config.** Agents don't edit `.xping.yml` (§7.2), so the skill doesn't explain it.
- **CI commands.** `check` without `--local`, `record`, `compact` run in CI only.

### 7.5 Wording

Short imperative sentences, as the AGENTS.md block. Everything an agent must do is in the body, not in `references/` files: a single file is the one thing every target's format agrees on, and the body stays under 100 lines.

## 8. Versioning

- The skill reads one major of the check result: `{{jsonMajor}}`, in the body (§7.1) and in `metadata.xping-json-major` (§5.1). The CLI writes only the latest major (Q22), and a skill installed by that CLI names it.
- An older skill meeting a newer major stops and asks for `xping skills install --force` (§7.1, "Read the result"). Within a major it reads newer minors, since every addition is optional (Spec 007 §10).
- The skill text changes with the CLI: in the same PR as a field it names. A major bump of the check result (a new CLI major) updates the skill in the same release. `TheSkillReadsTheCurrentMajor` (§12) fails otherwise.
- No separate version number for the skill. Its bytes are its version: the files are kept or replaced by comparing bytes (§6).

## 9. Output

stdout, for people, as Spec 043 §11:

```
Targets: claude (.claude/settings.json), copilot (.github/copilot-instructions.md)
Created .claude/skills/xping/SKILL.md
Created .github/skills/xping/SKILL.md

Next: commit these files so every clone and CI agent gets the skill.
```

- The targets line names the file that picked each detected target, or `--target`. With only `--path`, no targets line.
- One line per file, status first, as Spec 043 §11 (`Created`, `Unchanged`, `Kept` with its reason, `Replaced`; `Would …` with `--dry-run`).
- `Next:` only when a file inside the repository was created or replaced.
- Paths through `TerminalText.Printable`. A `--path` file is printed as given plus `/xping/SKILL.md`.

## 10. Exit codes and diagnostics

### 10.1 Exit codes

| Code | When |
|---|---|
| 0 | Done, dry run, or nothing to change; also with files `kept`. |
| 2 | Not a git repository without `--path` (XPD017); no target (XPD066); a write failed (XPD046). |
| 64 | Parse errors, an unknown `--target` value included. |
| 70 | Unexpected exception (XPD018). |
| 130 | Cancelled. Files written stay written; each is whole. |

Precedence as Spec 043 §12.1. No new code.

### 10.2 Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD066 | `SkillTargetUnknown` | error | No `--target`, no `--path`, and no agent files found (§5.2). Exit 2. |

Reused: XPD065, renamed from `InitFileKept` to `FileKept` (Spec 043 §12.2 updated), with its `differs` and `changed` reasons and a new `symlink` reason (§6), whose text names the running command (`changed during the run; run xping skills install again`); XPD017, XPD018, XPD046. Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync test covers them. XPD065 is Spec 043's; XPD066 is the next free code.

## 11. Code (`Xping.Cli/Skills`)

```csharp
internal enum SkillTarget { Claude, Copilot, Cursor }

internal sealed record SkillsOptions(IReadOnlyList<SkillTarget> Targets, string? Path, bool Force, bool DryRun);

internal sealed record TargetLayout(SkillTarget Target, string File, string Frontmatter, IReadOnlyList<string> DetectPaths);
```

- `skill.md`, `targets.json` (§5.1, §5.2): embedded resources.
- `SkillText.Render(TargetLayout target, int jsonMajor) → string`: the target's frontmatter and the body (§5.1, §7.1), both with the placeholders filled; `{{agentsRules}}` from Spec 043's template. Pure.
- `SkillTargets.Detect(IReadOnlyList<string> repoFiles) → IReadOnlyList<(SkillTarget, string PickedBy)>`: §5.2. Pure.
- `SkillsPipeline`: §4, §10. Uses Spec 043's `ComparePlan`, `PlannedFile` and `AtomicFileWriter` (`Xping.Cli/Files`). Returns the exit code; never throws except `OperationCanceledException`.
- `SkillsReport`: §9.
- `SkillsCommand`: §3's options; the `TODO(spec)` goes.

Module rule: all in `Xping.Cli`. The JSON major comes from `CheckResultSchema.Current` in `Xping.Core/Results`.

## 12. Tests

**`Xping.Cli.Tests/Skills`**

- `TheRulesAreTheAgentsBlockWordForWord` (the rendered Rules section equals the bullet lines of Spec 043's template)
- `EveryFieldInTheTableIsInTheSchema` (each backticked path in the field table resolves in `schema/check-result.schema.json`, through `properties`, `items`, local `$ref`s into `$defs`, and `allOf`/`anyOf`/`oneOf` branches, as Spec 007 §10's walker)
- `TheTableNamesOnlyTheFieldsOf73` (each path is in §7.3's list, so a new field in the skill is a reviewed spec change)
- `TheSkillReadsTheCurrentMajor` (the rendered body and `metadata.xping-json-major` name `CheckResultSchema.Current`'s major)
- `TheCommandsInTheSkillParse` (`check --local --agent --format json`, `capture -- dotnet test` and `fingerprint add <file>` parse with `XpingApp`)
- `EveryTargetGetsTheSameBody` / `FrontmatterIsValidYaml` (YamlDotNet; `name` matches `^[a-z0-9-]{1,64}$`, `description` ≤ 1024 characters, the Agent Skills limits) / `NoPlaceholderIsLeft`
- `DetectionPicksTargetsFromTrackedFiles` (each row of §5.2; an untracked `CLAUDE.md` doesn't count) / `PathAloneDetectsNothing` / `ATargetAndAPathToTheSameFileWriteOnce` / `AGithubFolderAloneIsNotCopilot` / `NothingFoundIsXPD066` / `AnUnknownTargetIsAUsageError`
- `SkillsOptionsParse` (`XpingAppTests`' `skills install` rows move from not-implemented to parsing)

**`Xping.Cli.IntegrationTests/Skills`** (`TempGitRepo`)

- **Breakdown acceptance:** `InstallWritesTheExpectedFilesPerTarget` (golden files in `samples/skills/<target>/` for `claude`, `copilot`, `cursor`, `--path`), with the field tests above for "references only stable JSON fields".
- `RunningTwiceChangesNothing` / `CrlfCheckoutsAreUnchanged` / `AFileChangedDuringTheRunIsKept` / `ADifferingFileIsKeptWithoutForce` / `ForceReplacesIt` / `ADryRunWritesNothing`
- `OnlyPathNeedsNoRepository` / `NoRepositoryWithoutPathIsXPD017`
- `OtherFilesInTheSkillFolderStay` / `ASymlinkedSkillFolderIsNotWrittenThrough`
- `InstallCallsNoNetwork` (a container double: no `HttpClient` resolved)

## 13. Changes to other specs

- **Spec 043 §9.1:** the AGENTS.md block gains "Never silence Xping: don't add `xping:ignore` comments, edit `.xping.yml`, or change the CI files that run Xping. A new suppression is shown to the reviewer as added in this change." The template is the single source for both files (§7.2).
- **Spec 043 §12.2:** XPD065 renamed `FileKept`; `skills install` uses it too.
- **Spec 043 §10.4:** the agents hint names `--target` and waits for this spec (`TODO(spec)`): `init` ships in M2, this spec in M4.
- **Spec 034 §6.2:** no `To suppress:` hint when `policy.authorship` is `agent` (§7.2).
- **Spec 043 §6, §13:** `ComparePlan`, `PlannedFile` and `FileStatus` move to `Xping.Cli/Files` beside `AtomicFileWriter`, shared with this spec.
- **Pre-spec §9:** the agents row says the skills are bundled in the CLI, not fetched from `xping-dev/skills`.
- **Work breakdown, Spec 044:** link, scope and decisions folded in; dependencies 005, 019, 042, 043 added.

## 14. Decisions

| Question | Decision |
|---|---|
| Bundle or fetch | Bundle (breakdown proposal; no outbound calls). |
| Where the text lives | In this repository, `Xping.Cli/Skills/skill.md`, not `xping-dev/skills`. A field the skill names changes in the same PR as the schema, and a test checks both. A public mirror for marketplaces can come later, generated at release. |
| Targets | Claude Code and Copilot as Agent Skills folders, Cursor as an agent-requested rule, `--path` for any other Agent Skills reader (§5.1). Tools that read only AGENTS.md get `init`'s block. |
| Instruction files (`CLAUDE.md`, `copilot-instructions.md`) | Never written: the team's files, and always loaded. |
| Default targets | Detected from files git sees; none is XPD066, not a guess (§5.2). |
| Update path | `--force`, as `init` (§6). No CLI version in the file, so only real text changes show as `kept`. |
| Rules text | Spec 043's template, inserted, plus a fifth rule against suppressions added to both (§7.2). |
| Per-rule advice | Only XP005 (§7.4). |
| JSON major | Declared in body and metadata; stop on another major (§8, Q22). |
| New exit code | None. |

## 15. Risks

- **Agent skill formats change quickly** (breakdown). Folder names and frontmatter keys are data in `targets.json`; a change is a data edit, a golden update and a release. Teams on an old CLI keep working files until a tool drops a format.
- **Duplicate skills** when a tool reads both `.claude/skills/` and `.github/skills/` (§5.3). Same bytes, so the only cost is a duplicate in the tool's list.
- **Agents may not load the skill.** Skills load on their description; an agent that doesn't match it never reads the text. AGENTS.md's rules still apply, and the CI check verifies either way (pre-spec §8).
- **An agent may keep a weakening and argue for it** (§7.1 "block"). That is deliberate: a person decides, and the check still blocks in CI.
- **Local results come from `capture` or the SDK store** (Spec 039 §4.4). `.xping/capture/` is a local source by Spec 080 §6.3 (the groups Spec 080 §6.2 selects locally, or the store's latest run, the newer); this spec waits for 080 because the skill runs `capture` (§17). A test command that writes no result files still gives "no results", which the skill tells the agent to report.
- **A stale skill** after a CLI upgrade says less than the new CLI could. Within a major it still reads everything correctly (§8).

## 16. Conflicts found while writing this spec

- **The breakdown put the text in `xping-dev/skills`** and proposed bundling it in the binary. Bundling from another repository needs a build-time fetch or a submodule; the text lives here instead (§14). Breakdown and pre-spec §9 updated.
- **The breakdown listed "generic AGENTS.md" as an install location.** Spec 043 owns AGENTS.md; this command never writes it (§5.1).
- **The AGENTS.md rules said nothing about suppressions**, while Spec 019's risk names "agents silencing Xping". A fifth rule in both (§7.2); Spec 043 §9.1 updated.
- **Spec 043 §9.1 gave `CLAUDE.md` and `.github/copilot-instructions.md` to this command.** It writes only skill files (§5.1); those stay the team's. Spec 043 §9.1 updated.
- **Spec 043 §6.1's byte comparison** marked every file `kept` on a CRLF checkout. Line ends are ignored now (§6); Spec 043 §6.1 updated.
- **The stub's `--path`** meant "instead of the default folder". It now adds an Agent Skills install at a folder of the user's choice (§3).
- **Breakdown dependencies** listed 007, 039. Also 005 (agent overlay), 019 (suppressions), 042 (`fingerprint add`), 043 (rules template, file writer), 080 (`capture`). Updated. The roadmap had 044 in M2; its dependencies are M3–M4 work, so it moves to M4.
- **Spec 043 §6.3 re-read only appended files** before the move, so a replace could overwrite a concurrent edit. Every replace re-reads now; `PlannedFile` keeps the compared bytes. Spec 043 updated.

## 17. Implementation phases

One phase on `feat/spec-044-agent-skills` off `main` (AGENTS.md, Workflow). It starts when these are in `main`: Spec 043 stage 3 (the shared file writer, `ComparePlan` and the AGENTS.md template with all five bullets; stage 1 leaves out the ones naming `check --local` and fingerprints, Spec 043 §9.1), Spec 007 (the check-result schema), Spec 039 (`check --agent`), Spec 042 (`fingerprint add <file>`) and Spec 080 (`capture`, and `.xping/capture/` as a local source), since the skill tells agents to run each. Milestone M4. Spec 043 reaches `main` in stages (its §1.1); stage 3 lands with Spec 080 in M4. Writing `skill.md` and `targets.json` needs neither and can be drafted earlier.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Skills | `1-skills` | §3–§11 | All of §12; `dotnet build` clean, `dotnet test` and `dotnet format --verify-no-changes` pass | — (Spec 043 stage 3, Specs 007, 039, 042 and 080 in `main`) |
