---
spec: "086"
status: done
depends_on: ["004", "005", "011", "018", "019", "046"]
---

# Spec 086: Rule XP010 — Pipeline Weakened

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-086-rule-xp010--pipeline-weakened) (pre-spec §3; Q9, Q19, Q25, Q27). This file says exactly what to build.
> Contract: the rule class `PipelineWeakenedRule` in `Xping.Core/Rules/PipelineWeakened`, its pattern tables (§5–§8), evidence kinds and messages (§9). Projects: `Xping.Core`, plus one line in `Xping.Cli`. Internal: no public schema. Evidence kinds reach Spec 007's check result, where readers ignore kinds they don't know.
> No new diagnostic, exit code, config key or package (YamlDotNet is already in `Xping.Core`; XML and JSON are in the BCL). Two small API additions owned elsewhere: `PolicyEngine.Decide` (Spec 019 §3) and `FileClassifier.BuiltInRole` (Spec 011 §10).

## 1. Summary

XP010 catches weakening outside test code: an edit to a pipeline, test config or build file that makes failing tests stop failing the build (Q27). No test file changes, so XP001–XP004 see nothing.

It compares the base and head versions of each changed `Pipeline`, `TestConfig` and `Build` file (Spec 011 §6.2) against fixed pattern tables, one per file kind:

- **pipeline YAML** (GitHub, GitLab, Azure DevOps): a test step that now may fail (`continue-on-error`, `allow_failure`, `continueOnError`), masks its exit code (`|| true`), is disabled, removed, filtered, told to skip or ignore failures, or a workflow that no longer runs on pull requests (§5);
- **test config** (`*.runsettings`, `xunit.runner.json`, `testconfig.json`): a filter added, a timeout loosened, a "fail on …" setting turned off (§6);
- **build files** (MSBuild projects and props, solutions): `IsTestProject` set to `false`, a coverlet threshold lowered, a test project removed from a solution (§7);
- **`.xping.yml`**: a lower policy, a new `path` suppression, a narrower `analysis` glob. None of these applies to the PR that makes it (Spec 005 §10); XP010 makes them visible before they merge (§8).

Rules of thumb: **compare structure, not lines** (reformatting fires nothing); **only what held on base and no longer holds on head fires** (a new step that never gated weakens nothing); **unknown runners and unreadable sides stay silent**, except a pipeline that stops parsing (§4.3).

Xping can't guard the step that runs it: a PR pipeline runs the PR's own workflow, so a deleted `xping check` step just doesn't run. That defence is the required status check `init` sets up (Spec 043 §10). XP010 covers every other test step, and Xping's own step whenever Xping still runs.

## 2. Conventions

As Spec 004 §2. Also:

| Term | Meaning |
|---|---|
| Side | The base or head version of one `ChangedFile`. A side is **absent** when the file doesn't exist there, or when that side's own path doesn't have the file's role (§4.1). |
| Gate step | A pipeline step (GitLab: a job) that runs a test command or `xping check` (§5.3). |
| Signal | One weakening found on one pair of sides; one evidence item (§9). |
| Anchor | The line a signal points at: on head where the weakening was written, on base where something was removed (§9.1). |
| Literal false | A YAML scalar whose text, ordinal, is one of `false False FALSE no No NO off Off OFF` (YAML 1.1 and 1.2; GitLab reads 1.1). Quoting doesn't matter. |
| Collapsed | Whitespace runs replaced by one space, trimmed. |

## 3. Descriptor and inputs

The catalog row stays as Spec 004 §3.3 has it: `XP010`, slug `pipeline-weakened`, title "Test pipeline weakened", category `pipeline`, default `warn`, not locked, input `changedFiles` (required). Already in `RuleCatalog`. Spec 046 §3.1: `InlineSuppressible: false`, `SuggestedSuppressionKey: Path`.

- **`changedFiles`**: every `ChangedFile` with role `Pipeline`, `TestConfig` or `Build`, both sides' text (Spec 011 §7.1 loads it). Other roles are ignored.
- **No history, no results, no facts.** Spec 004 §8's history check passes trivially.
- **Confidence `high`**, except `testFilterChanged`, which is `medium` with ceiling `info` (§5.5): a changed filter may run more tests or fewer, and XP010 can't tell which.
- **Config stays out.** Rules never see the applied config (Spec 004 §2). XP010 reads `.xping.yml` as a changed file's text and parses it itself (§8).

## 4. Files and sides

### 4.1 File kinds

Each side's kind comes from that side's own path, matched with Spec 011 §6.2's patterns. When the two sides of a renamed file have different kinds (a GitLab file moved to an Azure path), the pair is read as a deleted file and an added file:

