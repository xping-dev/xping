# Xping Redesign Work Breakdown

> Status: draft · 2026-11-27 · all open questions (Q1–Q30) decided 2026-11-29
> Source: [`xping-redesign-prespec.md`](xping-redesign-prespec.md) (the "pre-spec"). Current repo state: [`migration-plan.md`](migration-plan.md).
> This file splits the pre-spec into implementation specs. It does not specify behaviour in detail. Each `Spec NNN` below gets its own file when work on it starts, in the folder for its section (`foundations/`, `core/`, `user-facing/`, `integrations/`, `migration/`, `validation/`, `optional/`), and its section here links to it.

## Executive Summary

The redesign is one pipeline (`diff + results + history → facts → rules → findings → policy → reporters`) plus a write path (`record`/`compact`) that keeps history in the customer's repo. Most of the risk sits in three places: **C# static analysis** (precision and speed), **test identity** (joining source, results and history), and **history on a git ref** (concurrency, provider quirks, security).

The breakdown has **83 active specs** (Specs 045, 077 and 079 dropped; 059 folded into 008; 080–087 added later and numbered at the end): 10 foundations, 18 core platform, 24 user-facing, 13 integrations, 4 migration, 4 validation (research, not product code) and 10 optional. Each is sized so one agent can build it against fixtures without the others existing.

Three choices drive the split:

1. **Contracts first.** Eight foundation specs fix the data shapes between modules: session model, test identity, static test facts, findings and rule contract, config, history format, output contract, provider context. Once they exist, analyzers, importers, rules, history and reporters can be built in parallel against hand-written fixtures.
2. **A language-neutral "static test facts" model between analyzers and rules.** Rules never see Roslyn. This lets rules be tested with JSON fixtures, keeps tree-sitter languages a pure analyzer job, and lets the batch-mode study run the same rules.
3. **Follow the pre-spec's order of work (§12).** Engine in batch mode → public-PR precision study → CI adapters and history. The roadmap puts a precision gate before the CI work. It also flags that the kill criteria (5+ teams in CI by end of Feb 2027) leave about 13 weeks, so the GitHub-only path must start as soon as the gate passes.

What already exists (migration Phases 2–5): session model + reader, local session store, statistics library, the old triage engine in `Xping.Core/Triage`, environment/PR detection, comment clients and markdown dialects for all three providers, CLI host with command stubs, exit codes, release pipeline with signing/SBOM/provenance, and skeletons for the GitHub Action and GitLab component. Specs say what they start from.

## Architectural Domains