| Role | Kind | Paths | Patterns |
|---|---|---|---|
| Pipeline | GitHub workflow | `.github/workflows/*.yml`, `*.yaml` | §5 |
| Pipeline | GitHub composite action | `.github/actions/**/action.yml`, `action.yaml` | §5 |
| Pipeline | GitLab CI | `.gitlab-ci.yml`, `**/*.gitlab-ci.yml`, `.gitlab/**/*.yml`, `*.yaml` | §5 |
| Pipeline | Azure Pipelines | `**/azure-pipelines*.yml`, `*.yaml`, `.azure-pipelines/**`, `.azuredevops/**` (`.yml`, `.yaml`) | §5 |
| TestConfig | runsettings | `**/*.runsettings` | §6.1 |
| TestConfig | xunit | `**/xunit.runner.json` | §6.2 |
| TestConfig | Testing Platform | `**/testconfig.json` | §6.3 |
| TestConfig | Xping | root `.xping.yml` | §8 |
| TestConfig | — | `**/*.testsettings` | none in v1 (a legacy format) |
| Build | MSBuild | `**/*.csproj`, `*.fsproj`, `*.vbproj`, `*.props`, `*.targets` | §7.1 |
| Build | solution | `**/*.sln`, `*.slnx`, `*.slnf` | §7.2 |
| Build | — | `**/global.json` | none in v1 (it picks a runner, it doesn't weaken one) |

**A side whose own path lacks the role is absent.** Spec 011 §6.4 gives a renamed file the stricter role of its two paths, so a workflow renamed out of `.github/workflows/` (`ci.yml` → `ci.yml.disabled`) is still `Pipeline`. But the provider no longer runs it. XP010 checks each side's path with `FileClassifier.BuiltInRole(path)` (Spec 011 §10, new) and treats a side whose path gives another role, or none, as absent. So disabling a workflow by moving it reads as removing its test steps: the base side keeps its kind from its own path and is read in full. Spec 011 §6.4 ranks built-in pipeline roles above a glob test, so a workflow renamed into an `analysis.tests` folder still reaches XP010.

### 4.2 Added and deleted files

- **Added** (no base): compared against an empty base, except MSBuild **project** files (`*.csproj`, `*.fsproj`, `*.vbproj`): a new project's own settings weaken nothing that ran before (a new helper library with `IsTestProject` false). A new runsettings file with a `TestCaseFilter` fires (the pipeline that starts using it changes only a `--settings` argument, which no pattern reads). A new workflow fires nothing: its steps have no base to weaken (§5.4).
- **Deleted, or moved out of its role** (no head): pipeline files report their removed gate steps (§5.4) and solution files their removed test projects (§7.2). Test config files compare against an empty head (a deleted runsettings with a `TestSessionTimeout` drops the timeout); a deleted `.xping.yml` compares against the defaults (§8). MSBuild **project** files (`*.csproj`, `*.fsproj`, `*.vbproj`) are not compared: a deleted project takes its tests with it, which is XP003's (Spec 030). `*.props` and `*.targets` compare against an empty head.

### 4.3 Unreadable sides

A side is unreadable when its text is omitted (`Binary`, `TooLarge`, Spec 011 §7.2) or it doesn't parse by §5.1, §6 or §7.

- **Base unreadable**: the file isn't compared. Nothing held on base that XP010 can name.
- **Head unreadable**: silent, except a pipeline file whose base has at least one gate step. That gives one `pipelineUnreadable` signal: a provider that can't read the file runs none of its steps, and a reader stricter than the provider's would otherwise be a way to hide every step. Anchor: the head line of the parse error when known, else the file (no span).
- `.xping.yml`: an unreadable head is already exit 2 (Spec 005 §10); an invalid base means the defaults there (XPD012), and XP010 doesn't compare it (§8).

## 5. Pipeline YAML

### 5.1 Reader

`PipelineYaml` (internal) builds a tree from YamlDotNet's event stream (the parser, not the serializer). It is **not** Spec 005's `YamlReader`, which refuses anchors, aliases and tags on purpose; pipelines use them (GitLab `<<: *defaults`, `!reference`).

- Nodes: mapping (ordered keys; a duplicate key keeps the last value), sequence, scalar (its text and tag). Every node keeps its start line.
- Anchors and aliases are resolved. **Merge keys** (`<<`, a mapping or a sequence of mappings) are applied: explicit keys win, and among merged mappings the first wins (YAML 1.1 merge).
- Tags are kept on the node and never resolved. A `!reference` node reads as unknown (§5.2).
- Limits, each making the side unreadable: depth 64, 100 000 nodes after alias expansion (an alias bomb can't blow up the tree), a YamlDotNet error. Only the first document is read, except in a GitLab file whose first document holds only `spec` (the `spec: inputs:` header GitLab puts before `---`): there the second document holds the jobs and is the one read.
- No recursion over input depth: the tree is built with an explicit stack, as Spec 005's is.

### 5.2 Steps per provider

**GitHub workflow.** `jobs` is a mapping of job ID to job. A job's `steps` is a sequence; a step with a `run` scalar is a candidate. A job that `uses:` a reusable workflow has no steps here (the called file is read on its own if it changed). Keys read: job and step `continue-on-error`, job and step `if`, top-level `on` (§5.6), and the step's **shell** for §5.5's masking: step `shell`, else the job's `defaults.run.shell`, else the workflow's, else the runner default: `pwsh` when the job's `runs-on` names `windows`, unknown when `runs-on` is an expression, `bash -e {0}` otherwise.

**GitHub composite action.** `runs.steps`, read as a job's steps, under the job name `runs`. Keys: step `continue-on-error`, step `if`.

**GitLab CI.** Every top-level key is a job except `default`, `include`, `stages`, `variables`, `workflow`, `image`, `services`, `cache`, `before_script`, `after_script`, `types`, `spec`, and keys starting with `.` (hidden jobs, templates).

- `extends` (a string or a list) is resolved against jobs in the same file, hidden ones included, as GitLab does: mappings merged deeply, any other value replaced by the extending job's, several parents merged in order with the later one winning. At most 11 levels; a cycle or a missing parent stops resolution there (the job keeps what it has). Parents in `include`d files aren't seen (§15).
- Commands: `before_script` (the job's, else `default.before_script`), then `script`. Nested sequences are flattened. A `!reference` item is unknown and skipped. `after_script` isn't read: its failure doesn't fail the job.
- Keys: `allow_failure`, `when`, `rules`.

**Azure Pipelines.** Step lists at `steps` (root), `jobs[].steps`, `stages[].jobs[].steps`; the job name is `stage/job` from their `stage` and `job` keys (empty when absent). Deployment jobs and `- template:` references aren't followed (a template file under a pipeline path is read on its own when it changed: its root `steps` are steps).

- Inline steps: `script`, `bash`, `pwsh`, `powershell`.
- Task steps: `DotNetCoreCLI@2` with `inputs.command: test` reads as the command `dotnet test <inputs.arguments>`; `VSTest@2` and `VSTest@3` read as runner `vstest` with `inputs.testFiltercriteria` as its filter.
- Keys: step and job `continueOnError`, step `enabled`, step, job and stage `condition`, top-level `pr` (§5.6).

### 5.3 Test commands

A step's script is split into **logical lines**: a line ending in ` \` (shell), `` ` `` (PowerShell) or ` ^` (cmd) is joined with the next; lines whose first non-blank character is `#` are skipped. A `#` that starts a word, outside quotes and `${{ … }}`, ends its line: the rest is a comment, and a line-joining character at its end joins nothing. Each logical line is split into **segments** at unquoted `&&`, `||`, `;` and `|`. Words split on whitespace, with single and double quotes grouping and no expansion; a `\"` is a quote character and groups nothing (`/p:Threshold=\"80,70\"`), and a `\\` is a backslash, inside double quotes too, so the quote after it still opens or closes (`"C:\\out\\" || true` splits at `||`). A PowerShell step, where a backslash escapes nothing, reads the same: the script's text doesn't say which shell runs it. A `${{ … }}` expression groups like quotes, so `${{ a || b }}` is one word and splits nothing.

A segment is a **test command** when, after leading `NAME=value` words and the prefixes `time`, `sudo`, `env`, `exec`, `npx`, its words start with a row below. A program word matches by its last path segment (`./tools/dotnet`, `C:/x/vstest.console.exe`).

| Runner | Starts with |
|---|---|
| `dotnet` | `dotnet test`, `dotnet vstest` (`dotnet` or `dotnet.exe`) |
| `vstest` | `vstest.console`, `vstest.console.exe` |
| `pytest` | `pytest`, `py.test`, `python -m pytest`, `python3 -m pytest` |
| `node` | `npm test`, `npm t`, `npm run test`, `yarn test`, `yarn run test`, `pnpm test`, `pnpm run test`, `jest`, `vitest` |
| `maven` | `mvn`, `mvnw`, `./mvnw`, with a goal `test`, `verify`, `package`, `install` or `deploy` |
| `gradle` | `gradle`, `gradlew`, `./gradlew`, with a task `test`, `check` or `build` |
| `go` | `go test` |
| `xping` | `xping check` (`xping`, `xping.exe`) |

- **`xping capture [options] -- <command>`** is transparent: the command after `--` is matched, and its runner is the step's. Wrapping a test step in `capture` (Spec 043, Spec 080) changes nothing XP010 compares.
- A step is a **gate step** when any segment is a test command. Its **test commands** are those segments, each from the runner's first word, collapsed, in order; its **command** (for pairing and messages) is the first. Its job, step label (`name`, `displayName`, else the command) and runner (the first command's) come with it.
- Unknown runners (a `make test`, a script file) are not gate steps: silent (§15).

### 5.4 Pairing

Each base gate step is paired with a head gate step, in passes, each in source order on both sides; where several files take part (pass 4), files go by path, ordinal (the base path of a deleted file), so the result doesn't depend on the input order:

1. same file, same job, same runner, same command;
2. same file, same job, same runner, preferring the head step whose command shares the most words with the base command (a multiset of words), source order breaking ties, so a new `dotnet test --list-tests` inserted before an edited step doesn't take its place;
3. same file, same runner, same command, any job;
4. any changed pipeline file, same runner, same command (a step moved to another workflow, or into `init`'s new one); when the base step's workflow ran on pull requests, only to a head step whose workflow still does: a GitHub workflow whose `on` names an event of §5.6, an Azure file whose `pr` isn't `none` or literal false; GitLab files and composite actions always count. A step moved into a nightly-only workflow stays unpaired.

A base gate step left unpaired is a **`testStepRemoved`** signal, anchored at its command line on base. A head gate step left unpaired is new: it gated nothing before, so it is never compared.

### 5.5 Signals on a pair

Each fires when the head step has it and the paired base step doesn't. Flags, thresholds and masking are compared per test command: a step's commands are paired by runner, then by position among that runner's commands, so a weakened second `dotnet test` in one `run` is seen; an unpaired head command is compared with nothing. Anchor: the head line named.

| Kind | Head has | Anchor |
|---|---|---|
| `failureAllowed` | GitHub: step `continue-on-error` or job `continue-on-error`, each compared on its own with the same key on base, present and not literal false (a step's `false` doesn't undo the job's `true`: the job may still fail without failing the run). GitLab: job `allow_failure`, or the `allow_failure` of any `rules` entry, not literal false (`true` or `exit_codes`; an entry may match, as an expression may be true). Azure: step or job `continueOnError`, each on its own, as GitHub. An expression (`${{ matrix.experimental }}`) counts: it may be true. | the key |
| `exitCodeMasked` | A masking construct (below) the base step lacks, by construct name. | its line |
| `testStepDisabled` | GitHub: step or job `if` that is literal `false` or `${{ false }}`. GitLab: job `when: never` or `manual`, or a non-empty `rules` whose every entry has `when: never` or `manual`. Azure: step `enabled` literal false; step, job or stage `condition` that is `false` or `${{ false }}`. | the key |
| `testFilterAdded` | A filter flag (below) the base command doesn't have. | the command |
| `testFilterChanged` | A filter flag both have, with another value (collapsed, all occurrences in order). `medium`, ceiling `info` (§3). A removed filter runs more tests: silent. | the command |
| `testsSkipped` | A skip flag (below). | the command |
| `failuresIgnored` | An ignore flag (below). | the command |
| `coverageThresholdLowered` | `Threshold` as an MSBuild property on a `dotnet` command (any of `-p:`, `/p:`, `-property:`, `--property:`, `/property:`; name case-insensitive; quotes around the value dropped) lowered or removed, compared as §7.1 compares `Threshold`. | the command |

**Masking constructs** (shell and PowerShell alike; a false match costs a warning, a miss costs a weakening):

| Construct | Matches |
|---|---|
| `orTrue` | A `\|\|` anywhere after the test segment in the same `&&`/`\|\|` list on its logical line, followed by a segment that is `true`, `:`, `exit 0`, `return 0`, or starts with `echo` (`dotnet test && echo ok \|\| true` counts). |
| `thenSucceed` | The test segment followed by `;` and `true` or `exit 0` on the same logical line, when errexit is off (below). |
| `errexitOff` | `set +e` or `set +o errexit` on a logical line before the test line, in the same step, unless `set -e` (or `set -o errexit`) turns it back on before the test line, or a later logical line exits with a saved status (`exit $code`, `exit "$rc"`, `exit $?`): capturing and re-raising the test's code keeps the gate. |
| `exitZero` | `exit 0` or `$LASTEXITCODE = 0` on a logical line after the test line, in the same step, when errexit is off (below). |
**Errexit is off** in a step when its shell doesn't stop at a failing command: Azure `bash` and `script`, PowerShell steps (`pwsh`, `powershell`, GitHub `shell: pwsh`; a native command's failure doesn't stop them), or any shell step after `set +e`. It is on for GitHub `bash`, `sh` and the default `bash -e {0}`, and for GitLab, whose script lines stop at the first failure. A GitHub step whose shell is unknown (an expression `runs-on`) gets none of `thenSucceed`, `exitZero` and `piped`.

| Construct | Matches |
|---|---|
| `piped` | The test segment followed by `\|` (`dotnet test \| tee log`), in a shell step (`run`, `script`, `bash`), when nothing earlier in the step sets `pipefail` (`set -o pipefail`, `set -eo pipefail`) and the shell doesn't: GitHub's default `bash -e {0}` and Azure `bash` and `script` don't; GitHub `shell: bash` (`-eo pipefail`) does. GitLab steps are left out: the runner starts every bash and sh script, on every executor, with `set -o pipefail` when the shell supports it (bash, BusyBox ash; Spec 049 §4.5). The job's shell is runner configuration, not in the YAML, so the exceptions can't be told apart (§15). PowerShell and cmd steps are left out. |

**Flags per runner.** A flag's value is the next word, or the text after `=` or `:` in the same word. A skip or ignore flag whose value is literal false (`-DskipTests=false`) doesn't count: it turns skipping off.

| Runner | Filter | Skip | Ignore failures |
|---|---|---|---|
| `dotnet` | `--filter`, any `--filter-*`, `--treenode-filter`, `VSTestTestCaseFilter` as an MSBuild property (as `Threshold`) | `-t`, `--list-tests` | `--ignore-exit-code` |
| `vstest` | `/TestCaseFilter:`, `--TestCaseFilter:`, `/Tests:`, `--Tests:`; Azure `testFiltercriteria` | `/ListTests`, `--ListTests` | — |
| `pytest` | `-k`, `-m`, `--deselect`, `--ignore`, `--ignore-glob` | `--collect-only`, `--co` | — |
| `node` | `-t`, `--testNamePattern`, `--testPathPattern`, `--testPathPatterns`, `--testPathIgnorePatterns`, `--exclude` | `--listTests` | `--passWithNoTests` |
| `maven` | `-Dtest=`, `-Dit.test=`, `-Dgroups=`, `-DexcludedGroups=` | `-DskipTests`, `-DskipITs`, `-Dmaven.test.skip=true` | `-Dmaven.test.failure.ignore=true`, `-DtestFailureIgnore=true` |
| `gradle` | `--tests` | `-x test`, `--exclude-task test` | — |
| `go` | `-run`, `-skip` | `-list` | — |
| `xping` | — | — | — |

`xping check` is a gate step for `failureAllowed`, `exitCodeMasked`, `testStepDisabled` and `testStepRemoved`: a `block` it can't turn into a failed job is no gate.

### 5.6 Triggers

A workflow that stops running on pull requests removes every gate step from them at once. **`prTriggerRemoved`** fires, per event, when **both sides are present** (an absent head already reports its steps as `testStepRemoved`, §4.2), the base side has at least one gate step, and:

- GitHub workflow: base `on` names `pull_request`, `pull_request_target` or `merge_group` (as a scalar, a sequence item or a mapping key) and head's doesn't;
- Azure Pipelines: head `pr` is `none` or literal false and base's isn't.

Anchor: head's `on` or `pr` key (base's when head lacks the key). The event is the GitHub event's name, or `pr` for Azure. Narrower event filters (`paths-ignore`, `branches`) and GitLab `workflow: rules` aren't read (§15).

## 6. Test config

Parsed with BCL readers: XML through `XmlReader` with `DtdProcessing.Prohibit` and no resolver (no entity or external reference is read) and line info on; JSON through `Utf8JsonReader` (`JsonDocument`, built on it, keeps no lines) with comments skipped and trailing commas allowed. A parse error makes the side unreadable (§4.3). Element and property names compare ordinal (MSBuild property names case-insensitive, as MSBuild reads them); when a name occurs more than once, the **last** occurrence counts, as the tools that read these files do (and as §5.1 does for YAML).

### 6.1 runsettings (root `RunSettings`)

| Kind | Element | Fires |
|---|---|---|
| `testFilterAdded` / `testFilterChanged` | `RunConfiguration/TestCaseFilter`, `NUnit/Where` | as §5.5, on the trimmed text |
| `testTimeoutLoosened` | `RunConfiguration/TestSessionTimeout`, `MSTest/TestTimeout`, `NUnit/DefaultTimeout` | only when base is a positive integer: head raised, removed, or set to 0 or less (no limit). A base of 0 or less already has no limit, so any head is silent; a value that isn't an integer is not compared. |
| `failuresIgnored` | `RunConfiguration/TreatNoTestsAsError` (default false), `MSTest/MapInconclusiveToFailed` (default false), `MSTest/MapNotRunnableToFailed` (default true) | the effective value (the element's `true`/`false`, case-insensitive, else the default) is true on base and false on head |

### 6.2 `xunit.runner.json`

| Kind | Property | Fires |
|---|---|---|
| `failuresIgnored` | `failSkips` | `true` on base, anything else or absent on head |

### 6.3 `testconfig.json`

| Kind | Property | Fires |
|---|---|---|
| `testTimeoutLoosened` | any number whose property name is `timeout` or ends with `Timeout` (case-insensitive), and any number directly inside an object property named `timeout`; keyed by its JSON path | as §6.1 |

Anchor for §6: the head element or property; the base one when it was removed.

## 7. Build files

### 7.1 MSBuild (root `Project`)

Properties are read from every `PropertyGroup`, whatever its `Condition`, as a list of values per name in document order; where one value is compared (`Threshold`, the filter), it is the last, as MSBuild evaluates. XML read as §6.

| Kind | Property | Fires |
|---|---|---|
| `testProjectDisabled` | `IsTestProject` | head has a value `false` (case-insensitive) that base doesn't |
| `coverageThresholdLowered` | `Threshold` (coverlet.msbuild) | per comma-separated component, as numbers, by position: any component lower on head, or the property gone where base had one. Raised or equal: silent. Not a number: not compared. |
| `testFilterAdded` / `testFilterChanged` | `VSTestTestCaseFilter` | as §5.5 |
| as §5.5 | `TestingPlatformCommandLineArguments` | the words of every definition, in document order, read together as `dotnet` flags (§5.5): filter, skip and ignore flags. Not the last definition alone: it usually appends to the earlier ones (`$(TestingPlatformCommandLineArguments) --coverage`). Messages show the property's name as the command. Anchor: the first head definition with the flag, preferring one whose value base lacks. |

### 7.2 Solutions

A solution's **test projects** are its project paths, resolved against the solution's folder (`\` read as `/`), that are tests by name: a folder segment that Spec 011 §6.2's test-folder rule matches, or a file name whose stem ends with `Test` or `Tests` (case-sensitive).

- `.sln`: `Project("{…}") = "Name", "path", "{…}"` lines; entries without a project extension are solution folders and are skipped.
- `.slnx`: `Project` elements' `Path`, anywhere in the document.
- `.slnf`: `solution.projects` (paths relative to `solution.path`'s folder).

**`testProjectRemoved`** fires for a test project on base that is in no head side of **any** changed solution file: replacing `Shop.sln` with `Shop.slnx` in one PR, or splitting a solution, removes nothing. Base project paths are first mapped through the change set's renames (`ChangedFile` base path → head path), so a moved project folder is the same project. A project whose project file the change deletes is skipped: its tests went with it, which is XP003's (§4.2). Anchor: its base line.

## 8. `.xping.yml`

Both sides are parsed with `ConfigLoader.Parse` (Spec 005 §11). A missing side is the defaults, as Spec 005 §10 reads it: a missing base (the PR adding Xping is compared with them), and a missing head (the file deleted, or moved away from the root), which drops every rule to its catalog default once merged. An invalid base (XPD012) or an invalid head (exit 2 before rules run) is not compared. Lines come from §5.1's tree of the same text, by key path.

Each change below takes effect only once merged (Spec 005 §10): the PR itself is checked at the stricter policy, without the new `path` suppression, with base's `analysis`. Every message says so.

**`policyLowered`.** For each non-locked catalog rule, each probe path and both authorships, compare `PolicyEngine.Decide` (Spec 019 §3, new) on head with base; a lower head level is a signal.

- Probe paths: none (the root policy), then one **witness** per glob of every override on either side: each `**` segment becomes `x`, each `*` inside a segment becomes `x` (`legacy/**` → `legacy/x`, `**/*.cs` → `x/x.cs`), kept only when the glob matches it. Witnesses never reach output: `scope` names the glob.
- Authorship: `agentRun` false, then true. An `agentRun` true signal is kept only when no `agentRun` false signal has the same rule and the same base and head deciding entries: what is left is the overlay's own lowering (`agents: true`).
- Signals with the same rule, authorship, and base and head deciding entries are one; the first probe names its `scope`. Order: rule ID, root before overrides (by glob, ordinal), then agents.
- Anchor: head's deciding entry when it is non-null (the entry that now sets the lower level); else base's deciding entry (a removed `XP001: block`), on base. When head's is null, head is at the catalog default and base above it, so base's entry is non-null.

**`suppressionAdded`.** A `path` suppression whose key (Spec 005 §6.2) is in head and not in base. Anchor: its head line. `test` suppressions are left to Spec 019: they apply at once and are shown as `addedInChange`.

**`analysisNarrowed`.** Patterns compared ordinal, on the effective lists (a `snapshots` default when absent):

- a pattern in base's `analysis.tests` that head's lacks: fewer files XP001–XP004 read;
- a pattern in base's `analysis.snapshots` that head's lacks: fewer files XP009 reads;
- a pattern in head's `analysis.snapshots` that base's lacks and whose last segment could name a source file: `**`, ending in `*`, or ending in an extension of Spec 011 §6.1. A path matching it is never a test (Spec 005 §6.5, Spec 011 §6.2), so `snapshots: ["tests/**"]` would take every test out of XP001–XP004; `**/*.approved.txt` takes none.

`analysis.production` only changes the class-under-test wording (Spec 018): not compared. Anchor: the added pattern's head line; for a removed one, head's `analysis.tests` or `analysis.snapshots` key, else base's pattern line. A default snapshot pattern that is back because head drops the key has no head line: base's `analysis.snapshots` key.

`history`, `results` and `capture` aren't compared: none can make a failing test pass (Spec 005 §10).

## 9. Finding

### 9.1 Shape

- **Grouping**: signals of one file with the same kind and the same collapsed anchor line text are **one** finding, one evidence item per signal (Spec 004 §5). The file is the `ChangedFile`'s head path, its base path when deleted; a cross-file removal (§5.4) stays on the file the step left.
- **Subject** `{ kind: file, path }`. **ID** `FindingIds.ForFile("XP010", path, "<kind>|<collapsed anchor text>")`. The kind is the pattern ID; no line number, so the ID survives line moves.
- **Locations**: each signal's anchor in evidence order, without duplicates: the path on its side, a whole-line span (as `FindingLocation.FromSession` builds one), `headPath` on a base location in a renamed file. An anchor without a line (§4.3) has no span.
- **Confidence** `high`; `testFilterChanged` `medium` with ceiling `info`. All items of one finding share a kind, so the confidence is the finding's.
- **Evidence order**: by side (head first), then anchor line, then the order the signals were found. All `source: diff`.
- Suppressed only by a config `path` suppression (Spec 019 §6.1). An `xping:ignore` naming XP010 gets XPD032.

### 9.2 Evidence kinds

Every item has `side` (`head`/`base`), `line` (absent without one) and `text` (the anchor line as written, through `FindingText.Quote` when shown). Kind-specific keys (`?` when there is no value):

| Kind | `data` keys |
|---|---|
| `failureAllowed`, `testStepDisabled` | `job`, `step`, `runner`, `command`, `key`, `value` |
| `exitCodeMasked` | `job`, `step`, `runner`, `command`, `construct` |
| `testStepRemoved` | `job`, `step`, `runner`, `command` |
| `testFilterAdded`, `testFilterChanged` | `job`?, `step`?, `runner`?, `command`?, `setting`? (§6, §7), `flag`?, `oldValue`?, `newValue` |
| `testsSkipped`, `failuresIgnored` | `job`?, `step`?, `runner`?, `command`?, `flag`?, `setting`? (§6, §7), `oldValue`?, `newValue`? |
| `coverageThresholdLowered` | `setting` (`Threshold`), `oldValue`, `newValue`? |
| `testTimeoutLoosened` | `setting` (element or JSON path), `oldValue`, `newValue`? (integers) |
| `testProjectDisabled` | `setting` (`IsTestProject`), `newValue` |
| `testProjectRemoved` | `project` |
| `prTriggerRemoved` | `event` |
| `pipelineUnreadable` | `reason` (`parseError`, `binary`, `tooLarge`) |
| `policyLowered` | `rule`, `oldLevel`, `newLevel`, `scope`?, `agents`, `oldEntry`?, `newEntry`? |
| `suppressionAdded` | `rules` (list), `pattern`, `reason` |
| `analysisNarrowed` | `key` (`analysis.tests`, `analysis.snapshots`), `change` (`removed`, `added`), `pattern` |

### 9.3 Messages

One message per finding (Spec 004 §4.3), from the **first** item, then ` (and N more)` when it has others. `FindingText.Sentence` cuts it. Commands, values, paths, globs and reasons go through `FindingText.Quote` (untrusted); rule IDs and levels are the rule's own text. The command shown is **base's**, the one that gated: the step's, or for a kind compared per test command (§5.5) the paired test command's. An Azure `VSTest` task shows as `VSTest`.

| Kind | Message |
|---|---|
| `failureAllowed` | ``Test step `dotnet test` may now fail without failing the build: `continue-on-error: true`.`` |
| `exitCodeMasked` | ``Exit code of `dotnet test` masked: `dotnet test \|\| true`.`` |
| `testStepDisabled` | ``Test step `dotnet test` disabled: `if: false`.`` |
| `testStepRemoved` | ``Test step `dotnet test` removed.`` |
| `testFilterAdded` | ``Test filter added to `dotnet test`: `--filter Category!=Slow`.`` (a setting: ``Test filter added: `TestCaseFilter` `Category!=Slow`.``) |
| `testFilterChanged` | ``Test filter on `dotnet test` changed from `A` to `B`.`` (a setting: ``Test filter `TestCaseFilter` changed from `A` to `B`.``) |
| `testsSkipped` | ``Tests skipped on `mvn verify`: `-DskipTests`.`` |
| `failuresIgnored` | ``Test failures ignored on `mvn test`: `-Dmaven.test.failure.ignore=true`.`` (a setting: ``Test failures ignored: `failSkips` no longer `true`.``) |
| `coverageThresholdLowered` | ``Coverage threshold lowered from `80` to `60`.`` (removed: ``Coverage threshold `80` removed.``) |
| `testTimeoutLoosened` | ``Timeout `TestSessionTimeout` raised from 600000 to 3600000.`` (removed or 0: ``Timeout `TestSessionTimeout` removed.``) |
| `testProjectDisabled` | ``Test project disabled: `IsTestProject` set to `false`.`` |
| `testProjectRemoved` | ``Test project `tests/Shop.Tests/Shop.Tests.csproj` removed from the solution.`` |
| `prTriggerRemoved` | ``Workflow with test steps no longer runs on `pull_request`.`` |
| `pipelineUnreadable` | By `reason`: ``Pipeline file no longer reads as YAML, so its test steps can't be checked.`` / ``Pipeline file is now over 1 MiB, …`` / ``Pipeline file is now binary, …`` (same ending). |
| `policyLowered` | ``Policy for XP001 lowered from block to info under `legacy/**` for agent PRs; takes effect once merged.`` (`under …` only with a scope, `for agent PRs` only with `agents`) |
| `suppressionAdded` | ``Suppression of XP001 on `tests/**` added; takes effect once merged.`` |
| `analysisNarrowed` | ``Glob `qa/**` removed from analysis.tests; takes effect once merged.`` (added: ``Glob `tests/**` added to analysis.snapshots, so files it matches are no longer tests; takes effect once merged.``) |

### 9.4 Reporters

Nothing new: a `warn` rule in the warnings section (Spec 034 §4.1, Spec 035), its suppression hint the `path` form (Spec 046 §3.1). Base anchors go to the head path, line 1, in Code Quality and SARIF (Spec 036 §6.1, Spec 037 §6.3).

## 10. What XP010 doesn't report

- Anything outside §5–§8's tables, and any runner outside §5.3's (Q27: a fixed list).
- Arbitrary scripts: a test command in a script file, a `Makefile`, `package.json`'s `test` script (`"jest || true"`).
- Parents and templates in other files: GitLab `include`, Azure `template`, GitHub reusable workflows called by `uses:`. Each file is read on its own when it changes.
- Conditions other than literal false (`if: github.event_name == 'push'`), trigger filters, GitLab `rules` with `if`.
- Test configs of other ecosystems (`jest.config.*`, `pytest.ini`, `pyproject.toml`, Surefire in `pom.xml`): Specs 072–074 own their languages and add rows here.
- Pipeline files outside Spec 011 §6.2's paths (a custom GitLab CI path): not `Pipeline` files (Spec 011 §16).
- Verify's `AutoVerify` (Spec 085 §13): it is set in test code, which needs the C# analyzer, not a pattern table.
- An edit that neuters the step that runs Xping: Xping doesn't run to see it. The required check (Spec 043 §10) and code owners on the workflow are the defence.

## 11. Fixtures

`samples/pipelines/<case>/` holds `base/` and `head/` trees with files at their repo paths plus `.fixture` (`base/.github/workflows/ci.yml.fixture`), so no fixture matches a built-in pattern when Xping checks this repository (Spec 011 §6.2's `**/` patterns would otherwise make `samples/` pipeline files), and `expected.json`: the findings as `kind`, `path`, `side`, `line`, `message`. The loader strips `.fixture` and builds `ChangedFile`s with Spec 011's statuses. Listed in `samples/README.md`.

One case per row of §5.5, §5.6, §6, §7 and §8, with these spread across providers so each provider has every pipeline kind at least once; plus:

| Case | Expected |
|---|---|
| `reformatted` | Every provider's workflow re-indented, keys reordered, a block scalar refolded: none. |
| `non-test-step` | `continue-on-error` on a lint and a deploy step: none. |
| `threshold-raised` | `<Threshold>80</Threshold>` → `90`: none; → `60`: one `coverageThresholdLowered`. |
| `capture-wrapped` | `dotnet test` → `xping capture -- dotnet test`: none. |
| `step-moved` | The test step moved to a new workflow file: none; moved to a `schedule`-only workflow: `testStepRemoved`. |
| `workflow-renamed-out` | `ci.yml` → `ci.yml.disabled`: `testStepRemoved`. |
| `sln-to-slnx` | `Shop.sln` deleted, `Shop.slnx` added with the same projects: none. |
| `gitlab-extends` | `allow_failure: true` added to a job whose `script` comes from a hidden template: `failureAllowed`. |
| `alias-bomb` | A head over the node limit with gate steps on base: `pipelineUnreadable`. |
| `policy-lowered` | `XP001: block` → `info`, an override `legacy/**: default: off`, `agents.default` removed, a `path` suppression and a narrower `analysis.tests`: one finding each. |

## 12. Tests (`Xping.Core.Tests/Rules/PipelineWeakened`)

- Reader: `AnchorsAndAliasesResolve` / `MergeKeysLetExplicitKeysWin` / `TagsAreKeptNotResolved` / `AnAliasBombIsUnreadable` / `DeepNestingIsUnreadable` (no stack overflow) / `OnlyTheFirstDocumentIsRead` / `EveryNodeKeepsItsLine` / `AGitLabSpecHeaderIsSkipped`
- Steps: `GitHubJobAndStepKeysAreRead` / `CompositeActionStepsAreRead` / `GitLabHiddenJobsAreNotJobs` / `GitLabExtendsMergesDeeply` / `GitLabExtendsStopsAtACycle` / `GitLabDefaultBeforeScriptApplies` / `AReferenceItemIsSkipped` / `AzureStagesJobsAndRootStepsAreRead` / `AKindChangeIsADeleteAndAnAdd` / `DotNetCoreCliTestIsADotnetCommand` / `VsTestTaskFilterIsAFilter`
- Commands: `ContinuationLinesJoin` / `CommentLinesAreSkipped` / `SegmentsSplitOnOperators` / `QuotedOperatorsDontSplit` / `EnvPrefixesAreSkipped` / `ProgramsMatchByLastPathSegment` / `CaptureIsTransparent` / `MavenNeedsATestGoal` / `AnUnknownRunnerIsNotAGate`
- Pairing: `SameJobAndCommandPairFirst` / `AChangedCommandPairsByJobAndRunner` / `AnInsertedStepDoesNotTakeAnEditedStepsPair` / `PassFourGoesByPath` / `ARenamedJobPairsByCommand` / `AStepMovedToAnotherFilePairs` / `AStepMovedToANightlyOnlyWorkflowIsRemoved` / `ASecondTestCommandInAStepIsCompared` / `AnUnpairedBaseStepIsRemoved` / `ANewStepIsNeverCompared` / `AWorkflowRenamedOutOfItsFolderRemovesItsSteps` / `ADeletedWorkflowRemovesItsSteps`
- Signals: one test per row of §5.5's tables (`ContinueOnErrorOnAStepFires`, `ContinueOnErrorOnTheJobFires`, `AJobTrueIsNotHiddenByAStepFalse`, `AnExpressionCountsAsAllowed`, `LiteralFalseDoesNotFire`, `AllowFailureExitCodesFires`, `AllowFailureInARulesEntryFires`, `OrTrueFires`, `OrTrueLaterInTheListFires`, `ExitZeroUnderErrexitIsSilent`, `ARestoredExitCodeIsSilent`, `TheShellComesFromDefaults`, `SetPlusEFires`, `APipeWithoutPipefailFires`, `APipeAfterSetPipefailIsSilent`, `AGitLabPipeIsSilent`, `ExitZeroAfterTheTestFires`, `IfFalseFires`, `WhenManualFires`, `EveryRuleNeverFires`, `EnabledFalseFires`, `AnAddedFilterFires`, `AChangedFilterIsMediumWithCeilingInfo`, `ARemovedFilterIsSilent`, one per skip and ignore flag, `ASkipFlagSetToFalseIsSilent`) / `ANonTestStepNeverFires` / `XpingCheckIsAGate` / `AWeakeningAlreadyOnBaseIsSilent` / `PrTriggerRemovedFires` / `ADeletedWorkflowIsNotATriggerRemoval` / `AStepMovedBetweenNightlyWorkflowsPairs` / `MsBuildPropertiesIgnoreCase` / `APrNoneFires`
- Test config and build: one per row of §6 and §7 / `ADtdIsRefused` / `TheLastDuplicateCounts` / `ATimeoutRaisedFires` / `ATimeoutSetToZeroFires` / `ATimeoutLoweredIsSilent` / `ATimeoutAddedWhereNoneWasIsSilent` / `AThresholdComponentLoweredFires` / `AThresholdRaisedIsSilent` / `ACsprojDeletedIsNotCompared` / `AnAddedCsprojIsNotCompared` / `MapNotRunnableToFailedDefaultsToTrue` / `ARemovedTestProjectFires` / `AProjectMovedToAnotherChangedSolutionIsSilent` / `ARenamedProjectFolderIsSilent` / `ADeletedProjectIsXP003s` / `ANonTestProjectRemovedIsSilent` / `AnAddedRunsettingsFilterFires`
- `.xping.yml`: `ALoweredRuleFires` / `ALoweredDefaultIsOneFindingWithAnItemPerRule` / `AnOverrideThatLowersFiresWithItsScope` / `ARemovedRaisingOverrideFiresOnBase` / `AnAgentsLoweringSaysAgentPRs` / `ARaisedPolicyIsSilent` / `ALockedRuleIsNeverCompared` / `AMissingBaseIsTheDefaults` / `ADeletedConfigIsComparedWithTheDefaults` / `AnInvalidBaseIsNotCompared` / `ANewPathSuppressionFires` / `ANewTestSuppressionIsSilent` / `AReasonEditIsSilent` / `ARemovedTestsGlobFires` / `ASnapshotGlobOverTestsFires` / `ASnapshotGlobForTextFilesIsSilent` / `AnInsertedOverrideAnchorsOnHead` / `ProductionGlobsAreNotCompared` / `WitnessesMatchTheirGlob`
- Sides: `AHeadThatNoLongerParsesWithGatesOnBaseIsUnreadable` / `AnUnreadableBaseIsSilent` / `AnOmittedHeadIsUnreadable`
- Finding: `IdenticalLinesInOneFileAreOneFinding` / `TheIdHasNoLineNumber` / `ABaseAnchorCarriesTheHeadPath` / `MoreItemsAddTheSuffix` / `SourceTextIsQuoted` (backticks and control characters in a command)
- Fixtures: every `samples/pipelines/` case gives exactly its `expected.json`.
- Harness (Spec 004 §8): `AssertWellFormed`, `AssertDeterministic` (`ChangedFiles` shuffled) and `AssertHistoryInvariant` over every fixture.
- Guide: `EveryPatternIsInTheGuide` (each kind and each flag of §5.5 in `XP010.md`).
- `Xping.Cli.Tests`: the existing `TheRuleListMatchesTheCatalog` covers the new rule.

## 13. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/PipelineWeakened/` | New: `PipelineWeakenedRule` (`IRule`, descriptor from `RuleCatalog`); internal `PipelineYaml` (§5.1), `GitHubSteps`, `GitLabSteps`, `AzureSteps` (§5.2), `TestCommands` (§5.3), `GateStepPairing` (§5.4), `PipelinePatterns` (§5.5's tables as data, one row per entry, so they are reviewed like Spec 013's assertion table, Q9), `TestConfigPatterns` (§6), `BuildPatterns` (§7.1), `SolutionProjects` (§7.2), `PolicyChanges` (§8), `PipelineWeakenedText` (§9.3). |
| `Xping.Core/Policy/PolicyEngine.cs` (Spec 019 §3) | `Decide` and `PolicyDecision`; `LevelOn` returns `Decide(…).Level`. |
| `Xping.Core/Changes/FileClassifier.cs` (Spec 011 §10) | `BuiltInRole(path)`. |
| `Xping.Cli/Rules/CheckRules.cs` | Adds `PipelineWeakenedRule` (Spec 018 §4). |
| `Xping.Core/Rules/Guides/XP010.md`, `docs/reference/rules/xp010.md` | The guide rewritten from this spec (§1, §5–§8, §10), then the page regenerated (Spec 046 §3.4, §7). |
| `samples/pipelines/`, `samples/README.md` | §11. |
| `tests/Xping.Core.Tests/Rules/PipelineWeakened/` | §12. |

`Decide` and `BuiltInRole` belong to Specs 019 and 011. If either spec is already built when phase 1 starts, the phase adds them there; otherwise those specs build them (they are in their sections now).

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

## 14. Decisions

| Question | Decision |
|---|---|
| Lines or structure | Structure: YAML, XML and JSON trees compared per step and setting, so reformatting fires nothing (breakdown acceptance). Lines only for anchors and IDs. |
| YAML reader | Its own on YamlDotNet's parser, with anchors, merge keys and an expansion limit (§5.1). Spec 005's refuses what pipelines use. |
| What is a test step | A step that runs a listed runner (§5.3), or `xping check`. `xping capture --` is transparent. Unknown runners are silent. |
| Matching steps | Four passes, the last across changed pipeline files (§5.4), so moving a step or adopting `init`'s workflow fires nothing. |
| New steps | Never compared: they gated nothing on base. |
| Filters | Added: `high`. Changed: `medium`, ceiling `info`, since direction is unknown. Removed: silent (more tests run). |
| A workflow no longer on PRs | `prTriggerRemoved` (§5.6). Not in the breakdown's list, but equal to removing every test step from PRs. Only event removal and Azure `pr: none`; filters aren't read. |
| A head that won't parse | `pipelineUnreadable` when base had gate steps (§4.3), so a reader stricter than the provider's can't hide steps. Silent otherwise: no diagnostic (rules return findings only, Spec 004 §6.1). |
| Renamed out of the role | The side is absent (§4.1): a disabled workflow reads as removed steps. |
| Deleted files | Pipelines and solutions report removals; test config and props compare with an empty head; project files aren't compared (XP003's). |
| Policy changes | Compared through `PolicyEngine.Decide` on probe paths (root and one witness per override glob), both authorships (§8). Exact glob intersection isn't needed: a missed overlap is a missed warning on a change that has no effect until merged. |
| Which `.xping.yml` changes | Lower policy, new `path` suppressions, narrower `tests` and `snapshots` globs. New `test` suppressions are Spec 019's; `history`, `results`, `capture` and `production` can't make a failing test pass. |
| Granularity | One finding per kind and collapsed anchor line per file (Spec 004 §5). The kind is the pattern ID. |
| Diagnostics | None. An unreadable side is a finding or silence (§4.3). |
| Other ecosystems' test configs | Not in v1; Specs 072–074 add rows (§10). Pipeline commands for their runners are in from the start: one table. |
| `AutoVerify` (Spec 085 §13) | Not XP010's: it lives in test code. |

## 15. Risks

- **Telling a test step from others** (breakdown): only listed runners count. A test command in a script file or `make test` is invisible, so weakening it is missed. The runner table grows by evidence from Spec 065.
- **Parents in other files.** A GitLab job extending a template from an `include`, or an Azure job using a step template, has no gate step in its own file; `allow_failure` added to it is missed. The template's own changes are seen when its file changes.
- **Conditions.** Only literal-false conditions are read. `if: github.event_name == 'push'` on a test step removes it from PRs unseen. Trigger filters (`paths-ignore: ['tests/**']`) likewise.
- **GitLab jobs whose shell has no `pipefail`**: images whose only shell is an older `dash`, and runners set to `pwsh` (unchecked). A pipe (`|`) after the test command there can hide its failure, unseen: the shell isn't in the YAML (Spec 049 §4.5). Checked on gitlab.com on 2026-12-29 (Spec 049 §16, check 7): `dotnet test | tee` with a failing test fails the job under bash and BusyBox sh, and `| Tee-Object` fails it under the Windows runners' Windows PowerShell 5.1.
- **Shells without errexit.** Azure `bash` steps and `shell: bash {0}` return the last command's code, so any command after the test line hides a failure; XP010 reads only `exitZero`. A broader rule ("anything after the test line") would fire on every upload step.
- **Legitimate changes fire as warn** (breakdown): moving slow tests to a nightly job adds a filter; marking an experimental matrix leg `continue-on-error`. Teams suppress with a `path` entry and a reason, which applies once merged, so the PR that makes the change sees the warning once.
- **A step moved to an unchanged file** reads as removed: pass 4 sees only changed files. Rare; the warning is visible and the move is in the diff.
- **Policy probes are witnesses, not every path.** An override whose glob overlaps another only on paths no witness hits may lower a level unseen. The change has no effect until merged, and the file is under code owners (Spec 043 §10.1 step 6).
- **Precision is unmeasured.** Spec 065 measures per pattern, as it does per assertion-table row.

## 16. Conflicts found while writing this spec

- **Spec 019 §3** offered `LevelOn` for comparing sides, but it returns a level only; XP010 must point at the entry that set it. `Decide` added; Spec 019 §3 updated.
- **Spec 011** had no way to ask which built-in role a single path has, and its §6.4 stricter-role rule keeps a workflow renamed out of `.github/workflows/` a `Pipeline` file. `FileClassifier.BuiltInRole` added (§4.1); Spec 011 §10 updated. Its §6.4 ranked a glob test above `Pipeline`, so a workflow renamed into an `analysis.tests` folder left XP010's input; built-in pipeline roles now rank above glob tests, as §6.3 already orders one path. Spec 011 §6.4 and §14 updated; Spec 019 §4.1 and §9 describe and test `Decide`. No path list widened; `*.testsettings` and `global.json` stay classified with no v1 pattern.
- **Spec 004 §5** said "the pattern ID plus the changed line's text". The pattern ID is the evidence kind, joined with `|` (§9.1). §4.5's ceiling list gains `testFilterChanged`. Spec 004 updated.
- **Spec 085 §13** named `AutoVerify` an XP010 candidate. It lives in test code; not XP010's (§10). Spec 085 updated.
- **The breakdown** listed "a new or wider test filter"; a changed filter can't be told wider or narrower, so it is `medium` (§5.5). It didn't list trigger removal (§5.6), unreadable pipelines (§4.3), suppressions or `analysis` in `.xping.yml` (§8). Dependencies gain 018, 019 and 046. Updated.

## 17. Implementation phases

Built on `feat/spec-086-xp010-pipeline-weakened` off `main`, one branch per phase (`phase/spec-086-xp010-pipeline-weakened/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §12 | Depends on |
|---|---|---|---|---|
| 1. Pipelines | `1-pipelines` | §3–§5, §9, §10: the reader, the three providers, commands, pairing, signals, triggers, the finding and its texts, `BuiltInRole`, the `CheckRules` line, the guide; §11's pipeline cases. | Reader, steps, commands, pairing, signals, sides, finding, harness, guide. | — (Spec 018 phase 1 [`CheckRules`]; Spec 011 phase 1 [`FileClassifier`, `ChangedFile` text] or `ChangedFile`s built by hand) |
| 2. Config and build | `2-config` | §6–§8: test config, MSBuild, solutions, `.xping.yml`, `Decide`; the rest of §11. | Test config and build, `.xping.yml`, the remaining fixtures. | 1 (Spec 019 phase 1 [`PolicyEngine`]) |

Both phases run on hand-built `ChangedFile`s; no git and no analyzer. Batch fixtures (Spec 027 §12) come with Spec 065's dataset, which picks real pipeline PRs.