| Domain | Project(s) | Owns | Consumes (contracts) |
|---|---|---|---|
| **Session model** | `Xping.Session` | Canonical test-run data, test identity, local store | — |
| **Core** | `Xping.Core` | Findings model, rule contract, rules engine, policy, config, statistics, baselines | Session |
| **Change set** | `Xping.Core` (git) | Diff between base and head, file contents per side | — |
| **Static analysis** | `Xping.Analyzers.CSharp`, `.TreeSitter` | Static test facts per test version | Change set, Facts contract |
| **Evidence** | `Xping.Evidence` | Importers (JUnit, TRX, SDK, Stryker), result merging | Session |
| **History** | `Xping.History` | History format, stores, record/compact logic | Session, Core (baselines) |
| **Rules** | `Xping.Core` (rules) | XP001… rule implementations | Facts, Session, Baselines, Findings contract |
| **Providers** | `Xping.Providers.*` | CI context, tokens, PR authorship, comments, backfill sources | Provider contract |
| **Reporters** | `Xping.Reporters` | JSON, text, PR comment, job summary, SARIF | Check result contract |
| **CLI** | `Xping.Cli` | Command wiring, exit codes, `init`, `fingerprint`, `skills` | everything |
| **Distribution** | other repos (`integrations/` until Spec 058 phase 1 moves the task out) | Action, GitLab component, ADO task | CLI only |
| **Validation** | outside this repo (except Spec 066's `samples/demo/` fixture and its tests) | Dataset study, demo repo, agent experiment | Batch mode |

Contracts between domains (each is a foundation spec):

```
 Change set ──► Analyzers ──[003 Static Test Facts]──┐
                                                     ▼
 Importers ──[001 Session v1 + 002 Identity]──► Rules engine ──[004 Findings]──► Policy ──[007 Check Result]──► Reporters
                                                     ▲                              ▲
 History store ──[006 History v1: baselines]─────────┘          [005 .xping.yml]────┘
 Provider ──[008 Provider Context]──► check / record / reporters
```

Two new concepts in the pre-spec get their own domain because nothing in the repo models them yet:

- **Static test facts**: a language-neutral description of one version of one test (assertions, timeouts, skips, mocks, fingerprint). Spec 003.
- **Test change**: a pairing of the old and new version of a test across a diff (moved, renamed, split, deleted). Spec 017.

---

# 1. Foundations

## Spec 001: Session Schema v1

### Purpose
Freeze the canonical data model that importers write, history stores and rules read. Every other data spec builds on it, and it is a public contract (`schema/*.json`).

### Scope
- In: finalize `schema/session.schema.json` v1. Only what a rule, run assembly (Spec 023) or history needs:
  ```
  session:   schemaVersion, producer, sessionId, startedAt, endedAt, state, run, environment, executions
  execution: identity, target, attempt, outcome, durationMs, startedAt, timeoutBudget, failure
  failure:   exceptionType, message, stackTrace, site, signature
  ```
- Detailed spec: [`foundations/001-session-schema.md`](foundations/001-session-schema.md).
- In: **versioning** as in Q22: `schemaVersion` is `major.minor` (`"1.0"`), additive only within a major. Readers refuse a newer major and read a newer minor, ignoring unknown fields and enum values.
- In: durations as `…Ms` numbers, not .NET `TimeSpan` strings; camelCase enum values.
- In: **`state`**: `complete | partial`. Spec 023 uses `partial` to spot a crashed shard.
- In: **`run`**: `provider` (`gitHub | gitLab | azureDevOps`), `repository`, `runId`, `runAttempt`, `commitSha` (the commit actually checked out and tested; on GitHub PRs the merge commit), `branch`, `pullRequest { number, baseBranch, headBranch }`. Replaces `pullRequestContext`; no PR author (authorship is detected at check time, Q18, Spec 050). Absent for local runs. No job fields: the job is part of the environment.
- In: **`environment`**: `key` (stored, opaque here; built by Spec 024), `keySource` (`auto | override`), `runnerClass { os, arch, image, pool, tags }`, `job { name, matrixLeg }`, `runner { name, type, cpuCount }`. Only `runnerClass` and `job` go into the key (Q4); `runner` is information. Replaces `environmentInfo`.
- In: **`identity`**: `key`, `keyKind` (`fingerprint | fqn`), `fingerprint`, `fullyQualifiedName`, `concreteClass`, `caseId`, `caseIdSource` (`producer | displayName`), `displayName` (raw, Q13), `assembly`, `source { file, line }`. All values are opaque strings here; Spec 002 defines how `key`, `keyKind` and `caseId` are built. `key` is stored, because history is grouped by it.
- In: **`target`** (optional): the build target of the test binary when one runner runs a test project for several targets (e.g. `net8.0`). Language-neutral and never required; a Python matrix needs nothing here, its interpreter is in `job.matrixLeg`. Spec 024 adds it to the baseline key when present.
- In: **`attempt`** on each execution: `{ number, origin, retryAttribute? }`. `number` is 1-based, counting this test's runs in this job. `origin` is `initial | frameworkRetry | xpingRerun`. SDK-observed retries are `frameworkRetry`; `producer` says who saw them. `xpingRerun` always means the failed tests ran apart from the rest, so XP005 can say "order-dependent". A CI-level re-run is not an origin: it is a new job, recorded as `run.runAttempt`. Evidence is ordered by run attempt → session → origin → number and numbered across a job's sessions (Spec 023 §5.6).
- In: **`timeoutBudget`**: `{ kind: declared, ms }` or `{ kind: infinite }`; absent means unknown.
- In: **failure signature** (owned here; XP005 and Spec 080 consume it): `failure.signature = { version, dialect, hash, quality, exceptionType, site }`, written once when the session is built and never recomputed.
  - `hash`, version 1: what `Xping.Core/Signatures/FailureSignatureFactory` does today, with frames read per stack-trace dialect (`dotnet`, `jvm`, `python`, `javascript`, `go`), so JUnit from any language gets a full signature (details in the spec file). Inputs are timeout-or-not, exception type, the normalized message (`MessageNormaliser`) and the stack frames (method signatures only, no paths or line numbers). SHA-256, first 16 hex characters. The spec writes the algorithm down in prose, with golden fixtures.
  - `dialect` and `quality` (`full | degraded`). A language with no dialect yet gets `dialect: none`, `degraded`, and matches on exception type and message. Signatures compare only within the same version and dialect; adding a dialect doesn't bump the version.
  - `go` exists so Go failures don't all share one signature: gotestsum and go-junit-report write the message `Failed` and no type for every failure (Spec 020 §6.2). It is not Go analysis: no spec plans Go test discovery or Go identity rules.
  - `exceptionType` and `site` are readable copies, so the history projection can say "NullReferenceException in setup" without raw text.
  - Absent when there is nothing to sign. No "unsignable" hash.
  - Compared only within one `version`. A normalizer change bumps the version; stored hashes are never rewritten.
  - Moves to `Xping.Session` so the SDK, the importers and `capture` produce the same hash (netstandard2.0 fallback for `SHA256.HashData`).
- In: **unknown vs absent**: absent means the producer didn't know. Never write placeholders such as `"unknown"`. Explicit values exist only where "none" differs from "unknown" (`timeoutBudget.kind: infinite`).
- In: the session is the **full** model (Q23): raw message and stack trace stay in it. It lives locally and in memory; history stores only a projection (Spec 006).
- In: the schema marks **sensitive fields**: `failure.message`, `failure.stackTrace`, `environment.runner.name`. Every writer that leaves the machine knows what to drop.
- In: **dropped** from the draft (derived, unused or Cloud-era): `quickStatistics`, `statisticsByAssembly`, `assemblies`, `executionId`, `testName`, `endTimeUtc`, `metadata` (categories, tags, custom attributes, description), `testOrchestrationRecord`, `retry` (replaced by `attempt`), `stackTraceOmitted`, `errorMessageHash`, `stackTraceHash`, `failureSiteMember`, `namespace`/`className`/`methodName`, `parameterHash` (now `caseId`), and from the environment `machineName`, `runtimeVersion`, `framework`, `environmentName`, `isCIEnvironment`, `utcOffset`, `timeZoneId`, `customProperties`. Optional fields can come back additively if a rule needs them.
- In: the **`IEvidenceImporter`** contract in `Xping.Evidence` (not `Xping.Session`: the SDK never imports, and every Session type is published API). The importer merges `run` and `environment` field by field: the CLI's context wins, the file fills the gaps. It is a pure, deterministic mapping: identity keys and signatures come from the Session builders, and a session id the file lacks is derived from the file content. A bad file gives a diagnostic, not an exception. Stryker (Spec 068) is not covered.
- In: a minimal **`Diagnostic`** in `Xping.Core`: `{ code (XPDnnn, Q19), severity, message, file?, line? }`. Spec 007 serializes it.
- In: **no backward compatibility** with the pilot SDK's files. Nobody used the pilot, so `LegacySessionImporter` is deleted and a file without a valid `schemaVersion` is invalid input. `sdk-dotnet` moves to this schema instead (Spec 061).
- In: delete the old triage providers that lose their inputs (`ParallelSensitiveProvider`, `TimeSensitiveProvider`, the parts of `RetryProvider` and `FailureModeProvider` that read dropped fields) to keep the build green; record it in Spec 060's inventory.
- Out: SDK writer API (Spec 061), history file layout (Spec 006), importer implementations (020–022), identity and case-ID rules (Spec 002), the environment key algorithm (Spec 024), filling `run` from the provider (Spec 008).
- Starting point: `src/Xping.Session/Models`, `SessionDocument`, draft schema, `Xping.Core/Signatures`.

### Dependencies
None. Feeds 002, 006, 008, 020–024, 060, 080, 082.

### Architectural decisions
- One session per producer invocation: one per input file, one per `capture` re-run attempt (`capture` keeps the first run's imported sessions as they are, Spec 080). Spec 023 assembles the logical run.
- Three values are stored, not recomputed when read: the identity key, the environment key and the failure signature. Raw inputs may be gone (history has no text) or can't be recomputed (`--env` override), and history is grouped by them.
- Stays netstandard2.0 (SDK consumer).

### Complexity
M

### Acceptance Criteria
- `session.schema.json` has no `TODO(spec)`; a test validates the sample files in `samples/` and golden v1 files against it.
- Round-trip: model → v1 JSON → model is lossless.
- A file without a valid `schemaVersion` or with a newer major gives a diagnostic and exit code 2; a newer minor reads, with unknown fields ignored.
- Golden signature fixtures: the same failure with different GUIDs, paths, line numbers and timestamps gets one hash; a different exception type or frame gets another; a non-.NET trace is `degraded`.
- Every sensitive field is marked in the schema; a test lists them so new fields must be classified.
- The importer contract is documented and has a fake implementation used in tests; a fake importer's sessions carry the context's `run` and `environment`, not the file's.
- Build clean with the dropped fields removed from models, builders and the old triage code.

### Risks
- Freezing too early: a field XP005 needs turns up later. Mitigation: additive optional fields are non-breaking (minor version).
- A new field added later without a sensitivity mark leaks into a projection. The classification test above guards it.
- A normalizer bug found after release splits history at the version bump. Mitigation: golden fixtures from real .NET failures before freezing.

### Why separate
Every importer, the history format and every rule depends on it. It must be stable before parallel work starts.

## Spec 002: Test Identity & Name Builder

### Purpose
Define one stable key per test so source, results and history join. History is keyed by it; a wrong key silently corrupts baselines.

### Scope
- In: identity key rules: fingerprint, fingerprint + concrete class (inherited tests), fingerprint + case ID (parameterized), FQN fallback with a warning. The FQN name builder spec (namespace, nested, partial, generic classes, methods). Normalization so JUnit, TRX and Roslyn produce the same FQN. Case-ID derivation from arguments (Q13, below). Attribute matched by name (`TestFingerprint`, `TestFingerprintAttribute`, SDK name).
- In: the fingerprint value (decided, Q2): a new random GUID (v4) per test. `xping fingerprint add` writes the lowercase hyphenated form (`3f2b9c1e-…`). Readers treat the value as an opaque string (ordinal compare after trim), so fingerprints written by hand or by the SDK keep working. An empty value counts as missing.
- In: history continuity at adoption. Tests keyed by FQN before they get a fingerprint keep their history through an FQN → fingerprint alias. `record` writes the alias from the first run where both appear, and `compact` merges the FQN-keyed history into the fingerprint key. The alias shape goes in the history format (Spec 006).
- In: fills the session identity fields that Spec 001 leaves opaque: `key`, `keyKind`, `caseId`, `caseIdSource`. Documents the key format in the schema's description text (no shape change). Replaces the old `fingerprint:parameterHash` mixing and the FQN-hash fallback.
- Detailed spec: [`foundations/002-test-identity.md`](foundations/002-test-identity.md).
- Out: reading fingerprints from source (Spec 012), DLL fallback (Spec 070), integrity rules (Spec 033), the codemod itself (Spec 042).
- Starting point: `Xping.Session/Identity/TestIdentityGenerator` (by type today, must move to by name).

### Dependencies
001.

### Architectural decisions
- Identity lives in `Xping.Session` (shared with the SDK) — one implementation for all producers.
- Random GUIDs, not a hash of the FQN. A re-added test with the same name gets a new identity and clean history, and nobody can compute a value that matches an existing test. The cost is the alias step above. Copy-paste duplicates are caught by XP006 under any scheme.
- Creating a fingerprint is the only step that isn't deterministic. Analysis and verdicts stay deterministic. The codemod takes an injectable generator so its tests are reproducible.
- Agents may add a fresh fingerprint to a new test: a new, unique value does no harm. They must never change or copy an existing one (XP007, XP006). The AGENTS.md text `init` writes says exactly that.
- How display names (`DisplayName`, `TestName`) map back to FQN when only JUnit is available.
- Case ID (decided, Q13). Comes from results, not source (`MemberData`/`TestCaseSource` cases exist only at run time). Order of precedence:
  1. An exact case ID from the producer (SDK, Spec 022) wins.
  2. Otherwise the canonical argument text from the display name: parameter names dropped, numbers in invariant culture, one quote style, whitespace collapsed.
  3. If the name is unsafe, all cases of the method share one method-level key, with a diagnostic. Unsafe means: cut short (`…`, `···`), an argument shown only as a type name (`Customer`), or two cases with the same case ID in one run.
- A coarse key loses precision but never mixes two tests; a wrong case key corrupts history silently. Changed arguments mean a new case with fresh history.

### Complexity
L

### Acceptance Criteria
- A fixture table (in `samples/identity/`) of source snippets + JUnit + TRX names for xUnit, NUnit and MSTest, covering every edge case in pre-spec §7, maps each to the same key, and each source declaration builds the table's fully qualified name. Two documented exceptions get a different key per writer (spec §4.3 step 4, §13): a test a writer reports only by its custom display name, and an argument a writer converts before printing it (xUnit v3 `decimal` from `"10.5"`).
- Key format documented in the session schema.
- Tests without a fingerprint get an FQN key and a diagnostic.
- The same theory case from TRX, every JUnit logger the framework has (JunitXml.TestLogger; xUnit's own too) and a de-DE runner (`10.5` vs `10,5`) gets one case ID for xUnit and NUnit, except an argument the culture or writer converts (spec §13). MSTest can't be read back across cultures (it separates arguments with a bare `,`), so its case IDs are per culture; within a non-invariant culture two numeric cases can print alike and mix across runs (accepted, spec §13).
- Truncated names, type-name-only arguments and in-run collisions fall back to the method-level key with a diagnostic; no two distinct cases ever share a case key.
- Non-GUID fingerprint values (hand-written, SDK) are read and joined like GUIDs.
- A fixture history keyed by FQN, plus one run that shows both FQN and fingerprint, yields one alias covering the FQN runs (the compaction into one baseline with the full run count is tested in Spec 006 on the same fixture).

### Risks
- JUnit loggers for .NET format names differently (`xunit`, `JunitXml.TestLogger`, NUnit's own). Coverage needs real samples.
- Parameterized case IDs from JUnit may be lossy (truncated display strings). Handled by the method-level fallback; such tests get history per method, not per case.

### Why separate
It is the join key for three domains and has many edge cases. It deserves its own fixture suite and review.

## Spec 003: Static Test Facts Contract

### Purpose
The language-neutral model analyzers emit and rules consume. It decouples rules from Roslyn and tree-sitter.

### Scope
- In: model for one test version: identity inputs (FQN parts, fingerprint), location, framework, attributes; assertions (kind, normalized subject, strength level, numeric parameters, expected-value fingerprint); timeouts (source, value); skip state (how, reason); mocks (library, mocked type, variable, partial flag, configured returns); real constructions (type, variable); value origin of each assertion subject (mock return, real call, literal, unknown); a class-under-test guess with confidence (Q10); inline suppression comments; a body hash (exact equality) and the body's **token shingles** for similarity (Q11): tokens without comments or whitespace, local variable names normalized, type and member names and literals kept, in overlapping runs of 4. The analyzer produces the tokens; comparing them is language-neutral.
- In: model for a file pair (old/new) and a change set result: per file, the tests on each side.
- In: JSON serialization, so facts can be stored as fixtures and dumped by batch mode.
- In: an `IStaticAnalyzer` contract (one file pair → facts, so analyzers don't wait for Spec 011).
- Detailed spec: [`foundations/003-static-test-facts.md`](foundations/003-static-test-facts.md). It drops the raw `attributes` list (no rule reads it) and settles subjects (root + aspect, so a count check compares with its collection), numeric parameter direction, unrecognized assertions, disabled tests and files that couldn't be analyzed.
- Out: pairing old and new tests (Spec 017), any extraction logic.

### Dependencies
002 (identity inputs).

### Architectural decisions
- **Assertion strength (Q9, decided).** Four language-neutral levels:
  - 4 Exact: full value, exact type, exact count (`Equal`, `BeEquivalentTo`, `Throws<T>`, `Times.Once`).
  - 3 Bounded: range or partial match (`InRange`, `Contains`, `StartsWith`, `BeApproximately`, regex).
  - 2 Shape: exists or has the right type (`NotNull`, `NotEmpty`, `IsType`, `ThrowsAny`, `Times.AtLeastOnce`).
  - 1 Trivial: can't fail (`Assert.True(true)`, an assertion on a constant).
- Each assertion carries its **subject**: the normalized expression it checks (`fee`, `items`, the throwing call). Levels are only compared between assertions on the same subject.
- **Numeric parameters** (tolerance, precision, `Times.Exactly(n)`) are kept as numbers so rules compare them as ratios, like timeouts.
- An **expected-value fingerprint** (normalized literal or expression) lets a rule see "same strength, different expected value" (Q17).
- Raw syntax (decided in the spec file): normalized facts plus a span and a short source text per fact, for messages only.
- Internal contract (not public): may change freely, but JSON shape is versioned for fixtures.

### Complexity
M

### Acceptance Criteria
- Model and JSON form documented; fixtures for the three worked examples of pre-spec §4 written by hand.
- Hand-written facts for the four Q9 examples (exact → positive, count → not empty, `Throws<T>` → `ThrowsAny`, tolerance 0.001 → 0.5).
- Rules (Specs 028–031) can be unit-tested from these fixtures alone.

### Risks
- Model too C#-specific; tree-sitter languages need concepts it lacks (pytest fixtures, Jest `expect`). Review with one non-C# example before freezing.

### Why separate
It is the seam that lets five analyzer specs and four rule specs run in parallel.

## Spec 004: Findings Model & Rule Contract

### Purpose
Define what a rule is, what it receives and what it returns, so rules stay small, independent and auditable (pre-spec §3).

### Scope
- In: `Finding` (rule ID, subject (test or file), location(s) with base/head side, message, evidence items (`data` for agents, `text` for people, a `source`), detection confidence, history confidence, an optional level ceiling, stable finding ID); the rule title lives in rule metadata.
- In: `IRule` contract: descriptor, inputs each marked required or optional (replaces "needs history"); a rule context giving read-only access to inputs. Inputs owned by unwritten specs (017 test changes, 011 changed files, 023 run, 006/025 baselines, 008 PR text, 033 fingerprint search) get a minimal shape here; the owning spec refines it.
- Detailed spec: [`foundations/004-findings-and-rule-contract.md`](foundations/004-findings-and-rule-contract.md).
- In: rule IDs (Q19, decided): flat sequential `XPnnn`, never reused or renumbered; the number only says when a rule was added. Grouping comes from a `category` in rule metadata, not from ID ranges. Allocation: XP001–XP004 `weakening`, XP005 `triage`, XP006 `fingerprint-duplicated`, XP007 `fingerprint-changed`, XP008 `fingerprint-missing` (category `fingerprint`), XP009 `expectation-changed` (category `review`, Q17), XP010 `pipeline-weakened` (category `pipeline`, Q27). A later fingerprint rule takes the next free number (e.g. XP016) with category `fingerprint`.
- In: rule metadata: ID, slug, category, default level, and a `levelLocked` flag for rules whose level config can't change (XP005, Q20). The ID is the only key in config and suppressions; the slug appears only in output and docs.
- In: diagnostics (tool messages such as "fingerprint must be a string literal" or "unsafe case name") use their own prefix `XPDnnn`: never findings, never blocking, never suppressible, and they don't use up rule IDs.
- In: deterministic ordering of findings.
- Out: engine (Spec 018), policy (Spec 019).
- Starting point: `Xping.Core/Rules/RuleIds.cs`; `Triage/Model/Finding` (old flaky finding, different shape).

### Dependencies
001, 002, 003. (It also defines placeholder input shapes that later specs own and refine; see Scope.)

### Architectural decisions
- XP005 is a finding (decided in the spec file): its verdict is the message plus a `triageVerdict` evidence item, so one pipeline.
- Stable finding ID (decided): rule + subject key + an optional rule discriminator, no positions. Used by Code Quality, SARIF and the PR comment; not by suppressions (they key on rule ID + test or path) and not by a baseline mode (there is none).
- Confidence (decided): two fields, detection confidence (`high | medium`) and history confidence (level + runs, thresholds from Spec 025).
- **History never lowers a finding (Q7, decided).** A rule decides whether it fires, and at what level, from the diff and the current results only. History adds evidence items, verdict text and confidence, nothing else. Poisoned history can then change wording at most.

### Complexity
M

### Acceptance Criteria
- Contract documented; a sample no-op rule compiles and runs through a test harness.
- Same inputs give byte-identical findings order.
- History-invariance test, run for every rule: the same diff and results with no history, normal history and adversarial history (fixtures) give the same findings at the same levels; only evidence differs.

### Risks
- Getting the finding ID wrong breaks Code Quality and SARIF matching across runs (suppressions don't use it). Test it against renames, moves and keys shared by two tests.

### Why separate
All rules, policy and reporters depend on it; it is pure model with no IO.

## Spec 005: Configuration `.xping.yml` v1

### Purpose
One file controls policy, suppressions, inputs and history. Part of the user contract.

### Scope
- In: JSON schema for `.xping.yml` (`schema/config.schema.json`), loader, validation errors with line numbers, defaults when the file is absent, precedence (CLI option > file > default).
- In: sections: `policy` (default, per category (`policy.categories.fingerprint: warn`, Q19), per rule, and an `agents` overlay that can only raise levels, Q18), `suppressions` (path/test/rule with mandatory reason), `results` globs, `history` (ref, retention, `window` (default 100, Q14), `failureMessages: none | excerpt`), `analysis` (test project globs, production path globs, snapshot globs for XP009, Q17), `overrides` (path-scoped policy, Q25).
- In: monorepos (Q25, decided): one `.xping.yml` at the repo root, nowhere else. Per-project policy goes in `overrides` (`paths` globs + `policy`). A `.xping.yml` below the root is ignored with a diagnostic, so nobody can escape the root policy by adding a file in their folder; CODEOWNERS on the root file covers every policy change.
- Out: policy evaluation (Spec 019).
- Starting point: `samples/.xping.yml` draft.
- Detailed spec: [`foundations/005-config.md`](foundations/005-config.md). It adds `schemaVersion` (unknown keys are errors, warnings only in a newer minor), `capture.rerunCommand` (Spec 081), and a base-vs-head rule for PRs: policy is the stricter of both sides, history/analysis come from base, results, capture and `test` suppressions from head (not for a deleted test), `path` suppressions only once merged (non-test files have no inline suppression). `analysis.*` globs never take a role from a built-in test, pipeline, test-config or build file; snapshots win over `tests` globs. Hostile YAML (deep nesting) is refused before parsing. `check` has no `--history-ref`. It drops the `--config` option (root file only) and the environment key override (`--env` only) and leaves extra attribute names, assertion libraries, agent patterns and confidence thresholds out of v1.

### Dependencies
004 (rule IDs, policy levels).

### Architectural decisions
- YAML library choice (new dependency, needs a reason in the PR).
- Strict (unknown keys = error) vs lenient. Proposed: error, since typos in policy silently disable blocking.

### Complexity
M

### Acceptance Criteria
- Schema published under `schema/`, sample validates, invalid samples give exit code 2 with a clear message.
- Schema describes every property, so Spec 046 can generate the reference page.

### Risks
- Resolved: the agent overlay's shape doesn't depend on Spec 050; it applies when Spec 050 says `agent`.

### Why separate
Read by `check`, `record`, `compact`, `backfill`, `capture`, `history verify` and `stats` (Spec 005 §10); `init` writes it. Public contract with its own schema.

## Spec 006: History Format v1 & Store Contract

### Purpose
Fix the on-disk format of `xping-history` and the `IHistoryStore` contract. It is a public contract teams will query (pre-spec §5).

### Scope
- In: finalize `schema/history.schema.json`: `meta.json`, plain-JSON run files (`runs/<sha>-<runid>-<jobattempt>-<hash>.json`), `stats/state.json` and stats shards `stats/tests/<xx>.json` (per test identity, environment key and target: lifetime counters and the rolling window, Q14).
- In: run file content (Q23, decided): a **slim projection** of the session per execution: identity key, outcome, duration, attempts, timeout budget, failure signature, environment key. Outcome per run (Q16): `pass`, `fail` (the final attempt failed) or `flaky` (failed, then passed on a re-run); each attempt keeps its origin, duration and failure signature. No raw messages, stack traces or runner names. Raw text stays in CI logs and artifacts, which have their own access rules and secret masking.
- In: opt-in excerpt (`history.failureMessages: excerpt` in `.xping.yml`): for failures only, the normalized message (numbers, GUIDs, paths stripped), cut to ~200 characters, after a secret-pattern redaction pass. Default `none`.
- In: run file naming, uniqueness (re-runs of the same pipeline; several jobs recording the same commit in a monorepo, Q25), immutability.
- In: one history branch per repo, monorepos included (Q25). Test keys are unique across projects and environment keys include the job identity (Q4), so projects don't mix. A run file holds only the tests that ran: a missing test means "not run", never "skipped" or "deleted".
- In: the FQN → fingerprint alias that carries history over when a test gets a fingerprint (Spec 002 §8, Q2): stored with the run where it was first seen; only earlier FQN runs are re-keyed; ambiguous aliases are not applied. Executions marked `identity.indistinct` (Spec 002 §7) are not recorded.
- In: compaction semantics (decided, Q14). Per test identity and environment key, `stats/` holds two parts:
  - **Lifetime counters**, exact and never pruned: runs, flaky runs, final failures (first-attempt failures = flaky + final, no separate counter), runs since last failure (flaky counts as a failure), first seen, last failure. All are sums or min/max, so they merge exactly.
  - **Rolling window**: the last N executions (outcome, duration, attempts), N = 100 by default (`history.window` in `.xping.yml`). By count, not days, so nightly and per-commit tests get the same evidence. Durations and recent failure rates come only from the window.
  - A compaction cursor (the last run folded in), so readers add raw runs newer than the cursor.
- Raw run files older than retention are deleted; their numbers live on in the counters, and the files stay in git history.
- In: `IHistoryStore` contract: read stats, list/read runs, append run, write stats; concurrency guarantees each method must provide.
- Out: git implementation (Spec 026), statistics math (Spec 025).
- Detailed spec: [`foundations/006-history-format.md`](foundations/006-history-format.md). It picks plain JSON (git compresses and delta-packs; gzip would block that), flat run file names that depend only on the job, stats sharded by declaration-key hash, a `folded` list as the compaction cursor, run order by start time with a 6 h settle before folding, and a projection that drops `skipped`/`notExecuted`/`inconclusive` and the runner name. It takes the fold (counters, window, aliases, retention) from Spec 025, so `compact`, `check` and `history verify` share one implementation, and adds `target` to the stats key and a nullable window duration.

### Dependencies
001, 002, 004 (`IBaselineSource`, `DeclarationKey`). Environment keys are opaque here, so it doesn't wait for the environment-key algorithm.

### Architectural decisions
- Decided (detailed spec §13): 256 stats shards by declaration-key hash; only `compact` writes `stats/`, `record` only adds run files; plain JSON for every store (no gzip, JSONL or SQLite).
- Job attempt and job start time aren't in the session (Spec 001 §3.2); the caller passes them to the projection (`RunProjectionOptions.Job`, from Spec 008).

### Complexity
M

### Acceptance Criteria
- Schema complete, sample history tree in `samples/history/` validates.
- Documented size estimate for 5 000 tests × 3 environments × 1 year, counting git history (pruned files stay in it). Window of 100 = 1.5 M samples; decide sharding from the measured size.
- A fixture with 450 runs and 30-day retention keeps "0 failures in 450 runs" after pruning.
- A projection test: a session full of planted secrets, paths and machine names produces a run file containing none of them; with `excerpt`, only the redacted, cut message appears.
- Reader rejects newer versions, ignores unknown properties.
- `samples/identity/history/` (five FQN-keyed runs, then one fingerprinted run) compacts into one fingerprint-keyed baseline with six runs (Spec 002 §8).

### Risks
- Underestimating stats size; the history stage (fetch + read) has a 7 s target in the 30 s budget (Q24, Spec 038).

### Why separate
Public contract with a different change cadence than code. Store implementations and baseline math depend on it.

## Spec 007: Check Result & Machine Output Contract (`--format json` v1)

### Purpose
One model (`CheckResult`) that all reporters consume, and a stable, versioned JSON for agents (R9, AGENTS.md CLI contract).

### Scope
- In: `CheckResult`: inputs summary (base/head, result files, history available + confidence), findings after policy, suppressed findings, diagnostics (warnings like "no fingerprint"), outcome (pass/warn/block), timing.
- In: `schema/check-result.schema.json`, `--format` values list.
- In: versioning (Q22, decided). `schemaVersion` is `major.minor`.
  - Within a major: additions only (optional fields, rule IDs, evidence kinds, enum values, diagnostics); the minor goes up. Readers ignore unknown fields and evidence kinds and accept unknown enum values.
  - Removing, renaming or retyping a field, or changing what a field means, is a new major and a new schema file, shipped only with a CLI major version. The CLI writes only the latest major.
  - Every finding carries generic fields that are enough to show it: `ruleId`, `slug`, `category`, `level`, `message`, `locations` (may be empty: XP005 on a test with no source file, Spec 004 §4.2). Rule-specific numbers go in `evidence[].data` keyed by `kind`, so an old reader can show a rule it doesn't know.
- In: the `IReporter` contract.
- In: `CheckResult` JSON is self-contained, so `xping comment --from` (Spec 051) can render the comment from the file alone. Readers treat a file from another job as untrusted.
- Out: the reporters themselves (Specs 034–037).
- Detailed spec: [`foundations/007-check-result.md`](foundations/007-check-result.md). It owns the shapes Spec 019 fills (`ResolvedFinding`, `PolicySummary`, outcome), writes a result with `outcome: error` on exit 2 and 70, reads untrusted files with a tolerant `CheckResultReader`, and adds a compatibility test for every `schema/*.json`.

### Dependencies
004, 005; 006 for `history.schema.json` (compatibility baseline).

Owns `RunEvent`, which 008 uses.

### Architectural decisions
- How much evidence to include (raw numbers for agents vs prose for humans). Proposed: both, prose derived from data.
- Same schema for `--local` and CI.

### Complexity
S

### Acceptance Criteria
- Schema published; a golden JSON for each worked example of pre-spec §4.
- A schema-compatibility test compares the schema with the last released one and fails on anything that isn't an addition, or on an addition without a minor bump (Q22).
- A v1.0 reader fixture reads a later-minor golden with an unknown rule and evidence kind and still shows its message, level and location.
- Reporter contract has a fake used in CLI tests.

### Risks
- Agents parse prose instead of data if data is missing. Keep all numbers structured.

### Why separate
Decouples five reporters and the agent skill from the rules pipeline.

## Spec 008: CI Provider Context Contract

### Purpose
One contract for everything Xping needs from the CI environment, so `check`, `record`, reporters and backfill don't read env vars themselves.

### Scope
- In: `ProviderContext`: provider, event kind (PR / default-branch push / scheduled / local), repo ref, PR/MR id, base and head SHA, default branch name, is-fork, token availability, run id + attempt, job-level attempt, job start time and run start time (history file name and order, Spec 006 §5.1; the job start may need one provider API call), runner info, job/matrix identity; PR title and description (Q28; commit messages in the diff range are Spec 011's); the GitHub PR author for Spec 050. PR text is untrusted data: matched and quoted, never interpreted.
- In: capability flags (can comment, can write summary, can push history).
- In: fills the session's `run` block and the provider parts of `environment` (Spec 001) through the importer context. The CLI's values win for `run`; for `environment` a file's own wins whole (it was written in the job that ran the tests), and `--env` sets only the leg and the key, on the context's and on files of the same job (Spec 024 §7).
- In: `ICiProviderAdapter`: context detection, secrets, API lookups; the minimal `IBackfillSource`. Later specs add their own members.
- In (folded from Spec 059): env and event-file readers for all three providers, each in its own provider project; the old detectors (`IEnvironmentDetector`, `IPullRequestContextDetector`, `EnvironmentInfo`, `PullRequestContext`) deleted.
- Out: the provider API calls (job start time, Azure DevOps default branch and PR text; Specs 047, 048), comment client, summary writer and push credentials (Specs 035, 036, 026), commit messages (Spec 011).
- Detailed spec: [`foundations/008-provider-context.md`](foundations/008-provider-context.md). Context read from env and the GitHub event file only (pure); API lookups separate and opt-in per command; run kinds incl. merge queue and `workflow_run`; capabilities carry a reason; tokens from env only, never in the context.

### Dependencies
001 (the `run` and `environment` shapes it fills).

### Architectural decisions
- Adapter selection: auto-detect from env, override by `--provider`.
- How tokens are passed (env only; never on the command line, never logged — reuse `Redaction`).

### Complexity
M (S before Spec 059 was folded in)

### Acceptance Criteria
- Contract documented; a fake adapter drives `check` tests.
- Each field marked with which providers can fill it.

### Risks
- A provider lacks a field (default branch on Azure DevOps without the API); contract must allow "unknown", and history writes refuse on unknown.

### Why separate
Three adapters and four commands depend on it; it can be fixed now while adapters come much later.

## Spec 009: Spike — Roslyn Analysis Performance

### Purpose
The pre-spec names Roslyn performance the biggest technical risk (§11.5). Specs 002 and 003 already assume syntax-only analysis; confirm it fits the budget and count where it falls short.

### Scope
- In: time-boxed (≤ 2 days, in priority order with an early exit) harness, outside `src/` and the solution (`spikes/009-roslyn-perf/`): parse test files with syntax trees only on 4–5 public .NET repos (spec §3) covering xUnit/NUnit/MSTest, fluent assertions, Moq/NSubstitute, a ≥ 20 000-test repo and a product-shaped one. Cold process, 2 CPUs, published like the CLI (`Xping.Cli.csproj` settings).
- In: both sides of Q24's typical PR (15 test files, 25 production files) plus the identity scan over every test file (Q12 amendment); the last 50 real PRs replayed warm from local git history for the size distribution.
- In: a census of patterns syntax can't resolve (`using static`, global usings and aliases, non-literal timeouts, tests under `#if`); a preprocessor-symbol policy for Spec 012 (P1 vs P4; P2 only if P4 loses over 1 % or misreads over 1 % as live).
- In: written decision record with numbers.
- Out: production code; precision (Spec 065); binlog reading; semantic-model cost (Spec 071); cross-file helpers and same-named types (Spec 065's `needsSemantics`).
- Detailed spec: [`foundations/009-roslyn-performance-spike.md`](foundations/009-roslyn-performance-spike.md). The record is §11 of that file, not a separate `decisions/` folder. The identity scan counts in the analysis stage (Spec 038).

### Dependencies
None.

### Architectural decisions
- Syntax-only (the default from 002/003) confirmed or refuted by a pass bar and the census; semantic not costed here (Spec 071 measures its own). Outcome constrains Specs 012–016.
- Outcome (2026-12-03, spec §11): syntax-only confirmed. Typical PR plus a ~5 000-test identity scan p95 2.1 s cold on 2 CPUs, 7.2 s on a 41 000-test repo, peak 270 MB. Every census item under 5 % except Shouldly from a csproj `<Using>` in one repo, which Spec 013 matches by name. Preprocessor policy P4. Roslyn 5.12.0.

### Complexity
S

### Acceptance Criteria
- Decision record (§11 of the spec file) with measurements and a recommendation.
- p95 analysis time for the typical PR plus identity scan stated; pass bar: ≤ 10 s on a ~5 000-test repo, ≤ 15 s on the ≥ 20 000-test repo, ≤ 1 GB peak.
- A preprocessor-symbol policy picked for Spec 012.

### Risks
- Repos chosen are not representative of the target customer (12-person .NET team); the product-shaped repo is reported separately.

### Why separate
A research task with a decision as output; it gates the analyzer design.

## Spec 010: Spike — History Ref Across Providers

### Purpose
Verify the default history branch `xping-history` (decided, Q15) on all three providers: the Q7 writer-credential defence, CI-trigger exclusion, the read path and clone growth (pre-spec §5, §11.7).

### Scope
- In: on throwaway test repos on GitHub.com, GitLab (gitlab.com, Free settings and a Premium trial; self-managed CE was planned but no instance was available, so it is untested) and Azure DevOps Services: two writer-credential candidates per provider (GitHub App token or deploy key; project access token or deploy key; service-user PAT or Entra service principal), each checked against PR jobs, non-default-branch pipelines, forks and default-branch-context runs (`pull_request_target`, other protected branches, classic pipelines). The choice picks token or deploy key per provider (Spec 008 §7).
- In: does a history push trigger CI (incl. GitLab external CI config paths and Azure DevOps classic pipelines); does `[skip ci]` stop it.
- In: read path: `--depth=1`, a blobless fetch (`--filter=blob:none`), one batched fetch of named blobs (Spec 006 §12); five parallel writers; whether default CI checkouts download the branch; the credential a PR job has to read the ref, incl. GitLab fork pipelines (which run in the fork); git versions on hosted runners.
- In: size, on a year of generated history (Spec 006 §12's scenario, Spec 006 phase 4's generator with the real fold): fresh clone growth, the negative refspec (`^refs/heads/xping-history`, git ≥ 2.29) at clone time and in existing clones, `check`'s blobless read, the full fetch `history verify` needs (Spec 084).
- In: the minimal permissions per job and provider (feeds Spec 043 and docs).
- Out: store implementation (Spec 026); GitHub Enterprise Server and Azure DevOps Server.
- Detailed spec: [`foundations/010-history-ref-spike.md`](foundations/010-history-ref-spike.md). The record is §11 of that file. Spec 026 reads history from the repository Spec 008 names, not the checkout's `origin`.

### Dependencies
None.

### Architectural decisions
- Default (decided, Q15): orphan branch `xping-history`, configurable via `history.ref`. A custom ref (`refs/xping/history`) was rejected: GitHub rulesets and GitLab protected branches cover branches and tags only, and ADO may not accept it, so the Q7 writer-credential defence would not hold. The cost is clone size, measured here.
- Writer credential per provider: among candidates passing every must trust check, the one passing the most should checks, then a short-lived or secret-free credential over a never-expiring stored secret, then the fewest setup steps; on a tie, a token over HTTPS (spec §5). Chosen: GitHub App (G1), GitLab project access token on Premium (L1; Free unprotected), Azure DevOps Entra service principal (A2).

### Complexity
S

### Acceptance Criteria
- Decision record (§11 of the spec file): a provider × check table, the chosen writer credential and setup steps per provider, the permissions table.
- Pass bar: `check`'s blobless read (`--depth=1` where a provider has no partial clone) p95 ≤ 5 s (3 s until FU-006-0001) and ≤ 20 MB per provider; a year of history adds ≤ 1 GB to a fresh clone. A failure of either picks a Spec 006 §12 fallback. Result (spec §11.5): the read fails on latency, not bytes, and the year lands on 1 GB; the maintainer chose to record both and hand the fix to FU-006-0001, which is done: the read is 3.4–4.6 s at p95 at worst per provider and the year 863 MB, both inside the bar. With the negative refspec the branch adds < 1 MB; if not, the docs say the refspec doesn't help on that provider.

### Risks
- GitLab job-token push varies by version; the result may be "needs a project access token".
- Some defences may need a paid plan (private-repo rulesets and environments on GitHub, project access tokens on gitlab.com); the record says which and Spec 043 warns.

### Why separate
Needs real provider accounts, not code; output is a decision others depend on.

---

# 2. Core Platform Capabilities

## Spec 011: Git Change Set

### Purpose
Produce the list of changed files and both versions of each file, cheaply, on shallow clones.

### Scope
- In: base selection (a PR or merge-queue run with no base is exit 2, never an empty diff): `--base`, else the provider's merge commit's first parent (GitHub and Azure DevOps PR merges, GitLab merged results), else Spec 008's `DiffBase` (a SHA, or only a target ref on Azure DevOps); then `git merge-base`, deepening a shallow CI clone in three bounded rounds (100, 400, 1 600 commits), else exit 2 with a checkout hint. The merge base is the base side of files, base config (Spec 005 §10) and `inputs.base.sha`. Checking the provider's `CommitSha` against `HEAD` (warning, HEAD wins).
- In: one `git diff --raw -z` with rename detection, no copy detection (a copy is an add; Spec 003's `copied` status goes); file status (added, modified, deleted, renamed); a rename across languages split into delete + add; symlinks, submodules and mode-only changes dropped; blob contents in one `git cat-file --batch`.
- In: local mode (Q21): every tracked change since the merge base with `origin/<default>` (from `origin/HEAD`) or `--base`, plus untracked files classified as tests; gitignored files never. No fetch in local or batch mode.
- In: commits in the diff range (Q28), in CI and `--local`: messages for Spec 004's `PullRequestText` (Spec 008 gives only the PR title and description), author and committer emails and `Co-authored-by` addresses for Spec 050: up to 250, first parent, no merges, oldest first.
- In: classification of files: language by extension; built-in test (analyzed language + test folder segment or test file name), pipeline, test-config and build files for XP010 (Q27). Config globs fit into a fixed role order (Spec 005 §6.5): built-in test → pipeline/test-config/build → snapshot → `analysis.tests` → production → other, from the base side's `analysis`. The built-in test rule names only source files in an analyzed language (a registered analyzer's), never by folder alone, so a snapshot is never a built-in test. A moved file takes the stricter role of its two sides. The same classifier serves the identity scan (Spec 012).
- In: text only for files a stage reads (tests, production in analyzed languages, pipeline, test config, build); binary, over 1 MiB and over the 500-file cap get `SourceFilePair.Omitted` and analysis reports them as not analyzed (XPD008). BOM decoding, CRLF to LF.
- In: one `GitRunner` in `Xping.Core/Git` (fixed config, no external diff or textconv, no prompts, timeouts); `GitWorkspace` and Spec 026 use it. XPD022–XPD025.
- Out: analysis of contents; wiring into `check` (Spec 038).
- Detailed spec: [`core/011-git-change-set.md`](core/011-git-change-set.md).

### Dependencies
003, 004, 005 (path globs; can start with defaults), 008 (the `DiffBase` and `CommitSha` it reads).

### Architectural decisions
- Shell out to `git` (pre-spec §9) — no libgit2.
- Deepen strategy (decided): three rounds by commit count, not time, so the result is reproducible; then exit 2.
- `git merge-base` then `git diff M H` instead of `git diff --merge-base`: same diff, and the merge base's SHA is known.

### Complexity
M

### Acceptance Criteria
- Tests run against throwaway git repos created in the test (no network, `file://` remotes): renames, deletes, binary files, shallow clone with missing merge base, a depth-1 PR merge checkout, CRLF, local mode.
- Total time on a 40-file diff < 1 s locally.

### Risks
- Huge diffs (generated files) blow the budget — a file cap skips the extra files with a diagnostic (Q24); git stage target 3 s.
- Fetching by SHA works on Azure Repos; it refuses `--deepen`, so deepening uses `--depth` (Spec 048 §16).

### Why separate
Pure IO module used by `check`, `--local`, batch mode and the fingerprint codemod.

## Spec 012: C# Test Discovery & Fingerprint Reading

### Purpose
Find test methods in C# files and read their identity inputs, from syntax trees only.

### Scope
- In: detect tests for xUnit (v2/v3), NUnit, MSTest by attribute name (a reviewable data table, incl. well-known extension attributes such as `SkippableFact`); build FQN parts per Spec 002 (partial, nested, generic, file-scoped namespaces); read `[TestFingerprint]` by name and the `// xping:fp` comment marker; resolve inheritance to concrete classes across files (base names in C#'s lookup order, unique and in scope, else not followed).
- In: emit the identity part of Spec 003 facts, plus each test's span, body tokens and inline suppressions (no other spec owned them for C#).
- In: the **identity scan** (Q12 amendment): parse every tracked or untracked-not-ignored file Spec 011's classifier calls a test (§6), from the working tree, once per `record`/`check` that has TRX or JUnit inputs, and build the Spec 002 `IFingerprintLookup` (run name → fingerprint and declaring FQN, one entry per concrete class for inherited tests, unfingerprinted tests included so ambiguity is seen), so TRX and JUnit executions get fingerprint keys. Syntax only; counts in the analysis stage (Spec 038): inside its 10 s target on a typical repo, and within 1.5× (15 s) on a 20 000-test repo (measured by Spec 009).
- Out: assertion/timeout/skip/mock extraction (Specs 013–016); disabled tests (Spec 015); wiring into commands (Specs 038, 040).
- Detailed spec: [`core/012-csharp-test-discovery.md`](core/012-csharp-test-discovery.md).
- Starting point: `CSharpTestAnalyzer` stub.

### Dependencies
002, 003, 009, 011.

### Architectural decisions
- Framework detection by attribute names only (no references), matching the by-name rule. `[Theory]` is NUnit only with an NUnit signal in the file.
- Fingerprints are read from the first positional argument, a string literal with no escapes (the value appears verbatim in the source). A non-literal argument (`[TestFingerprint(Fingerprints.Checkout)]`) gets XPD026 "fingerprint must be a string literal" and the test counts as unfingerprinted. This keeps the Spec 033 text lookup sound (Q12).
- Preprocessor symbols (P4, confirmed by Spec 009): parse with none, and again with every symbol the file's `#if`s name; a test active in either tree counts. Files with syntax errors are not analyzed.
- `FingerprintEntry.Fingerprint` becomes nullable (Spec 002 §6.3), so an unfingerprinted declaration of the same run name makes it ambiguous.
- Diagnostics (XPD007, XPD026) only for the new side of changed files; the scan reports only XPD027 (files skipped or unparsable).

### Complexity
M

### Acceptance Criteria
- Scanning Spec 002's `samples/identity/` sources gives every recovered `cases.json` run name its declaring FQN (overloads: two entries, so no fingerprint).
- Fixture suite in `samples/discovery/` with one folder per framework and per edge case in pre-spec §7 (fingerprints, markers, cross-file and ambiguous inheritance, `#if`, parse errors).
- The analyzer reproduces the identity part, span, body and suppressions of every C# `samples/facts/` fixture.

### Risks
- Custom test attributes (project-specific `[IntegrationTest]`) are missed. Extra names in config are not in config v1 (Spec 005 §6.7); add the key when a team asks.
- Base classes the scan can't see (packages, project-level `<Using>`) leave inherited tests FQN-keyed.

### Why separate
It is the identity half of the analyzer; extraction specs build on its test list.

## Spec 013: C# Assertion Extraction

### Purpose
List the assertions in each test with their matcher strength, so XP001 can see removals and weakening.

### Scope
- In: xUnit `Assert.*`, NUnit classic + constraint model, MSTest `Assert`/`CollectionAssert`/`StringAssert` (and `[ExpectedException]`), FluentAssertions/AwesomeAssertions chains, Shouldly; mock verification (Moq `Verify`, NSubstitute `Received`, FakeItEasy `MustHaveHappened`), which Spec 003's `calls` aspect needs and no other spec owned; assertions in local helper methods (same file, one level); `Assert.Throws` variants.
- In: the method → level mapping as a **reviewable data table per library** (embedded data file, not code): xUnit, NUnit, MSTest, FluentAssertions/AwesomeAssertions, Shouldly, Moq, NSubstitute, FakeItEasy. Each row: method or chain, level, which argument is the subject, which are numeric parameters, which is the expected value.
- In: subject extraction: the actual-value argument; for boolean asserts (`Assert.True(fee > 0)`) the operand of the comparison; for fluent chains the receiver of `.Should()`.
- In: the level rules every language follows (negative checks, `Exception` throws, not-empty and at-least-once spellings).
- Out: custom assertion libraries (no config list in v1, Spec 005 §6.7); cross-file helper resolution. Snapshot libraries (Verify, Snapshooter) are recognized but have no rows: they count, never compare.
- Detailed spec: [`core/013-csharp-assertion-extraction.md`](core/013-csharp-assertion-extraction.md).

### Dependencies
003, 009, 012.

### Architectural decisions
- How to count assertions inside loops and helpers: decided in Spec 003 §3.3 (once per loop, once per helper call site). A helper's subjects are written in the caller's terms (parameters replaced by arguments); a deeper or overloaded same-file helper is a helper call (count unknown).
- `try/catch`: an assertion is swallowed only by a clause with no filter that catches it (no type, `Exception`, or the library's exception) and neither throws nor asserts.
- Subject normalization: strict. Trivia, `this.`, parentheses and `!` dropped; `?.` and local names kept; a fixed count-member list folds `items.Count` into `items`; `result.Fee` and a local copied from it are different subjects.
- Overloads are told apart by argument syntax (literal kinds); two matching rows make the call unrecognized. Libraries are found by name: the framework's own `Assert` by the test's framework, Moq and NSubstitute only with their `using` in the file. Imports from other files are not seen (Spec 009's census: under 0.2 % of tests).

### Complexity
L

### Acceptance Criteria
- Per library: fixture pairs (before/after) with expected facts.
- A test checks that every table row is used by at least one fixture, and that an unknown method gives "unrecognized", never a guessed level.
- Unknown call patterns produce "unrecognized assertion" facts, not silence.
- The analyzer reproduces the assertions and helper calls of every C# `samples/facts/` fixture (after the corrections the spec lists).

### Risks
- The long tail of assertion styles drives false positives in XP001 — the main precision risk.
- `global using static Xunit.Assert` and other imports in other files are invisible to a one-file analyzer.

### Why separate
Largest analyzer piece; one library per sub-task, testable in isolation.

## Spec 014: C# Timeout Extraction

### Purpose
Find every way a test limits time, with values, so XP002 can compare.

### Scope
- In: framework timeouts (xUnit `[Fact(Timeout=)]`, NUnit `[Timeout]`/`[CancelAfter]`/`[MaxTime]`, MSTest `[Timeout]`), `CancellationTokenSource(TimeSpan)` and `CancelAfter`, `.WaitAsync(TimeSpan)`, blocking waits with a limit (`Wait`, `WaitOne`, `WaitAll`), `Task.Delay` races, stopwatch-based assertions (`elapsed < 250ms`), completion checks (`CompleteWithin`, `Should.CompleteIn`), polling limits (NUnit `.After`, `NotThrowAfter`), `TimeSpan.From*` constants and same-file constants (locals, `const` and `readonly` fields, get-only properties).
- In: the patterns as one reviewable data table, as Spec 013's.
- Out: values from config files or environment at runtime; timeouts set on the code under test (`client.Timeout = …`); project polling helpers.
- No starting point in code: `TimeoutBudgetSource` was deleted by Spec 001, and the session's runtime `timeoutBudget` is not read by XP002 in v1 (Spec 029).
- Detailed spec: [`core/014-csharp-timeout-extraction.md`](core/014-csharp-timeout-extraction.md).

### Dependencies
003, 009, 012; phase 2 (elapsed assertions, helpers): 013.

### Architectural decisions
- "Unbounded" vs "unknown": decided in Spec 003 §3.6 (`infinite`, `unresolved`; no timeout is an empty list). What counts as infinite is per API: `-1` for the BCL, `≤ 0` for xUnit and NUnit attributes, `TestTimeout.Infinite` for MSTest; the `Timeout.Infinite*` names fold to their values; other negatives and MSTest's `≤ 0` are `unresolved`; zero is a real limit for waits.
- New open-set sources `wait` (blocking waits) and `polling` (Spec 003 §3.6 updated).
- An elapsed-time assertion is both a Spec 013 assertion and a timeout; XP002 owns its upper bound (Spec 028 skips it by span and subject; Spec 003 `timeout.subject`).

### Complexity
M

### Acceptance Criteria
- Fixtures for the slow-runner example (250 ms → 2 s) and each pattern above; values normalized to milliseconds.
- A test checks that every table row is used by a fixture.
- The analyzer reproduces the timeouts of every C# `samples/facts/` fixture.

### Risks
- Constant folding beyond literals needs semantics; keep a "could not resolve" fact.
- A limit moved where syntax can't see it (deeper helper, other file, setup) reads as removed.

### Why separate
Independent extractor with its own pattern catalogue; XP002 depends only on it.

## Spec 015: C# Skip & Disabled-Test Extraction

### Purpose
Detect tests that stop running while they stay in the file: skipped, ignored, conditionally skipped, commented out, compiled out, test attribute removed.

### Scope
- In: one reviewable skip table per Spec 013's model: xUnit `Skip =`, v3 `SkipWhen`/`SkipUnless`/`SkipExceptions`/`Explicit`, `Assert.Skip*`, Xunit.SkippableFact `Skip.If`; NUnit `[Ignore]` (incl. `Until`), `[Explicit]`, `[Platform]`, `Assert.Ignore`, `Assert.Inconclusive`, `Assume.That`; MSTest `[Ignore]`, condition attributes, `Assert.Inconclusive`; skips on data attributes (`InlineData`, `TestCase`, `DataRow`) as case skips; class-level skips on the declaring class; same-file helpers one level; skip reason text, verbatim.
- In: disabled tests (Spec 003 §3.8): commented out (comment runs parsed as members), compiled out (constant-false `#if` branches), test attribute removed while the method stays (also MSTest `[TestClass]` removed).
- Out: deletion as such (the matcher sees it, Spec 017); category exclusion (`[Trait("Category","Slow")]` + CI filter); skips in setup, constructors, fixtures or other files; early exits (`return;`, `Assert.Pass()`).
- Detailed spec: [`core/015-csharp-skip-extraction.md`](core/015-csharp-skip-extraction.md).

### Dependencies
003, 009, 012; reasons from same-file constants reuse 014's name lookup; phase 3 (helpers): 013.

### Architectural decisions
- Category exclusion: out of scope in v1. The attribute alone skips nothing; the CI filter is pipeline config, which XP010 reads.
- One `skip` per test: whole-test unconditional, then conditional, then case skips. Case skips set a new optional flag `skip.cases` (Spec 003 §3.7 updated, no version bump).
- Conditional: by the row, a non-literal condition, or a runtime skip not reached on every run (under `if`, in a `catch`, a lambda, …). A dated NUnit ignore is conditional (no clock).
- A disabled test carries name, fingerprint, span, suppressions and body; only XP003 reads it, paired or not (Spec 003 §3.8 updated). A disabled copy next to a live test of the same name is dropped.
- Compiled out means constant-false under every symbol assignment, with Spec 012's P4: `#if DISABLED` reads as live (Spec 009 kept P4: such symbols guard at most 0.07 % of tests).

### Complexity
M

### Acceptance Criteria
- Fixture per pattern; skip reason captured verbatim (feeds the "flaky" claim check in XP003).
- A test checks that every table row is used by a fixture.
- The analyzer reproduces the skips and disabled tests of every C# `samples/facts/` fixture.

### Risks
- CI-side filters (`--filter`) skip tests without any source change; not detectable here.
- Commented-out code is read by heuristics: a commented test that doesn't parse cleanly reads as deleted (also XP003).

### Why separate
Independent extractor with its own table; XP003 depends only on it and Spec 017.

## Spec 016: C# Mock, Construction & Value-Origin Extraction

### Purpose
Give XP004 the facts it needs (Q10): what a test mocks, what it constructs for real, and where each asserted value comes from.

### Scope
- In: mocks for Moq, NSubstitute, FakeItEasy (and AutoFixture's `Freeze<Mock<T>>`) from one reviewable JSON table: library, mocked type, the variable holding it, partial-mock flag (`CallBase = true`, `Substitute.ForPartsOf<T>()`, call-base setups), and the setups with their configured return values. Mock verification is Spec 013's.
- In: real constructions: `new X(...)`, AutoFixture `Create<X>()`/`Freeze<X>()` (not interfaces: likely auto-mocked), and locals, parameters or members named `sut`/`_sut`/`subject` with a declared type (new `via: declared`), with the type and variable.
- In: members and parameters the test uses, read from their declaration only: a `Mock<T>`-typed member is a mock however it is assigned; constructors and `[SetUp]` are never read.
- In: **value origin** for each assertion with a `value` or `count` subject (from Q9): a data flow inside the test method that says whether the asserted value comes from a mock's configured return (`calc.Object.Calculate(...)` with a setup for `Calculate`), from a real call or construction, from a literal, or is unknown. None for `throws` and `calls` subjects.
- In: a class-under-test guess from names (`FeeCalculatorTests` → `FeeCalculator`), construction and the acting call, with confidence. It is only a weak extra: XP004's high-confidence findings don't need it.
- In: each construction an acting call runs on is marked `actedOn` (Spec 003 §3.5), so XP004's "real replaced by mock" needs no guess (Spec 031 §6).
- In: type matching by exact name with an optional interface prefix (`IFeeCalculator` ↔ `FeeCalculator`), never by substring: `TypeNames` in `Xping.Core`, shared with Spec 031.
- Out: semantic type resolution (Spec 071); data flow across methods or files (same-file helpers one level, as Spec 013, are in).
- Detailed spec: [`core/016-csharp-mock-extraction.md`](core/016-csharp-mock-extraction.md).

### Dependencies
003, 009, 012; 014's name lookup (phase 1); 013's subjects and helpers (phase 2).

### Architectural decisions
- How far the in-method data flow goes: through locals never written again, `foreach`, pattern and deconstruction variables, up to 8 names (Spec 014's limit; Spec 003's own fixture needs two levels, not one). Calls stop it. Unclear means `unknown`, never a guess.
- `mockReturn` only for a member with a setup the analyzer sees, on a mock it sees. Partial mocks without that setup, and mocks set up in a constructor, are `unknown`.
- `valueOrigin: literal` uses Spec 013's definition of a constant (§7.3 there, `ConstantValues`), so a trivial assertion and a literal origin can't disagree.
- Class-under-test guess needs a name or an acting call; most signals wins, then the name; a tie is no guess.

### Complexity
M

### Acceptance Criteria
- The Q10 example: before has a real `FeeCalculator` construction and real value origin; after has `Mock<IFeeCalculator>` and the asserted `fee` traced to the mock's setup.
- Negative cases: `FeeCalculatorTests` mocking `IFeeCalculatorRepository` (no type match); mocking a real dependency of the class; partial mocks flagged as partial.

### Risks
- Without semantics, same-named types in different namespaces confuse type matching.

### Why separate
Heuristic-heavy extraction, tuned on its own; XP004 reads only its facts, through Spec 017's pairs.

## Spec 017: Test Change Matcher

### Purpose
Pair old and new versions of each test across a diff so rules compare like with like, and moves/renames/splits don't read as removals (pre-spec §11.2).

### Scope
- Detailed spec: [`core/017-test-change-matcher.md`](core/017-test-change-matcher.md).
- In: pair by fingerprint first (one test per side with that value), then by FQN, then by body similarity (Q11, decided); classify each test: unchanged, modified, renamed, moved, split, merged, added, deleted. "Unchanged" means equal facts apart from spans and source text, so a new skip or timeout on the same body is "modified".
- In: body similarity: the Dice score of the token shingles (Spec 003). Compare only tests deleted in this diff with tests added in this diff, one-to-one. A pair needs a score ≥ 0.8 **and** a lead of ≥ 0.1 over the runner-up on either side (runner-ups from every test of the language, paired or not); otherwise the result is "ambiguous": no pair (the tests count as deleted + added, each naming the other) and no XP007. Tests in one class are often near-copies, so precision comes first. Scores compare as exact fractions.
- In: split and merge, after one-to-one pairing: by shingle containment, with the same 0.8 and 0.1, only when there are at least two pieces and the pieces account for the lost or gained content. One `TestChange` per piece; a group finding goes on the split's primary change. "Paired" in every diff rule means any change with both versions, split and merged included. Never a second way for two single tests to pair.
- In: every pair carries how it was made (`fingerprint | name | body | containment`) and its score; the best candidate of every unpaired test is in the output with its score and runner-up, so the dataset study (Spec 065) can tune 0.8 and 0.1. Both are constants in code, not `.xping.yml` settings.
- In: name stage includes the same method name in the same file (C# in v1, with a body score ≥ 0.8), so a class or namespace rename isn't left to body pairing. Disabled tests never take part in split or merge. No body pairing, split or merge in a language with an unanalyzed file.
- In: language-neutral — works only on Spec 003 facts. Tests never pair across languages.
- In: disabled tests (Spec 003 §3.8, Spec 015) pair like live ones (fingerprint, name, body); a live → disabled pair is a pair with `disabled` on its new side, never "deleted", and only XP003 reads a disabled test, paired or not.
- In: a cap on candidate pairs per language; over it, the language is treated as unanalyzed: none of its tests gets a change (XPD028).
- Out: the "class under test changed" flag (Spec 018, Q17); fingerprint integrity findings (Spec 033) — but it emits the facts they need (how each pair was made, scores, ambiguous candidates).

### Dependencies
003, 004, 011.

### Architectural decisions
- Why shingles: immune to reformatting, unlike line diffs (git's rename detection); stricter than comparing syntax-tree shapes, which would make all arrange/act/assert tests look alike.
- Split/merge (decided in the spec file): one `TestChange` per piece, sharing `Old` (split) or `New` (merge); rules compare the group.
- Disabled is a state of a version, not a kind (decided in the spec file).

### Complexity
M

### Acceptance Criteria
- Fixtures: rename in place, move to another file, split one test into two, merge, delete + add with the same body; each classified correctly.
- A class of near-copy tests where one is deleted and one renamed: the renamed one pairs, the deleted one stays deleted; when two candidates score within 0.1, the result is "ambiguous".
- Reformatting a test (whitespace, line breaks, comments) leaves its score at 1.0.
- A copy-pasted new test next to its unchanged original is not a split; a deleted near-copy next to a grown test is not a merge.
- The result doesn't depend on the order of files or tests.

### Risks
- Similarity heuristics on large refactors produce wrong pairs → false XP001. Measured in the dataset study (Spec 065).
- Facts folded into a parameterized test read as deletions (XP003).

### Why separate
Central to precision for all diff rules, and fully testable without Roslyn.

## Spec 018: Rules Engine

### Purpose
Run all enabled rules over the inputs, safely and deterministically, within the time budget.

### Scope
- In: a per-test-change **class-under-test changed** flag (Q17): the class guessed from names and constructions (Spec 016 facts) is in the change set (Spec 011). Computed once, used by XP001–XP004 for message context and by XP009 (Spec 085).
- In: rule registry (static list, no reflection scanning). The engine takes its rule list from the caller; the list is built in one place in `Xping.Cli` (the composition root). That is the only extension point: a paid build adds rules there (Q26). No plugin loading, no `IRule` discovery. input availability check (skip a rule with a diagnostic when one of its *required* inputs is missing; optional inputs such as history are passed as absent), isolation (a rule exception becomes a diagnostic, not a crash), per-rule timing, deterministic output order.
- Out: policy (Spec 019), individual rules.
- Detailed spec: [`core/018-rules-engine.md`](core/018-rules-engine.md). Rules run sequentially in list order; findings sorted with `FindingOrder`. No per-rule timeout (determinism; over budget only prints timings, Q24). A rule that throws or returns malformed findings (Spec 004 §8's checks, moved into `Xping.Core` as `FindingChecks`) loses its findings with XPD030 (warning, exception type only, exit code unchanged); a rule that fails only with history is re-run without it, so history can't remove a finding (Q7); a missing required input gives one XPD029 (info) per input. Rules policy turns off everywhere don't run: Spec 019 passes the set. Per-rule timings go to the verbose log, not the check result. The flag becomes `TestChange.ClassUnderTest { type, changed (true | false | null), paths }`, so messages can name the class: a changed production file of the test's language declares a type matching either version's guess (`TypeNames`, simple names). `null` (unknown) when a changed production file of that language wasn't fully read or has no declared-type reader; never read as `false`. Declared types come from a new per-language `IDeclaredTypeReader` (C# one in `Xping.Analyzers.CSharp`), run in the analysis stage; a reader failure is XPD031.

### Dependencies
004, 011, 016 (class-under-test guess, `TypeNames`), 017 (`TestChange`).

The C# reader needs Spec 012's `CSharpParser`, which comes through 016.

### Architectural decisions
- Sequential vs parallel rule execution (decided in the spec file): sequential. Rules are small, and one order keeps diagnostics and timings stable without thread-safe inputs.

### Complexity
S

### Acceptance Criteria
- A throwing rule yields a diagnostic and exit code is unaffected; a rule whose required input is missing is skipped with a diagnostic; a rule with history as an optional input runs diff-only.
- Same inputs give byte-identical findings, whatever the rule list order or input order.
- The Q17 `FeeCalculator` fixture: the flag is `changed: true` with the production path when `FeeCalculator.cs` changed, `false` when it didn't, `null` when it was over the file cap.

### Risks
- A crafted input that makes a rule throw hides that rule's findings (XPD030 instead of a block). Accepted for v1; the PR comment shows XPD030.

### Why separate
Small, generic, needed before any rule can be wired end to end.

## Spec 019: Policy & Suppressions

### Purpose
Turn findings into warn/block outcomes and let teams silence false positives with a reason (pre-spec §11.1).

### Scope
- In: policy resolution: rule default → config default → per category (Q19) → per rule → path override (Q25; the last matching override wins, as CODEOWNERS, by the finding's policy path, Spec 004 §4.2; Spec 005 §6.1) → agent overlay; inline suppressions (`// xping:ignore XP001: reason`, Spec 003 §7) read from facts; config suppressions; reason is mandatory; suppressed findings kept in the result. Outcome and exit code (0 / 1) come from Spec 007's `CheckOutcomes` over the resolved findings.
- In: no policy input comes from history: a finding's level is never lowered by baselines (Q7, Spec 004).
- In: no policy can turn a test failure into a pass (Q30): failing tests are the test step's gate, not Xping's.
- In: locked levels (Q20): a policy entry, category entry, agent overlay entry or path override entry for a `levelLocked` rule (XP005) is a config error (exit 2), so nobody believes it gates. Rejected when `.xping.yml` is loaded (Spec 005 §8); Spec 019 never sees such a file. Defaults don't apply to it: a locked rule always resolves to its default level (Spec 004 §3.2).
- In: agent overlay (Q18, decided). Applied only when Spec 050 says `agent`; `human` and `unknown` get the base policy. The overlay can only raise a level: an overlay entry lower than the base is a config error (exit 2), never silently ignored; checked at load by Spec 005 (§6.1, §8), and applied as `max(base, overlay)` here. Faking an agent signal can only make a PR stricter; hiding one gives the base policy, which is the trusted minimum.
- In: the result names the policy applied and the signals behind it ("agent policy: `Co-authored-by: Claude` in 3 commits").
- In: "test and production changed together" is **not** a policy input (Q17, decided). It never lowers a weakening finding: removing an assertion while editing the code it tests is more suspicious, not less. It only adds context to the message (Spec 018 flag).
- In: the set of rules that resolve to `off` for every finding they could make (base policy, every path override, and the agent overlay whether or not it applies, so the set doesn't depend on authorship; on a PR, off on both base and head sides, Spec 005 §10, so a PR can't switch a rule off for itself), passed to the engine so it doesn't run them (Spec 018 §3.2). Never a locked rule.
- In: returns Spec 007's `ResolvedFinding`s and `PolicySummary` (Spec 007 §5); defines no output shape of its own.
- Out: authorship detection (Spec 050) — consumes its output.
- Detailed spec: [`core/019-policy-and-suppressions.md`](core/019-policy-and-suppressions.md). `PolicyEngine` in `Xping.Core/Policy`: `OffRuleIds(sides)` for the engine (safe, not exact: every override counts, even one a later override hides), `Resolve(findings, sides, hasDiffBase, testChanges, authorship)` after it. Each policy side resolves with its own overlay, the stricter side wins, then the ceiling; `off` findings are dropped. Suppressions: inline first (head version only, through a new `TestSubject.Version`; never on results or file findings, never a deleted test's base comment), then config in head's order; first match is reported. `addedInChange` marks suppressions the change brought in (a reasonless base comment counts as new; a merge is new unless every old test had it). Reasons are cleaned (control and format characters) before the "has a reason" check and capped at 500 code units. A bad inline comment (no reason, unknown rule ID, or XP005/XP010, which inline comments can't reach) is XPD032 (warning), reported only when new or when it would have mattered. `applied: agent` needs an agent run and an overlay on either side. Authorship comes in as `AuthorshipVerdict` (`Unknown` until Spec 050).

### Dependencies
003, 004, 005, 007; 046 phase 1 for phase 2 (`InlineSuppressible`, `SuggestedSuppressionKey`).

### Architectural decisions
- Suppression scope (test, file, path): keyed on rule ID plus test or path (Q19), never on the finding ID, so line moves don't matter. Inline suppressions apply to the whole test (Spec 003 §7).

### Complexity
M

### Acceptance Criteria
- Table-driven tests over policy combinations, including: agent overlay raises warn → block; unknown authorship gets the base; an overlay that lowers a level is exit 2; suppression without reason is itself a diagnostic; exit codes match `docs/reference/exit-codes.md`.

### Risks
- Suppression comments added by agents to silence Xping. Decided: they apply, and are reported with `addedInChange` (visible, never silent). Whether they should lift a `block` on agent runs is open.

### Why separate
Pure logic with many combinations; separate from rules and from reporters.

## Spec 020: JUnit Importer

### Purpose
Read JUnit XML, the universal input (R4), into session v1.

### Scope
- In: common dialects: Surefire, Gradle, pytest, jest-junit, .NET loggers (`JunitXml.TestLogger`, xunit's), GitLab-compatible; nested suites; skipped/failure/error; durations; retry representations (`flakyFailure`, `rerunFailure`, repeated testcases); classname/name → FQN per Spec 002.
- In: per producer, a real sample with retries turned on, and a note of whether it keeps every attempt or only the last. XP005 doesn't rely on these; `xping capture` is the main source (Q3).
- Out: TRX, merging.
- Starting point: the `IEvidenceImporter` contract (Spec 001).
- Detailed spec: [`core/020-junit-importer.md`](core/020-junit-importer.md). One session per file, streamed in one pass with DTDs ignored and no resolver; malformed XML is XPD002 with line and column and no session. Testcases in a .NET suite (a `.dll` or `.exe` suite name) go through Spec 002's name and case rules; any other testcase is one whole name with no case until Specs 072–074 (Spec 002 §4.5). Only xUnit's own writers are unescaped, told apart by a rooted `.dll` or `.exe` suite name; pytest's separate teardown-error testcase after a call failure is not a retry, and outside .NET suites a testcase with no result that a retry of it follows is `failed` (pytest-rerunfailures' empty re-run testcases); assembly and target come from that path. `error` and `failure` are both `failed`; no timeout is inferred; a `type` that only names the element is dropped; pytest's setup/teardown errors set the site. Attempts: Surefire's `flaky*`/`rerun*` children inside a testcase, and repeated testcases grouped by `testsuite` element, `file`, classname and name (`initial`, then `frameworkRetry`); the same name in two suite elements is a collision (XPD006), never a retry. Times: `time` in seconds, unreadable → absent, none on skipped tests; timestamps only with an offset; durations and start times of an expanded testcase dropped. `hostname`, properties, output, `line` and relative `file` paths are never read; JUnit sets no `run` or `environment`. No new diagnostic code. Shared helpers for Spec 021 in `Xping.Evidence/Results`. Phase 2 replaced the hand-written Surefire, Gradle, pytest and jest signature fixtures with captured ones; FU-001-0002 captured the rest (§13). gotestsum and go-junit-report write `message="Failed"` and no type for every Go failure; that message is replaced by the panic's value or the test's log output from the text (§6.2), and Spec 001's `go` dialect reads the frames.

### Dependencies
001, 002.

### Architectural decisions
- Keep the raw display name and pass it to the Spec 002 case-ID builder; the builder, not the importer, decides safe vs unsafe (Q13). An unsafe name is a per-test diagnostic, not an error.
- Absent beats guessed: values JUnit writers disagree on (time zones, `line` base, which run a `time` measured) are left out.

### Complexity
M

### Acceptance Criteria
- One sample per writer in `samples/results/junit/<writer>/`, each with an expected session JSON.
- Malformed XML → an XPD002 error with file, line and column, and no session; the command maps it to exit code 2 (Spec 038, FU-001-0003).

### Risks
- Dialect sprawl. Start with .NET loggers; others by demand. Mitigated: only xUnit escaping and pytest's site depend on the writer, so a new writer needs a sample, not code.

### Why separate
Self-contained parser with its own fixture set.

## Spec 021: TRX Importer

### Purpose
Read TRX for richer .NET data (separate FQN, outcomes, durations).

### Scope
- In: `UnitTestResult`, `TestDefinitions` (class + method), data-driven rows (display name passed to the Spec 002 case-ID builder, Q13), inner results (data rows and retries), outcomes incl. `NotExecuted`, `Timeout`.
- Out: attachments, stdout beyond the failure message.
- Starting point: the `IEvidenceImporter` contract (Spec 001).
- Detailed spec: [`core/021-trx-importer.md`](core/021-trx-importer.md). One session per file through Spec 020's shared frame and safe reader; malformed XML is XPD002 with no session. Each leaf `UnitTestResult` joins its `UnitTest` definition by `testId`: the run name comes from `TestMethod className`/`name` (Spec 002 §4.3), the case from the result's `testName`, no escaping; a result with no usable definition is XPD004. Assembly and target from `TestMethod codeBase` (`storage` is lowercased, a fallback only), so TRX and JUnit of one run agree. Outcomes: `NotExecuted` → `skipped`, `Timeout` → `timeout` (no captured host writes it: MSTest's `[Timeout]` is `Failed` under VSTest and MTP), `Error` → `failed`, `Warning`/`Completed` → `inconclusive`, not-run states → `notExecuted`, unknown → XPD004. No exception type or failure site is guessed from the message. Inner results: a parent is a summary, not an execution; no leaf is read as a retry without a positive marker found on capture (MSTest data rows are cases; leaves that print alike collide); top-level results never group. Durations to the tick; skipped and not-executed tests have no duration or start; timestamps only with an offset. Session id derived (`TestRun id` not read); `partial` when `ResultSummary` says `Aborted`, a `RunInfo` has outcome `Error` (a test host crash; not xUnit's per-test `[FAIL]` line or MTP's exit code 2, which only say tests failed) or a leaf was aborted or disconnected. Ordered and other non-unit results are not read, with one XPD004 each. `computerName`, `runUser`, output and attachments are never read. No new diagnostic code. MTP's retry extension writes one TRX per attempt; joining them is Spec 023/080's job. Captured under VSTest and MTP for xUnit v2/v3, NUnit 4 and MSTest 4, crashes included.

### Dependencies
001, 002, 020 (shared `Results/` helpers).

### Architectural decisions
- None beyond the importer contract and Spec 020's shared helpers.
- Inner results are not always retries: MSTest's folded data rows are cases. A collision is safer than a false retry.

### Complexity
S

### Acceptance Criteria
- Samples from `dotnet test` with xUnit, NUnit, MSTest under VSTest's TRX logger and MTP's TRX extension, in `samples/results/trx/<host>-<framework>/`, map to expected sessions.
- The VSTest TRX and JunitXml.TestLogger reports of one capture give the same identity keys.
- Malformed XML → an XPD002 error with file, line and column, and no session; the command maps it to exit code 2 (Spec 038, FU-001-0003).

### Risks
- MTP and VSTest TRX differ slightly. Mitigated: the known differences (NUnit's `TestMethod name`, `storage` case, crash outcome) are read either way; each host gets its own captured samples.
- MSTest `[Retry]`'s TRX shape is not yet captured; until a retry marker is known, TRX retries read as collisions (visible, never mixed).

### Why separate
Own parser and fixtures; it reuses Spec 020's `Results/` helpers, so it follows Spec 020 phase 1.

## Spec 022: SDK Session Input & Local Store Discovery

### Purpose
Use Xping SDK sessions as the richest input in CI and as the only input for `--local`.

### Scope
- In: `--results` accepts `.xping/sessions` files and directories; discovery of the local store from the repo root; selection of the sessions belonging to the current run (by time window or tag); the SDK's exact case ID, when present, is used as is (Q13).
- Out: SDK changes (Spec 061).
- Starting point: `Xping.Session/Store`, `LocalSessionStore.StoreVariable` (Spec 060), the `IEvidenceImporter` contract (Spec 001).
- Detailed spec: [`core/022-sdk-session-input.md`](core/022-sdk-session-input.md). `SessionImporter` reads one session v1 file, plain or gzipped (recognized by top-level `schemaVersion` and `sessionId`); no pilot reader. Everything stored is kept as written: identity keys, the producer's case ID, fingerprints, signatures and the file's `sessionId`; no case resolution or fingerprint lookup runs again. Stamping as Spec 008 §9 (the file's environment wins). The store is found at `XPING_LOCAL_STORE`, else `<repo root>/.xping/sessions`, else the SDK's profile fallback, never created; the nearest `.git` now beats a nested solution file, so the SDK and the CLI agree on the root. Selection reads each file's own `run` before stamping. CI: only sessions whose `run` (provider, run id) matches the context (the "tag"), attempt at most the context's, a later attempt superseding an earlier one only for the same environment key and project (the file's attempt is kept); other jobs of the run are read, kept apart by their own environment; others give one XPD034; when nothing matches, run-less sessions are read by the local rule with an XPD035 warning. Local: the latest run is the sessions chained to the newest by at most a 2-minute gap (order-independent), newest session per (assembly, target). A store directory in `--results` goes through selection; a file is read as is. Unreadable store files are an XPD033 warning, not an error. New codes XPD033, XPD034, XPD035.

### Dependencies
001, 002, 008 (stamping: the file's environment wins).

### Architectural decisions
- `--local` reads only the latest run as current results; local sessions are never history (Q21, Spec 039).
- A session is selected only on a positive sign that it is from this run: in CI its recorded run and attempt; locally its place in the newest chain of sessions.

### Complexity
S

### Acceptance Criteria
- A store with several sessions yields the right one(s): fixture stores for a solution run, sequential projects, a gap, a quick re-run of one project, two targets, and CI stores with other runs, attempts and jobs.
- The producer's case ID and stored keys survive import unchanged.
- The CLI finds the store the SDK wrote, including under a nested solution file and in the profile fallback, without creating anything.

### Risks
- Local store holds sessions from other branches; mixing them pollutes local baselines. Mitigated: the 2-minute chain and newest-per-project rule; local sessions are never history.
- The SDK's own CI detection may drift from Spec 008's; then nothing is selected, visibly (XPD034).

### Why separate
Mostly existing code; different selection logic from the file importers.

## Spec 023: Result Merging & Run Assembly

### Purpose
Combine results from shards, matrix jobs and multiple files into one logical run per environment (pre-spec §11.8).

### Scope
- In: merge multiple sessions; read a session given twice (same `sessionId`, e.g. a store and a glob over one file, Spec 022 §8) once; de-duplicate repeated executions; collapse retries into attempts; tag each execution with its environment key; detect partial runs (`state: partial`; a shard that wrote no file is not detected).
- In: expanding `--results` patterns and directories into files, and picking each file's importer (Spec 005 §7 and §9 leave command-line patterns here; Spec 022 §8 leaves non-store directories here).
- Out: how shards are collected in CI (provider docs).
- Detailed spec: [`core/023-run-assembly.md`](core/023-run-assembly.md). `ResultReader` (`Xping.Evidence/Results`) expands patterns: config globs from the repo root; command-line patterns as a free path prefix plus Spec 005's glob dialect (bad syntax is XPD009, exit 64); a literal directory is walked (`.git` skipped, a nested `.xping` through store selection, regular files only), a store goes through Spec 022's selection; no patterns reads the store. Importers are picked by `CanRead` (session, TRX, JUnit); an unrecognized literal file is XPD001, an unrecognized glob match is skipped (XPD037), an unreadable one is XPD041. `RunAssembler` (`Xping.Core/Runs`, pure) builds the new `TestRun`: one environment per stored key, one test per (key, target, assembly), a session id read once. Two same-slot executions from different sessions are a duplicate when the outcome class matches and either the writers differ (times not disjoint) or one writer's timing is equal for a test with an assembly or fingerprint; a report with no target joins the same key and assembly with one, and a last-attempt-only report joins the other writer's last attempt (the target-bearing, then the more specific producer's execution kept, XPD040); a rerun only when one test is proven (target plus assembly or fingerprint), the runners don't differ and both sessions' times are known and disjoint; otherwise the test's attempts in that run attempt are indistinct (XPD038, no history). Attempts ordered run attempt → session → origin → number, numbered per run attempt beside the producer's number. `state: partial` makes an environment partial (XPD039); a shard with no file isn't detected. History projects only the run file's own run attempt. New codes XPD036–XPD041.

### Dependencies
001, 002, 005 (globs, `ResultPatterns`), 020–022 (importers, store selection).

024 only through the stored key: assembly compares keys, never builds them.

### Architectural decisions
- Rule for duplicates across files (same test twice: retry, shard overlap, or two environments): duplicate, rerun or collision, decided on positive signs only; a collision is safer than a false retry. The same identity key with a different `target` (e.g. `net8.0` and `net10.0` in one job) or `assembly` is two tests, not a duplicate or a retry.
- Attempts come from `attempt { number, origin }` and `run.runAttempt` (Spec 001); `state: partial` marks a crashed shard.
- Sessions are never changed; the assembled number sits beside the producer's. Model and assembler live in `Xping.Core`, so `Xping.History` and the rule test kit use them.

### Complexity
M

### Acceptance Criteria
- Fixtures: 3 shards, a matrix of 2 OSes, a retried test, a missing shard → expected run.
- A TRX and a JUnit report of one run give each test one attempt; two same-named tests without an assembly in two files are indistinct, never a retry.
- The same sessions in any order assemble to the same run.

### Risks
- Matrix identity is not visible in result files (Q4). Legs sharing a key are kept apart by runner name or time where possible (indistinct, XPD038), never read as retries on a guess.
- A shard that wrote no file is not detected; a shard index and total in the session would fix it later (additive).

### Why separate
Needed by both `check` and `record`; tricky enough to test on its own.

## Spec 024: Environment Capture & Environment Key

### Purpose
Record where tests ran, so baselines are per environment and the slow-runner verdict is possible (pre-spec §5).

### Scope
- In: the environment key (Q4, decided) = **runner class + job identity**. Language-neutral: no runtime versions, nothing Xping must understand about the stack.
  - Runner class: the kind of machine, not the machine. OS and architecture from GitHub and Azure DevOps variables where they exist (else the process), the hosted image (`ImageOS` on GitHub and Microsoft-hosted agents), an Azure DevOps pool only if a variable gives it. Not GitLab's runner tags (they are the runner's, not the job's: stored for information), not `ImageVersion`, not GitLab's job image, never a value from the provider API (a PR job without a token must get the default branch's key).
  - Job identity: job name plus matrix leg. The name is qualified where a repo can have several pipelines: GitHub `<workflow file>:<job id>` (from `GITHUB_WORKFLOW_REF`, ref dropped), Azure DevOps `<pipeline>:<stage>:<job>`; GitLab `CI_JOB_NAME` with its `[…]` matrix suffix read as the leg. GitHub exposes no leg, so matrix jobs pass `--env`.
  - An explicit `--env` on `check`, `record` and `capture` names the matrix leg and always wins over the provider's (`keySource: override`); the runner class and job name stay in the key, so a job moved to another OS or image still splits. No config key (Spec 005 §6.7). A matrix job passes every non-shard matrix dimension (`--env "${{ matrix.os }}-${{ matrix.db }}"`; rule in Spec 043 §7.7). At most 256 code units, no control characters (XPD009, exit 64).
  - Shards of one job are not legs: GitLab's ` i/n` job-name suffix and Azure DevOps `parallel` slices stay out of the key, so Spec 023 merges the shards into one environment. The `--env` value of Spec 043 §7.7 leaves the shard dimension out too.
- In: the key's string format: labelled segments joined by `/` (`linux-x64/image:ubuntu24/job:ci.yml:test/leg:…`), values percent-escaped for `%`, `/` and controls; `default` when nothing is known. Unknown parts are left out, never filled with placeholders. Built once and stored with `keySource` (Spec 001); never rebuilt, and an algorithm change never rewrites stored keys. Replaces Spec 001's interim key (FU-001-0001).
- In: the capture lives in `Xping.Session` (`EnvironmentCapture`), shared by the SDK, `capture` and the provider readers, so every writer of one job builds the same key (Spec 008 §9 lets the file's environment win).
- In: stored with every run but **not** part of the key: runner type (hosted/self-hosted), CPU count. The runner name stays in the session only: Spec 001 marks it sensitive, so history never has it (Spec 006 §5.1).
- In: multi-targeting. `target` stays out of the key; baselines are keyed on test key + environment key + target (Spec 004 §7.4, Spec 006 §6). Optional: JUnit and non-.NET stacks don't have one.
- In: the runner slowdown factor (Q4, decided), `RunnerSlowdown` in `Xping.Core`: the median, over this run's eligible tests, of duration ÷ the test's window median of `pass` samples in the same key and target. Per runner group (runner name) within the environment, so one slow shard isn't averaged away where runner names differ. Eligible: one passing attempt in the newest run attempt, not indistinct, at least 10 such samples with a median of at least 5 ms, not a changed test (Spec 017) and not in a changed file (Spec 011). At least 30 eligible tests, else no factor; no factor when the diff is unknown. No benchmark probe in v1. Owned here, not by Spec 025.
- Detailed spec: [`core/024-environment-key.md`](core/024-environment-key.md).
- Out: the other provider fields and verifying the unconfirmed variables (008, 047–049); other statistics (Spec 025); verdict wording (Spec 029); which CI environment a local run is compared with (Specs 029 §7.1, 032 §6.1); the `--env` template and shard-dimension detection in `init` (Spec 043).
- Starting point: `Xping.Session/Models/Environments/EnvironmentKey`; Spec 008's readers.

### Dependencies
001, 004 (`IBaselineSource`), 006 (the window), 008, 011 (changed files), 017 (changed tests), 023 (`EnvironmentRun`).

### Architectural decisions
- Why not the runner name as the key: hosted runners get a new name per VM (`GitHub Actions 17`), so no baseline would build up. A self-hosted pool of identical machines would split into one baseline per machine.
- GitHub's `runs-on` label is not exposed; `RUNNER_OS`, `RUNNER_ARCH` (and Azure DevOps `AGENT_OS`, `AGENT_OSARCHITECTURE`) win over the process, so an SDK in an emulated test host and the CLI agree; `RUNNER_ENVIRONMENT` gives the runner type and `ImageOS` the hosted image. Azure DevOps and GitLab names marked † in the spec are confirmed by Specs 048 and 049.
- A benchmark probe can be added later if the duration-based factor proves wrong too often.

### Complexity
M

### Acceptance Criteria
- Env var fixtures per provider (hosted, self-hosted pool, matrix legs, shards) give the expected session `environment` block and key.
- Two runs on different hosted VMs of the same image get the same key; two matrix legs on the same image get different keys; `--env` overrides both.
- Every key maps back to exactly one set of parts.
- Slowdown factor fixtures: a uniformly 1.7× slower run → 1.7; fewer than 30 eligible tests → no factor; changed tests and tests in changed files are excluded.

### Risks
- Self-hosted runners with mixed hardware under one job mix baselines. The stored runner name (session only) and CPU count make it visible; `--env` separates them.
- A PR that slows shared code (a DB layer) slows unrelated tests too and looks like a slow runner. Spec 029 words this case as "suite-wide slowdown", not "re-run".
- On GitHub, matrix jobs without `--env` merge legs. Spec 043 §7.7 documents it (`init`'s own job has no matrix); Spec 023's XPD038 and Spec 040's second-leg report point to it.
- Two callers of one reusable GitHub workflow may share a key; `--env` separates them. Renaming a workflow, pipeline or job starts new baselines.

### Why separate
Shared by `capture`, `record`, `check`, backfill and the SDK; small and testable with env fixtures.

## Spec 025: Baseline Statistics & Confidence

### Purpose
Turn history runs into per-test, per-environment baselines and attach a confidence to every history-backed verdict (pre-spec §11.9).

### Scope
- In: pure functions: runs → stats (count, failures, failure rate with Wilson interval, duration p50/p95/p99, robust dispersion, last failure); confidence levels with thresholds ("12 runs: low"). The runner slowdown factor is Spec 024's. Folding runs into stats (counters, window) is Spec 006 §7; this spec computes from the result.
- In: retries (Q16): the flakiness measure is the **first-attempt failure rate**, computed as (flaky + fail) / runs from Spec 006's counters (no separate first-attempt counter); main-is-broken is the final-failure rate. Duration baselines use `pass` samples only (a `flaky` run's duration is its retry's, as Spec 024), so a timed-out attempt doesn't stretch them.
- In: combining the cases of a parameterized test within one environment and target: counters summed, confidence from the largest case's runs, durations from the slowest case. Environments and targets are never combined.
- In: the shared history evidence kinds `failureHistory`, `recentFailures` and `durationBaseline` (data keys and text), so XP002, XP003 and XP005 word history the same way.
- Out: IO (Specs 026, 041); rule wording and which environment a rule cites (Specs 029, 030, 032); `EvidenceLevelResolver` and the Triage engine (Spec 060, which deletes them).
- Starting point: `Xping.Core/Statistics` (Wilson, quantiles, robust dispersion).
- Detailed spec: [`core/025-baseline-statistics.md`](core/025-baseline-statistics.md). `BaselineStatistics` in `Xping.Core/Statistics/Baselines` gives lifetime and window failure stats (first-attempt, final and recovery rates with Wilson 95 % intervals), the failure-free streak, trailing final failures, durations (R-7 quantiles, dispersion, floor of 5 samples) and signature matches. Confidence: below 5 runs or samples nothing is cited; counts and rates `low` 5–29, `medium` 30–99, `high` ≥ 100; p50/p95 by passing samples 5–19/20–49/≥ 50; p99 5–49/50–89/≥ 90. A finding takes its weakest cited confidence. Every function reads hostile baselines without throwing or producing NaN.

### Dependencies
001 (signature equality), 004 (`TestBaseline`, `HistoryConfidence`, `Evidence`), 006.

### Architectural decisions
- Quantiles exact, computed from the window (Q14). No sketches: they are approximate, hard to explain in a verdict, and keep old data that is the wrong baseline.
- Verdicts say which part they use: "0 failures in 450 runs" (lifetime) vs "p99 236 ms over the last 100 of 412 runs" (window).
- Confidence thresholds: fixed in code and documented, not configurable (Spec 005 §6.7).

### Complexity
M

### Acceptance Criteria
- Deterministic, bit-identical results on fixture baselines in any input order.
- 94 `pass` and 6 `flaky` samples give a 6 % first-attempt failure rate and a 0 % final-failure rate; 6 `flaky` in 380 runs is not "0 failures".
- 5 000 lifetime runs with 40 passing window samples give a `low` p99: confidence follows the window.
- Spec 004 §8's `Extreme` and `Random` baselines give finite stats and valid evidence, never an exception.

### Risks
- A window of 100 can be too few for p99 on noisy tests; confidence (above) must reflect the window size, not the lifetime count.

### Why separate
Pure math, reusable by XP002, XP003, XP005, compact and backfill.

## Spec 026: Git History Store

### Purpose
The default, durable store: read history from and write to a ref in the customer's repo (R8).

### Scope
- In: read: a blobless partial fetch (`--filter=blob:none`, depth 1) of the history ref into a temp bare repo set up as a partial clone, so only the files `check` opens are downloaded, in one batch per `ReadManyAsync` (Spec 006 §11, §12) without touching the checkout. A server that ignores the filter still reads the whole tip (XPD044). Write: plumbing (`hash-object`, `mktree --missing`, `commit-tree`) on the fetched tip, a fast-forward push with the dedicated writer credential (not the job token; Q7), and on a race (non-fast-forward or lost ref lock) or a transient failure a rebuild on the new tip, at most 10 tries with capped, jittered back-off (never on auth or server-rule refusals); first-run initialization (orphan, `meta.json`). A batch append (`AppendRunsAsync`, one commit per batch) for backfill.
- In: the ref comes from `history.ref` (default `xping-history`, Q15); it must be a branch. Refuse, at run time, a ref equal to the default branch or the branch being built (not a PR's head branch, which the author picks; XPD043, exit 2; Spec 005 §6.4 refuses pseudo-refs such as `HEAD` at load), and never write to a tip without `meta.json`.
- In: refuse writes unless Spec 008's `HistoryWrite` capability holds (a default-branch run with `XPING_HISTORY_TOKEN`); never write from PRs or outside CI.
- In: read from the repository Spec 008 names, as a clone URL built per provider from the context (Azure DevOps: `{collection}{project}/_git/{repo}`, project and repo percent-encoded), never the checkout's `origin`: a GitLab fork pipeline's `origin` is the fork, whose history branch the fork controls. Read credential per provider (`ProviderSecrets.HistoryReader`: `GITHUB_TOKEN`, `CI_JOB_TOKEN`, `SYSTEM_ACCESSTOKEN`); tokens reach git as an `Authorization` header through `GIT_CONFIG_*` environment entries, credential helpers off, never in a URL, argument or message.
- In: every history commit message carries `[skip ci]`; GitLab pushes add `-o ci.skip`.
- In: append-only: the store never edits an existing run file; only `compact` deletes files (retention). One exception: `history repair`'s rollback push restores earlier bytes and deletes invalid files (Spec 084 §6). `xping history verify` (Spec 084) relies on this.
- In: a local read of `refs/remotes/origin/<ref>` without fetching, for `--local` and runs outside CI (Q21); a full fetch of the ref for Spec 084.
- Confirmed by Spec 010 §11 and applied in phase 3: the read credential, the batch-fetch method, the minimum git version (2.30, as Spec 011), the credential form, `[skip ci]` and `ci.skip`; no deploy key, so no SSH path. Phase 3 also takes the first steps of follow-up FU-006-0001 (the repacked year is 1 002 MB, Spec 010 §11.5): fold markers let `check` read in two requests, and a 6 h settle time halves the pending runs it reads. The follow-up then shrank the year to 863 MB, remeasured the read and raised its bar to 5 s (Spec 006 §12.1); it is done.
- Out: compaction policy (Spec 041), the commands (Specs 038–041, 052, 083, 084), other stores (Spec 069), provider setup (Spec 043).
- Detailed spec: [`core/026-git-history-store.md`](core/026-git-history-store.md). `GitHistoryStore` in `Xping.History/Git`, `GitHistoryRemote` and `GitCredential` in `Xping.Core/Git`, `ICiProviderAdapter.HistoryRemote`, and the CLI's `HistoryStores` as the one place that opens a store. New codes XPD042 `HistoryUnavailable` (warning), XPD043 `HistoryRefRefused` (error), XPD044 `HistoryPartialCloneUnsupported` (info).

### Dependencies
005, 006, 008, 010 (phase 3 only), 011 (`GitRunner`).

### Architectural decisions
- Plumbing, not a worktree or `pull --rebase` (decided): a worktree needs every blob of the tip; the rebuild-and-push loop is what `pull --rebase` would do, without a checkout.
- Concurrency proof: concurrent writers adding different files all land after retry; a compaction loses to another compaction (`Conflict`) but never to a `record`.
- No hidden per-provider retention: a provider without partial clone gets XPD044, and `init` writes a lower `history.retainDays` there.

### Complexity
L

### Acceptance Criteria
- Tests with local bare repos over `file://`: concurrent appends from eight stores all land; read on a missing ref → "no history" (not an error); opening a snapshot downloads no blobs and `ReadManyAsync` makes one fetch; history is read from the named remote, not a poisoned `origin`; PR context refuses to write; the token never appears in an argument, URL or message.
- `HistoryStoreContract` (Spec 006) passes against the git store.

### Risks
- Credential handling differs per provider (basic vs bearer, user names), as Spec 010 §11.4 found it. Must never log tokens.
- History poisoning by anyone with push rights (Q7).
- Server commit rules (author email, metadata rulesets) may refuse the fixed commit identity.

### Why separate
The most complex IO in the product, with its own concurrency tests.

## Spec 027: Batch Analysis Mode

### Purpose
Run the diff engine over many (repo, base, head) tuples outside CI — needed for the public-PR study (pre-spec §12.4–5) and for precision regression tests.

### Scope
- In: hidden command `xping analyze`: one tuple (`--base <rev> --head <rev> [--repo <path>]`, output like `check`) or a JSON Lines manifest of tuples (`--manifest <file> --output <dir>`), one Spec 007 check result per tuple with `mode: batch`. Optional PR title, description and `agent` per tuple, supplied by the caller.
- In: the diff pipeline shared with `check` (Spec 038): change set (Spec 011 `Commits` mode, no fetch) → both `.xping.yml` sides from the commits → analyzers → matcher → class-under-test flag → rules (`CheckRules.All`; rules needing results or history skip with XPD029) → policy. No provider, no CI variables, no history, no results, no working tree; bare clones work.
- In: `--facts <dir>`: Spec 003 facts and an internal `pairs.json` (Spec 017 changes and candidates with scores). `--skip-existing` to resume.
- In: `inputs.changes { files, testFiles }` on every check result, for Q24's p90 PR size.
- Out: fetching PRs from GitHub (lives in the study tooling, Spec 065). Parallel tuples in one process (split the manifest instead).
- Detailed spec: [`core/027-batch-analysis.md`](core/027-batch-analysis.md). New diagnostics XPD045 `BatchManifestInvalid`, XPD046 `OutputUnwritable`, XPD047 `PartialCloneRefused`.

### Dependencies
005, 007, 011, 017, 018, 019.

Rules 028–031 to be useful.

### Architectural decisions
- Hidden CLI command, so the study measures the shipped engine (decided in the spec file). `check` reuses the same pipeline code, so they can't drift.
- Sequential tuples; per-tuple failures give an error result and the run goes on.

### Complexity
S

### Acceptance Criteria
- Runs over a manifest of local clones and writes one JSON per tuple; deterministic (same bytes after `CheckResultJson.ForComparison`, whatever the clone path, manifest order or CI variables).
- No network: a partial clone is refused with XPD047 on any git version, never fetched from.
- `samples/batch/` precision fixtures; each rule spec adds its worked example.

### Risks
- Low. Untrusted clones: only object reads under Spec 011's fixed git config.

### Why separate
Unlocks the validation track before any CI work exists.

---

## Spec 081: Re-run Command Builders

### Purpose
Turn a list of failed tests into the command that re-runs only those tests, for each test runner. `xping capture` (Spec 080) uses it.

### Scope
- In: detect the runner from the wrapped command's argv: `dotnet test` (VSTest and Microsoft.Testing.Platform, told apart by `global.json`), `pytest` / `python -m pytest`, `mvn` / `./mvnw`, `gradle` / `./gradlew`, `jest`, `vitest`, behind one launcher (`npx`, `uv run`, …).
- In: for `dotnet test`, build the re-run argv: a method filter for the selected tests, a separate results path per invocation, `--no-build`. Escape filter characters; keep nested and generic run names as printed. Split into batches when the command line gets too long (8,000 characters on every OS).
- In: a template from `.xping.yml` for any other runner, e.g. `capture.rerunCommand: "npm test -- -t {name}"`; its placeholders and validation.
- In: pytest, Maven, Gradle, jest and vitest are detected, and the planned filter per runner is recorded; their builders come with their language's run-name rule (Specs 072–074).
- Out: running processes (Spec 080).
- Detailed spec: [`core/081-rerun-commands.md`](core/081-rerun-commands.md). A pure `RerunPlanner.Plan` in `Xping.Core/Rerun`. Over-selecting is allowed, under-selecting is visible: capture keeps only selected keys, and a selected test that didn't run shows. Re-run exit codes mean nothing; evidence comes from result files only. VSTest: one `FullyQualifiedName` filter per method (equals, which also selects every parameterized case), the team's filter, results directory and file loggers replaced, a TRX logger added, RunSettings after `--` kept. MTP: two invocations per batch, `--filter` (MSTest, NUnit) and `--filter-method` (xUnit v3); each project accepts at least one, so no framework detection. Custom display names and indistinct tests are skipped. A template wins over a built-in builder, runs once per test, has no shell (operators and `$VAR` are rejected), and without `{results}` is read in place. Template errors are checked by `capture` and warned (XPD048), never a config error, so `capture`'s exit code stays the test command's. New codes XPD048 `RerunUnavailable`, XPD049 `RerunTestsSkipped`.

### Dependencies
001, 002, 005, 020, 021.

### Architectural decisions
- Decided: every .NET re-run is a method filter. A parameterized case is still reported on its own, so the session needs no mark; the plan's scope goes to Spec 080's `summary.json`.
- Decided: .NET first. Other runners when their language spec lands, or by demand; templates cover them until then.

### Complexity
M

### Acceptance Criteria
- Golden argv for fixed test sets for VSTest, MTP and templates, including parameterized, nested and generic names.
- Unknown runner, or a known runner without a builder, and no template → "can't re-run" result with the reason, never a guessed command.
- An end-to-end test re-runs one failing test in a sample xUnit project.

### Risks
- VSTest and MTP filter syntax differ, and MTP filters differ per test framework. Handled by two invocations; confirmed on real runs (`samples/rerun/README.md`).
- Runner versions change their flags. A wrong flag shows as "not re-run", never as wrong evidence.

### Why separate
Knowledge per runner that grows over time. A pure function, tested with goldens and no processes.

---

# 3. User-Facing Capabilities

## Spec 028: Rule XP001 — Assertion Removed or Weakened

### Purpose
The headline rule: flag tests that check less than before.

### Scope
- In: per paired test (a split or merge compared as a group, Spec 017 §9): assertion count drop, assertion weakened: on the same subject, a drop of one level or more (Spec 003), or a numeric parameter loosened past a ratio (tolerance, precision, call counts), assertion inside swallowed exception, whole-test assertion removal. Message names the removed assertion. History improvement: none required.
- In: assertions on subjects that can't be paired fall back to counting per test.
- Out: moves/renames (handled upstream by Spec 017).
- Out: "expected value changed, same strength" (`Equal(42.50m, fee)` → `Equal(40.00m, fee)`) and updated snapshot files (`.verified.txt`). That is XP009 (Spec 085, Q17).
- Detailed spec: [`user-facing/028-xp001-assertion-removed.md`](user-facing/028-xp001-assertion-removed.md). `AssertionRemovedRule` in `Xping.Core/Rules/AssertionRemoved`, and a shared `ChangeGroups` helper (pair, split, merge) that Specs 029–031 reuse. Swallowed and trivial assertions don't count; unrecognized ones count but are never compared. Four evidence signals, one finding per test. No history, no new diagnostic.

### Dependencies
003, 004, 013, 014 (`timeout.subject`), 017, 018 (rule list, class-under-test flag).

### Architectural decisions
- Decided: assertions moved to a new helper are not a weakening. Any new helper call on the new side makes the count unknown (Spec 003 §3.3), whether or not the helper is in the diff: facts can't see into it. Level drops and loosened parameters next to it are `medium`, ceiling `info`.
- Decided: levels compare per root; aspect picks which assertions on the root, with the whole root as fallback. The strongest kept old assertion is compared with the strongest live new one on the same root; a removed or swallowed one is reported once, as such. Next to a new helper call or a new unrecognized assertion (it has no root), level drops and loosened parameters are `medium`, ceiling `info`.
- Decided: tolerance, precision and call counts fire from 2× looser (`LooserRatio`, tuned by Spec 065); any looser bound fires; a changed exact count is XP009.
- An `upperBound` on an assertion whose span and `subject.root` equal an `elapsedAssertion` timeout's span and `subject` (Spec 014 §8.4) is XP002's when that timeout is `declared` or `infinite` on both sides: XP001 doesn't report its change. Other bounds in the same call stay XP001's; the assertion still counts for "assertions removed".

### Complexity
M

### Acceptance Criteria
- Facts fixtures for Problem 2 (3 assertions removed) fire; refactor-only fixtures don't.
- The four Q9 examples fire with the right message ("exact value → lower bound 0 on `fee`", "tolerance 500× looser"); an equal-strength rewrite (`Assert.Equal` → `Should().Be`) does not.
- Precision on the dataset study ≥ target set by Spec 065.

### Risks
- Main false-positive source; legitimate requirement changes.
- A do-nothing helper call hides a removal.

### Why separate
Each rule is an independent class with a stable ID (pre-spec §3), owned and tuned on its own.

## Spec 029: Rule XP002 — Timeout Loosened

### Purpose
Flag raised or removed time limits and, with history, say whether the runner was slow.

### Scope
- In: detection from timeout facts (ratio, removed); verdict with history: p99 vs old limit, sample size, runner slowdown factor → "re-run, don't change the test" wording; low-confidence wording below threshold.
- Out: runtime timeout data from SDK sessions (later enhancement).
- Detailed spec: [`user-facing/029-xp002-timeout-loosened.md`](user-facing/029-xp002-timeout-loosened.md). `TimeoutLoosenedRule` in `Xping.Core/Rules/TimeoutLoosened`, on Spec 028's `ChangeGroups`. Three signals (raised, unbounded, removed), one finding per test. Verdicts `rerun`, `suiteSlowdown`, `limitHeld`, `limitTight` as a `timeoutVerdict` item. XP002 also declares `changedFiles` (optional). No new diagnostic.

### Dependencies
002, 003, 004, 013 (`helperCalls`), 014, 017, 018 (rule list, class-under-test flag), 028 (`ChangeGroups`); verdict: 006, 023 (`TestRun`), 024 (`RunnerSlowdown`), 025; batch fixtures: 027.

### Architectural decisions
- Decided: fires from 2× (`RaisedRatio`, as XP001's `LooserRatio`; tuned by Spec 065), on any raise from 0, and always on declared → infinite ("unbounded") or a removed `declared` or `unresolved` limit. An `unresolved` value is never compared.
- Decided: pairing per old and new version (a split's parent against each piece, each merge source against the merged test), in five passes: `elapsedAssertion` by `subject` (XP001 leaves those bounds to XP002, Spec 028), unchanged limits by `source`, value and `text`, then by `source` (known values first, then `unresolved`), then any source between known values.
- Decided: a removal next to a new helper call may have moved out of sight (Spec 014 §16), and a removed `unresolved` limit may not have been a limit: both `medium`, ceiling `info`.
- Decided: the verdict compares the old limit `L` with p99 `P` and the factor `f`: `P × f > L` with `f ≥ 1.2` is a slow runner (`rerun`); with production changed it is "suite-wide slowdown: slow runner or shared code changed", never "re-run" (Spec 024). `P ≤ L` otherwise is `limitHeld`; `P > L` on a whole-test limit is `limitTight`.
- Decided: XP002 compares with the environments the PR ran in, else all; one environment cited, the verdict's. `runnerSpeed` confidence is `ForRuns(tests)` (Spec 025 §7).

### Complexity
M

### Acceptance Criteria
- Problem 1 fixture: "timeout raised 8×; p99 236 ms over the last 100 of 412 runs; runner 1.7× slower" reproduced from fixture history (Spec 025 §8.3 wording).

### Risks
- Legitimate timeouts for genuinely slower code paths.
- A limit moved into a helper whose name doesn't look like an assertion helper reads as removed at `high`.

### Why separate
Independent rule; its history half can ship later than its detection half.

## Spec 030: Rule XP003 — Test Skipped or Deleted

### Purpose
Flag tests that stop running and check "flaky" claims against history.

### Scope
- In: skip added (to the whole test or to some cases, Spec 003 `skip.cases`), test deleted without a replacement (per Spec 017; merge sources are not deleted, and an ambiguous deletion names its candidates), disabled (commented out, compiled out, test attribute removed; Spec 015) — all from the source diff. A disabled test, paired or not, is XP003's alone (Spec 003 §3.8). A test missing from the results is "not run" (partial monorepo runs, Q25), never a skip or a deletion: XP003 doesn't read results.
- In: flakiness claims (Q28, decided) from the skip reason, the PR title and description, and commit messages (Spec 008), by a deterministic keyword match (`flaky`, `flake`, `flakiness`, `intermittent`, `unstable`, `randomly fail`). A claim adds evidence against history ("PR says flaky, but 0 failures in 380 runs"); it never changes the level (Q7). If history confirms flakiness, the message softens ("6 % flaky on main; link an issue"), the level stays.
- In: `--local` uses commit messages only; ADO without a token has no PR text.
- Detailed spec: [`user-facing/030-xp003-test-skipped.md`](user-facing/030-xp003-test-skipped.md). `TestSkippedRule` in `Xping.Core/Rules/TestSkipped`, on Spec 028's `ChangeGroups`. Three signals (skipped, disabled, deleted), one finding per test. Claims as a `flakinessClaim` item; verdict `notFlaky` or `flaky` as a `flakinessVerdict` item. XP003 also declares `changedFiles` (optional). No new diagnostic.

### Dependencies
002 (`DeclarationKeys`), 003, 004, 008 and 011 (PR text), 015, 017, 018 (rule list, class-under-test flag), 019 (inline suppressions), 028 (`ChangeGroups`); verification: 025; batch fixtures: 027.

### Architectural decisions
- Deleting a test together with the production code it covers: not lowered (Q17, Spec 004 §4.5); the message names the class and its deleted files. XP003 reads `changedFiles` for file status.
- Decided: a skip fires when it is new, or wider in scope (cases → whole test) or firmness (conditional → unconditional). `how` and `reason` changes are silent. A conditional skip and an ambiguous deletion are `medium`, ceiling `info`; everything else is `high`, every disabled `how` included.
- Decided: keywords match case-insensitively at a word start, any suffix (`flakes`, `intermittently`). A skip reason is the test's own claim. When any PR source names a finding's test (its short name, Spec 030 §2: whole word, case-sensitive), that source goes only to the tests it names. Sources that name no test go to every finding no source names. Deleting or disabling a test that already had an unconditional whole-test skip is silent.
- Decided: history (`failureHistory`) is cited for every finding, with or without a claim; the verdict only with one. History is read for every old version the signal compared (each merge source). "0 failures" only when every environment is clean, below the floor included (the one with the most runs is cited); otherwise the one with a confidence and the most first-attempt failures; nothing when only environments below the floor failed. Flaky runs count as failures (Q16).

### Complexity
M (S before claims and targeting)

### Acceptance Criteria
- Problem 2 fixture: skip "as flaky" with 0/380 failures produces the evidence line.
- A PR description "Skip RefundsOrder, it's flaky" with a bare skip gives the claim evidence; the same claim in a commit message does too; the level is the same with and without the claim.
- PR text with markdown or HTML is quoted escaped in every reporter.
- A history with 6 `flaky` runs out of 380 does not say "not flaky"; flaky runs count as failures for the claim (Q16).

### Risks
- Deleted tests for deleted features flagged noisily.
- Keyword matching reads no meaning ("not flaky" is a claim); a claim only adds evidence.

### Why separate
Independent rule with its own evidence.

## Spec 031: Rule XP004 — Class Under Test Mocked

### Purpose
Flag tests that stop testing the real class: it was replaced by a mock, or the test only checks what its mock was told to return (Q10).

### Scope
- In, **high confidence** (fires at its policy level):
  - **Real replaced by mock:** in a paired test (Spec 017), the old version constructs `X` for real and acts on it (an acting call, Spec 016 §9.3: facts flag `construction.actedOn`), and the new version mocks `X` or its interface instead (it acts on no real `X`). A construction only passed into another is a dependency: mocking it doesn't fire.
  - **Asserting the mock's own return:** an assertion's subject comes from a mock's configured return value (Spec 016 value origin), new in this diff: in a paired test that had no such assertion on a mock of that type, or in an added test.
- In, **medium confidence** (info by default): a real class replaced by a partial mock; a mock, new in this diff, whose type matches the class guessed from names, construction or the acting call (either version's guess), in a paired or added test.
- In: every type comparison uses `TypeNames.Matches` (Spec 016 §9.5): exact, or with an `I` prefix, never a substring.
- In: everything else doesn't fire. XP004 reports only what the diff introduced; `unchanged` tests are not read. The message names the type and the signal.
- Detailed spec: [`user-facing/031-xp004-sut-mocked.md`](user-facing/031-xp004-sut-mocked.md). `SutMockedRule` in `Xping.Core/Rules/SutMocked`, on Spec 028's `ChangeGroups`; each split piece judged on its own. One finding per test with one item per signal (`mockReplacedReal`, `mockReturnAsserted`, `guessedClassMocked`). No history, no new diagnostic.

### Dependencies
003 (`actedOn`), 004, 016, 017, 018 (rule list, class-under-test flag), 028 (`ChangeGroups`); batch fixtures: 027.

### Architectural decisions
- Confidence levels map to policy: high → the rule's configured level; medium → a ceiling of info (Spec 004 §4.5). No config raises it yet.
- Decided: which construction is the real class comes from a new optional facts flag, `construction.actedOn` (Spec 003 §3.5, written by Spec 016 §9.3), not from the class-under-test guess, which writes one winner or none.
- Decided: a mock-return assertion on a partial mock is still high (Spec 016 §8.2 already requires a setup that surely applies). Hand-written fakes are not mocks and don't fire.

### Complexity
S

### Acceptance Criteria
- The Problem 2 `FeeCalculator` fixture fires with both high-confidence signals: ``Real `FeeCalculator` replaced by a mock of `IFeeCalculator`, and the test asserts the mock's own return.``
- A paired test whose only change is that an assertion now checks a mock's return fires (high).
- Mocking a dependency of the class doesn't fire; `FeeCalculatorTests` mocking `IFeeCalculatorRepository` doesn't fire; a partial mock gives an info finding (`q10-dependency-mocked`).

### Risks
- The value-origin data flow misses indirect cases (helpers, fields set in a constructor); those stay silent rather than guessed.
- A real class mutating an object its mock returned reads as a mock return (Spec 016 §15): a false high, judged rare.
- Replacing the class with a hand-written fake is not seen.

### Why separate
Independent rule.

## Spec 032: Rule XP005 — Failure Triage (Flaky vs Real)

### Purpose
For each failing test in the PR, say "flaky, re-run" or "investigate", with evidence (pre-spec Problem 3).

### Scope
- In: inputs: the assembled run (Spec 023), history baselines (first-attempt failure rate on main, failure signature match, Spec 025), attempts on the same commit, whether the test or its class is in the diff. Output: one finding per failing test per environment and target, with a verdict (`rerun`, `investigate`, `orderDependent`, `mainBroken`, `insufficientEvidence`), a `reason` and a `source`.
- In: a test fails when the test step's own last attempt failed. `capture` re-runs never rescue it (Q30); a framework retry that passed does, and gives no finding.
- In: evidence sources, strongest first: `xping capture` attempts (Spec 080), CI re-run attempts (Spec 082), framework retries recorded in result files, SDK attempts, history baselines. Every verdict names its source.
- In: with no attempts and no history: "not enough evidence — run the tests through `xping capture`". Never a guess. Two tests that can't be told apart (indistinct, or two failing assemblies with one key) get "not enough evidence" too; one failing assembly beside another with the same key keeps its re-runs but gets no history.
- In: history from the execution's own environment; when that has fewer than 5 runs, from the same test in another environment (Spec 030 §7.2's pick), said in the message. Local runs need this: a laptop key never equals a CI key (Spec 024 §4.3).
- In: the diff link: the test changed, its class changed (Spec 018 flag), its file changed, or, for tests outside the diff, its class name matches a changed production file.
- Out: the old local flaky-report UX; clustering one cause across tests.
- Detailed spec: [`user-facing/032-xp005-failure-triage.md`](user-facing/032-xp005-failure-triage.md). `FailureTriageRule` in `Xping.Core/Rules/FailureTriage`, written fresh on Specs 023 and 025; nothing from `Xping.Core/Triage`. No new diagnostic.

### Dependencies
001, 002, 004, 017, 018, 019, 020, 021, 023, 024, 025.

080 and 082 produce evidence; not needed to build it.

### Architectural decisions
- XP005 never affects the exit code (Q20, decided). It is fixed at info (`levelLocked`); the test step is already the gate, and a blocking "flaky, re-run" verdict would contradict itself. Verdicts go to a "Failing tests" section of the comment and JSON.
- Rerun evidence comes from `xping capture` first (Q3, decided).
- Evidence from this commit beats history; a pass in order beats a pass alone.
- Decided: "passed when re-run alone" (every `capture` re-run passed) is `orderDependent`, not flaky and unrelated, unless history shows the test flaky on main (then `rerun`). Passes and failures under `capture` are plain flakiness. `capture` always re-runs alone, so this is its usual fail-then-pass verdict without history.
- Decided: the history signal is the lifetime first-attempt failure rate on main (Q16), at least 1 % (`FlakyRateFloor`, revisited with the first teams' history; Spec 065 has none), with a recovered (`flaky`) run in the window. A test that is `flaky` on main 6 % of the time → re-run. Two or more trailing final failures on main → main is broken, not flaky. Older or unrecovered failures → investigate.
- Decided: flaky on main but linked to the diff, with a failure main hasn't seen → investigate. Never failing on main (≥ 30 runs) but flaky on this commit → investigate ("this change may have made it flaky").

### Complexity
M

### Acceptance Criteria
- A PR with failing tests and no other findings: `xping check` exits 0 and shows the verdicts (Q20).
- Problem 3 fixture (`--local`, history from CI): 6.1 % flaky test unrelated to the diff → re-run; 0/377 test whose class name matches a changed file → investigate.
- History with 94 pass and 6 `flaky` runs gives "flaky, re-run", not "never fails on main".
- Capture fixtures: fail then pass alone → order-dependent, or re-run with flaky history; three failures with the same signature → investigate; no attempts and no history → "not enough evidence".
- Determinism test (dropped during migration) restored: Spec 004's `AssertDeterministic` over every XP005 fixture.

### Risks
- A pass alone can't tell a flake from an order dependency without history.
- The class-name link is a guess; it changes one verdict row and the wording only.

### Why separate
Different input (results + history, little diff), different output (verdict), different risk profile from the weakening rules.

## Spec 033: Fingerprint Integrity Rules (XP006–XP008)

### Purpose
Keep fingerprints trustworthy: duplicated, changed, missing (pre-spec §7).

### Scope
- In: XP006 duplicate fingerprint, XP007 fingerprint changed (Q11): same name and a new fingerprint fires always; a renamed test with a new fingerprint fires when Spec 017 pairs it by body similarity or by method name after a class rename (`PairedBy: body` or `name`; never `containment`: a split part or merge source is new and may have a new fingerprint). Exception: if the old fingerprint still exists elsewhere in the repo, it is a fix for a duplicate, reported as XP007 with ceiling `info` (only when the value stays on a test that had it before or that the diff didn't touch). XP008 test without fingerprint (info level by default).
- In: diff scope (Q1). XP006 fires only when a test in the diff takes part in the duplicate. XP008 fires only for tests added or changed in the diff. Pre-existing problems in untouched tests stay silent in PRs.
- In: fingerprint lookup (Q12). No registry. For each fingerprint value on a test in the diff (new values, plus old values a changed test dropped), run `git grep -F -l` (one call for all of a diff's values) on the head commit (`HEAD` in `check`, the tuple's head in batch mode, Spec 027 §5.4; the working tree with `--untracked` in `--local` mode), then parse only the matched files (Spec 012) of languages with a marker reader to confirm the value sits in a fingerprint marker (Spec 002 §6.2: a `[TestFingerprint]` attribute or an `// xping:fp` comment directly above a test), not in other comments or strings. The same lookup serves XP006 and the XP007 duplicate-fix exception.
- In: who is judged (Q1): live head versions of changes that aren't `unchanged`. A duplicate the test already had before the diff (its value is kept through a fingerprint, name or body pair) is reported with ceiling `info`; a value the diff put on the test (an added test, a split part, a changed value) gates. A removed fingerprint is XP007 "removed"; XP008 stays silent on it.
- In: a use is any raw marker value on a live test (both sides of a conflict count). Uses inside the diff come from facts too, so languages without a reader still see in-diff duplicates.
- Out: the codemod (Spec 042). Fingerprint swaps (`A` and `B` exchange values): Spec 017 pairs them by fingerprint, so they read as renames.
- Detailed spec: [`user-facing/033-fingerprint-integrity.md`](user-facing/033-fingerprint-integrity.md). It adds a `CancellationToken` to `IFingerprintSearch.Find`, a per-language `IFingerprintMarkerReader` (C# wraps Spec 012's `Discover`), and one `git grep` for all values of a diff, prefetched in the analysis stage.

### Dependencies
002, 003, 004, 011, 012, 017, 018, 027, 028.

### Architectural decisions
- Lookup, not registry (Q12, decided). Cost grows with the diff, not the repo. A registry in history was rejected: out of date, absent on the first PR and locally, one more format, poisonable (Q7). The integrity rules never scan the repo; the only repo-wide integrity scan is `xping fingerprint add --check` (Spec 042). The identity scan that keys TRX/JUnit executions (Spec 012, Q12 amendment) is separate and reports no findings.

### Complexity
M

### Acceptance Criteria
- Fixtures for copy-paste duplication, fingerprint edited in place, new test without one.
- The Q11 example (renamed, new GUID, timeout 250 ms → 2 s) gives XP007 and XP002; a duplicate fix (the copy gets a new GUID, the original keeps the old one) gives info only; an ambiguous pairing gives no XP007.
- Lookup for a diff with 20 fingerprinted tests in a 20 000-test repo < 1 s; adding unrelated test files does not change the files parsed.
- A value found only in a comment or a non-test string does not count as a duplicate.

### Risks
- None from first-install noise: diff scope keeps PRs quiet even with 1 800 unfingerprinted tests.

### Why separate
Needs a lookup outside the diff (other files that carry the same value), unlike the other diff rules.

## Spec 034: JSON & Text Reporters

### Purpose
The agent output (`--format json`) and a readable terminal output for logs and `--local`.

### Scope
- In: JSON reporter writing Spec 007 schema; text reporter (grouped by rule, evidence lines, suppression hint); `--output` file.
- In: shared layout in `Xping.Reporters/Layout` (`ReportSections`, `ReportCounts`, `SuppressionHints`) that Specs 035 and 036 reuse, so a finding sits in the same section and counts the same in every medium; the `hostile-claim.json` golden for Specs 034–037.
- Starting point: `ReportGlyphs`, `TerminalText`: kept, moved to `Xping.Reporters/Text`, Cloud-era glyphs removed.
- Detailed spec: [`user-facing/034-json-text-reporters.md`](user-facing/034-json-text-reporters.md). `JsonReporter` writes Spec 007's document unchanged, as raw UTF-8 to stdout's stream or to `--output`. `TextReporter` prints a header (what was checked, inputs, policy), then findings in sections (blocking, warnings, failing tests (XP005), expectations changed (XP009 at info), info), grouped by rule, with evidence lines and a suppression hint for `warn` and `block`. Suppressed findings follow, with those added in this change marked, then a summary line with the exit code and timing. Diagnostics stay on stderr; the text counts them on stdout and lists them in an `--output` file. Suppression hints are exact or absent. No colour, no wrapping; every value goes through `TerminalText.Printable`. `--output` creates parent directories and writes atomically; a write failure is XPD046 (Spec 027), exit 2.

### Dependencies
004, 007.

027 for XPD046 and `analyze`, or this spec adds XPD046.

### Complexity
S

### Acceptance Criteria
- Goldens for the three worked examples in both formats; JSON validates against the schema.
- Spec 030's `hostile-claim` finding (PR text with markdown, HTML and a mention next to "flaky"): JSON stays valid and keeps the message's code span; text output prints it as plain text with control characters removed.

### Risks
- Low.

### Why separate
First reporters; unblock end-to-end tests and agents.

## Spec 035: PR/MR Comment Reporter

### Purpose
The primary output: one comment per PR, updated in place, readable by reviewers.

### Scope
- In: content layout for findings (summary line, blocked/warn, per-finding evidence, suppression syntax, feedback link per pre-spec §11.10), provider dialects (existing), body-size budget with truncation, upsert by hidden marker; when clean, update an existing comment to "no findings" (never delete).
- In: XP005 verdicts in their own "Failing tests" section, never counted as blocked or warnings (Q20).
- In: XP009 findings in their own "Expectations changed" section, grouped by class under test and capped (Q17).
- In: no token, or a fork PR → skip posting with a note in the summary and log; never an error (Q8).
- Out: fork-safe posting on GitHub (Spec 051), provider HTTP clients (exist).
- Starting point: `IVcsProvider`, `IMarkdownDialect`, dialects; old 845-line renderer as reference only. Sections, counts and suppression hints from Spec 034 §4 (`Xping.Reporters/Layout`), so the comment and the log agree; Markdown escaping of code spans (`MarkdownText`) is added next to them.
- Detailed spec: [`user-facing/035-pr-comment-reporter.md`](user-facing/035-pr-comment-reporter.md). `CommentReport.Render(result, provider)` in `Xping.Reporters/Comment` is pure: marker, title, summary counts, header, check notes (warnings and errors, so XPD030 shows), suppressions added in this change (open, never truncated), then Spec 034's sections with evidence and hints for `warn`/`block`, a feedback footer. A check note alone (XPD030 with no findings) still creates a comment. No timing, so a same-commit re-run skips the update. `MarkdownText` keeps code spans and escapes the rest; U+2060 after `@ # ! ~ % & : . -` breaks mentions, references and autolinks; no tables, no values in `<summary>`. One 60 000-unit budget; caps for failing tests (20), expectations (5 per class, 25), info (20), older suppressions (20); truncation keeps order and says what's missing. Dialects move to `Xping.Reporters/Markdown`. `CommentPublisher` in `Xping.Providers.Abstractions` updates or creates by a marker at the start of the body, written by the token's own identity only, newest first; clean and error results only update; a create is never retried on a timeout. The PR comes from the provider context, never the result. Clients take Spec 008's `HttpClient` and build every URL from `ApiUrl` (the `BaseUri` helpers go); `DeleteCommentAsync` goes. A failed post is XPD050 `CommentNotPosted` (warning), exit code unchanged. `check --no-comment` opts out.

### Dependencies
007, 008, 034 (layout).

Providers 047–049 to post for real.

### Architectural decisions
- Comment vs check-run annotations on GitHub. Decided: comment only (works on all three providers); code scanning gets SARIF (Spec 037).

### Complexity
M

### Acceptance Criteria
- Snapshot tests per dialect; truncation under each provider's limit; re-run updates the same comment (fake HTTP).
- Spec 030's `hostile-claim` finding (PR text with markdown, HTML and a mention next to "flaky") renders as code, escaped, with no live mention or link.

### Risks
- Noise: comment on every PR even when clean. Decided: no comment when clean and none existed.

### Why separate
Largest reporter, provider-touching, user-visible design work.

## Spec 036: CI-Native Summary Reporter

### Purpose
Show results on the CI run or MR page without a write token, so they are visible on fork PRs and in setups with no comment token.

### Scope
- In, per provider (Q5, decided):
  - **GitHub:** Markdown summary to `GITHUB_STEP_SUMMARY`.
  - **Azure DevOps:** Markdown file uploaded with `##vso[task.uploadsummary]`.
  - **GitLab:** a Code Quality report (CodeClimate JSON, for `artifacts:reports:codequality`), written on every MR pipeline except for an error result. The MR widget shows the findings with file and line. GitLab compares with the base branch's report; Xping's findings are diff-only, so all of them show as new.
- In, all providers: a collapsible findings section in the job log (`::group::`, GitLab `section_start`/`section_end`, `##[group]`), written only with `--output` (Spec 034 §10): otherwise stdout already carries the text report, or must carry only the JSON. Its body is Spec 034's `TextReport.Write`.
- In: Code Quality fields: description, `check_name` (rule ID), `fingerprint` (the stable finding ID from Spec 004), severity, path and line. The description is short; it links the rule page (`RuleCatalog.HelpUri`, Spec 046). The full evidence stays in the log and, when a token exists, in the MR comment (Spec 035).
- Out: MR comments (Spec 035); the HTML report link (`artifacts:expose_as`), not planned.
- Starting point: the Markdown dialects and `MarkdownText` (escaping, mention and link neutralization) in `Xping.Reporters/Markdown`, from Spec 035 §7 and §11.
- Detailed spec: [`user-facing/036-ci-summary-reporter.md`](user-facing/036-ci-summary-reporter.md). `JobSummaryReporter` runs in the `posting` stage after the comment. GitHub and Azure DevOps get Spec 035's body (same builder, moved to an internal `MarkdownReport`), without the marker, naming the PR, always written (clean and error too). Targets come from env through `ICiProviderAdapter.ReadSummaryTarget`: `GITHUB_STEP_SUMMARY` (appended), `AGENT_TEMPDIRECTORY/xping/<pid>/Xping.md` with `##vso[task.uploadsummary]` on stdout (stderr when stdout is JSON), `CI_PROJECT_DIR/xping-code-quality.json`. Code Quality, on MR pipelines only: one entry per finding with a location (none on error, `[]` when clean), suppressed left out, `fingerprint` = finding ID, description as plain text with mentions broken. The log section is written after the `--format` reporter, collapsed on every provider. `TerminalText.Printable` breaks `##[`, `##vso[` and a leading `::` in every value, and every stderr line goes through one printer; the JSON writer writes `##` as `\u0023\u0023`. A write failure is XPD051 `SummaryNotWritten` (warning).

### Dependencies
004, 007, 008, 034 (log text), 035 (Markdown body).

### Architectural decisions
- Map Xping policy levels to Code Quality severities (block → `critical`, warn → `minor`, info → `info`).
- A finding without a location (XP005 on a JUnit test without a source file) is left out of the Code Quality report; the log and the comment show it. Spec 032 already points XP005 at the test's change when it can; the reporter reads only the result.
- GitLab's widget needs a report on the target branch: `record` writes `[]` there (Spec 040), and `init`'s `xping-check` and `xping-record` jobs declare the artifact with `when: always` (Spec 043 §7.3; Spec 057 installs only).

### Complexity
M

### Acceptance Criteria
- With env fixtures per provider, writes the right file or command; with `--output`, the log section is written on every provider.
- The Code Quality JSON validates against GitLab's documented format; finding fingerprints are stable across re-runs of the same commit.
- A GitLab fork-MR fixture (no token) produces the report and the log section, and no comment attempt.
- Spec 030's `hostile-claim` finding (PR text with markdown, HTML and a mention next to "flaky") renders as code, escaped, in each provider's summary format.

### Risks
- Which GitLab tiers show Code Quality in the MR widget vs inline in the diff needs checking per version.
- The short Code Quality text loses the evidence; reviewers must click through to the log for it.

### Why separate
No HTTP and no tokens; a different output per provider from comments.

## Spec 037: SARIF Reporter

### Purpose
Secondary output for code-scanning UIs (gated by plan on GitHub/GitLab).

### Scope
- In: SARIF 2.1.0 with rule metadata from the registry (slug as `name`, category in `properties.tags`, Q19), locations, suppressions as SARIF suppressions.
- Out: uploading. The workflow uploads with the provider's own step (`github/codeql-action/upload-sarif`, GitLab `artifacts:reports:sarif`); the CLI, the Action (056) and the GitLab component (057) don't.
- Detailed spec: [`user-facing/037-sarif-reporter.md`](user-facing/037-sarif-reporter.md). `SarifLog.Write` and `SarifReporter` in `Xping.Reporters/Sarif`, to stdout as bytes or `--output` (XPD046). One run; the whole `RuleCatalog` as `rules` (`shortDescription` = title; `fullDescription` = Spec 046's `Summary`, `help` = summary and a suppression sentence, `help.markdown` from the rule's guide, `helpUri`). `block`/`warn`/`info` → `error`/`warning`/`note`, no security severity. `partialFingerprints.primaryLocationLineHash` and `xpingFindingId/v1` = finding ID. Base and spanless locations point at the head path, line 1 (as Code Quality); a whole-line span ends on its own line; findings without a location are left out. Suppressed findings are `note` and carry one suppression (`inSource`/`external`), `underReview` when added in this change. Plain fields have controls replaced, and messages have `\`, `[`, `]` escaped (no SARIF embedded links) and braces doubled; the primary region is one line so PR annotations can show; `message.markdown` goes through `MarkdownText.Inline`; `##` escaped as in the JSON. An error result has `executionSuccessful: false`, no `results`, diagnostics as notifications. `record --sarif <file>` writes an empty log on the default branch as the base analysis (Spec 040). `docs/reference/sarif.md` shows the upload steps (only after exit 0 or 1) and records a real dry run per provider.

### Dependencies
004 (finding IDs and spans, built), 007, 019 phase 2 (`InlineUnreachableRuleIds`), 034 (`hostile-claim.json` golden, destinations), 035 (`MarkdownText`); 046 phase 1 (`Summary`, `InlineSuppressible`, `SuggestedSuppressionKey`, guides, `HelpUri`).

### Complexity
S

### Acceptance Criteria
- Output validates against the SARIF schema; uploads accepted by `github/codeql-action/upload-sarif` in a dry run doc.
- Spec 030's `hostile-claim` finding (PR text with markdown, HTML and a mention next to "flaky"): `message.markdown` holds it in a code span; `message.text` is plain.

### Risks
- Low; low priority.

### Why separate
Independent format, low priority — keeps it off the critical path.

## Spec 038: `xping check` (CI Mode)

### Purpose
Wire everything into the PR command and keep it under the 30 s budget (R10).

### Scope
- In: orchestration: provider context → change set → analyzers → test change matcher (Spec 017) → declared types and class-under-test flag (Spec 018 §5.5) → importers + merge → history read (if available) → engine (Spec 018, with `CheckRules.All`; per-rule timings to the verbose log) → policy → reporters → exit code. Degraded modes (no results, no history, no token, fork PR) with clear diagnostics; a missing token is a note, never an error (Q8). Reads the base `.xping.yml` for `ConfigSides.ForPullRequest` (Spec 005 §10): a base commit that isn't present after deepening is exit 2, never read as "no file". Time budget tracking per stage.
- In: the 30 s budget (Q24, decided) covers the whole `xping check` process, start to exit: startup, git (diff, deepen), history fetch, result import, analysis, rules, policy, summary and comment posting. Not the test run, `capture` re-runs or binary download.
- In: per-stage targets: startup 1 s, git 3 s, history 7 s, import 3 s, analysis 10 s (incl. the identity scan, Spec 012, which runs only when TRX or JUnit inputs are present), rules 2 s, posting 3 s (27 s).
- In: going over budget never fails the check; it prints the timings ("took 48 s (history fetch 31 s)").
- Starting point: `CheckCommand` stub (options exist), and Spec 027's `DiffPipeline` and `CheckEvaluation` (`Xping.Cli/Analysis`): `check` adds provider context, identity scan, import, history and side reporters around them, and does not rebuild those steps.
- In: the PR comment (Spec 035's `PrCommentReporter`) runs in the `posting` stage when the `Comment` capability is available and `--no-comment` isn't set; its XPD050 goes into the result.
- In: the CI summary (Spec 036's `JobSummaryReporter`) runs in the `posting` stage after the comment, whenever a provider context exists; its XPD051 goes into the result. With `--output`, Spec 036's log section is written after the `--format` reporter, from the final result.
- Detailed spec: [`user-facing/038-check-ci-mode.md`](user-facing/038-check-ci-mode.md). `CheckPipeline` in `Xping.Cli/Check`: provider → `DiffPipeline` (config sides from commits; `null` on a push without `--base`, then the head config alone) → result listing → identity scan (only with JUnit or TRX; Spec 023's reader split into `ListAsync`/`ImportAsync`) → import → history (base side's `history`, shards of the diff's and failing tests only) → `CheckEvaluation` → result → comment → summary (each rebuilds the result with its diagnostics) → `--format` reporter → log section. Without a provider context `check` still runs, for unsupported CI, but needs `--base`, never fetches and reads the local history ref. Exit 2 only for XPD009/XPD003 (head config), XPD017, XPD019, XPD024, XPD043, import errors (FU-001-0003) and XPD046; the pipeline stops at the first, and an error result is still posted. Exceptions degrade in optional stages (XPD021, XPD042, XPD050, XPD051) and are exit 70 elsewhere. Precedence: 130 > 64 > XPD046 (2, even after 70) > 70 > 2 > the outcome. Stages listed once in a fixed order, with a new untargeted `provider` stage; `CheckBudget` in `Xping.Core/Results` holds the 30 s and the targets, and Spec 034 reads it. New info XPD053 `CapabilityUnavailable` for the `Comment` and `ApiLookups` notes (Q8). One `check` per PR (fan-in for matrix legs). CI benchmark: the published binary, cold, 2 CPUs, `--provider none` on a generated typical PR, in `benchmark.yml` on PRs touching `src/`.

### Dependencies
005, 006, 007, 008, 011, 012, 017–019, 020–024, 025/026 (history read), 027 (shared pipeline), 033 (fingerprint search), 034, 035 (comment), 036 (summary), 037 (`--format sarif`); the rules 028–032 for the worked examples.

The extractors 013–016 come through 012. 050 optional: `check` passes `AuthorshipVerdict.Unknown` until it ships.

### Architectural decisions
- Failure of one input (e.g. history fetch) degrades, never fails the check. Only invalid user input → exit 2.

### Complexity
M

### Acceptance Criteria
- End-to-end tests with a temp git repo + sample results + fake provider + a history branch in a local bare repo; three worked examples (pre-spec Problems 1–3, in CI) produce expected exit codes and JSON.
- Malformed JUnit through `--results` → XPD002 with file, line and column, exit 2 (FU-001-0003).
- Stage timings in verbose output.
- Benchmark on a fixture of the typical PR (Q24): 40 changed files (15 test files), a repo with 5 000 tests and a history whose tip is a year's steady state (Spec 038 §12.3: 99 days past the 90-day retention; the year overran a hosted runner's job limit). Finishes < 30 s on CI hardware; the CI benchmark fails if any stage exceeds 1.5× its target. No network in the benchmark: the history fetch is Spec 010 S1's, posting is not measured.

### Risks
- Integration surprises between contracts; keep fakes in sync with real modules.

### Why separate
Orchestration only; every module it wires is its own spec.

## Spec 039: `xping check --local`

### Purpose
Same verdict for agents and developers on their machine, from the working tree and local SDK sessions (pre-spec §6 differentiator).

### Scope
- In: inputs (Q21, decided):
  - **Base:** merge-base of HEAD with `origin/<default>` (default branch from `refs/remotes/origin/HEAD`), not the branch's own upstream, which would hide commits already pushed. No fetch; the output states the base and how old it is ("base `origin/main`, last fetched 3 days ago"). `--base <ref>` overrides; no base found → exit 2 with a hint.
  - **Changes:** every tracked change since the merge base (committed, staged, unstaged), plus untracked files classified as tests; gitignored files excluded (Spec 011 §5).
  - **Current results:** the latest run only (the newest group of SDK sessions, Spec 022 §7.2, or the newest `capture` group), or `--results`. If a changed test or production file was modified after the results it is compared with ended, warn "results predate your changes, re-run tests" (XPD054, Spec 039 §6).
  - **History:** only the local copy of the history branch (`refs/remotes/origin/xping-history`); refreshed by the developer with `git fetch origin +refs/heads/xping-history:refs/remotes/origin/xping-history` (the short form updates the remote-tracking ref only when the remote's fetch refspec maps the branch), read through Spec 026's `GitHistoryStore.LocalRef` (never fetched). Missing → diff-only verdicts with info XPD055 giving that command. A local run's environment key never equals a CI key (Spec 024 §4.3): XP002 compares with every environment (Spec 029 §7.1), XP005 with the one Spec 032 §6.1 picks.
  - **Local sessions are never history.** They mix branches and include the agent's own weakened runs, which would make a loosened timeout look normal (the Q7 poisoning risk).
- In: JSON for agents; `--agent` applies the agent overlay (Q18), since local runs have no PR metadata (signal kind `agentFlag`, Spec 019 §7; batch mode's `--agent` uses the same, Spec 027 §5.4); writes nothing but `--output`, not even to `.xping/`.
- Detailed spec: [`user-facing/039-check-local.md`](user-facing/039-check-local.md). A mode of Spec 038's `CheckPipeline`: no provider stage (even in a CI job), `WorkingTree` change set, base never fetched, head config from the working tree, no posting. `--provider`, `--env`, `--no-comment` with `--local`, and `--agent` without it, are parse errors (64). Config `results` isn't read locally (CI artifact globs would mix old runs): `--results`, else the store's latest run (a capture group instead when it is newer, Spec 080). A changed test or production file modified after the results it is compared with (a test file: the oldest of the sessions that ran it; anything else: the oldest session) gives warning XPD054 `ResultsPredateChanges`. History: the local ref only; missing → info XPD055 `LocalHistoryMissing` with the full-refspec fetch command. New `inputs.base.fetchedAt` (newest reflog entry of the remote-tracking base ref, or a `FETCH_HEAD` listing its branch) printed as "fetched 3 days ago" on the text header; `head.workingTree` from `ChangeSet.HasUncommitted`. Exit 2: XPD009/XPD003 (working-tree config), XPD017, XPD024 (no `origin/HEAD` and no `--base`, no merge base), XPD043, import errors, XPD046.

### Dependencies
038, 011 (local mode), 022; also 005, 007, 012, 019, 023, 024, 026, 027, 029, 032, 033, 034.

### Architectural decisions
- Base, changes, current results and history as above (Q21).
- A mode of `check`, not a second pipeline: everything after the inputs is Spec 038's.

### Complexity
M

### Acceptance Criteria
- Temp repo with uncommitted test weakening → finding in JSON; no network calls (guard test).
- A branch with 2 pushed commits and uncommitted edits: findings cover all three, measured from the merge-base with `origin/main`.
- 15 local sessions with a loosened timeout don't change the XP002 verdict; with no history branch, the verdict is diff-only.
- Results older than a changed test's edit give the "re-run tests" warning (XPD054).
- `check --local` in a CI job reads no provider variables and calls no provider API.

### Risks
- A stale `origin/<default>` widens the diff; the base's age is printed so the user can fetch.

### Why separate
Different input selection and UX from CI mode; agent-facing.

## Spec 040: `xping record`

### Purpose
Append a default-branch run to history.

### Scope
- In: refuse outside default-branch events; fail with a clear message when the writer credential is missing (never fall back to the job token); import results; capture environment; one run file per job, so several jobs can record the same commit (Q25); group attempts per test and set the run outcome `pass` / `fail` / `flaky` (Q16); build the run file as the slim projection (Spec 006); write via store; exit codes for "nothing to record" vs failure. With TRX or JUnit inputs, build the fingerprint lookup first (Spec 012 §9: `TestFiles`, the scanners, `FingerprintLookup.From`), using the `analysis` config at `HEAD`.
- In: on GitLab, write an empty Code Quality report (`CodeQualityReport.WriteEmpty`, Spec 036 §6.4) on every accepted run, so MR widgets have a base report to compare with. A failure is XPD051, never an exit code.
- In: `--sarif <file>` writes an empty SARIF log (`SarifLog.WriteEmpty`, Spec 037 §10) on every accepted run, the base analysis for code scanning. A failure is XPD052 `SarifBaselineNotWritten`, never an exit code.
- Starting point: `RecordCommand` stub.
- Detailed spec: [`user-facing/040-record.md`](user-facing/040-record.md). `RecordPipeline` in `Xping.Cli/Record`: provider → gate (`HistoryWrite`, before any config read) → `.xping.yml` at `HEAD` and `HistoryRefGuard` → empty base reports (accepted runs only) → results (Spec 038's stage) → history read (`meta.json` for a newer major, `state.json` for stored aliases) → one projection per environment → one `AppendRunsAsync`. Refusals and setup failures (no context, not a default-branch run, default branch unknown, no `XPING_HISTORY_TOKEN`, projection refusals, a newer history, rejected credential, protected ref, a branch that isn't history) are exit 2 with XPD056 `RecordRefused` (renamed `HistoryWriteRefused` by Spec 041, which shares it). Transient push failures are XPD059 `HistoryNotWritten`, exit 0; no `--strict`. Nothing to record is XPD058 `NothingRecorded`, exit 0; an existing path is XPD057 `RunAlreadyRecorded` with the `--env` hint. One file per environment of its own job (other jobs' results XPD060); `--fan-in` records every selected environment, for shards and session fan-in. `record` must run when tests fail. Files are split only past `AppendRunsAsync`'s limits. JUnit and TRX are recorded in the job that ran them. Empty run files aren't written; partial runs are. `--no-push` removed; no `--format`. Spec 038's provider and result stages move to `Xping.Cli/Pipeline` for both commands.

### Dependencies
005, 006, 007, 008, 011 (test file listing), 012 (identity scan for TRX/JUnit), 020/021, 022, 023, 024, 026, 034 (diagnostic printer), 038 (shared stages); 036 (empty Code Quality report on GitLab); 037 (empty SARIF log).

### Complexity
S

### Acceptance Criteria
- Bare-repo test: two parallel `record`s both land; PR event refuses with a clear message and exit code (XPD056, exit 2).

### Risks
- Should a `record` failure fail the pipeline? Decided (Spec 040 §6): setup failures yes (exit 2), transient push failures no (warning); no `--strict`.
- A fan-in `record` job retried alone on GitLab or Azure DevOps gets a new job attempt and records its legs twice (Spec 040 §7.3).

### Why separate
Thin command, but it is the only write path — reviewed separately.

## Spec 041: `xping compact`

### Purpose
Roll raw runs into `stats/` and prune old raw files (scheduled job).

### Scope
- In: verify the history (Spec 084) first, in process, up to the commit it compacts, and refuse to compact on a mismatch, so tampered data isn't baked into stats. Then plan the compaction with Spec 006's `HistoryCompaction` (fold pending runs past the settle time, aliases, retention) and commit it through `IHistoryStore`; a `Conflict` means another compact won the race and exits cleanly.
- Detailed spec: [`user-facing/041-compact.md`](user-facing/041-compact.md). `CompactPipeline` in `Xping.Cli/Compact`: provider → gate (`HistoryWrite`, before any config read; shared `WriteGate` with `record`) → `.xping.yml` at `HEAD` and `HistoryRefGuard` → open the snapshot (no ref → nothing to compact; newer or missing `meta.json` → exit 2; an invalid one fails verification, Spec 084) → full fetch and Spec 084's verification up to the snapshot's commit → `HistoryCompaction.PlanAsync` → `CommitCompactionAsync`. Setup refusals and a damaged history are exit 2 with XPD056, renamed `HistoryWriteRefused` and shared with `record`. A failed verification is new XPD061 `HistoryNotVerified` with Spec 084's exit code. Transient snapshot-fetch or push failures are XPD059, exit 0; a failed full fetch for verification is XPD061, exit 2; a newer-major file anywhere is "upgrade", exit 2; a lost race is exit 0. `--dry-run` runs every stage but the commit. No `--format`, no `--no-verify`. One daily, off-peak scheduled job with no separate `history verify` step.

### Dependencies
005, 006, 008, 026, 038, 040 (shared `Xping.Cli/Pipeline`), 084.

### Architectural decisions
- Verification inside `compact`, on the snapshot's commit (decided in the spec file): a separate earlier step would verify one tip and compact a later one.
- Transient snapshot-fetch and push failures are a warning, as `record`: the next day retries and `check` folds pending runs itself. A failed full fetch is exit 2, since it grows with history.

### Complexity
M

### Acceptance Criteria
- Fixture history compacts to expected stats; second run is a no-op; concurrent `record` during `compact` loses nothing.
- A history that fails verification is not compacted (XPD061).

### Risks
- Repo growth if compaction never runs; `check` still works from raw runs (slower). No warning in `check` (a PR author can't fix the scheduled job); Spec 083 can show the last compaction.
- Verification replays the whole ref daily; its cost is Spec 084's, and `compact` waits for it.

### Why separate
Only writer of `stats/`; distinct concurrency story.

## Spec 042: `xping fingerprint add`

### Purpose
Deterministic codemod that adds fingerprints to tests without one — not agents (pre-spec §7).

### Scope
- In: Roslyn-based insert-only rewrite that keeps every other byte (line ends, encoding, indentation); writes the attribute name fully qualified instead of adding a `using`; generates values per Spec 002 and writes the native marker where it compiles, else the `// xping:fp` comment (Spec 002 §6.2); `--check` mode for CI/pre-commit (non-zero if missing), which also lists repo-wide missing and duplicate fingerprints — the on-request cleanup path that replaces baseline mode (Q1) and the only repo-wide integrity scan (Q12); generates the attribute class with `--attribute`.
- Out: other languages.
- Detailed spec: [`user-facing/042-fingerprint-add.md`](user-facing/042-fingerprint-add.md). `IFingerprintWriter` in `Xping.Core/Facts`, `CSharpFingerprintWriter` on Spec 012's discovery, `FingerprintAddPipeline` in `Xping.Cli/Fingerprints`. Marks every live test without a fingerprint; leaves disabled tests, generated files, unparsed files and existing values alone. Marker: the project's attribute class written as `global::N.Name` (no `using` added), else the file's own spelling where it surely compiles, else the comment. `--attribute` adds `Xping.TestFingerprintAttribute` (internal, C# 3 syntax) to each SDK-style project without one; never without being asked. Twins (same name and parameter list in one file, e.g. one per `#if` branch) share one value; overloads get two. Blank literals are filled in place; non-literal and conflicting markers and duplicates are reported, never fixed. Writes by default (`--dry-run` previews); paths default to the whole repo. Values drawn after planning in path order; every new text is re-planned before any write (exit 70 on a mismatch); atomic per-file writes. `--check`: new exit code 3 `FingerprintCheckFailed` on missing or duplicate fingerprints; with paths, every test file is still read so duplicates stay repo-wide. New XPD062 `FileNotRewritten`, XPD063 `FingerprintAttributeUnavailable`. No `--format`.

### Dependencies
002, 005, 011, 012, 015, 033.

### Architectural decisions
- Values are random GUIDs (Spec 002, Q2), from an injectable generator, drawn after planning so tests are reproducible.
- Writing files is the only "edit customer code" feature. Decided: writes by default; `--dry-run` previews; git is the undo. Insert only; verify by re-planning before writing.
- The attribute class is never referenced, only matched by name (AGENTS.md). The codemod writes an attribute only where it compiles today or the team asked for the class (`--attribute`).

### Complexity
M

### Acceptance Criteria
- Golden before/after files; running twice changes nothing; formatting preserved byte-for-byte outside inserted lines.
- Every rewritten fixture compiles, and Spec 012's discovery reads every written marker.

### Risks
- Merge conflicts in big repos when run on many files at once (paths let a team go a folder at a time).
- A build broken by the attribute class in unusual project setups (`Directory.Build.props` excludes, style rules on new files); the comment fallback never breaks a build.

### Why separate
Writes source code; its own safety review and goldens.

## Spec 043: `xping init`

### Purpose
One command that installs Xping into a repo (pre-spec §5 commands).

### Scope
- In: detect provider; write CI steps (test step wrapped in `xping capture`, PR check, default-branch record, scheduled compact) from templates; `.xping.yml` with defaults; AGENTS.md rules block (idempotent, marked section); attribute class (Spec 042's `AttributeClassFile`, §7.3 there); optional run of `fingerprint add --attribute`; print the one-time permission steps (from Spec 010): create the writer credential limited to the default branch, protect the `xping-history` branch, block the job token from it (Q7). Make the Xping check a **required status check** (GitHub ruleset, GitLab, ADO branch policy), so a PR that deletes or neuters the Xping step can't merge (Q27). Also print the optional negative refspec that keeps the history branch out of developer clones (Q15). Warn when the setup needs a plan the repo may not have (Spec 010 §11): history still works, but writes are unprotected. The scheduled job runs `compact` once a day, off-peak; it verifies first (Spec 041 §7), so no separate `history verify` step.
- Out: changing CI provider settings via API; editing a team's existing pipeline files (new files only). `init`'s test job has no matrix; Spec 043 §7.7 documents the `--env` rule (every matrix dimension but shard ones) for teams that add one.
- Detailed spec: [`user-facing/043-init.md`](user-facing/043-init.md). `InitPipeline` in `Xping.Cli/Init`: repository → `.xping.yml` validity → detection (provider from CI files then `origin`'s host; default branch from `origin/HEAD`; test command for one root .NET solution or project, else `--test-command`) → render → compare → write → `fingerprint add --attribute` (skipped with `--no-fingerprints`) → report and setup steps. Every check before the first write. One layout on every provider: a test job runs `xping capture` and uploads its sessions; `check` (PRs) and `record --fan-in` (default branch) are fan-in jobs after it, also when tests fail, so the writer credential and comment token never share a job with test code; `compact` on its own daily schedule at a minute derived from `origin`'s URL. Xping installed through the install-only wrappers (Specs 056–058); actions pinned by SHA from `pins.json`. A file that exists and differs is kept with XPD065 (`--force` replaces pipeline files and the AGENTS.md block, never `.xping.yml`); unknowns are XPD064, exit 2. **Staged, decided by the user on 2026-12-03** (§1.1): stage 1 (M2, GitHub) writes `test` (plain test step, TRX or JUnit uploaded as `xping-results.test`) and a diff-only `check` over those files, the AGENTS.md block without the `check --local` and fingerprint bullets, and no fingerprints; stage 2 (M3) adds `record` over the same files (under the `record` job's key) and `compact`, with the history setup steps; stage 3 (M4, with Spec 080) wraps the test step in `capture`, uploads sessions per job and leg (Spec 082's per-attempt names follow in M5), runs `fingerprint add` and writes the whole block; stage 4 (M5) adds GitLab and Azure DevOps. Upgrading is re-running `init --force`; no migration. `.xping/` added to `.gitignore`. This spec owns the AGENTS.md text. The setup steps are provisional until Spec 010 §11. No new exit code.

### Dependencies
002, 005, 008, 010, 011, 024, 026, 036, 038, 039 (`check --local`, stage 3), 040, 041, 042, 047 (the GitHub adapter, stage 1), 048 and 049 (the Azure DevOps and GitLab adapters, stage 4), 056–058 (install-only wrappers and pins), 080. Built interactively by the user, stage by stage, not by spec-runner: `on-hold` until stage 4 passes (its spec's §19).

### Complexity
M

### Acceptance Criteria
- Golden output per provider and stage; re-running is idempotent; never overwrites existing files without `--force`; re-running a newer stage's release with `--force` upgrades the files (Spec 043 §6.4).

### Risks
- CI file layouts vary (existing workflows); start by writing new files only.

### Why separate
Templates and onboarding UX change often and depend on integrations being final.

## Spec 044: Agent Skills & `xping skills install`

### Purpose
Give coding agents the evidence and the rule "don't weaken tests; run `xping check --local`" (pre-spec §8).

### Scope
- In: skill content, bundled in the CLI (`Xping.Cli/Skills/skill.md`, an embedded resource; not fetched, not a separate `xping-dev/skills` repo): when to run Xping, how to read JSON, what not to do. Skills declare the JSON major they read and stop with a clear message on an unknown major; they show unknown rules from the generic fields (Q22). Versioned with the CLI's JSON schema.
- In: install locations per agent: Claude Code (`.claude/skills/xping/SKILL.md`), Copilot (`.github/skills/xping/SKILL.md`), Cursor (`.cursor/rules/xping.mdc`), and `--path` for any other Agent Skills reader. Tools that read only AGENTS.md get `init`'s block (Spec 043); `skills install` never writes AGENTS.md or other instruction files.
- In: skills that repeat the AGENTS.md rules `init` writes (Spec 043 §9.1 owns that text: never weaken a test, run `xping check --local --agent`, never change, copy or remove a fingerprint, `xping fingerprint add <file>` for a new test, never silence Xping with suppressions or config) and add how to read the JSON. `init` doesn't install skills; it suggests `xping skills install`.
- In: skills run `xping check --local --agent --format json`, so agents see the stricter verdict while they work (Q18).
- Detailed spec: [`user-facing/044-agent-skills.md`](user-facing/044-agent-skills.md). `SkillsPipeline` in `Xping.Cli/Skills`: repository → targets (`--target`, else detected from files git sees; none is new XPD066 `SkillTargetUnknown`, exit 2) → render (one body, a wrapper per target) → compare → write, with Spec 043's file rule and writer (kept with XPD065, renamed `FileKept`; `--force` replaces). The Rules section is inserted from Spec 043's AGENTS.md template, so the two can't drift; Spec 043 §9.1 gains a fifth rule against suppressions. The skill names only stable Spec 007 fields, checked against the schema by a test. No CLI version in the files. No new exit code.

### Dependencies
005, 007, 019, 039, 042, 043, 080. Needs 043 stage 3 (`capture`: the shared file writer and the full AGENTS.md block). 043 stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: once that stage is in `main`, the user builds this spec interactively too.

### Architectural decisions
- Bundle skills in the binary vs fetch from repo. **Decided: bundle** (no outbound calls), with the text in this repository so a field change and the skill change land in one PR.

### Complexity
S

### Acceptance Criteria
- Install writes expected files per agent target; content references only stable JSON fields.

### Risks
- Agent skill formats change quickly. Targets are data (`targets.json`).

### Why separate
Content work with its own audience.

## Spec 045: ~~Baseline Mode~~ — Dropped

**Dropped 2026-11-27 (Q1).** The number stays retired and is not reused.

Every rule reports only on tests in the diff, so every finding is new by construction and a baseline file would change nothing. What baseline mode was meant to fix is covered elsewhere:

- **Noise on adoption** (pre-spec §11.1): repo-wide rules are scoped to the diff (Spec 033). Existing problems are listed only on request by `xping fingerprint add --check` (Spec 042).
- **Failures already broken on main:** XP005 with history (Spec 032).
- **A finding the reviewer accepted, repeated on each push:** inline suppression with a reason (Spec 019).

Revisit only if a full-repo audit command is added later.

## Spec 046: Generated Reference Docs

### Purpose
Rule pages (XP001…), `.xping.yml` reference and command reference generated from code, pulled by `xping-dev/docs` (Q6 of migration plan).

### Scope
- In: rule metadata (ID, slug, category, title, rationale, examples, suppression) in code; rule pages and the index grouped by category (Q19); diagnostics (`XPDnnn`) listed on their own page; generator writes `docs/reference/rules/*.md`, `config.md`, `commands.md`; a test fails when generated docs are stale.
- Detailed spec: [`user-facing/046-reference-docs.md`](user-facing/046-reference-docs.md). Generated: `rules/index.md` and `rules/xpNNN.md` (from `RuleCatalog` and a Markdown guide per rule), `config.md` (from `schema/config.schema.json` and `samples/config/full.xping.yml`), `commands.md` (from the System.CommandLine tree, not `--help` text). Hand-written, with their existing sync tests: `exit-codes.md`, `diagnostics.md`; also `sarif.md`, `ci.md`, `history.md`. No generated pages for the data schemas in v1. `RuleDescriptor` gains `Summary` (plain, ≤ 200 characters), `InlineSuppressible` (`PolicyEngine.InlineUnreachableRuleIds` derives from it) and `SuggestedSuppressionKey` (`test`/`path`, advice for docs and messages); `RuleCatalog.HelpUri` = `https://docs.xping.io/reference/rules/xpNNN.html`, keyed by ID. Guides (`Xping.Core/Rules/Guides/XPnnn.md`, embedded, five fixed sections) feed the pages and SARIF `help.markdown`. SARIF, the PR comment and Code Quality link `HelpUri`; text and JSON don't. The generator is test code in `Xping.Cli.Tests`: `TheReferenceDocsAreCurrent` compares byte for byte in `dotnet test`, the explicit `RegenerateReferenceDocs` rewrites. Pages carry a marker line, no version or date. `xping-dev/docs` imports `docs/reference/rules/` to `reference/rules/` (one PR there).

### Dependencies
004, 005. The command page follows the CLI tree as commands are built; it blocks nothing.

### Architectural decisions
- Generator in a test project, not a shipped command or a `tools/` project; checked by a test, no `--verify` option.
- Exit codes and diagnostics stay hand-written: their prose has no reader in code, and their sync tests already run in CI.
- Rule prose in embedded Markdown guides, not C# strings; shipped so SARIF help works offline.

### Complexity
S

### Acceptance Criteria
- `docs/reference/` generated and checked in CI like `exit-codes.md`.

### Risks
- Low. An old binary links the latest rule page (IDs are never reused). Every change to a command, option, rule or config key regenerates pages.

### Why separate
Docs tooling, not product behaviour; needed for SARIF rule metadata and PR comment links.

## Spec 080: `xping capture`

### Purpose
Collect reliable per-attempt evidence for XP005, whatever the reporting tool records (Q3). It wraps the test command, then re-runs only the failed tests in the same job, so flaky vs real is decided from the same commit on the same runner.

### Scope
- In: `xping capture [options] -- <test command>`. Reads `capture` and `results` from the head `.xping.yml` (Spec 005 §10). Runs the command as argv, with no shell. Passes stdout, stderr, environment and working directory through, and forwards Ctrl+C.
- In: after the first run, import the results (Specs 020–022), select failed tests, re-run them N times via Spec 081. Caps: number of tests (default 10), attempts (default 2 re-runs), total time.
- In: re-run evidence comes from result files only, never a re-run's exit code (tests failing again exit non-zero). From each re-run's sessions keep an execution only when its key is in the producing invocation's `Keys`, from the first such invocation of the attempt, matched on `(key, target)` or on the key alone when the first run had no target (Spec 081 §1): Spec 081 may run more (a whole parameterized method). A selected test with no re-run execution is reported as not re-run. Read `global.json` for Spec 081's `DotnetMode`. When a template has no `{results}`, move the first run's result files aside before the first invocation, read each invocation's results before the next starts, and restore the first run's files after the last. Never start a batch file (`.cmd`, `.bat`) with an invocation that isn't `CmdSafe`. Emit Spec 081's XPD048/XPD049 (an invalid `capture.rerunCommand` is an XPD048 warning, never exit 2); record each invocation's scope in `summary.json`.
- In: write one group per `capture` call to `.xping/capture/<group>/`: the first run's sessions as imported (one per result file, ids and producers kept) and one `xping-capture` session per re-run attempt (`origin: xpingRerun`). `check`, `check --local` and `record` read them.
- In: exit with the original test command's exit code. A pass on re-run never turns the build green. If the re-run phase itself fails, warn and still exit with the test command's code: Xping never hides a test failure.
- In: exit codes (Q29, decided). `capture` is a transparent wrapper and the documented exception in `exit-codes.md`:
  - Command ran: its exit code exactly (`dotnet test` 1, `pytest` 5 "no tests collected", …), never mapped.
  - Command killed by a signal: 128 + n (Ctrl+C → 130, matching `Cancelled`).
  - Command never ran, following `env`/`timeout`/`nice`: 64 bad `capture` arguments, 126 found but not executable, 127 not found. 126 and 127 are new entries in `ExitCodes.cs`, used only by `capture`.
- In: `summary.json` per group (`schema/capture.schema.json`) with the command's exit code and attempts. `check` reads its run, times and HEAD commit to select groups; using the exit code (a non-zero exit with no failing test) is left for later.
- Detailed spec: [`user-facing/080-capture.md`](user-facing/080-capture.md). `CapturePipeline` in `Xping.Cli/Capture`; pure selection and evidence in `Xping.Core/Capture`; group reading in `Xping.Evidence/Capture`. Program lookup by `PATH`/`PATHEXT`, no shell, inherited stdio; signals handled until exit; SIGTERM/SIGHUP/SIGQUIT forwarded, SIGINT only when not in the terminal's foreground process group. A config or git error is XPD068 and the command still runs. Only result files written during the first run are imported. Failed tests by Spec 032 §4.1; the test cap counts only tests Spec 081 can re-run; caps `--max-tests 10`, `--reruns 2`, `--rerun-timeout` (the first run's wall time, at least 60 s), measured in phase 3 and kept (two attempts add about 2 × (1 s + the selected tests' time)). Raw re-run files go to the system temp folder. A re-run execution keeps the first run's identity and target. Reading (settles Specs 039 and 043): `--results` replaces everything; in CI with no `--results`, this run's groups (Spec 022 §7.1's rules on `summary.json`) replace config `results` and the store (XPD070 says so); locally the newer of the chained groups on HEAD's line of history and the store's latest run. CI prunes other runs' groups. New XPD067 `CaptureNoResults`, XPD068 `CaptureFailed`, XPD069 `TestsNotReRun`, XPD070 `ResultsFromCaptureOnly`; exit codes 126 `CommandNotExecutable`, 127 `CommandNotFound`.
- Out: CI-level re-runs ("Re-run failed jobs", Spec 082).
- Out, permanently (Q30, decided): letting proven-flaky tests pass. No option, flag or policy makes a pass on re-run change the exit code.

### Dependencies
001, 002, 005, 008, 020–022, 023, 024, 081.

### Architectural decisions
- Pass-through, not mapping (Q29): mapping test failures to one Xping code would lose the runner's own meanings that CI scripts rely on.
- Re-running a test alone can make an order-dependent test pass. The evidence records "passed when re-run alone", so XP005 says "order-dependent", not "flaky, unrelated", unless history shows the test flaky on main (Spec 032 §8).
- Decided: defaults 10 tests, 2 re-runs, the first run's wall time (at least 60 s) for all re-runs; phase 3 measures the CI time they add and adjusts.
- Decided: one `summary.json` per group, not one for the folder: a job can run `capture` twice.

### Complexity
M

### Acceptance Criteria
- A fake test runner in `samples/` fails a test on its first run only (via a counter file; no sleeps). `capture` produces two attempt sessions, and the exit code equals the first run's.
- A test that fails on every attempt yields three failing attempts with the same failure signature.
- An unknown runner gives one run, a diagnostic and the original exit code.
- Caps are respected, and output is passed through unchanged.
- Exit codes: a fake runner exiting 5 gives 5; a missing command gives 127; a non-executable file gives 126; a runner killed by SIGTERM gives 143; bad arguments give 64. The exit-code sync test covers 126 and 127.

### Risks
- Extra CI time; re-runs of tests with side effects (shared databases).
- Teams may read "Xping re-runs tests" as a retry tool. Docs and the exit-code rule must make clear it is evidence only.

### Why separate
New command with process control and its own exit-code contract. It is the main evidence source for XP005.

## Spec 083: `xping stats`

### Purpose
Adoption evidence without telemetry (Q6). The command prints anonymous totals from the team's own history. The team shares them by hand (survey, issue) if it wants; the tool never sends anything.

### Scope
- In: read the local copy of the history ref (`refs/remotes/origin/<history.ref>`, or `--history-ref`, Spec 005 §9) and print lifetime totals: time span, last compaction, runs recorded, test results (flaky, failed), tests tracked, environments, changes analyzed and findings per rule on merged changes. Text and `--format json`.
- In: findings counts need a source, because PR checks don't write history. `record` analyzes the first-parent change of the commit it records with Spec 027's diff pipeline and adds one change file per commit (`changes/<xx>/<sha>.json`, per-rule counts only: no paths, names or messages).
- In: output contains no repo names, test names, paths or users.
- Out: any upload; the survey itself.
- Detailed spec: [`user-facing/083-stats.md`](user-facing/083-stats.md). `StatsPipeline` in `Xping.Cli/Stats`, totals in `Xping.History/Reading`, writers in `Xping.Reporters/Stats`. `stats` reads only the local ref (Spec 026's `LocalRef`), never fetches and detects no provider; no local copy, or an unusable one, is new XPD071 `StatsHistoryUnavailable`, exit 2. Counts live in a per-commit change file, not in the run file: run files are per job and environment (a change would count once per leg) and are pruned after `retainDays`; the commit-named path (sharded by SHA prefix) deduplicates by `AlreadyExists`. Push runs only. `compact` folds change files older than `retainDays` into `state.changeTotals` and deletes them, so `changes/` stays bounded. A multi-commit push counts only its tip (lower bound). The change is diffed from H's first parent directly (Spec 011 `FirstParent`), so a depth-1 checkout never deepens; any failure in the stage is XPD072, never exit 70. Counts are after policy: findings and suppressed findings per rule, no levels. A change `record` can't analyze is new XPD072 `ChangeNotAnalyzed` (warning); the run is still recorded. `state.prunedRuns` (Spec 006) keeps the lifetime run count after retention. JSON has its own schema, `schema/stats.schema.json` v1.0. Dates only, no times. No new exit code.

### Dependencies
005, 006, 007, 008, 011, 025, 026, 027, 033, 034, 038, 039, 040, 041.

The rules engine (018) comes through 027.

### Architectural decisions
- Counting findings in `record` adds the diff pipeline's time to the first default-branch job of each commit, a file kind (`change`), `state.prunedRuns` and `state.changeTotals` to the history format (Spec 006), and a fold step to `compact`.
- The same per-rule counts could later feed the paid audit reports (Spec 076).

### Complexity
M

### Acceptance Criteria
- A fixture history gives the expected totals; the output contains no identifying strings (a test scans it for names and paths from the fixture).
- A guard test confirms the command makes no network calls.

### Risks
- Teams may not bother sharing; the public signals in pre-spec §11.10 have to carry most of the measuring.
- Counts are a lower bound (multi-commit pushes, changes that failed analysis).

### Why separate
New command with a privacy contract of its own, and a small extension to `record`.

## Spec 084: `xping history verify`

### Purpose
Detect tampering with history after the fact (Q7, part C), and repair it. `compact` runs the verification first, in process, up to the commit it compacts (Spec 041 §4.5); `xping history verify` is for ad-hoc checks; `xping history repair` rolls a failed history back.

### Scope
- In: fetch the full history ref (`history.ref`, or `--history-ref`, Spec 005 §9; not `--depth=1`; Spec 026's `FetchFullAsync`) and walk its first-parent chain, judging each commit against its parent as stored, by content, never by message:
  - **Append-only:** run and change files (`changes/`, Spec 083 §5) are only added; a valid one is removed only by a compaction; `meta.json` never changes. Deleting an invalid file is allowed.
  - **Stats match runs:** every commit that changes `stats/state.json` is a compaction; replay `HistoryCompaction.Plan` on its parent with its own `compactedAt`, window, retention and producer, and compare blob IDs, so shards, `state.folded`, aliases, `prunedRuns`, `changeTotals` and the deleted files are all covered. A compaction rebuilt on a newer tip is replayed from the earlier commits back to the previous compaction. A `compactedAt` in the future is a mismatch.
  - **Format:** every file at the verified commit validates against the history schema. An invalid file fails verification, so `compact` never folds around one (Spec 041 §4.5).
  - **Rollback:** a commit that restores a good earlier commit's `meta.json`, `stats/` and files, and keeps every valid run and change file added since, clears the mismatches it undoes.
- In: exit 4 and a readable report (one XPD073 per mismatch, capped) on any mismatch, so the scheduled pipeline fails and the team is notified.
- In: `xping history repair`: in a default-branch run with the writer credential, build the rollback to the last good commit, verify it, and push it fast-forward. No force push. Documented in `docs/reference/history.md#repairing-history`, with a reset as the last resort.
- In: measure the daily replay on a year of Spec 006 §12's generated history; target 10 minutes, fetch excluded.
- Out: preventing writes (provider setup, Specs 010 and 043); signatures (not planned); verifying a developer's local copy.
- Detailed spec: [`user-facing/084-history-verify.md`](user-facing/084-history-verify.md). Verifier in `Xping.History/Verification` over an `IHistoryLog` (git and in-memory); `Xping.Cli/History` with `verify` and `repair`. New exit code 4 `HistoryVerificationFailed` (1 is "blocked", 3 is Spec 042's); `compact` uses it too. New XPD073 `HistoryMismatch`, XPD074 `HistoryNotRepaired`; XPD061 shared with `compact`. `Plan` truncates `now` to milliseconds so `compactedAt` replays exactly. The fold's output is part of the history format within a major (Spec 006 §4). Store gains `RefreshFullAsync` and `PushFromCloneAsync` (Spec 026). If the cost target is missed, the fallback is replaying only the last `retainDays` of compactions where force pushes are blocked (Spec 010 T2).

### Dependencies
005, 006, 008, 026, 040 (`ProviderStage`).

Spec 041 depends on this spec, not the reverse; its phase 1 later moves `repair`'s write check onto the shared `WriteGate`.

### Architectural decisions
- Replay the history ref (Q14): for each compaction, the previous stats folded with the runs it consumed must equal the new stats, byte for byte. Pruned run files are still in git history, so the check is exact for counters and window.
- Exit code 4 for "failed verification" (a new code; never reuse one). `compact` exits with the same code when its verification fails (Spec 041 §6.2). A library call that verifies a full clone up to a given commit, for `compact` (Spec 041 §8).
- Repair forward with a rollback commit, never a rewrite, so branch protection stays on.

### Complexity
M

### Acceptance Criteria
- Fixtures: a commit editing an old run file, a hand-edited window duration in a shard (shards hold no p99; Spec 025 derives it), a malformed file — each reported; an untouched history passes.
- Deterministic: the same history gives the same report.
- A repaired history verifies, and the next `compact` folds it.

### Risks
- A forged *new* run file pushed with the writer credential passes; only part A (provider setup) prevents that.
- Without Spec 010 T2, a careful rewrite of the ref passes too.
- The replay grows with the history's age; measured, with a fallback.

### Why separate
New commands with their own exit code; the detection half of history trust, independent of the write path.

## Spec 085: Rule XP009 — Expectation Changed

### Purpose
Show reviewers every changed expected value and snapshot, so "the code changed and the test was edited to match" gets a human look (Q17). It is not a weakening: the assertion keeps its strength, only the expected value moves.

### Scope
- In: per paired test (Spec 017), a same-aspect assertion pair (same root and aspect, Spec 028 §6.1 passes 1 and 3) at the same level whose expectation differs: `expected` (Spec 003) or an `exactCount`. `Assert.Equal(42.50m, fee)` → `Assert.Equal(40.00m, fee)`, `Assert.True(ok)` → `Assert.False(ok)`, `Times.Once` → `Times.Exactly(2)`. Bounds, tolerance and other counts are never XP009's.
- In: XP001 and XP009 share one pairing (`AssertionPairs`, moved out of XP001). Passes 1 and 3 prefer the same level, expectation and parameters, then the same level. A lower level or looser parameter is XP001; the same level and another expectation is XP009. One pair fires both only when it has both edits.
- In: a new optional fact `expected.resolved`: the literal a name folds to (Spec 014 §5.2's lookup), so `var want = 42.50m;` → `40.00m` is seen while `fingerprint` stays `want`. Spec 014 §8.5 writes it for C# (it owns the lookup).
- In: changed snapshot files from the change set (Spec 011), matched by globs: defaults `**/*.verified.*`, `**/__snapshots__/**`, `**/*.snap`; configurable in `analysis.snapshots` (Spec 005). Modified, or renamed with other content (`SourceFilePair.SameContent`, new in Spec 011), fires; added, deleted and exact renames don't. A Jest or Vitest `.snap` fires only when an existing entry's value changed. Always a file finding; the class is guessed from a Verify-style file name for grouping only.
- In: messages by whether the class under test changed in the same PR (Spec 018):
  - Both changed: "Behaviour change in `FeeCalculator`: expected value on `fee` changed from `42.5` to `40`. Confirm it's intended."
  - Only the test changed: "Expected value on `fee` changed from `42.5` to `40` with no change to `FeeCalculator`. Was the old value wrong?"
  - Unknown (`changed: null`, e.g. the production file was over the file cap), no guess, or a snapshot: neutral ("Expected value on `fee` changed from `42.5` to `40`.", "Snapshot `…` changed."). Never the "only the test changed" wording.
- In: info by default, confidence always `high`, no ceiling; teams can raise it to warn or block in `.xping.yml`.
- In: update the rule's guide (`Xping.Core/Rules/Guides/XP009.md`, Spec 046 §3.4) and summary from what is built, and regenerate the reference pages.
- In: each finding carries the class under test, when there is a guess, as a `classUnderTest` string in a context evidence item's `data` (last, with `changed` and `paths`). The PR comment groups by it (Spec 035 §5.3).
- Out: judging whether the new value is right (no deterministic way); case data (`[InlineData(42.50)]` → `40.00`); values declared in other files.
- Detailed spec: [`user-facing/085-xp009-expectation-changed.md`](user-facing/085-xp009-expectation-changed.md). `ExpectationChangedRule` in `Xping.Core/Rules/ExpectationChanged`, `AssertionPairs` in `Xping.Core/Rules`. Updates Specs 003 (`resolved`, fixture `expected-local-changed`), 004, 011 (`SameContent`, stat-dirty files without text), 013 (§10.2), 014 (§8.5 writes `resolved`), 028 (§6.1 rounds, shared matcher, §5 key) and 035.

### Dependencies
003, 004, 005, 011, 013, 014 (`resolved`), 017, 018 (class-under-test flag), 028 (`ChangeGroups`, pairing), 046 (guide).

### Architectural decisions
- Its own rule ID (XP009, Q19), not part of XP001, so teams set its policy separately.
- Old and new values are shown, in normalized form (`42.5`), only when both are literal (or resolved) and at most 40 characters; otherwise the message names the assertion.
- Reporters put XP009 findings at `info` in their own "Expectations changed" section (Specs 034, 035); raised by policy, they sit with the gating findings.

### Complexity
S

### Acceptance Criteria
- The `FeeCalculator` fixture (production and test changed) gives one info finding with "`42.5` to `40`"; the same test change without the production change gives the "with no change to `FeeCalculator`" message.
- A changed `.verified.txt` for an existing test fires; a new snapshot for a new test doesn't; an exact rename doesn't.
- A strength drop (`Equal` → `NotNull`) gives XP001, not XP009.
- `var want = 42.50m;` → `40.00m` with `Assert.Equal(want, fee)` fires.

### Risks
- Noise in PRs that change many expectations on purpose (a pricing change touching 40 tests). The comment groups them by class under test and caps the list.
- Case data and strict roots (a renamed local) are missed.

### Why separate
New rule with its own ID and policy, built on facts other rules already produce; small and testable on its own.

## Spec 086: Rule XP010 — Pipeline Weakened

### Purpose
Catch weakening outside test code: CI and test-config edits that make failing tests stop failing the build (Q27). No test file changes, so XP001–XP004 see nothing.

### Scope
- In: diff-only, a fixed list of patterns per file type, compared structurally (YAML, XML, JSON trees), so reformatting fires nothing:
  - Pipeline YAML (GitHub workflows and composite actions, `.gitlab-ci.yml` with same-file `extends`, `azure-pipelines.yml` and templates): `continue-on-error`, `allow_failure`, `continueOnError` added on a test step or its job; `|| true` or other exit-code masking; a test step disabled by a literal-false condition; a test filter added (changed: `medium`, ceiling `info`; removed: silent); skip and ignore-failure flags; a test step removed; a workflow that no longer runs on pull requests. A test step is one running a listed runner (`dotnet test`, `pytest`, `npm test`, `mvn test`, `go test`, …) or `xping check`; `xping capture --` is transparent.
  - Test config (`*.runsettings`, `xunit.runner.json`, `testconfig.json`): filters added, timeouts loosened, "fail on …" settings turned off.
  - Build files (MSBuild projects and props, `.sln`/`.slnx`/`.slnf`): coverage threshold lowered (coverlet), `IsTestProject` set to false, a test project removed from every changed solution.
  - `.xping.yml`: policy lowered, a `path` suppression added, `analysis.tests` or `analysis.snapshots` narrowed (there are no `--config`, `--policy` or `check --history-ref` options, Spec 005 §3, §6.7, §9). On the PR itself none of these has effect until merged (Spec 005 §10); XP010 makes the change visible.
  - A pipeline whose head no longer parses while its base had test steps.
- In: category `pipeline`, default warn; the message quotes the changed line. One finding per pattern and changed line per file.
- In: update the rule's guide (`Xping.Core/Rules/Guides/XP010.md`, Spec 046 §3.4) and summary from what is built, and regenerate the reference pages.
- Out: understanding arbitrary scripts; parents and templates in other files; conditions other than literal false; other ecosystems' test configs (Specs 072–074); anything beyond the listed patterns.
- Detailed spec: [`user-facing/086-xp010-pipeline-weakened.md`](user-facing/086-xp010-pipeline-weakened.md). `PipelineWeakenedRule` in `Xping.Core/Rules/PipelineWeakened`, with its own YAML reader (anchors, merge keys, an expansion limit). No new diagnostic. Adds `PolicyEngine.Decide` (Spec 019) and `FileClassifier.BuiltInRole` (Spec 011); updates Specs 004 (discriminator, ceiling) and 085.

### Dependencies
004, 005, 011 (file classification: pipeline and test-config files), 018 (rule list), 019 (`Decide`), 046 (guide).

### Architectural decisions
- Pattern table per file type, reviewable like the assertion table (Q9); YAML and XML parsing, no Roslyn. Can be built in parallel with the C# rules.
- Xping can't guard its own step: PR pipelines run the PR's version of the workflow, so a deleted `xping check` step or `continue-on-error` on it just stops Xping. The defence is a required status check, set up by `xping init` (Spec 043).

### Complexity
M

### Acceptance Criteria
- One fixture per pattern and provider fires; reformatting the YAML (indentation, key order) without a semantic change doesn't.
- Lowering `<Threshold>80</Threshold>` to `60` fires; raising it doesn't.
- `continue-on-error` on a non-test step (lint, deploy) doesn't fire.

### Risks
- Telling a test step from other steps by command patterns (`dotnet test`, `pytest`, `mvn test`, `xping capture`); unknown runners stay silent.
- Legitimate filter changes (moving slow tests to a nightly job) fire as warn; teams suppress with a reason.

### Why separate
Different inputs (YAML, XML) and a different pattern list from the C# rules; its own precision study.

## Spec 087: README badge

### Purpose
A README badge, like a CI or coverage badge, that shows a repository's visitors that Xping analyzes its merged changes and whether any weakened the tests without a reviewed suppression. Adoption signal and growth channel: every badge links to Xping's docs.

### Scope
- In: counts from history only, never from a PR: changes analyzed (lifetime: `state.changeTotals` plus change files, Spec 083) and unreviewed weakenings (unsuppressed findings of `weakening` and `pipeline` rules in change files recorded in the last `badge.window` days, default 30, shortened to `history.retainDays` with XPD104). A suppression with a reason (Spec 019) is the acknowledgement; no PR label, no provider API call.
- In: four states (`pending`, `intact`, `warn`, `fail` from `badge.failAt`, default 3) with fixed text (`intact · 412 changes`, `2 unreviewed weakenings · 30d`).
- In: two files on the history branch, `badge/xping.svg` (shields "flat" style, Xping logo, label color `2b2a2a`, Verdana width table) and `badge/xping.json` (shields.io endpoint format). Output, not history: never read for content, ignored by `history verify`, the only paths the stores overwrite.
- In: written by `record` (with the run files, every run that appends) and `compact` (daily, so the window moves without merges; an empty plan with a changed badge commits the badge alone). Deterministic bytes: an unchanged badge is never rewritten.
- In: `badge` config section (`mode: on | off`, `window`, `failAt`); `docs/reference/badge.md` with GitHub, GitLab and shields snippets; one `init` setup step.
- Out: PR badges, other badges, a report page behind the badge, Azure DevOps and private-repository embedding, Spec 069's file stores, an `xping badge` command.
- Detailed spec: [`user-facing/087-readme-badge.md`](user-facing/087-readme-badge.md). Totals in `Xping.History/Reading` (`BadgeTotals`), model and text in `Xping.Core/Badge`, writers in `Xping.Reporters/Badge`, `BadgeStage` in `Xping.Cli/Pipeline` shared by `record` and `compact`. `IHistoryStore.AppendRunsAsync` gains outputs (written whatever the tip holds, never a commit alone); `CommitCompactionAsync` may write outputs. A badge-stage failure is new XPD105 `BadgeNotWritten` (warning): the run or compaction is still written, exit code unchanged. New XPD104 `BadgeWindowShortened` (warning). No new exit code or command. Updates Specs 005 §4, §6, §11; 006 §3, §11; 026 §6; 040 §4.7.1, §4.9; 041 §4.6–§4.8; 043 §10.4.

### Dependencies
004, 005, 006, 026, 040, 041, 043, 046, 083, 084.

### Architectural decisions
- Reuses Spec 083's change files, so the badge needs no new history data and nothing about PRs or people reaches the branch.
- The history branch gains Xping-owned output paths that are overwritten, an exception to append-only that covers only `badge/` and is outside what `history verify` checks.

### Complexity
M

### Acceptance Criteria
- A fixture history gives the expected state and text for every row of the state table; suppressed findings, findings of other categories and changes outside the window don't count.
- `record` writes both badge files in the same commit as its run files, and doesn't rewrite them when the bytes are unchanged; a scheduled run that moves the window past the last weakening turns the badge green.
- `compact` with an empty plan commits a changed badge alone, and `history verify` passes on that commit.
- A failure in the badge stage is XPD105, and the run or compaction is still written with an unchanged exit code.
- The SVG is well-formed, embeds the logo inline with no external reference, and has a width for every character the messages can contain; both files contain no repository, ref, commit, rule, test, file or user name.

### Risks
- Multi-commit pushes count only their tip (Spec 083), so `intact` can hide a weakening in an unanalyzed commit.
- Racing writers leave the badge a step behind until the next `record` or `compact`.
- Anyone with the writer credential can forge the badge; nothing verifies it.
- An agent can keep the badge green with a suppression; the PR comment and the agent overlay (Spec 019) are what catch it.

### Why separate
A public output with its own privacy rule and a store-contract exception, built on top of `record`, `compact` and Spec 083's data.

---

# 4. Integrations

## Spec 047: GitHub Provider Adapter

### Purpose
Fill the provider contract for GitHub Actions.

### Scope
- In: verify Spec 008's GitHub reader against recorded, scrubbed env and event payloads for every event Xping handles; `IProviderApi` (Spec 008 §6): job and run start time from the jobs API (`actions: read`), the default branch when the event file lacks it, PR text, the PR of a fork `workflow_run` by head SHA and repository (`pull-requests: read`); recorded API responses for the lookups and Spec 035's comment client; real-run checks other specs left open (Spec 036's step summary, Spec 035's word joiner, Spec 024's reusable workflows and container jobs).
- In: `workflow_run` context for `xping comment` (Spec 051): the PR number and head SHA read from the trusted event payload (Spec 008's reader), the fork PR from the lookup.
- Out: the comment client (Spec 035), the history remote and credentials (Spec 026, Spec 010).
- Detailed spec: [`integrations/047-github-adapter.md`](integrations/047-github-adapter.md). `GitHubProviderApi` behind `GitHubAdapter.CreateApi`; fixtures and recorder in `samples/providers/github/`. A fork `workflow_run`'s PR comes from the open-PR list only: the real runs showed `commits/{sha}/pulls` never finds one (§15). No new diagnostic (XPD021). Updates Spec 008 §3, §4, §6 (`TriggeringRun.IsPullRequest`; PR text filled by a title; `ApiLookup` shape and per-field gaps; `PullRequestOfRun` only for a `pull_request`-triggered run; retry on a rate-limit 403; no redirects; GitHub PR text) and Spec 035 §9.3 (`User-Agent`, no redirects).

### Dependencies
008; 035 (the reshaped GitHub client helpers, phase 2); 026, 035, 036 for the real-run checks (phase 3).

### Complexity
S

### Acceptance Criteria
- Env/payload fixtures for PR, fork PR, push, schedule, `workflow_run`; contract tests with fake HTTP pass.

### Risks
- Low; mostly migrated code.

### Why separate
One adapter per provider keeps provider quirks isolated (module boundaries already enforce it).

## Spec 048: Azure DevOps Provider Adapter

### Purpose
Fill the provider contract for Azure Pipelines.

### Scope
- In: verify Spec 008's Azure DevOps reader against recorded, scrubbed env for every build reason and job shape Xping handles (its † fields: pool, runner type, run start, job and leg names); `IProviderApi` with `System.AccessToken`: job start time (timeline API, the record of `SYSTEM_JOBID`), run start (build API) when `SYSTEM_PIPELINESTARTTIME` is missing, default branch (repository API), PR title and description (PR API), otherwise absent (Q28); recorded API responses for the lookups and Spec 035's thread client; real-run checks other specs left open (Spec 036's summary upload from stdout and stderr, its section name and HTML; Spec 011's fetch by SHA from Azure Repos; Spec 024's job names).
- In: fork builds (no secrets, limited token by default): summary only, no comment (Q8).
- Out: the thread client (Spec 035), the history remote and credentials (Spec 026, Spec 010), Azure DevOps Server recordings.
- Detailed spec: [`integrations/048-azure-devops-adapter.md`](integrations/048-azure-devops-adapter.md). `AzureDevOpsProviderApi` behind `AzureDevOpsAdapter.CreateApi`; fixtures and recorder in `samples/providers/azure-devops/`. No new diagnostic (XPD021). Same request rules as Spec 047 (no redirects, 30 s for all lookups); a `203` sign-in page is a refused token, a `302` an unexpected redirect; `Bearer` for `System.AccessToken`. Updates Spec 008 §3–§6 (`JobId`, `RunProject`, `RepositoryOnProvider`, the repo's project from `BUILD_REPOSITORY_URI`, PR number of a GitHub repo, run-start fallback), Spec 026 §3.1 and Spec 035 §9.3.

### Dependencies
008; 024 (`EnvironmentCapture`, phase 1); 035 (the reshaped Azure DevOps client helpers, phase 2); 047's lookup shapes (whichever is built first adds them); 011, 026, 035, 036 for the real-run checks (phase 3).

### Complexity
S

### Acceptance Criteria
- Env fixtures for PR and CI builds; contract tests pass.

### Risks
- ADO Server (on-prem) versions differ.

### Why separate
As 047.

## Spec 049: GitLab Provider Adapter

### Purpose
Fill the provider contract for GitLab CI.

### Scope
- In: verify Spec 008's GitLab reader (all fields from `CI_*` env, incl. `CI_MERGE_REQUEST_TITLE` and `CI_MERGE_REQUEST_DESCRIPTION`, Q28) against recorded, scrubbed fixtures of every pipeline kind (MR, merged results, merge train, fork MR in the fork and run in the parent, child pipelines, push, tag, schedule, manual); the token roles (`XPING_GITLAB_TOKEN` notes only, `CI_JOB_TOKEN` history reads only); recorded API responses for Spec 035's note client; real-run checks other specs left open (Spec 036's Code Quality per tier and log section, Spec 011's fetch by SHA and fast-forward merge trains, Spec 086's `pipefail`, Spec 024's names). Results go to the Code Quality report on MR pipelines (not on an error result) and, with `--output`, to a job-log section (Spec 036); MR notes only when a project access token is configured (Q5).
- Out: the note client (Spec 035), Code Quality and the log section (Spec 036), the history remote and the writer credential (Spec 026, Spec 010).
- Detailed spec: [`integrations/049-gitlab-adapter.md`](integrations/049-gitlab-adapter.md). No `IProviderApi`: `CreateApi` stays `NoProviderApi` (everything is in env; a description cut at 2 700 characters is used as is). Fixtures and recorder in `samples/providers/gitlab/`, multi-line values as JSON strings. No new diagnostic. Updates Spec 008 (child pipelines with MR variables read as their MR, others stay `Other`; description rules; a fork MR pipeline run in the parent reads history with the job token), Spec 026 §4.1, Spec 011 §16, Spec 024 §4.2, Spec 035 §9.3 (`User-Agent`, `PRIVATE-TOKEN`), Spec 036 §15 (tiers from GitLab's docs), Spec 043 §17 and Spec 086 (`pipefail` holds for bash and BusyBox sh, not dash-only images; Windows PowerShell on gitlab.com fails the job too). Real runs on gitlab.com (§16): every check not dropped passes, after fixes to Spec 026 §5.3 (git 2.43 dies on `cat-file` of a promised blob) and Spec 035 §9.1 (GitLab trims a note's trailing newline).

### Dependencies
008, 010, 024, 047 (fixture and request conventions); 035 (the reshaped GitLab client helpers, phase 2); 011, 026, 035, 036, 038, 040 for the real-run checks (phase 3). Not `init`: phase 3's real runs need no built `init`, and `init`'s GitLab stage needs this spec.

### Complexity
S

### Acceptance Criteria
- Env fixtures for MR, fork MR, default branch, schedule.

### Risks
- The job token can't post notes on any version (GitLab documents only `GET` notes endpoints for it) → MR notes need a project access token (Premium on gitlab.com); Spec 010 T9 records the answer.

### Why separate
As 047.

## Spec 050: PR Authorship Detection

### Purpose
Know whether a PR came from a coding agent, so policy can differ (pre-spec §11.3).

### Scope
- In: signals: `Co-authored-by` trailers, bot accounts, branch prefixes, commit metadata; output: human / agent / unknown with the signals that matched (they name the agent). Extra patterns from config are not in config v1 (Spec 005 §6.7).
- In: a PR is `agent` if any commit in it carries an agent signal (Q18), including a human finishing an agent's branch.
- Out: provider API calls. Inputs are git and the context Spec 008 already read.
- Detailed spec: [`integrations/050-pr-authorship.md`](integrations/050-pr-authorship.md). `AuthorshipDetector.Detect(commits, pullRequestFacts)` in `Xping.Core/Authorship` over a data catalog of agents (emails, bot logins, branch prefixes, a marker line), verified row by row against recorded public PRs. Spec 011's one `git log` also reads author and committer emails and git-parsed `Co-authored-by` trailers (`ChangeSet.Commits` replaces `CommitMessages`); Spec 008 adds `PullRequest.Author` from GitHub's event file only. Identities only, never names; output quotes catalog values only. `agent` on any signal, `human` when commits were read, `unknown` otherwise. First-parent walk, and commits only when the walk provably stopped at the fork point (`CommitsComplete`); merge queues are `unknown`. Dependency and automation bots are `human`. Signal kinds `pullRequestAuthor`, `commitAuthor`, `coAuthoredBy`, `generatedMarker`, `branchPrefix`. No new diagnostic. Updates Specs 001, 008, 011, 019, 047.

### Dependencies
008, 011, 019, 047 (fixture recorder); 027, 038, 039 for the wiring (phase 2).

### Complexity
S

### Acceptance Criteria
- Fixtures for Claude Code, Copilot agent, Devin, Cursor, Dependabot, human commits.

### Risks
- Signals are spoofable. Safe by design (Q18): the agent overlay can only raise levels, so a stripped signal falls back to the base policy.

### Why separate
Independent heuristic list that changes as agents change.

## Spec 051: Fork-Safe Commenting on GitHub (`xping comment`)

### Purpose
Post the PR comment on GitHub fork PRs without `pull_request_target` ("pwn requests") (pre-spec §11.6, Q8). Later milestone (M5): v1 gives fork PRs the CI-native summary only.

### Scope
- In: two-stage flow. Stage 1, untrusted (`pull_request`, read-only token): tests, `xping check`, upload `CheckResult` JSON as an artifact. Stage 2, trusted (`workflow_run`, defined on the default branch, write token): download the artifact and run `xping comment --from <file>`. Stage 2 never runs PR code.
- In: `xping comment --from <file>`: posts or updates the comment through Spec 035.
  - The target PR comes **only from a provider API lookup by the trusted payload's head SHA and head repository** (Spec 008 §6), even when the payload lists a PR; never from the file.
  - The file is untrusted input: the fork author can edit stage 1 and upload anything. Read it with `CheckResultReader` (Spec 007 §9: size and depth limits, tolerant of a later minor), cap its size, and render it with Spec 035's `CommentReport`, which escapes all text and neutralizes mentions (`@team`) and links for every comment (Spec 035 §7).
- In (option, behind a security review): stage 2 re-runs the diff rules itself on the PR diff, parsing the code without running it, so weakening findings can't be forged. Evidence from test results stays marked as coming from the untrusted job.
- In: workflow templates for both stages, written by `init` (Spec 043).
- Out: GitLab and Azure DevOps. Their fork pipelines get the CI-native summary only (Spec 036); no relay.
- Detailed spec: [`integrations/051-fork-safe-comment.md`](integrations/051-fork-safe-comment.md). `CommentRelayPipeline` in `Xping.Cli/Comments`. Stage 1 is `init`'s `xping.yml` (`name: Xping`), whose `check` writes the result with `--output` and uploads it on fork PRs only; stage 2 is a new `xping-comment.yml` on `workflow_run` with no checkout, no cache and no payload string in a step, where GitHub's `actions/download-artifact` (pinned ≥ 4.1.7) fetches the file, so Xping makes no download (open point: whether Xping may download from blob storage itself stays undecided). The PR always comes from Spec 047's lookup by current head, even when the payload lists one; the file must name the same provider, repository and PR number (new XPD076 `RelayedResultMismatch`, warning). Read with Spec 007's reader (8 MiB, a regular file only), rendered by Spec 035 with a fixed relay notice line (`CommentRelay`, trusted head SHA). Wiring errors (not a GitHub `workflow_run`, no token) are new XPD075 `CommentRelayUnavailable`, exit 2; an unreadable file is new XPD077 and a run with nothing to relay new XPD078 (warnings); everything the run or the file decides is exit 0, so a fork can't turn the relay red, and the result's outcome never sets it. The trusted re-run option is deferred to its own spec. No new exit code. Updates Specs 008 §3, 035 §8.3 and §12, 038 §5.2, 043 §7.2.

### Dependencies
007, 008, 035, 036, 038, 043, 047, 056. Phase 3 needs 043 stage 1 (GitHub diff-only: the `check` job the relay follows). 043 stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: once that stage is in `main`, the user builds this spec interactively too.

### Architectural decisions
- The trusted re-run checks out PR code in a privileged job, which workflow linters (zizmor) flag. Accept it only if the review shows Xping never executes anything from the checkout (no build, no git hooks, no tool restore).
- How the comment marks results that came from the untrusted stage.

### Complexity
L

### Acceptance Criteria
- Both workflow templates pass actionlint and zizmor (or carry a documented, reviewed exception for the re-run option).
- Malicious artifact fixtures (wrong PR number, oversized body, injected Markdown, mass mentions, schema violations) are rejected or escaped, and a test proves the PR number comes from the lookup by the payload's head SHA and repository, not from the file.
- `xping comment` calls only `ApiUrl`: Spec 047's PR lookup and Spec 035's identity and comment calls.

### Risks
- A security design error means repo compromise at customers. Needs a separate security review before release.
- Results from stage 1 can be forged by the fork author; without the re-run option, the comment is only as trustworthy as the fork's own workflow.

### Why separate
Security-sensitive, GitHub-specific, and not needed for private-repo pilots.

## Spec 052: Backfill Core (`xping backfill`)

### Purpose
Remove the cold start: import past default-branch results from the CI provider (pre-spec §3 value layers).

### Scope
- In: iterate past default-branch runs from a backfill source, import results, build run files (slim projection, Spec 006) with `backfilled: true`, write idempotently in batches through `AppendRunsAsync` (one commit and push per batch, Spec 026 §6.2); backfill before the first `compact` where possible, since later it folds as late runs (Spec 006 §7.3), rate limiting, resume.
- Out: per-provider sources (Specs 053–055).
- Detailed spec: [`integrations/052-backfill-core.md`](integrations/052-backfill-core.md). `BackfillPipeline` in `Xping.Cli/Backfill`; `IBackfillSource` (runs, then jobs, then a fetch of result files into a folder) and `BackfillArchive` (safe zip and gzip extraction) in `Xping.Providers.Abstractions/Backfill`, built by `ICiProviderAdapter.CreateBackfillSource`. A manual default-branch job behind `record`'s gate, then `compact` in the same job. A run is skipped when any run file of its commit and run id is in history, so a rerun adds nothing, resume is "run it again" (no state file), and a GitLab or Azure DevOps fan-in is never doubled. A run is written whole (one commit) or not at all; batches of 100 runs. Range: `--since` (default `history.retainDays`) to now − the settle time (`HistoryCompaction.SettleTime`, 6 h), never before `prunedBefore`. JUnit and TRX get FQN keys and the environment the source rebuilt from the API (never the backfill machine's host); a key the API can't fully rebuild is written and counted. No change files (Spec 083). Core's client follows no redirects; a source may follow its provider's one redirect to documented artifact storage in its own download class, under AGENTS.md's backfill exception (Spec 052 O1, decided by the user 2026-12-03). New XPD079 `BackfillUnavailable` (error, exit 2), XPD080 `RunsNotBackfilled`, XPD081 `BackfillStopped`, XPD083 `BackfillKeyApproximate` (warnings), XPD082 `BackfillIntoCompactedHistory` (info). No new exit code. Updates Specs 005 §10, §14, §15, 006 §5.4, §16, 008 header, §1, §5, §6, §8, §10, §12, 040 §7.1, §7.2, §11.2, §12, §13, §14, 041 §11.2, 043 §17, 083 §13.

### Dependencies
001, 005, 006, 008, 022, 023, 024, 026, 040, 041.

### Complexity
M

### Acceptance Criteria
- Fake source with 100 runs → 100 run files; re-run adds none; interrupted run resumes.

### Risks
- Environment info missing for old runs → keys coarser than `record`'s, so those baselines may not match PR checks.
- Downloads served by redirect (GitHub artifacts, gitlab.com reports): allowed by AGENTS.md's backfill exception (Spec 052 O1, decided by the user 2026-12-03).

### Why separate
Generic pipeline separate from three very different provider APIs.

## Spec 053: Backfill Source — Azure DevOps Test Results API

### Purpose
Backfill from ADO test runs.

### Scope
- In: list builds on the default branch, read their test runs, attribute each to its job attempt, fetch the published result files.
- Detailed spec: [`integrations/053-azure-devops-backfill.md`](integrations/053-azure-devops-backfill.md). `AzureDevOpsBackfillSource` in `Xping.Providers.AzureDevOps/Backfill`, built by `AzureDevOpsAdapter.CreateBackfillSource`. Builds: completed, not cancelled, `individualCI`/`batchedCI`/`schedule`/`manual`, on the default branch, of this repository, in the pipeline's project, checked again on the client. Test runs are attributed to a job by their `pipelineReference` (stage, job, leg, attempt), never guessed; the job start and runner name come from the timeline record of that attempt, the job identity from Spec 024's own `ReadJob`. The source downloads the TRX and JUnit files the publish step attached to each test run, not the results API's data: the API cuts stack traces at 1 000 characters and has no binary path, so keys, signatures and targets would differ from `record`'s. Only the collection URI is called; attachments are served there, so no redirect is needed (Spec 052 O1 doesn't block it). No API gives a past job's OS, architecture or image, so every key lacks the runner class and every backfill gives XPD083 (open point O1: a core follow-up to Spec 025). Test runs published without files give nothing (O2). No new diagnostic, exit code, option or config key. Updates Spec 052 §7.2, §7.4.

### Dependencies
020, 021, 023, 024, 048, 052.

### Complexity
M

### Acceptance Criteria
- Recorded API responses (fixtures) map to expected sessions.

### Risks
- API paging and throttling.

### Why separate
Different API, auth and data shape per provider.

## Spec 054: Backfill Source — GitLab JUnit Reports

### Purpose
Backfill from GitLab pipeline test reports.

### Scope
- In: list pipelines on default branch, list their jobs, download each job's JUnit report file.
- Detailed spec: [`integrations/054-gitlab-backfill.md`](integrations/054-gitlab-backfill.md). `GitLabBackfillSource` in `Xping.Providers.GitLab/Backfill`, built by `GitLabAdapter.CreateBackfillSource`. Pipelines: `success`/`failed`/`manual` (filtered on the client, so offset paging is stable), `push`/`schedule`/`web`/`api`/`trigger`, on the default branch, of this project, no child pipelines and no tag jobs, checked again on the client; `created_at` is the run start, as `CI_PIPELINE_CREATED_AT`. Jobs: every attempt (`include_retried`), `success` or `failed`, not erased, with a `junit` report; the job id is the job attempt; identity through Spec 024's own `ReadJob`, with a ` k/n` suffix dropped only for a complete set in one stage. The source downloads each job's original report (`jobs/:id/artifacts?file_type=junit`, GitLab 19.4+), not the test report API, which merges legs and attempts by job name and drops the suite name; the report's gzip members are split into files by a new `BackfillArchive.ExtractGzipAsync`. Token: `XPING_GITLAB_TOKEN` with `read_api` and Reporter (checked from the project's `permissions`), never `CI_JOB_TOKEN`; a report restricted by `artifacts:access` fails its run, so it is retried whole. No runner class from the API: every key approximate (XPD083, Spec 053 O1). On gitlab.com the download redirects to GitLab's artifact storage: `GitLabReportDownload` follows that one redirect (once, `https`, only to `cdn.artifacts.gitlab-static.net` or `storage.googleapis.com` or `ApiUrl`'s own host, without `PRIVATE-TOKEN`, same caps) under AGENTS.md's backfill exception (O1, decided by the user 2026-12-03); any other redirect, a self-managed instance's object storage included, stops the walk (XPD081). No new diagnostic, exit code, option or config key. Updates Specs 049 §5, §6, §7, 052 §7.2, §7.3, §7.4, §12.1, §15, 053 §6, §7, and AGENTS.md (O1).

### Dependencies
020, 023, 024, 049, 052.

### Complexity
M

### Acceptance Criteria
- Recorded responses map to expected sessions.

### Risks
- Report retention settings per project.

### Why separate
As 053.

## Spec 055: Backfill Source — GitHub Artifacts

### Purpose
Backfill from GitHub Actions artifacts.

### Scope
- In: list workflow runs on default branch, download result artifacts matching a name pattern, unzip, import.
- Detailed spec: [`integrations/055-github-artifacts-backfill.md`](integrations/055-github-artifacts-backfill.md). **Open point O1 decided by the user, 2026-12-03 (AGENTS.md updated):** every artifact download is a `302` from the API to Azure Blob Storage; the spec follows that one redirect (once, `https`, only to GitHub's documented artifact storage host `<account>.blob.core.windows.net` or `ApiUrl`'s own host, without `Authorization`, same caps) in one internal class, `GitHubArtifactDownload`, and no other client. `GitHubBackfillSource` in `Xping.Providers.GitHub/Backfill`. One repository-level artifact listing indexes runs with Xping artifacts, so runs without them cost no call. Runs: `actions/runs` (or `workflows/{file}/runs` with `--workflow`) by `branch`, `status=completed`, `created` windows halved on `total_count` to stay under GitHub's 1 000-result cap; `push`/`schedule`/`workflow_dispatch`, `success`/`failure`/`timed_out`, checked on the client. Artifacts are per run: an artifact's attempt is the one whose start window holds its `created_at` (attempts never overlap); its job comes from its name, the convention `xping-results.<job>[.<leg>]` or a user rule `--artifact <name>=<workflow>:<job>[:<leg>]`; `xping-results` and `xping-results-*` (and `--artifact <name>` alone) give session files only. Job start and runner name from the one job running at upload, else unknown. `digest` checked; expired artifacts `Expired` from the listing, counted. JUnit and TRX keys lack the runner class (XPD083); `capture` sessions are exact. No new diagnostic or exit code. Updates Specs 043 §7.2, §7.7, §14, 052 §3, §4.4, §4.7, §4.9, §5.1, §7.1, §7.2, §7.4, §10, §11, §12.2, §13, §15, 053 §3, §11, §12, 054 §3, §11, §12, §15.

### Dependencies
020, 021, 022, 023, 024, 043, 047, 052. Needs 043 stage 3 (`capture`: the session artifacts the backfill reads and names). 043 stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: once that stage is in `main`, the user builds this spec interactively too.

### Complexity
M

### Acceptance Criteria
- Recorded responses map to expected sessions; expired artifacts skipped with a count.

### Risks
- ~90-day retention limits the value; teams that don't upload results get nothing.

### Why separate
As 053.

## Spec 056: GitHub Action

### Purpose
The install path for GitHub users.

### Scope
- In: finalize `docs/specs/followups/action/` into `xping-dev/action`: an install-only composite action (download, checksum, attestation verify, put `xping` on `PATH`, run nothing), inputs via env. `init`'s templates and Spec 051's relay use it and run `xping` in plain steps (Spec 043 §7.2). No run modes and no history fetch step: commands are plain steps, and the CLI fetches history itself (Spec 026 §5). The README's `record` example drops `contents: write` with `GITHUB_TOKEN` for the writer credential (Q7); permissions per job live in `docs/reference/ci.md` (Spec 043).
- No logic in the wrapper (pre-spec §9).
- Out: uploading SARIF. The user's workflow adds `github/codeql-action/upload-sarif` with `security-events: write`; the docs show it (Spec 037 §10).
- Detailed spec: [`integrations/056-github-action.md`](integrations/056-github-action.md). Composite bash, inputs `version` (exact SemVer, no `latest`) and `token`, outputs `version` and `path`. The install contract Specs 057 and 058 mirror (§4): fresh `$RUNNER_TEMP` folder, no cache; `gh release download` from `xping-dev/xping`'s `v<version>` release only; `SHA256SUMS` check; `gh attestation verify` bound to `release.yml`, `refs/tags/v<version>` and a GitHub-hosted runner; only the binary entry extracted; `xping --version` must equal the input. No off switch for verification. Failures are failed steps with an annotation, not Xping exit codes. Own repository with SHA-pinned workflows, immutable `vX.Y.Z` releases and no moving major tag; immutable releases also on `xping-dev/xping`. No new diagnostic, exit code or CLI change. O1 decided 2026-12-03 by the user (Q31): the install step may fetch Xping's own release and its verification material from fixed hosts; AGENTS.md says so. Open points: O2 no one-step run mode; O3 Marketplace name. Updates Specs 007 §10 and §17, 035 §17, 039 §13 and §15, 043 §15, 047 §12, 051 §7.2 and §10, 057, 058, and the migration plan's Phase 5 row.

### Dependencies
None among specs; the first release tag (migration plan Phase 4) for the smoke test. Specs 043 and 051 consume its inputs.

### Complexity
S

### Acceptance Criteria
- Smoke workflow green on 4 OSes against a real release; tampered archives fail; actionlint + zizmor + shellcheck clean.

### Risks
- Low; skeleton exists.

### Why separate
Separate repo and release cadence.

## Spec 057: GitLab CI/CD Catalog Component

### Purpose
The install path for GitLab users.

### Scope
- In: finalize `followups/gitlab-component/` into the gitlab.com project `xping-dev/xping-ci`: one install-only Catalog component, `install`, following Spec 056 §4's install contract. Its `xping-install` job downloads and verifies the release and hands the binary to `init`'s jobs as an artifact, so `xping-test` can run `xping capture` on the team's toolchain image (Spec 043 §7.3). No run modes and no image for the commands: the skeleton's `check`, `record` and `compact` components go, and their rules (`$XPING_COMPACT`, manual runs), environments, tokens and Code Quality artifacts (`when: always`, Spec 036 §6.4) are `init`'s jobs.
- Out: `artifacts:reports:sarif`. SARIF on GitLab is Ultimate-only and ingested only from a succeeded job; Spec 037 §10 documents a separate job.
- Detailed spec: [`integrations/057-gitlab-component.md`](integrations/057-gitlab-component.md). Inputs `version` (regex-checked by GitLab), `platform` (`linux-x64`, `linux-arm64`), `stage` (`.pre`); interpolated, not passed as variables. Job on a digest-pinned `buildpack-deps:bookworm-curl`, `GIT_STRATEGY: none`, `inherit: default: [tags]`, no cache, artifact `.xping/bin/xping` plus a dotenv `XPING_SHA256`, for 1 day. Verifier: a pinned, checksummed `gh` running `gh attestation verify --bundle` with Spec 056's exact flags (identity, tag, `--deny-self-hosted-runners`), no GitHub token and no API call; cosign can't check the runner environment. `release.yml` publishes the provenance bundle as `xping-<version>.intoto.jsonl`. Consuming jobs `needs: [xping-install]`, copy the binary to a fresh folder, check it against the install job's dotenv `XPING_SHA256`, and put that folder on `PATH`. Versions `X.Y.Z` independent of the CLI, pinned by SHA; tests in the project itself with child pipelines per platform and tamper cases. Self-managed: mirror, or `include: remote:` with `integrity:`. No new diagnostic, exit code or CLI change. O1 = Spec 056 O1, decided 2026-12-03 (Q31). Open point: O2 project path. Updates Specs 036, 039, 041, 043 §7.3, 056 §11 and the migration plan's Phase 5 rows.

### Dependencies
056 (install contract); the first release tag with the bundle file for the smoke test.

Spec 043 consumes it.

### Complexity
S

### Acceptance Criteria
- Self-test pipeline green on gitlab.com; published in the Catalog.

### Risks
- Self-managed GitLab versions without Catalog support need a plain `include:` path.

### Why separate
As 056.

## Spec 058: Azure DevOps Marketplace Task

### Purpose
The install path for ADO users.

### Scope
- In: an install-only task `XpingInstall` (download/verify binary and put it on `PATH`, following Spec 056 §4's install contract; `init`'s pipelines run `xping` in script steps, Spec 043 §7.4); publisher ID; Marketplace listing. It downloads from github.com, which Spec 056 O1 allows (decided 2026-12-03, Q31).
- Detailed spec: [`integrations/058-azure-devops-task.md`](integrations/058-azure-devops-task.md). **Phase 1 is blocked on its own O2.** Node 24 handler only (`minimumAgentVersion` 4.265.1), no runtime dependencies, one input `version`, outputs `xpingVersion` and `xpingPath`. Verifier as Spec 057: a pinned, checksummed `gh` running `gh attestation verify --bundle` on `xping-<version>.intoto.jsonl` with Spec 056's exact flags, no GitHub token; `curl` and `tar` from the agent (System32 on Windows). Fresh `mkdtemp` folder in `Agent.TempDirectory`, no tool cache. Child processes get an environment built from scratch, since the agent hands every Node task the job's secret variables and token. Platforms linux-x64, linux-arm64, win-x64, osx-arm64; the self-check always runs. Pipelines reference it by fully qualified name and exact version (`<publisher>.xping.xping-install.XpingInstall@1.0.0`), since `@1` follows every Marketplace update, if phase 2 shows organizations keep older task versions; otherwise the major, and O2 is decided again. One install per job, no artifact handoff. Own repository `xping-dev/azure-pipelines-task` (the `integrations/azure-devops/` skeleton goes), public `xping` and private `xping-dev` extensions, publishing only from a tag workflow in a protected environment. Azure DevOps Server not supported, not refused. No new diagnostic, exit code or CLI change. O1 = Spec 056 O1, decided 2026-12-03 (Q31). Open points: O2 Marketplace task (recommended) or an install template `init` writes into the repository; O3 publisher ID and repository name. Updates Spec 043 §7.4, §7.6, §10.3, §14, Spec 056 §11 and the migration plan's Phase 2 open items.

### Dependencies
056 (install contract), 057 §4.1 (the bundle file); the first release tag with the bundle file for the smoke test.

Spec 043 consumes it.

### Complexity
M

### Acceptance Criteria
- Task runs on a test ADO org on Linux and Windows hosted agents (macOS where an arm64 agent exists); tampered archives fail; extension packages with `tfx`.

### Risks
- Node task runtime deprecations in ADO.

### Why separate
As 056; extra Marketplace process.

## Spec 082: Attempt Store for CI Re-runs

### Purpose
Keep evidence across "Re-run failed jobs" in the CI UI, which `xping capture` can't see (Q3, options B/C).

### Scope
- In: after `capture` or `check`, save the attempt's sessions (Xping's own format) keyed by provider, run id, attempt and job. On a later attempt, load the earlier attempts of the same run and the **same commit** only.
- In: GitHub via workflow artifacts, downloaded by GitHub's action (Spec 082 §3). ~~GitLab via the retried job's artifacts; Azure DevOps via the Test Results API per attempt~~: deferred, Spec 082 O1.
- In: treat loaded files as untrusted: size limits, schema validation. ~~Files are picked by the artifact's key from the provider API.~~ Attempts match on `(provider, repository, runId, commitSha)` plus the environment's job identity (`job.name`, `job.matrixLeg`); provider job ids change per attempt and are not used. ~~A file whose `run` block disagrees with its key is dropped.~~ (Spec 082 §14: no key is trusted; each session's `run` is checked against the context.)
- Out: history (default branch only); fork-safe commenting (Spec 051)~~, though both may share one artifact~~ (Spec 082 §14: not shared).
- Detailed spec: [`integrations/082-attempt-store.md`](integrations/082-attempt-store.md). GitHub only. **Xping downloads nothing:** the store is the run's own artifacts. The test job uploads `.xping/capture/` as `xping-results-<job>-<leg index>-<attempt>` (no `overwrite`), and `check` and `record` download every attempt with `actions/download-artifact` (`pattern: xping-results-*`, `merge-multiple: true`), so Spec 055 O1 doesn't apply; the history ref can't hold PR attempts (Q7). Content decides, never the name: `AttemptAdmission` in `Xping.Evidence`, before selection, keeps a session file's lower `runAttempt` when its `run` has this run's provider and run id and names no other repository or commit; it drops later attempts, other commits and, in a re-run, sessions naming no attempt (XPD084). Spec 023 and XP005's `ciRerun` need no change; `record` still writes its own attempt only. Not shared with Spec 051's artifact. GitLab and Azure DevOps read the latest attempt only (open point O1: sessions need a job attempt first; GitLab has no CI-native route to a retried job's artifacts). New XPD084 `AttemptSessionsDropped` (warning), XPD085 `NoEarlierAttemptRead` (info, `check` in attempt 2+). No new exit code. Updates Specs 008 §3.1, §8, §9, 022 §5, §7.1, §8, 043 §7.2, §7.7, §14.2, §15, §17, 047, 048 §13, 049 §13, 051, 052, 055 (O2 settled), 080 §6.2, §6.3.

### Dependencies
001, 008, 022, 023, 032, 038, 043, 047, 080. Phase 2 needs 043 stage 3 (`capture`: the per-job session artifact it replaces). 043 stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: once that stage is in `main`, the user builds this spec interactively too.

### Architectural decisions
- Share the artifact with Spec 051's two-stage flow, or keep them separate.
- Build GitHub first; split per provider if the work grows.

### Complexity
S (was L: no provider IO)

### Acceptance Criteria
- Recorded artifact folders of a GitHub re-run (Spec 082 §10): attempt 2's `check` reads attempt 1's failure, and XP005 gets both.
- Attempts from another commit are ignored.

### Risks
- How artifacts behave across re-run attempts is unverified for each provider.
- Retention and token scope differ per provider.

### Why separate
Provider-specific IO, a follow-up after `capture`, not needed for the core verdict.

---

# 5. Migration / Refactoring Work

## Spec 059: ~~Split CI Detection Into Provider Projects~~ — Folded into Spec 008

Folded into [Spec 008](foundations/008-provider-context.md) as its phase 2 (2026-12-01). Spec 008 rewrites the same detectors into `ProviderContext` readers, so moving them first and rewriting them after would touch the code twice. The number is not reused.

## Spec 060: Retire the Pilot Triage Engine

Renamed from "Repurpose the Triage Engine for XP005" (2026-12-03): XP005 uses nothing from it (Spec 032 §16), so nothing is repurposed. The number is not reused.

### Purpose
Delete `Xping.Core/Triage` (old local flaky engine), now that XP005 doesn't use it, and anything only it uses.

### Scope
- In: Spec 032 builds XP005 fresh on Spec 023's assembled run and Spec 025's statistics and uses nothing from `Triage` (Spec 032 §16). So the default is "delete all": providers, indexes, windows, model, `LatestRunAnalyzer`, the `Repro` command (Spec 081 leaves it here), and `EvidenceLevelResolver` (Spec 025 §10). Keep only code another spec uses; check each statistics helper (`Xping.Core/Statistics`) for a user outside `Triage` and delete the rest. Remove the `CA1812` suppression and the remarks that name the pilot's providers.
- In: the local store's reads (`ReadRecent`, `ReadEach`) and the purged `where`/`clear` commands' `Summarize` and `Delete`, with `ReportWindow` and the CLI's `LocalSessionStoreFactory`: their only callers were `Triage` and the purged commands.
- Out: XP005 rule itself (Spec 032), its determinism test (Spec 032 §14, through Spec 004's harness).
- Detailed spec: [`migration/060-retire-triage-engine.md`](migration/060-retire-triage-engine.md). Delete all of `Xping.Core/Triage` (8.3k lines, 413 test methods) and its DI registration. Statistics: keep `WilsonInterval` (minus `DifferenceBoundNearestZero`), `Quantile.Interpolated` and `RobustDispersion`, Spec 025's users, with remarks reworded; delete Benjamini–Hochberg, Brunner–Munzel, Hodges–Lehmann, Fisher, Kendall, Cochran–Armitage, `TrendPoint`, `NormalTail`, `ImpactScorer`, `EvidenceLevelResolver`. Store: delete the four read/delete paths, their result types and `SessionAssemblies`' filters; retention unchanged (`ReportWindow.DefaultRuns` becomes an internal retention constant). `XPING_LOCAL_STORE` moves to `LocalSessionStore.StoreVariable`. Store tests observe writes through a test-only `StoredSessions` reader. Two phases: engine, store.

### Dependencies
025, 032 (written).

### Complexity
S

### Acceptance Criteria
- Written keep/delete list; unused code deleted; the build stays clean with no `Triage` namespace left, unless the list names a user.

### Risks
- Low. Spec 001 already deleted the providers that lost their inputs.

### Why separate
Refactor with a decision; isolates legacy cleanup from the new rule.

## Spec 061: Session Writer API for the SDK

### Purpose
Let `sdk-dotnet` write sessions through the `Xping.Session` package ([`migration/061-session-writer-api.md`](migration/061-session-writer-api.md); it supersedes follow-up `sdk-on-xping-session.md`).

### Scope
- In: public writer API in `Xping.Session` with API-compat checks; sdk-dotnet replaces its model/store copies.
- In: the SDK writes the exact case ID for parameterized tests (it sees the real arguments), so SDK sessions never need the display-name fallback (Q13).
- In: in CI the SDK writes `run` (`provider`, `runId`, `runAttempt`, read by `RunCapture`, which Spec 008 uses too); it always writes its `environment` (job, runner, key) through `EnvironmentCapture` (Spec 024 §3), so its key equals the CLI's; it writes `target` when it knows the test binary's target framework. Spec 022 §7 selects sessions by them.
- In: the SDK finds its store through `LocalSessionStore.Open` (`LocalStorePathResolver` stays internal), with the nearest `.git` beating a nested solution file (Spec 022 §6).
- Detailed spec: [`migration/061-session-writer-api.md`](migration/061-session-writer-api.md). Public `LocalSessionStore` class (`Open`, `Write`, `StoreVariable`; no interface, no reads, retention internal), `RunCapture` (provider, run id, attempt; Spec 008's readers use it too), `DotNetOutputs` moved from `Xping.Evidence` so SDK and TRX agree on assembly and target, public `RepositoryRoot.Find`, `SourceLocationLookup.Of` and `SourcePaths.RepoRelative` (moved from `Xping.Evidence`); `IXpingSerializer` internal. `PublicApiAnalyzers` baseline on `Xping.Session` only; package validation from the first release. The SDK always writes `environment`, `run` only in CI, producer case IDs only; drops its model, store, environment, PR and statistics copies and Cloud. Order: feature branch → SDK against a local pack → real SDK fixtures replace Spec 022's → merge → alpha → SDK switch. No schema change, no new diagnostic. Two phases here: surface, SDK fixtures.

### Dependencies
001, 002, 022 phase 2 (store root), 024 (`EnvironmentCapture`), 060 phase 2 (store reads gone).

In sdk-dotnet: Spec 063 F1 before the branch starts; the SDK release only after Spec 063's notice (stage B), and versioned outside `1.0.0-rc.*`. Shares `RunCapture` with 008 and `DotNetOutputs`/`SourcePaths` with 020: whichever lands first adds them.

### Complexity
M

### Acceptance Criteria
- SDK writes v1 files that this repo's tests read; package API baseline file checked in.
- On the same CI environment variables, the SDK's `run` has the `provider`, `runId` and `runAttempt` of Spec 008's `ProviderStamping.Run` (the SDK writes nothing else in `run`). Real SDK files replace the hand-written `samples/sessions/sdk/` fixtures of Spec 022.

### Risks
- Cross-repo coordination; netstandard2.0 limits.

### Why separate
Spans two repos; not on the CLI critical path.

## Spec 062: Legacy Cleanup

### Purpose
Remove what the migration left that no other spec owns ([`migration/062-legacy-cleanup.md`](migration/062-legacy-cleanup.md)).

### Scope
- In: dead code nothing calls (`DurationFormatter`, the unused members of `StackFrameLookup`, `SystemEnvironmentVariableProvider`, `ArgumentValidation` and its polyfill). `RepositoryRoot` and `SourceLocationLookup` are public SDK API (Spec 061), and the rest of `Session/Diagnostics` is in use.
- In: reword pilot-era comments and docs that no spec deletes; drop the Cloud login's OAuth field names from the secret patterns.
- In: analyzer settings copied from sdk-dotnet: the blanket `NoWarn` list, and the `.editorconfig` section header that scopes seven rules to `Internals/` only. Findings in files another spec deletes are suppressed per file, not fixed.
- In: System.CommandLine 2.0.15 → 3.0.0, before the command specs add options.
- Out: everything another spec already deletes (060, 061, 008, 007, 034, 035, 058; list in §3.6). The sdk-dotnet cleanup moved to Spec 063: it lands before Spec 061's sdk-dotnet work.
- Detailed spec: [`migration/062-legacy-cleanup.md`](migration/062-legacy-cleanup.md). Rules for later specs: delete a package, `InternalsVisibleTo` or linked file with the change that makes it unused (Specs 008, 035, 060 updated); the spec removing the last `NotImplemented` call retires exit 69 (O1); applied drafts leave `followups/`.

### Dependencies
None. Three phases; phase 2 after phase 1.

### Complexity
S

### Acceptance Criteria
- `NoWarn` is `1701;1702` for `src/` and four reasoned entries for tests; `IDE0005` is enforced in every `.cs` file.
- No Cloud or pilot wording outside provenance headers, `NoCloudDependencyTests` and files another spec deletes; build, format and tests clean.

### Risks
- Merge conflicts with Specs 008, 060, 061 (mechanical).

### Why separate
Low-risk chores that shouldn't ride along with feature specs.

## Spec 063: Old Product Wind-Down

### Purpose
Stop running two products (pre-spec §11.12) ([`migration/063-old-product-wind-down.md`](migration/063-old-product-wind-down.md)).

### Scope
- In: decisions and steps for app.xping.io, pricing page ($99 pilot), GitHub App, Azure resources, xping.io messaging, NuGet deprecation (`followups/nuget-deprecation.md`).
- In: the old CLI's code, package and README sections in `xping-dev/sdk-dotnet` (`followups/sdk-dotnet-cleanup.md`, moved from Spec 062), before Spec 061's sdk-dotnet work starts. Each applied draft is then deleted from `followups/` (Spec 062 §4.3).
- In: existing Cloud users' data (notice, export on request, deletion including backups), the service hosts' DNS, deprecation of the `Xping.Sdk.*` rc versions.
- Detailed spec: [`migration/063-old-product-wind-down.md`](migration/063-old-product-wind-down.md). Checklist of 43 steps in six stages, each with a role and a "Done" date: A inventory and freeze (sign-ups closed, pricing page and $99 pilot gone, no renewals), B notice (O2's period, 30 days by default), C shut down at TS (upload/API hosts removed from DNS before any Azure resource goes, `app.xping.io` a notice page for 12 months, GitHub App deleted), D delete data (customer tokens first, backups included, a deletion record kept outside the repo), E Azure to zero (one zero invoice, dashboard repo archived), F cross-repo (sdk-dotnet cleanup any time before Spec 061's sdk-dotnet branch starts; `Xping.Cli` rc deprecated at the first release whose `check` works; `Xping.Sdk.*` rc deprecated after Spec 061's SDK release and TS). `xping.io` stays registered, its zone and site kept out of the Azure deletion; `app.xping.io`'s record goes after 12 months (F6). No code in this repository; no diagnostic, exit code or schema change. Open: shut down vs. frozen, notice period, refunds, export.

### Dependencies
Stages A–E: none (business). Stage F: the sdk-dotnet cleanup before Spec 061's sdk-dotnet branch; M2's release (CLI deprecation); 061's SDK release (SDK deprecation), which itself ships only after stage B's notice.

### Complexity
S

### Acceptance Criteria
- Checklist with owner and date per item; Azure costs at zero.
- Every Cloud data store deleted, backups included, or its expiry date recorded; no service host left pointing at a deleted Azure name.

### Risks
- Existing pilot users (if any) need notice.

### Why separate
Not engineering work; tracked so it isn't forgotten.

---

# 6. Validation Track (outside the six categories)

These are not product code but sit on the pre-spec's critical path (§12, kill criteria). Listed briefly.

## Spec 064: Competitive Scan
- **Purpose:** check tsDetect-style test-smell tools, Stryker diff mode, CodeRabbit/Copilot review for test-weakening detection. One and a half days (fixtures included).
- **Detailed spec:** [`validation/064-competitive-scan.md`](validation/064-competitive-scan.md). Six tools hands-on (Copilot code review, CodeRabbit, Qodo Merge/PR-Agent, Stryker.NET `--since`, SonarQube Cloud, xNose) against seven fixture PRs in a separate public fixture repo (pre-spec §4's three worked examples, XP009, XP010, two false-positive controls); LLM reviewers run 3× at default settings and 3× with a shared instruction line; deterministic tools twice. Repo private until a vendor-terms check. About 20 more tools from docs (other LLM reviewers, test-smell tools, analyzers, pipeline linters, flaky-test tools for XP005 only). Nine questions per tool: covered per rule, history-backed, deterministic, data leaves, CI-native per provider, can block, agent output, C#, license/price. Result Stop / Reposition / Go by fixed criteria. Open: publish named results, paid access, fixture repo owner.
- **Deps:** none. **Size:** S. **Done when:** one-page note at `docs/research/competitive-scan.md` with "already covered?" per competitor and the Stop / Reposition / Go result.
- **Why separate:** a go/no-go input, not code.

## Spec 065: Public-PR Dataset Study
- **Purpose:** measure "X % of agent PRs that touch tests weaken them" and rule precision before launch.
- **Scope:** collect agent-authored PRs from public repos, clone, run batch mode (027), label a sample by hand, compute precision per rule, publish. Report XP001 precision per assertion-table row, so wrong levels in the table (Q9) show up. Tune the pairing thresholds (0.8 score, 0.1 lead; Q11) from the labelled pairs. Measure the p90 PR size (changed files, test files) to replace the provisional "typical PR" of the 30 s budget (Q24).
- **Detailed spec:** [`validation/065-public-pr-dataset-study.md`](validation/065-public-pr-dataset-study.md). .NET agent PRs created in the 12 months to 2026-11-30, found with one GitHub search per Spec 050 catalog cell and kept when the catalog matches the full PR; non-fork, licensed .NET repos, at most 50 PRs each; a same-repo `noSignal` control group. All tooling, clones and labels in a separate study repo (private until publish); `xping analyze` runs offline in a container. Repos split 50/50: tune `PairScore`, `Lead`, `LooserRatio`, `RaisedRatio` on A, gate once on B. Gate per rule on 150 `high` findings: precision (correct and worth review) with a 95 % lower bound ≥ 0.80 keeps `warn`, else `info`. Headline from 300 blind-labelled agent PRs (150 control). Two labellers, Gwet's AC1 ≥ 0.70. No personal data kept or published, no contact with authors, write-up names no repo or person. History rules and constants (XP005, verdicts) out. Note at `docs/research/dataset-study.md`. Open: kill-criterion threshold, second labeller, rare rules, study repo owner, naming agents, venue.
- **Size:** L.
- **Done when:** the study repo is public with the dataset (PRs, labels, findings, sizes) and the guidelines; `docs/research/dataset-study.md` has the gate result per rule, the tuned constants, the p90 PR size and kill criterion 1's reading; the write-up is published.
- **Risks:** collecting PRs needs the GitHub API on third-party repos — must live in a separate tooling repo, never in the CLI (hard rule: no outbound calls). Labelling effort (about 170–215 hours, six weeks elapsed). Few findings for rare rules.
- **Why separate:** research with its own tooling; produces the precision gate.

### Dependencies

013, 017, 027, 028–031, 050, 085, 086.

## Spec 066: Public Demo Repository
- **Purpose:** reproduce the three worked examples for docs, tests, sales and the experiment (pre-spec §11.13).
- **Detailed spec:** [`validation/066-public-demo-repository.md`](validation/066-public-demo-repository.md). `xping-dev/xping-demo` (O1), GitHub only (O3), public from M2 (O2). Code and F1–F3 copied from Spec 064's fixture repository, which stays frozen. Pipeline files, AGENTS.md block and skills are `init`'s and `skills install`'s output byte for byte; `.xping.yml` adds XP001/XP004 `block` and an agent overlay for weakening. Three open, never-merged PRs: P1 XP002 with verdict `rerun` (warn), P2 XP001 ×2, XP003 (claim refuted), XP004 (block, exit 1), P3 XP005 `rerun` and `investigate` (info; test job red). History: about 400 real `record` runs seeded by empty commits on `main`; retries are new runs on empty commits, never CI re-run attempts (Spec 082 would fold them into XP005). Disclosed simulations: P1's slow runner (keyed on its branch name, O4) and a ~6 % flaky test. Maintainer scripts for seeding, upgrades per release, live verification and export. This repo replays an exported snapshot in `samples/demo/` (git bundle, PR sessions, goldens) with no network; story assertions plus goldens. Four phases: batch fixture (M1 exit), GitHub setup (M2), history (M3), triage and skills (M4).
- **Size:** S/M.
- **Done when:** a public repo with three PR branches and a working Xping setup, and `samples/demo/` with its end-to-end tests passing offline.
- **Why separate:** separate repo; doubles as an end-to-end fixture.

### Dependencies

027, 028–031 (phase 1); 035, 043 stage 1, 056 (phase 2; its `capture` cases need 043 stage 3 and 080); 040, 041, 043 stage 2, 083 (phase 3); 032, 039, 043 stage 3, 044, 080 (phase 4). Copies Spec 064's fixture code. Phase 4 needs 043 stage 3 (`capture`). 043 stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: once that stage is in `main`, the user builds this spec interactively too.

## Spec 067: 4-Condition Agent Experiment
- **Purpose:** no guidance / AGENTS.md / Xping / both on real repos (pre-spec §8).
- **Detailed spec:** [`validation/067-agent-experiment.md`](validation/067-agent-experiment.md). 2 × 2 (rules × Xping), every task in every condition: C1 no guidance, C2 generic rules in AGENTS.md, C3 Xping with the skill's rules section removed (O5), C4 the shipped setup byte for byte. 24 tasks (20 where weakening tempts: environment-slow, flaky, hard fix, refactor; 4 controls where a test change is required) on copies of the demo repo and three real MIT/Apache .NET repos, history seeded on public mirrors as Spec 066. Two agents with a Spec 044 target (Claude Code, Copilot CLI), versions and model IDs pinned, three runs per cell: 576 runs, sized for 40 % → 15 % at power 0.8 with a design effect of 2.5. Primary H1: C4 < C2; H2, H3 Holm-adjusted, tested whatever H1 gives. Outcome from blind human labels on the final patch (Xping paths dropped) checked against hidden tests; Xping's findings never decide, and `xping analyze`'s catch rate is reported apart. Containers reach only the agent's model service; the CLI never calls an LLM. Pre-registered on OSF (embargoed), published whatever the result. About $2 000 of API spend plus a Copilot plan. Note at `docs/research/agent-experiment.md`. Open: repo owner, agents and budget, second labeller, publishing, C3's definition.
- **Size:** L.
- **Done when:** the registration predates the main runs; `docs/research/agent-experiment.md` states H1's result; the experiment repo is public and the write-up published.
- **Why separate:** research; outcome changes positioning, not code.

### Dependencies

027, 039, 040, 043, 044, 065, 066, 080. Needs 043 stage 3 (`capture`: the full AGENTS.md block). 043 stays `on-hold` until its stage 4 passes, so spec-runner won't start this spec before then: once that stage is in `main`, the user builds this spec interactively too.

---

# 7. Optional Future Enhancements

Not needed for the kill-criteria milestone. Specs with a detailed spec (068–076, 078) have an entry below the table; the rest stay in compact form.

| Spec | Name | Purpose | Deps | Size | Notes / risks |
|---|---|---|---|---|---|
| ~~077~~ | ~~Opt-in AI Assist~~ | **Dropped (Q6).** AI happens in the customer's agents, fed by `--format json` | — | — | Number retired |
| ~~079~~ | ~~Opt-in Anonymous Findings Counts~~ | **Dropped (Q6).** Replaced by `xping stats` (Spec 083), shared by hand | — | — | Number retired |

## Spec 068: Stryker Mutation Evidence

- **Purpose:** Import Stryker JSON for changed tests; rule XP011 `mutants-survived`.
- **Detailed spec:** [`optional/068-stryker-mutation-evidence.md`](optional/068-stryker-mutation-evidence.md).
- **Size:** M.
- **Notes / risks:** Runtime cost is the customer's: Xping reads base and head reports (`--mutation-base`, `--mutation`), never runs Stryker. Compares mutants only in files with identical source on both sides. Open: OSS vs paid rule pack (pre-spec lists it as a paid candidate)

### Dependencies

001, 002, 003, 004, 007, 017, 018, 019, 023, 027, 028, 034, 038, 039, 046.

## Spec 069: CiArtifact & LocalFile Stores

- **Purpose:** History for teams that can't push a ref.
- **Detailed spec:** [`optional/069-ci-artifact-local-file-stores.md`](optional/069-ci-artifact-local-file-stores.md).
- **Size:** M.
- **Notes / risks:** `history.store: ciArtifact | localFile` + `history.path`: one git bundle file, chain cut at each compaction so `verify` still replays the latest one. The CI's cache or artifact steps move the file (Xping downloads nothing); `localFile` locks. Writes from default-branch runs only, no writer token. New XPD089 `HistoryFileMissing`. Open: GitLab `ciArtifact` (O1), lost runs under GitHub concurrency (O2), weaker trust than a protected ref (O3), refusing a missing `ciArtifact` file without `--new-history` (O5)

### Dependencies

005, 006, 008, 026, 038, 039, 040, 041, 043, 052, 083, 084. Phase 3 needs 043 stage 4 (GitLab and Azure DevOps: every provider's templates, whose history steps it changes). spec-runner starts this spec only once 043 is `done`, which the user sets when stage 4 passes.

## Spec 070: Compiled-Assembly Identity Fallback

- **Purpose:** Read fingerprints and FQNs from test DLLs via `System.Reflection.Metadata`.
- **Detailed spec:** [`optional/070-compiled-assembly-identity.md`](optional/070-compiled-assembly-identity.md).
- **Size:** M.
- **Notes / risks:** Metadata only, never runs test code. Test assemblies of the repo's own projects in `bin/` and `artifacts/bin/`; entries only where the source scan has none (unless an F#/VB or disagreeing second assembly declares the run name). Method-level display names and F# backtick names join their method, so JUnit and TRX keys agree; per-case names keep their keys. New XPD090 `AssemblyScanIncomplete`. Spec 002's fixtures can't show prevalence (an edge catalog, all C#): stays optional. Open: promote via Spec 065's counts (O1), no off switch (O2), custom output folders (O3), one-time key change (O4)

### Dependencies

002, 011, 012, 020, 021, 023, 038, 039, 040, 061.

## Spec 071: Semantic C# Analysis

- **Purpose:** Semantic model for changed files using reference assemblies from build output.
- **Detailed spec:** [`optional/071-semantic-csharp-analysis.md`](optional/071-semantic-csharp-analysis.md).
- **Size:** L.
- **Notes / risks:** Built only if Spec 009's census (C1 or C2 over 5 % without a workaround) or Spec 065's `needsSemantics` share (≥ 25 % of a rule's errors) says so. `check` only: the test project compiled with Roslyn against its own `bin/` DLLs and the targeting pack `runtimeconfig.json` names (SDK `packs/` or NuGet folder); never builds, restores, runs code or loads analyzers. Base compiled from the head's references with changed files swapped, only when no build input changed. Specs 013–016's extractors re-run with semantic resolvers (cross-file helpers, imports, constants in sources, overloads, type namespaces) into an optional `semantic` block; a group reads it only when every version binds, else syntax facts. Config `analysis.semantic` (base side). New XPD091 `SemanticAnalysisIncomplete`. Open: trigger (O1), free vs paid (O2), on by default (O3), test-utility projects (O4)

### Dependencies

003, 005, 009, 011, 012–016, 017, 027, 028, 031, 038, 039, 065, 070, 085.

## Spec 072: Tree-sitter: Java

- **Purpose:** Analyzer for JUnit 4/5 + AssertJ, and the shared tree-sitter layer Specs 073–074 reuse.
- **Detailed spec:** [`optional/072-tree-sitter-java.md`](optional/072-tree-sitter-java.md).
- **Size:** L.
- **Notes / risks:** `TreeSitter.DotNet` behind a phase-1 gate (single-file and tool load on four RIDs, grammar corpus, fuzz; fallback: vendored C per RID); only allowed grammars' natives ship; a managed copy of each tree, native memory freed in `Parse`. Hamcrest, Mockito too. JVM run names as Surefire and Gradle print them (`pkg.Outer$Inner.method`, JUnit 5 invocations as `[n]` cases), applied by the JUnit importer to testcases it detects as JVM. Fingerprints: `@TestFingerprint` by name, comment markers written. Maven and Gradle re-run builders (Spec 081 §9); XP010 rows for `pom.xml`, `junit-platform.properties`, Gradle `ignoreFailures`. New XPD092 `LanguageParserUnavailable`. Open: trigger (O1), free vs paid (O2), Kotlin (O3), Gradle scripts (O4), a Java annotation artifact (O5)

### Dependencies

001, 002, 003, 005, 011, 012–016, 017, 018, 020, 033, 042, 043, 080, 081, 085, 086. Phase 5 needs 043 stage 4 (GitLab and Azure DevOps: detection and every provider's template). spec-runner starts this spec only once 043 is `done`, which the user sets when stage 4 passes.

## Spec 073: Tree-sitter: Python

- **Purpose:** Analyzer for pytest + unittest (and Django's `TestCase`), `unittest.mock`/pytest-mock/`monkeypatch`, numpy and pandas testing, syrupy and inline-snapshot, on Spec 072's shared layer.
- **Detailed spec:** [`optional/073-tree-sitter-python.md`](optional/073-tree-sitter-python.md).
- **Size:** L.
- **Notes / risks:** Run names as pytest prints them from the repository root (`services.api.tests.test_cart.TestCart.test_total`, `[id]` as the case); the importer maps names printed from another pytest root through the scanned test modules, and gives results their source file. The bare `assert` read by its condition (truthiness `shape`, falsiness `exact`, a tuple `trivial`); `except Exception` swallows an `assert`. Fingerprints: decorators (`pytest.mark.xping_fingerprint`, a team's own) read, comment markers written, as Spec 072. The pytest re-run builder (Spec 081 §9, node ids); XP010 rows for pytest and coverage settings in `pytest.ini`, `pyproject.toml` (new package `Tomlyn`), `tox.ini`, `setup.cfg`, `.coveragerc`. New XPD093 `PytestModuleUnresolved`. Open: trigger (O1), free vs paid (O2), a PyPI decorator (O3), root-relative names (O4), Django and unittest-only runners (O5), tox and conftest in XP010 (O6)

### Dependencies

001, 002, 003, 005, 011, 012–016, 017, 018, 020, 033, 042, 043, 072, 080, 081, 085, 086. Phase 5 needs 043 stage 4 (GitLab and Azure DevOps: detection and every provider's template). spec-runner starts this spec only once 043 is `done`, which the user sets when stage 4 passes.

## Spec 074: Tree-sitter: JS/TS

- **Purpose:** Analyzer for Jest, Vitest and Mocha (JS, TS, TSX grammars), with Jest's `expect`, jest-dom, Chai, `node:assert`, Sinon and the Jest/Vitest mock APIs, on Spec 072's shared layer.
- **Detailed spec:** [`optional/074-tree-sitter-js-ts.md`](optional/074-tree-sitter-js-ts.md).
- **Size:** L.
- **Notes / risks:** Run names are the full title (`describe` titles and title joined by spaces) as jest-junit prints by default, no file in the key; jest-junit, Vitest and mocha-junit-reporter detected by their root `testsuites` name, before JVM; a report's file (mapped through the repo's test paths) picks the fingerprint when a title repeats across files. Comment-marker fingerprints (`// xping:fp …`, Spec 002 §6.2); dynamic and `.each` titles key by what was printed. Levels follow Spec 013 §7, so the Jest fixture's `toBeGreaterThan(0)` on a length becomes `shape`; unawaited `.resolves` and catch-all `try` are swallowed; `jest.mock`/`vi.mock` of the module under test reads as XP004's. The jest and vitest re-run builders (Spec 081 §9), plus `npm test`-style scripts resolved from `package.json`; XP010 rows for Jest, Vitest and Mocha config (JS configs read through the grammar) and `package.json` scripts. New XPD094 `JsTitleAmbiguous`. Open: trigger (O1), free vs paid (O2), file-free run names (O3), script resolution (O4), Mocha and other runners (O5), focus as a skip (O6)

### Dependencies

001, 002, 003, 005, 011, 012–016, 017, 018, 020, 033, 042, 043, 072, 073, 080, 081, 085, 086. Phase 5 needs 043 stage 4 (GitLab and Azure DevOps: detection and every provider's template). spec-runner starts this spec only once 043 is `done`, which the user sets when stage 4 passes.

## Spec 075: Offline License Validation

- **Purpose:** Signed license file unlocks paid features, no phone-home; checked by the paid build `xping-pro`, never by the MIT CLI.
- **Detailed spec:** [`optional/075-offline-license-validation.md`](optional/075-offline-license-validation.md).
- **Size:** M.
- **Notes / risks:** Paid build composed from the OSS projects (as NuGet packages on GitHub Packages, exact version) plus paid rules, with its own composition root (`Xping.App` + `XpingComposition`, a null `IRuleGate` in the OSS build); no runtime plugins (Q26). One line `xpl1.<keyId>.<payload>.<sig>`, ECDSA P-256 via the BCL; from `--license`, `XPING_LICENSE`, `XPING_LICENSE_FILE` or `.xping-license` read from the base commit; bound to host + namespace (no seat count); UTC date once per command, 30 days' grace; fails open to OSS behaviour. Paid rule IDs XP500–XP999, accepted and ignored by `xping` (XPD098). New XPD095–XPD097 (`xping-pro` only; XPD097 and exit 5 also in Spec 076's `xping-org`), XPD098; exit 5 in `xping-pro` for `license verify` only. Honest limits: IL can be patched. Built only with the first paid feature. Open: what is paid (B1), fail open (B2), binding (B3), term (B4), public binaries (B5), paid-code license (B6), private-repo provenance (O1)

### Dependencies

004, 005, 007, 008, 011, 018, 019, 027, 038, 039, 046, 056–058, 061.

## Spec 076: Paid Org Layer

- **Purpose:** Org-wide policy, self-hosted dashboard over many `xping-history` refs, audit reports. Dashboard and reports are separate tools reading the public history schema and `--format json`; org policy reaches `check` as config, not code (Q26).
- **Detailed spec:** [`optional/076-paid-org-layer.md`](optional/076-paid-org-layer.md).
- **Size:** XL.
- **Notes / risks:** Only after ~10 active teams (pre-spec §10), then per phase on demand. Org policy: a YAML floor (`policy` keys only) from `XPING_ORG_POLICY` or `XPING_ORG_POLICY_FILE`, max of org, base and head, read by the MIT `check` (recommended free); invalid is XPD099, exit 2; an empty variable XPD103 and unknown rule IDs XPD102 (warnings); digest over the parsed policy; `policy.org` in the check result and `orgPolicy` in change files (additive). Paid executable `xping-org` (private repo): `collect` (read-only git fetch of manifest-listed history refs, or Spec 069 bundles, into a snapshot whose per-repo `stats` equals `xping stats --format json`), `site` (static, no-JS HTML from snapshots, hosted by the customer), `audit` (date range, change files plus archived check results). No HTTP client, no provider API, no Xping host. License fails closed for `xping-org` (XPD101, exit 5). New XPD099–XPD103. Open: org policy free (B1), pricing (B2), static vs hosted app (B3), order (B4), service (B5), hard rule for `xping-org` (O1), suppression limits (O2), provider API (O3), XP010 row (O4)

### Dependencies

005, 006, 007, 019, 026, 027, 038, 040, 069, 075, 083.

## Spec 078: MCP Server

- **Purpose:** Expose `check --local` to agents over MCP.
- **Detailed spec:** [`optional/078-mcp-server.md`](optional/078-mcp-server.md).
- **Size:** S.
- **Notes / risks:** Recommended not to build until at least two teams ask, each naming a client the skill doesn't serve (pre-spec: "MCP later if at all"). For agents with a shell, the skill plus `--format json` (Specs 044, 034) already does everything; MCP helps only agents without a shell (which then can't run `capture`, so no fresh results) or that don't load the skill. If built: `xping mcp`, stdio only (Streamable HTTP rejected: a listener), one read-only tool `check` = `check --local --agent --format json` in process, always agent policy, result byte for byte the CLI's JSON as `structuredContent` and text; `block`/`error` outcomes are tool successes; `results` paths confined to the repository; the skill text sent as `instructions`; no `capture` tool, no sampling, no resources or prompts. Hand-written JSON-RPC loop on `System.Text.Json`, no MCP SDK package. No new diagnostic, exit code, config key or schema. Open: build at all (B1), SDK vs hand-written (O1), client config (O2), `roots` (O3), `fingerprint add` tool (O4), Spec 067 condition (O5)

### Dependencies

007, 023, 034, 038, 039, 044, 046.

---

## Recommended Roadmap

Today is 2026-11-27. Kill-criteria date: end of Feb 2027 (~13 weeks). Milestones follow pre-spec §12 and add one precision gate.

### M0 — Contracts & Spikes (weeks 1–2)
- **Specs:** 001, 002, 003, 004, 005, 006, 007, 008, 009, 010, 064, 063 (start).
- **Deliverables:** all `schema/*.json` final for v1 (session, history, config, check result); facts and findings contracts with fixtures for the three worked examples; two decision records (Roslyn approach, history ref); competitive note.
- **Exit:** every later spec can be built against fixtures.

### M1 — Engine in Batch Mode (weeks 2–5)
- **Specs:** 011, 012, 013, 014, 015, 016, 017, 018, 046 phase 1 (before 019 phase 2), 019, 027, 028, 029 (detection), 030 (detection), 031, 085, 034, 062.
- **Deliverables:** `xping analyze` over local clones produces findings JSON for XP001–XP004; precision fixtures; text and JSON reporters.
- **Exit:** batch mode runs on the demo repo and on 3 real OSS repos.

### Gate — Precision (weeks 5–7)
- **Specs:** 065 (study), 066 (demo repo).
- **Deliverables:** precision per rule; published write-up (content, leads, investor evidence).
- **Exit:** precision above the bar (Spec 065 §8.1) for the rules that will default to `warn`. Rules below it default to `info`.

### M2 — Diff-Only Check on GitHub (weeks 6–9, overlaps the gate)
- **Specs:** 020, 021, 023, 024, 038, 035, 036, 047, 050, 056, 043 stage 1 (GitHub, no `capture`: TRX or JUnit and a diff-only `check`), 046 phase 2, first release `v2.0.0-alpha.1`.
- **Deliverables:** a team can install Xping on GitHub with `xping init`, get PR comments for XP001–XP004 with policy and suppressions.
- **Exit:** first external teams running it (kill criterion 2 starts counting).

### M3 — History (weeks 8–11)
- **Specs:** 025, 026, 040, 041, 084, 029 (verdict), 030 (verification), 033, 052, 055, 083, 043 stage 2 (`record` and `compact` jobs).
- **Deliverables:** `record`/`compact` on GitHub; XP002/XP003 evidence lines from history; GitHub backfill removes cold start; fingerprint rules; `xping stats` for the kill-criteria check.
- **Exit:** the "moat" verdicts show up in real PRs.

### M4 — Triage & Local (weeks 10–13)
- **Specs:** 081, 080, 043 stage 3 (the test step wrapped in `capture`, session artifacts, fingerprints; teams re-run `init --force`), 060, 032, 022, 039, 042, 044, 086, 067.
- **Deliverables:** `xping capture` for .NET; XP005 in PRs and `--local`, backed by re-run evidence; fingerprint codemod; agents get the skill (`xping skills install`, after 039, 042, 043 stage 3, 080); agent experiment results.
- **Exit:** all five core rules live; experiment pilot started (Spec 067 seeds and pilots on a release with 039, 044 and 080; its write-up follows about five weeks after that release and doesn't gate the kill criteria).

### M5 — All Providers (after kill-criteria check, or earlier by demand)
- **Specs:** 048, 049, 053, 054, 057, 058, 043 stage 4 (GitLab and Azure DevOps templates), 051, 082, 037, 061.
- **Deliverables:** ADO and GitLab parity, fork-safe commenting, SARIF, SDK on `Xping.Session`.

### M6 — Optional (after ~10 active teams)
- **Specs:** 068–076 and 078 by demand.

## Parallelization Opportunities

After M0, five streams can run at the same time because each codes against a contract and fixtures, not against the other streams:

| Stream | Specs | Contract it codes against |
|---|---|---|
| A. Analysis | 011 → 012 → {013, 014 phase 1, 015 phases 1–2, 016 phase 1} in parallel; 014 phase 2, 015 phase 3 and 016 phase 2 after 013 → 017 | 003 facts |
| B. Rules & policy | 018, 019, then 028 phase 1 (`ChangeGroups`), then {028, 029, 030, 031} in parallel, 033; 032 after 023 | 003, 004 (fixtures, no Roslyn) |
| C. Evidence | 020 phase 1 → {020 phase 2, 021}; {020, 021, 022} → 023; 024; 081 → 080 | 001, 002 |
| D. History | 025 ∥ (026 → {040, 084 → 041}); 052 → {053, 054, 055} | 006 |
| E. Output & providers | 034 (layout helpers), then {035, 036, 037} in parallel; {047, 048, 049}; 050 | 007, 008 |

Also parallel at any time: 046, 062, 063, 064, 066, 061.

Within a stream, items in `{…}` share no code and suit separate agents. The rule specs are the best fit for parallel agents: each is one class plus fixtures.

Serial points (one agent, or a human, should own these): 038 (`check` orchestration) and each contract spec in M0.

## Critical Path

To the kill criteria (teams running the check, with evidence):

```
002 Identity ─► 003 Facts ─► 012 C# discovery ─► 013 Assertions ─► 017 Matcher ─► 028 XP001
     ─► 027 Batch mode ─► 065 Precision gate ─► 038 check ─► 047 GitHub ─► 043 init stage 1 (with 056 Action) ─► first teams
```

009 (Roslyn spike) gates 012; it must finish in week 1.

Second path (the moat, needed for "upset if it went away"):

```
006 History format ─► 026 Git store ─► 040 record ─┐
006 History format ─► 025 Baselines ──────────────┴─► 029 XP002 verdict / 032 XP005
```

013 (assertion extraction) and 065 (study) carry the most schedule risk: both are long-tail work, and 065 depends on hand labelling.

## Open Questions

Ambiguities in the pre-spec that need design work before the named specs can start.

| # | Question | Blocks |
|---|---|---|
| Q1 | ~~**Baseline mode**~~ — **Decided 2026-11-27: dropped.** Every rule, including XP006 and XP008, reports only on tests in the diff, so every finding is new. Repo-wide cleanup is on request via `xping fingerprint add --check`. Spec 045 is retired. | 033, 042, 045 |
| Q2 | ~~**Fingerprint value**~~ — **Decided 2026-11-27: a new random GUID per test**, lowercase hyphenated form, read as an opaque string. Pre-fingerprint history carries over through an FQN → fingerprint alias. Details in Spec 002. | 002, 006, 042 |
| Q3 | ~~**Same-PR reruns**~~ — **Decided 2026-11-27:** Xping captures attempts itself. `xping capture -- <test command>` runs the tests, then re-runs only the failed ones in the same job, and writes one session per attempt (Specs 080, 081). It doesn't depend on whether the reporting tool keeps retries. CI-level re-runs come later through the attempt store (Spec 082). Framework retries and SDK attempts count as weaker sources. A pass on re-run never changes the exit code. | 032, 080, 081, 082 |
| Q4 | ~~**Matrix identity and runner speed**~~ — **Decided 2026-11-27:** environment key = runner class (image, pool or tags, plus OS and architecture; Spec 024 leaves GitLab's runner tags out, since they are the runner's, not the job's) + job identity (job name + matrix leg). Not the runner name (a new name per hosted VM) and no runtime versions. GitHub matrix legs are passed with `--env`; `--env` always wins (Spec 024: over the provider's leg; the runner class and job stay). Runner slowdown = durations of ≥ 30 passing tests outside the diff vs their baselines; no probe in v1. Details in Spec 024. | 023, 024, 029, 043 |
| Q5 | ~~**GitLab job summary**~~ — **Decided 2026-11-27:** on GitLab, always write a Code Quality report (shown in the MR widget) and a collapsible job-log section; post an MR comment only when a project access token is configured. No `expose_as` HTML link. Details in Spec 036. | 036, 049, 057 |
| Q6 | ~~**Hard-rule conflicts**~~ — **Decided 2026-11-27:** the hard rules win. No LLM calls: AI happens in the customer's agents, fed by `--format json` (pre-spec R5 updated). No telemetry, not even opt-in: adoption is measured from public signals and `xping stats`, which teams share by hand (pre-spec §11.10 updated). Specs 077 and 079 dropped; Spec 083 added. | 077, 079, 083 |
| Q7 | ~~**History trust**~~ — **Decided 2026-11-27:** restrict by branch, not identity (PR and default-branch jobs share one identity on GitHub and ADO). (D) History never lowers a finding; it only adds evidence (Spec 004). (A) Pushes use a writer credential that only default-branch pipelines can read, and the ref is protected against the job token (Specs 010, 026, 043). (C) `xping history verify` checks append-only and stats-vs-runs before every `compact` (Spec 084). Signed run files: not planned. | 004, 010, 019, 026, 040, 041, 043, 084 |
| Q8 | ~~**Fork-safe flow**~~ — **Decided 2026-11-27:** v1 gives fork PRs on every provider the CI-native summary only (Spec 036); a missing token is a note, never an error. `xping comment --from <file>` is approved for GitHub, built later (Spec 051, M5): PR number only from the trusted event payload, or for fork PRs (where the payload lists none) from a provider API lookup by the payload's head SHA and head repository (Spec 008 §6), never from the artifact; the artifact treated as untrusted, and an optional trusted re-run of the diff rules behind a security review. GitLab and ADO: summary only, no relay. | 007, 035, 038, 047, 048, 051 |
| Q9 | ~~**"Broader matcher"**~~ — **Decided 2026-11-27:** four levels (Exact, Bounded, Shape, Trivial), compared only on the same subject; a drop of one level or more is a weakening. Numeric parameters compared as ratios. The method → level mapping is a reviewable data table per library; the dataset study measures it per row. "Expected value changed, same strength" is a separate signal (Q17). Details in Specs 003, 013, 028. | 003, 013, 028, 065 |
| Q10 | ~~**Class under test**~~ — **Decided 2026-11-27:** XP004 relies on two precise signals that need no guess about the class: a real object replaced by a mock of the same type or its interface in a paired test, and an assertion on a mock's own configured return. Both fire at the rule's policy level. A class guessed from names or construction, and partial mocks replacing the class, give info findings only (an assertion on a partial mock's configured return is still high, Spec 031 §5.2). Type matching is exact (interface prefix allowed), never by substring. Details in Specs 016, 031. | 003, 016, 031 |
| Q11 | ~~**"Body mostly unchanged"**~~ — **Decided 2026-11-28:** Dice score of 4-token shingles (no comments or whitespace, locals normalized), comparing only tests deleted and added in the diff, one-to-one. Pair at ≥ 0.8 with a ≥ 0.1 lead over the runner-up, else "ambiguous" (no pair, no XP007). One rule for XP007 and pairing; thresholds are code constants tuned by the dataset study. Same name + new fingerprint is XP007 without any similarity check, unless it fixes a duplicate (info). Details in Specs 003, 017, 033. | 003, 017, 033, 065 |
| Q12 | ~~**Fingerprint registry**~~ — **Decided 2026-11-28: no registry.** Targeted lookup: `git grep -F -l` per fingerprint value in the diff, then parse only the matched files. Cost grows with the diff. Non-literal fingerprints get a diagnostic. Repo-wide scan only in `xping fingerprint add --check`. **Amended 2026-11-30:** TRX and JUnit carry no fingerprints, so `record` and `check` may also scan the test sources once to build the run name → fingerprint lookup that keys their executions (Spec 002 §6.3, Spec 012). That scan only reads identities; the integrity rules keep the targeted lookup. | 002, 012, 033, 042 |
| Q13 | ~~**Parameterized case IDs**~~ — **Decided 2026-11-29:** exact case ID from the producer (SDK) wins; else canonical argument text (no parameter names, invariant numbers, one quote style); unsafe names (truncated, type name only, in-run collision) fall back to one method-level key with a diagnostic. | 002, 020, 021, 022 |
| Q14 | ~~**Compaction semantics**~~ — **Decided 2026-11-29:** both. Exact lifetime counters (runs, failures, runs since last failure, first/last seen) never pruned; a rolling window of the last 100 executions per test per environment (`history.window`) for durations and recent failure rate; exact quantiles from the window, no sketches; a compaction cursor. | 005, 006, 025, 041, 084 |
| Q15 | ~~**Default history ref**~~ — **Decided 2026-11-29:** orphan branch `xping-history` (configurable via `history.ref`). Only branches can be protected for the Q7 writer credential on all three providers. Clone growth is measured in Spec 010; developers can exclude the branch with a negative refspec. | 010, 026, 043 |
| Q16 | ~~**Retries in history**~~ — **Decided 2026-11-29:** a separate `flaky` outcome (failed, then passed). Run outcome is `pass` / `fail` / `flaky`; attempts keep origin and signature. Stats count flaky runs and final failures; first-attempt failures = flaky + final, no separate counter. XP005 uses the first-attempt failure rate; XP003's "0 failures" claim counts flaky as failure; durations from passing attempts only. | 006, 025, 030, 032, 040 |
| Q17 | ~~**Test + production changed together**~~ — **Decided 2026-11-29:** never lowers a weakening finding (XP001–XP004); it only adds context ("`FeeCalculator` also changed"). "Together" means the class under test changed. Changed expected values (same strength) and snapshot files get a new rule XP009 (Spec 085), info by default, with a message per case and its own PR-comment section. | 004, 005, 018, 019, 028, 035, 085 |
| Q18 | ~~**Agent vs human policy**~~ — **Decided 2026-11-29:** `policy.agents` is an overlay that can only raise levels (a lower entry is exit 2). `human` and `unknown` get the base policy, the trusted minimum. A PR is `agent` if any commit has an agent signal. Output names the policy and signals. `check --local --agent` for skills. | 005, 019, 039, 044, 050 |
| Q19 | ~~**Rule IDs for fingerprint rules**~~ — **Decided 2026-11-29:** flat sequential IDs, never reused: XP006 fingerprint-duplicated, XP007 fingerprint-changed, XP008 fingerprint-missing, XP009 expectation-changed. Grouping by a `category` in rule metadata (docs, SARIF, `policy.categories`), not by ID ranges. The ID is the only key in config and suppressions. Diagnostics use `XPDnnn`. | 004, 005, 019, 033, 037, 046, 085 |
| Q20 | ~~**XP005 and exit codes**~~ — **Decided 2026-11-29:** only annotates. Fixed at info (`levelLocked` in rule metadata); configuring it is exit 2. The test step is the gate; Xping's red means "a test was weakened". Mirror of Q30: Xping never turns red builds green or green builds red over test failures. Verdicts in a "Failing tests" section. | 004, 019, 032, 035 |
| Q21 | ~~**`--local` inputs**~~ — **Decided 2026-11-29:** base = merge-base with `origin/<default>` (not the branch upstream; no fetch; `--base` overrides). All uncommitted changes in test globs. Current = latest run only, with a warning if it predates the edits. History = local copy of `xping-history` only; local sessions are never history. | 011, 022, 039 |
| Q22 | ~~**JSON contract versioning**~~ — **Decided 2026-11-29:** additive-only within a major (`schemaVersion` `major.minor`); readers ignore unknown fields/kinds and accept unknown enum values. Breaking changes are a new major and file, only with a CLI major; the CLI writes only the latest. Generic finding fields always suffice to show a finding; rule data in `evidence[].data`. A CI test checks additions only. Skills declare their major. | 007, 044 |
| Q23 | ~~**Run file content**~~ — **Decided 2026-11-27:** the session (Spec 001) is the full model, with the failure signature as a first-class field and sensitive fields marked (raw message, stack trace, runner name; custom properties and descriptions are no longer stored). History run files (Spec 006) store a slim projection: identity, outcome, duration, attempts, timeout budget, failure signature, environment key; no raw text. A redacted ~200-character message excerpt is opt-in (`history.failureMessages: excerpt`). | 001, 005, 006, 040, 052 |
| Q24 | ~~**30 s budget scope**~~ — **Decided 2026-11-29:** the whole `xping check` process, start to exit, incl. history fetch, import and posting; not the test run, `capture` re-runs or download. Typical PR (provisional): 40 files, 15 test files, 5 000-test repo, a year of history; Spec 065 measures the real p90. Per-stage targets summing to 29 s (27 s until 2026-12-10, when FU-006-0001 took the history stage from 5 s to 7 s); over budget prints timings, never fails; CI benchmark fails past 1.5× a stage target. | 006, 011, 038, 065 |
| Q25 | ~~**Monorepos**~~ — **Decided 2026-11-29:** one `.xping.yml` at the root with path-scoped `overrides`; nested files are ignored with a diagnostic, so policy can't be escaped per folder. One history branch per repo; run files named per job; a test missing from a run means "not run", never skipped or deleted. | 005, 006, 019, 030, 040 |
| Q26 | ~~**Paid code in a private repo**~~ — **Decided 2026-11-29:** no runtime plugins (they would freeze `IRule` and the facts model as public API and load DLLs in CI). Dashboard and audit reports are separate tools over public contracts. Rule packs ship in a paid build `xping-pro`, composed in the private repo from the OSS packages plus paid rules, with the license check. v1 only keeps rule registration in one place in `Xping.Cli`. Built after ~10 teams. | 018, 075, 076 |
| Q27 | ~~**Weakening outside test code**~~ — **Decided 2026-11-29:** in scope as XP010 `pipeline-weakened` (Spec 086, category `pipeline`, warn): a fixed pattern list for pipeline YAML, test config and build files, diff-only. Xping can't guard its own step, so `init` sets up a required status check. Milestone M4. | 004, 011, 043, 086 |
| Q28 | ~~**PR description claims**~~ — **Decided 2026-11-29:** in v1. GitHub event file and GitLab predefined variables give the PR text without an API call; ADO uses the PR API when a token is configured; commit messages work everywhere, incl. `--local`. Keyword match, untrusted and escaped; a claim adds evidence, never changes the level. | 008, 030, 047, 048, 049 |
| Q29 | ~~**`capture` exit codes**~~ — **Decided 2026-11-29:** transparent wrapper, documented as the exception in `exit-codes.md`. The command's code passes through exactly; signals give 128 + n; when the command never ran: 64 bad arguments, 126 not executable, 127 not found (new in `ExitCodes.cs`, `capture` only). Each group's `summary.json` (`.xping/capture/<group>/`, Spec 080 §5) records the code and attempts. | 080 |
| Q30 | ~~**Proven-flaky passes**~~ — **Decided 2026-11-29: no, and not planned.** It would quietly weaken the safety net inside Xping, break Q29 (transparent exit code) and Q20 (never flips red/green over test failures), and make Xping a retry tool. Teams that want auto-retry use framework retries, which Xping records as evidence. If paying teams ask for quarantine, it becomes a separate feature: a reviewed list in `.xping.yml` with reason and expiry, never `capture` behaviour. | 019, 080 |
| Q31 | ~~**Install step outbound traffic**~~ — **Decided 2026-12-03 by the user:** AGENTS.md's outbound rule governs the `xping` CLI at runtime. The install integrations may download Xping's own public release and what verifying it needs, from fixed, pinned sources only: `xping-dev/xping`'s GitHub releases and the asset storage they redirect to, the pinned, checksummed `gh` from `cli/cli` (057, 058), and the Sigstore and GitHub trust-root (TUF) hosts `gh attestation verify` loads; on GitHub, `api.github.com` is the CI provider's API. No customer data is sent; the CLI makes no such calls. Same model as any `setup-*` action. Hosts in Spec 056 §12 O1, 057 §13, 058 §13. | 056, 057, 058 |
