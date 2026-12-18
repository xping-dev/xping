---
spec: "023"
status: done
depends_on: ["001", "002", "005", "020", "021", "022"]
---

# Spec 023: Result Merging & Run Assembly

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-023-result-merging--run-assembly) (Q3, Q4, Q16, pre-spec §11.8). This file says exactly what to build.
> Contract: `TestRun` (Spec 004 §7.2, replaced here) and `RunAssembler` in `Xping.Core`; `ResultReader` in `Xping.Evidence`. No schema change. Six diagnostic codes.

## 1. Summary

Importers write one session per producer invocation (Spec 001 §7): one per file, one per `capture` re-run attempt. A CI run is more than one: shards, matrix legs, a TRX and a JUnit report of the same tests, a retry tool that writes one file per attempt. This spec turns `--results` into files, files into sessions, and sessions into one **logical run per environment**:

- how `--results` patterns and the default discovery become files, and how each file finds its importer (§4);
- how sessions are merged: a session given twice is read once, a test reported twice is read once, a test run twice is two attempts, and two tests that can't be told apart are never read as one test's attempts (§5);
- the order and numbering of attempts across sessions (§5.6);
- which runs are incomplete (§5.7).

Two rules of thumb from Specs 020–022 hold here: **stored values are never recomputed** (identity key, environment key, signature), and **two tests are never read as one test's attempts**. A false retry makes a real failure look flaky; a collision only loses history.

## 2. Conventions

As Spec 001 §2. Also:

| Term | Meaning |
|---|---|
| Environment | All sessions with one `environment.key` (ordinal). A session without `environment` (SDK, local) is in the environment `""`, as Spec 004 §8 already reads it. |
| Test | Within one environment, all executions with the same `identity.key` (ordinal), `target` (ordinal) and `assembly` (ordinal ignoring case, Spec 021 §17). An absent `target` or `assembly` is one more value, as in Spec 002 §7. |
| Slot | An execution's `(run.runAttempt, attempt.origin, attempt.number)` within its test. An absent `runAttempt` is one more value. |
| Outcome class | `pass` (`passed`); `fail` (`failed`, `timeout`); `none` (`skipped`, `notExecuted`, `inconclusive`). Producers differ inside a class (MTP's TRX says `timeout` where JUnit says `failed`, Spec 021 §17), never across. |
| Time range | A session's `startedAt` to its `endedAt`. Known only when both are present. Two ranges are disjoint when one ends strictly before the other starts: ranges that touch overlap, so "one after the other" is never assumed at the boundary. |

## 3. API

```csharp
// Xping.Core/Rules/Inputs (replaces Spec 004 §7.2)
public sealed record TestRun(
    IReadOnlyList<TestSession> Sessions,          // every distinct session, in run order (§5.1)
    IReadOnlyList<EnvironmentRun> Environments)   // ordered by key, ordinal
{
    public static TestRun Empty { get; }
}

public sealed record EnvironmentRun(
    string Key,                                   // environment.key, "" without environment
    IReadOnlyList<TestSession> Sessions,          // run order
    IReadOnlyList<AssembledTest> Tests,           // ordered by key, target, assembly (absent first)
    bool Partial);                                // §5.7

public sealed record AssembledTest(
    string Key, string? Target, string? Assembly, // assembly as the first attempt spells it
    IReadOnlyList<AssembledAttempt> Attempts);    // in order (§5.6), never empty

public sealed record AssembledAttempt(TestSession Session, TestExecution Execution, int Number, bool Indistinct,
    bool SharedKey)
{
    // Indistinct: §5.5. Set on every attempt of the test in the same run attempt when any of them is
    // in a collision or has identity.indistinct; attempts of other run attempts are not affected.
    // SharedKey: §5.5, demoted cases. Set the same way; history keeps these attempts.
    public int? RunAttempt => Session.Run?.RunAttempt;
}

// Xping.Core/Runs
public static class RunAssembler
{
    public static RunAssembly Assemble(IReadOnlyList<RunInput> inputs);   // §5
}
public sealed record RunInput(TestSession Session, string? File);       // File: for diagnostics only
public sealed record RunAssembly(TestRun Run, IReadOnlyList<Diagnostic> Diagnostics);

// Xping.Evidence/Results
public sealed class ResultReader
{
    // importers: tried in this order by CanRead (§4.3). The CLI passes session, TRX, JUnit.
    // git: which capture groups are on HEAD's line of history (Spec 080 §6.2).
    public ResultReader(IReadOnlyList<IEvidenceImporter> importers, SessionStoreReader stores, GitRunner? git = null);

    // Two calls, so the command can build the fingerprint lookup only when a JUnit or TRX file is
    // listed (Spec 012 §9.1, Spec 038 §4.4).
    // patterns: ConfigPrecedence.Results (Spec 005 §9). No patterns: default discovery (§4.1).
    // startDirectory, explicitStore: as SessionStores.Find (Spec 022 §6).
    // §4.1–§4.3: expands patterns, reads each file's head and picks its importer. No import, no context.
    // run: the context's; null locally. captureGroups: false only in `capture` itself (Spec 080 §4.3).
    public Task<ResultListing> ListAsync(ResultPatterns patterns, string startDirectory, string? explicitStore,
        RunContext? run, CancellationToken ct, bool captureGroups = true);

    // §4.4: imports the listed files and runs store selection with the context. The ResultRead holds the
    // listing's diagnostics first, so HasErrors covers both calls.
    public Task<ResultRead> ImportAsync(ResultListing listing, ImportContext context, CancellationToken ct);
}

public sealed record ResultListing(
    IReadOnlyList<ListedFile> Files,              // file order (§4.2)
    IReadOnlyList<string> Stores,                 // sessions directories for store selection (§4.1, §4.2)
    IReadOnlyList<CaptureSelection> Groups,       // capture groups to read, and how (Spec 080 §6.4)
    IReadOnlyList<Diagnostic> Diagnostics)        // XPD001, XPD002, XPD009, XPD033, XPD036, XPD037, XPD041, XPD070 from listing
{
    public bool NewerOfGroupsAndStore { get; }    // locally: only one of the two is read (Spec 080 §6.3)
    public bool HasJUnitOrTrx { get; }            // any listed file whose importer is JUnit or TRX
}

public sealed record ListedFile(string Path, IEvidenceImporter Importer, bool FromLiteral, bool FromWalk);

public sealed record ResultRead(
    IReadOnlyList<RunInput> Inputs,               // every session, in file order (§4.4)
    IReadOnlyList<ResultFile> Files,              // Spec 007 inputs.results[]
    IReadOnlyList<Diagnostic> Diagnostics)
{
    public bool HasErrors { get; }                // any error: the command exits 2 (Spec 001 §7)
}

public sealed record ResultFile(string Path, EvidenceFormat Format, ResultFileState State, int Sessions, int Executions);
public enum ResultFileState { Imported, Failed }

public static class ResultPatternSyntax
{
    public static Diagnostic? Validate(string commandLinePattern);   // §4.2; null when valid
}
```

- **Assembly is pure.** `RunAssembler` reads only the sessions: no IO, no clock, no environment variables. The same set of sessions in any input order gives the same `TestRun` (§5.1). It lives in `Xping.Core` beside `TestRun`, so `Xping.History` (Spec 006's projection) and the rule tests (Spec 004 §8) use it without referencing `Xping.Evidence`.
- **Sessions are never changed.** Assembly groups and orders them. Executions keep their own `attempt`; the assembled `Number` is beside it (§5.6).
- Wiring the reader and the assembler into `check`, `check --local`, `record` and `capture` is the commands' job (Specs 038–040, 080).
- `Xping.Core.Results.RunInput` (Spec 007's `inputs.run`) shares the name of `Xping.Core.Runs.RunInput`; a file that imports both namespaces aliases the one it means.

## 4. Reading results (`ResultReader`)

### 4.1 Sources

- **Patterns given** (`--results`, else config `results`; Spec 005 §9): each pattern is expanded (§4.2). The files of all patterns are one set.
- **No patterns** (no `--results` and config `results: []`): the store `SessionStores.Find(startDirectory, explicitStore)` gives, through `SessionStoreReader.SelectAsync` (Spec 022 §8). No store: no results and no diagnostic; what a command does without results is its own (Specs 038, 039). JUnit and TRX files are never discovered.
- `.xping/capture/` groups (Spec 080 §6.3). With no `--results` in CI, the capture folder's selected groups replace config `results` and the store; locally the chained groups Spec 080 §6.2 selects or the store's latest run, the newer, is read. `ListAsync` takes the context's `RunContext?` for that selection. Their sessions are assembled like any other.

### 4.2 Patterns

**Config patterns** (`FromCommandLine: false`) are already checked (Spec 005 §7): repo-relative globs, anchored at `BaseDirectory` (the repo root). They are matched against files on disk with Spec 005's `GlobPattern` (FileSystemGlobbing, ordinal). They match files only, never a directory. A pattern with no `*` is a glob that matches one file or none.

**Command-line patterns** (`FromCommandLine: true`) may be absolute or relative to `BaseDirectory` (the current directory). `ResultPatternSyntax.Validate` checks each before anything runs; an error is XPD009 with no file and the command exits 64, as for `--history-ref` (Spec 005 §9). A pattern is split at its first segment that contains `*`:

- The **prefix** (the segments before it) is a plain path: absolute, a drive letter, `.` and `..` are allowed. It is resolved against `BaseDirectory`.
- The **glob** (that segment and the rest) follows Spec 005 §7: `*` within a segment, `**` across segments; no `.` or `..` segment; `?`, `{`, `}`, `!` refused; `[` and `]` literal; case-sensitive on every OS.
- `\` is a separator on Windows and becomes `/`. Elsewhere it is refused, with the hint to write `/`.
- An empty pattern is refused, and so is a glob that ends with `/` or holds an empty segment (`//`), as Spec 005 §7 refuses them.
- `ListAsync` checks each pattern again and reports a bad one as the same XPD009, skipping it, so a caller that didn't validate still gets the error.

A command-line pattern without `*` is a **literal path**:

| It names | Result |
|---|---|
| A file | That file. |
| A store (`SessionStores.TryGetSessionsDirectory`, Spec 022 §8) | Store selection (Spec 022 §7). |
| Another directory | A walk: every regular file below it, at any depth (§4.2.1). |
| Nothing | XPD002 (error): an explicit file that can't be opened (Spec 001 §8). |

A glob or a config pattern that matches no file gives one XPD036 warning naming the pattern. Not an error: a test step that produced nothing is common in CI, and the command already reports "no results".

#### 4.2.1 Walks

A literal directory is walked with these rules. A walk reads every report in the folder, old ones included (a local `TestResults/` keeps earlier runs' TRX files): pass the folder of this run's results.

- A directory named `.git` is not entered.
- A directory named `.xping` is not entered as files. Its `sessions/`, when present, goes through store selection (Spec 022 §7) as if passed by itself; its `capture/` goes through Spec 080 §6.2's group selection. A directory holding a capture `summary.json` (Spec 080 §6.1), anywhere else, is read as one group and not entered as files. Without this, a walk would read every old run in a local store. A `sessions/` folder under any other name is read as files, as Spec 022 §8 says.
- Only regular files are read: no device, pipe or socket, so a head read can't block. .NET can't tell those from an empty file (it reports them with length 0), so a file of length 0 is never opened and is handled as empty (§4.3): a pipe that a glob names is an error like an empty file, one in a walk a warning.
- A symbolic link to a directory is not followed, so a link loop can't hang the import.

Globs follow the same rules for `.git`, non-regular files and directory links: FileSystemGlobbing's default `DirectoryInfoWrapper` recurses into linked directories, so the reader matches through its own `DirectoryInfoBase` that lists links to directories as nothing. A glob that names files inside `.xping/` reads them as files (Spec 022 §8).

Each file appears once in the set, by full path (ordinal). The set is sorted by full path, ordinal: that is the **file order**.

### 4.3 Formats

Each file's first 4 KiB go to each importer's `CanRead`, in the order the CLI passes them (session, TRX, JUnit: the most specific first). The first that accepts it imports it.

- No importer accepts a **literal file** → XPD001 (error), as Spec 001 §8.
- No importer accepts a file found by a **glob or a directory walk** → skipped. One XPD037 (info) per pattern gives the count and the first five paths. `**/*.xml` over a folder with coverage reports must not fail the check.
- The head of a **literal file** can't be read (IO or access error) → XPD002 (error).
- The head of a file found by a glob or a walk can't be read → skipped, with one XPD041 (warning) per file naming it and the reason. A locked file somewhere in a tree must not fail the check; a warning, because it may hold this run's results.
- A file found by a **walk** that an importer accepts but can't import (XPD002, XPD003) → the import's diagnostic becomes one XPD041 (warning) carrying its message; the file is `Failed` in `ResultFile`. A walk is "whatever is in this folder", which may hold test fixtures or old files.
- An **empty** (0-byte) file, literal or found by a glob → XPD002 (error): a crashed writer often leaves one. In a walk, XPD041. It is reported by the listing, before any importer is picked, so it has no `ResultFile`.
- A file found by a **glob** that fails to import keeps its error: the pattern asked for that kind of file, and a truncated report (a crashed shard) must not pass quietly.

### 4.4 Import

Every file is imported with the one `ImportContext` the command built (Specs 008, 012). Imports may run concurrently; results are kept in file order. Store selections come after the files, in the order Spec 022 §7 gives. One file's error never stops the others: every file is read, every diagnostic kept.

`ResultFile` per imported or failed file, for Spec 007's `inputs.results[]`: `Path` repo-relative with `/` when the file is under `context.RepositoryRoot`, else the full path; `Format`; `State` (`Failed` when its import gave an error); session and execution counts. Store files appear only when selected. Skipped files (§4.3) do not appear. Spec 007 orders them by path.

## 5. Assembly (`RunAssembler.Assemble`)

### 5.1 Sessions

1. **One session per `sessionId`.** A session given twice (a store and a glob over one file, Spec 022 §8; one file through two patterns that resolve differently) has one id. The one whose `File` is smallest (ordinal, absent last; with no file on either, the smaller session JSON as `SessionDocument` writes it, ordinal) is kept, the rest dropped silently, so input order changes nothing. **Except** when their `environment.runner.name` are both present and different: then they are two legs or shards with one key and byte-identical reports (Spec 001 §7), both are kept, and their executions collide (§5.5, XPD038) rather than one leg vanishing: one session per runner name, chosen as above, and the copies without a runner name dropped. JUnit and TRX ids are derived from the file's bytes and the context (Spec 001 §7), so for them the same id means the same content. An SDK id is written by the SDK; a copied and edited session file keeps its id and is read once, as the smallest path gives it.
2. **Run order** of sessions: `run.runAttempt` ascending (absent first); then start (`startedAt`, else `endedAt`) ascending, sessions with neither last; then `sessionId` ordinal (lowercase, hyphenated); for one id kept on two runners, the runner name ordinal, then the session JSON. Only content decides it, so the order doesn't depend on file names or input order.
3. Sessions with no executions stay: they count in `Sessions` and can make an environment partial (§5.7).

### 5.2 Environments

Sessions are grouped by environment (§2). The key is stored and compared as is (Spec 001 §1): assembly never builds, parses or merges keys. Two keys are two environments, even when they differ only in a part Spec 024 later drops. This is how matrix legs stay apart: each leg's sessions carry their leg's key (Spec 008 §9, Spec 024). Shards of one job share a key and merge into one environment.

Within an environment, executions are grouped into tests (§2). A different `target` is a different test (`net8.0` and `net10.0` in one job). A different `assembly` is a different test too: two projects with one FQN share FQN-keyed history (Spec 002 §3) but are not each other's attempts.

**A missing target.** Some writers never record the target: JunitXml.TestLogger writes no path (Spec 020 §5.3, §17), while TRX of the same run does. So, for the duplicate check only (§5.4), an execution with no `target` is also compared with the same-slot executions of every test with the same key and assembly that has a target. When it is a duplicate of any of them, it is dropped and the target-bearing execution kept. Otherwise it stays in its own target-less test.

### 5.3 Same slot, different sessions

Within one session, the producer already resolved its executions: same-slot executions there are a collision Spec 002 §7 marked indistinct. Across sessions, two executions of one test in the same slot are one of three things:

| Case | Example | Read as |
|---|---|---|
| **Duplicate**: the same execution reported twice | A TRX and a JUnit report of one `dotnet test`; a merged JUnit file and the per-project file it was made from; an SDK session and the TRX of the same run | One execution (§5.4) |
| **Rerun**: the same test run again in the same job | MTP's retry extension (one TRX per attempt, each `initial`, Spec 021 §10); two test steps over one project; overlapping shards on one runner | Two attempts (§5.6) |
| **Collision**: two tests, or two jobs, that look alike | Two packages' jest tests that print alike, with no assembly (Spec 020 §7.2); two GitHub matrix legs without leg identity sharing one key (Q4) | Indistinct (§5.5) |

The rules below decide on positive signs only, in two passes per environment and run attempt, so the result doesn't depend on which session comes first:

1. **Duplicates** (§5.4). Every pair of executions from different sessions is checked, in both directions. Pairs that match link executions into groups; each group keeps one execution, chosen by content (§5.4), and the rest are dropped.
2. **Reruns and collisions** (§5.5), over the executions left. Every same-slot pair from different sessions is checked; one collision makes the test's attempts in that run attempt indistinct.

### 5.4 Duplicates

Two same-slot executions from different sessions are a duplicate when their **outcome class** is equal, their sessions' `environment.runner.name` are not both present and different (two runners ran two executions, §5.5 rule 2), and either:

- **Two writers:** their sessions have different `producer.name`, and their time ranges (§2) are not both known and disjoint (one run's reports overlap in time); or
- **One writer, twice:** the same `producer.name`, equal `durationMs`, equal `startedAt` (absent equal to absent), and the test has an `assembly` or a fingerprint key (one writer's report given twice in different files, such as a merged JUnit file and a per-project one). Without an assembly or fingerprint, two tests that print alike and both took 0 ms are not merged: they go on to §5.5 and collide.

**Last attempt only.** Some writers keep only a test's final attempt (JunitXml.TestLogger, Spec 020 §10), where the SDK and TRX keep every one. So when a test has exactly one execution in one session and several attempts in the same run attempt of another session from a different writer, the single execution is also compared with that session's last attempt, whatever their slots, under the two-writers rule above. The check is symmetric: it applies whichever session comes first.

The execution a group keeps is the one with a `target` when some have one and some don't (§5.2); then the one from the most specific producer: any other producer (the SDK, `capture`) over `xping-import-trx` over `xping-import-junit`; then the earliest session in run order. All others are dropped, except executions from the kept execution's own session: one session's executions were resolved by its producer and are never each other's duplicates, even when a group links them through another session. A target-less execution that is a duplicate of a target-bearing one (§5.2) is dropped and never joins the group, so two targets never meet in one group through it. One XPD040 (info) per environment gives the count and the files involved, so a team that passes both TRX and JUnit knows one is redundant.

A duplicate check never looks at failure messages or signatures: two writers sign one failure differently (Spec 021 §17).

### 5.5 Reruns and collisions

Two same-slot executions from different sessions that are not duplicates are a **rerun** when all of these hold:

1. **One test, proven.** The test has a `target` and either an `assembly` or a fingerprint key (`keyKind: fingerprint`); or it has no assembly (results outside .NET, which have no target either) and a fingerprint key. Without that, two tests in different files can print alike (jest suites per package; JUnit outside .NET has no assembly, Spec 020 §5.3), and one .NET test run for two targets by a writer that records no target (JunitXml.TestLogger, one file per target, Spec 020 §17) looks like one test run twice.
2. **Not two machines.** The sessions' `environment.runner.name` are not both present and different. Two runners with one key are two jobs, shards or matrix legs, not a retry in one job. (`runner.name` is sensitive, Spec 001 §3.9; it is read in memory and never written.)
3. **One after the other, proven.** Both sessions' time ranges (§2) are known and disjoint. One test can't be retried while its first run is still going, and without times the order of the two runs, and so which one was last (Q16), would be a guess.

Otherwise they are a **collision**: every attempt of the test in that run attempt is `Indistinct`. Slots include the run attempt, so a collision never reaches across run attempts. All attempts are kept, so rules and reports still see the outcomes; Spec 006 keeps no history for it, as for Spec 002 §7's indistinct executions. One XPD038 (warning) per environment gives the count and the first five tests with their files.

**Demoted cases.** Two executions of one session in one slot are not a collision: the producer resolved its own session (Spec 002 §7), and a session's executions are never each other's duplicates or reruns. They are the cases of a method Spec 002 §7 step 3 demoted to the method's key. Every attempt of the test in that run attempt gets `SharedKey`. History keeps one method-level run for them, failed when any case failed and never flaky (Spec 006 §5.2); rules and re-runs can't tell which case an attempt ran, so XP005 (Spec 032 §4) and `capture` (Spec 080 §4.4) treat `SharedKey` as `Indistinct`. Without it, one case that fails beside two that pass reads as "failed, passed on re-run" or "passed, then failed", depending on order.

A collision costs a test its history for this run. A false rerun reads two different tests, or two legs, as "failed, then passed": XP005 would say "flaky, re-run" about a real failure. So the default, when nothing proves a rerun, is a collision.

### 5.6 Attempt order and numbers

A test's attempts are ordered by:

1. `run.runAttempt` (absent first): a CI re-run is a later job (Spec 001 §3.6);
2. the session's run order (§5.1): a later invocation in one job ran later;
3. `attempt.origin` (`initial`, `frameworkRetry`, `xpingRerun`), then `attempt.number`: the producer's own order within one session.

`Number` is the position in that order, from 1, counting again from 1 for each `run.runAttempt`. It is what Spec 001 §3.6 means by "this test's runs in this job": each producer numbers only the runs it saw, assembly counts the runs of the whole job. Inside one session it follows the producer's order; it can differ from the producer's number where the producer's numbers have gaps (an execution skipped with XPD004) or repeat (a Spec 002 §7 collision).

Session before origin, not origin before session: a test that failed, passed on a framework retry, and then failed again in a later step ended failed. Origin first would put the framework retry last and read it as flaky (Q16).

Consumers read `Attempts` in this order and never sort them again: Spec 006's projection (§6.2), XP005 (Spec 032).

### 5.7 Partial runs

An environment is `Partial` when any of its sessions has `state: partial` (a crash, a cancel, a killed shard; Spec 001 §3.1). One XPD039 (warning) per partial session names its file: the tests it would have run after the crash are missing, not passed.

A shard that wrote **no file** can't be seen: nothing in the other files says how many shards there were. A glob that matches nothing is XPD036 (§4.2), but a glob that matches two shards out of three is not. Accepted for v1 (§11). JUnit can't say it is partial at all (Spec 020 §9), so a crashed JUnit shard is only visible if the file is truncated (XPD002).

`Partial` changes no verdict. It is a fact for reports and for `record` (Spec 040).

## 6. Consumers

### 6.1 Rules (Spec 004)

`RuleInputs.Results` is the assembled `TestRun`. Rules read `Environments[].Tests`, not raw executions, so a test reported by TRX and JUnit is one test with one attempt. A rule must not read `Indistinct` attempts as retries of one test: XP005 (Spec 032) treats them as unrelated outcomes. Spec 004 §8's `AssertDeterministic` builds each copy's `Results` with `RunAssembler` from the shuffled sessions.

### 6.2 History (Spec 006)

`record` (Spec 040) projects each `EnvironmentRun` into one run file (Spec 006 §5.1: one file per key). The projection (Spec 006 §5.2):

- keeps only attempts of the run file's own `run.runAttempt`. An environment can hold earlier attempts' sessions (legs a re-run didn't repeat, Spec 022 §7.1; Spec 082's store), and their runs belong to the run file their own job wrote. Numbers restart per run attempt (§5.6), so the kept attempts are numbered from 1;
- drops `Indistinct` attempts and attempts that aren't counted (a test with an indistinct attempt left writes nothing);
- groups by `(key, target)`. When two tests with counted attempts share it (two assemblies, §5.2), the first in `Tests` order is written;
- takes attempts in `Attempts` order and writes the assembled `Number`, so two runs of one test in two files are `initial` 1 and `initial` 2, not two `initial` 1s.

### 6.3 Check result (Spec 007)

`inputs.results[]` is `ResultRead.Files` (§4.4). No new field: partial runs, duplicates and collisions are diagnostics, which Spec 007 already writes.

## 7. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD001 | existing | error | A literal `--results` file that no importer reads (§4.3). |
| XPD002 | existing | error | A literal `--results` path that doesn't exist; a file whose head can't be read (§4.2, §4.3). |
| XPD009 | existing | error | A bad command-line pattern (§4.2), exit 64. No file. |
| **XPD036** | `ResultPatternMatchedNothing` | warning | A glob or config pattern matched no file (§4.2). Names the pattern and the directory it was matched in. |
| **XPD037** | `ResultFilesNotRecognized` | info | Once per pattern: files it matched that no importer reads were skipped (§4.3). Count and the first five paths. |
| **XPD038** | `ResultsIndistinct` | warning | Once per environment: tests reported by two sessions in the same slot that may be two tests or two jobs; they keep no history for this run (§5.5). Count, the first five tests and their files. Points to `--env` for matrix legs (Spec 024). |
| **XPD039** | `RunPartial` | warning | Once per partial session: the run stopped early, so some tests may be missing (§5.7). Names the file. |
| **XPD040** | `ResultsReportedTwice` | info | Once per environment: executions reported by more than one file were read once (§5.4). Count and the files. |
| **XPD041** | `ResultFileSkipped` | warning | A file a glob or a walk found can't be read (§4.3). Names the file and the reason. The rest is read. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync tests cover them.

## 8. Fixtures

| Path | Content |
|---|---|
| `samples/runs/<case>/inputs.json` | The assembler's input: a list of `{ file, session }`, `session` naming a session v1 JSON file in the case folder. |
| `samples/runs/<case>/expected.json` | The assembled run in a compact form: per environment `key`, `partial`, session ids in run order, and per test `key`, `target`, `assembly` and attempts as `{ sessionId, origin, number, assembledNumber, outcome, indistinct }`; plus the diagnostics (code and severity). |

Cases:

- **Breakdown acceptance:** three shards of one job (one key, disjoint tests) → one environment; a matrix of two OSes → two environments; a retried test (an SDK framework retry; `capture` initial plus two `xpingRerun` sessions; MTP's retry extension as two TRX sessions) → one test with ordered attempts; a missing shard → a crashed shard (`partial`, XPD039), and three expected shards with one file absent (assembled without it, not flagged, §5.7).
- **Duplicates:** a TRX and a JUnit session of one run (MTP's `timeout` against JUnit's `failed`) → one attempt from the TRX, XPD040; a VSTest TRX (with `target`) and a JunitXml.TestLogger report (no `target`) of one run → one test with the target, one attempt; a merged JUnit file and one per-project file; the same session twice → once, no diagnostic; an SDK session and a TRX of one run.
- **Last attempt only:** an SDK session with `initial` 1 failed and `frameworkRetry` 2 passed, and a JunitXml.TestLogger report of the same run with one passing execution → one test, two attempts, `flaky`.
- **Reruns and collisions:** two jest-like sessions with no assembly, one failed and one passed → indistinct, XPD038; two GitHub legs with one key and different runner names → indistinct; two overlapping sessions on one runner → indistinct; two undated sessions → indistinct; two JunitXml.TestLogger files of one project for two targets (same assembly, no target), one failed → indistinct; two 0 ms tests with no assembly in two files of one writer → indistinct, not merged; MTP's retry TRX files (target, assembly, disjoint times) → rerun; a fingerprinted test with no assembly run twice in sequence → rerun.
- **Order:** a failed test, a framework retry that passed, then a later step that failed → attempts 1, 2, 3 with the last failed; CI re-run sessions (`runAttempt` 1 and 2) → numbers restart at 1; undated sessions ordered last by id.
- **Grouping:** two targets of one project → two tests; two assemblies with one FQN → two tests; a session without `environment` → environment `""`; a session with no executions.

Reader tests build temporary directory trees in code (as Spec 022's store tests do); the importers are fakes, plus one end-to-end case per real importer over `samples/results/`.

Update `samples/README.md`.

## 9. Decisions

| Question | Decision |
|---|---|
| Duplicates across files | Same slot (or a last-attempt-only report against the other writer's last attempt), same outcome class, and two writers or equal timing (§5.4). The execution with a target is kept, then the more specific producer's. |
| Same test twice, not a duplicate | A rerun only on positive signs: proven one test (target plus assembly or fingerprint), not two runners, known disjoint times. Otherwise indistinct (§5.5). |
| Missing target on one side | Compared as a possible duplicate of the same key and assembly with a target (§5.2). |
| Run attempts in a run file | Only the run file's own run attempt is projected (§6.2). |
| Directory walks | Skip `.git`; a nested `.xping` goes through store selection; regular files only; no directory links (globs too); an unreadable or broken walked file is a warning (§4.2.1, §4.3). |
| Indistinct scope | Per run attempt, on the attempts (§5.5). |
| Different `target` or `assembly` | A different test, never a duplicate or a retry (§5.2). |
| Attempt order | Run attempt → session run order → origin → number (§5.6). Session before origin, so a later step's failure stays last. |
| Attempt numbers | Assembled per run attempt beside the producer's; sessions are never changed (§5.6). |
| Missing shards | `state: partial` only. A shard with no file is not detected (§5.7, §11). |
| Environment grouping | By the stored key, ordinal; nothing parsed or merged (§5.2). |
| Where the code lives | Model and assembler in `Xping.Core` (pure, used by History and rule tests); reading in `Xping.Evidence` (§3). |
| `--results` syntax | Spec 005 §7's glob dialect after a free path prefix; literal directories are walked, stores selected (§4.2). |
| Unrecognized files | An error for a literal file, skipped with XPD037 for a glob or a walk (§4.3). |
| New codes | XPD036–XPD041 (§7). |

## 10. Tests

**`Xping.Core.Tests/Runs`**
- `EveryRunCaseAssemblesAsExpected` (from `samples/runs/`)
- `TheSameSessionsInAnyOrderAssembleTheSame` (shuffled with seeds 1, 2, 3)
- `ASessionGivenTwiceIsReadOnce` / `ASessionIdOnTwoRunnersIsKeptTwice` / `TwoRunnersAreNeverDuplicates` (pure assembly, so here rather than in the reader tests)
- `ATrxAndAJUnitReportOfOneRunAreOneAttempt` / `TheMoreSpecificProducerIsKept` / `ATimeoutAndAFailureAreTheSameOutcomeClass` / `ADifferentOutcomeClassIsNotADuplicate` / `ATargetlessReportJoinsTheTestWithATarget` / `ATargetlessReportThatIsNoDuplicateStaysItsOwnTest` / `TwoWritersWithDisjointTimesAreNotDuplicates`
- `OneWritersReportGivenTwiceIsOneAttempt` / `OneWritersTwoRunsWithDifferentTimesAreTwoAttempts`
- `SameNamedTestsWithoutAnAssemblyAreIndistinct` / `TwoRunnersWithOneKeyAreIndistinct` / `OverlappingSessionsAreIndistinct` / `UndatedSessionsAreIndistinct` / `AnAssemblyWithoutATargetProvesNothing` / `ZeroMsTestsWithoutAnAssemblyAreNotMerged` / `AFingerprintProvesOneTest`
- `AnIndistinctExecutionMakesItsRunAttemptIndistinct` / `ACollisionInAnEarlierRunAttemptLeavesTheLaterOneClean` / `ADuplicateCheckComesBeforeACollisionCheck` / `ALastAttemptOnlyReportJoinsTheOtherWritersLastAttempt` / `TheTargetBearingDuplicateIsKept` / `ARepeatedSessionIdKeepsTheSmallestPath`
- `AttemptsFollowRunAttemptThenSessionThenOrigin` / `ALaterStepsFailureIsTheLastAttempt` / `NumbersRestartForEachRunAttempt` / `ASingleSessionKeepsItsProducersOrder`
- `TwoTargetsAreTwoTests` / `TwoAssembliesAreTwoTests` / `AssembliesCompareWithoutCase`
- `MatrixLegsAreTwoEnvironments` / `ShardsOfOneKeyAreOneEnvironment` / `ASessionWithoutEnvironmentIsInTheEmptyEnvironment` / `ASessionWithNoExecutionsIsKept`
- `APartialSessionMakesItsEnvironmentPartial` / `AMissingShardFileIsNotDetected` / `TheIndistinctDiagnosticNamesTheTestsAndTheirFiles`
- `SessionsAreNeverChanged` (every input session equals its copy after assembly)
- `DiagnosticCodesMatchTheReferencePage` (existing, covers XPD036–XPD041)

**`Xping.Evidence.Tests/Results`**
- `AnEmptyGlobbedFileIsXPD002`
- `ALiteralFileIsRead` / `AMissingLiteralFileIsXPD002` / `ALiteralFileNoImporterReadsIsXPD001`
- `ALiteralDirectoryIsWalked` / `AStoreDirectoryGoesThroughSelection` / `AResultsFolderWithASessionsSubfolderIsWalked` (Spec 022 §8)
- `AWalkSkipsGit` / `AWalkSelectsANestedXpingStore` / `AWalkSelectsCaptureGroups` (with Spec 080) / `AWalkReadsRegularFilesOnly` / `AnUnreadableWalkedFileIsXPD041` / `AnUnreadableGlobbedFileIsXPD041`
- `AGlobMatchingNothingIsXPD036` / `UnrecognizedGlobMatchesAreSkippedWithXPD037`
- `ConfigPatternsAreAnchoredAtTheRepoRoot` / `CommandLinePatternsAreRelativeToTheCurrentDirectory` / `AnAbsolutePatternIsAllowedOnTheCommandLine`
- `ABadCommandLinePatternIsXPD009` (theory: `?`, `{`, `!`, a `..` after `*`, a trailing `/`, empty, `\` off Windows) / `AGoodCommandLinePatternIsValid`
- `AFileMatchedTwiceIsReadOnce` / `FilesAreReadInPathOrder` / `OneFilesErrorDoesNotStopTheOthers`
- `TheMostSpecificImporterWins` (a session file is not read as JUnit)
- `DirectoryLinksAreNotFollowed` (a walk and a `**` glob over a link loop) / `ABrokenWalkedFileIsXPD041` / `ABrokenGlobbedFileIsAnError`
- `WithoutPatternsTheStoreIsRead` / `WithoutPatternsOrAStoreThereAreNoResults`
- `ResultFilesListImportedAndFailedFilesOnly` / `AFileOutsideTheRepositoryKeepsItsFullPath`
- `EachRealImporterReadsItsSamplesThroughTheReader`

## 11. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Rules/Inputs/TestRun.cs` | Replaced by §3's `TestRun`, `EnvironmentRun`, `AssembledTest`, `AssembledAttempt`. |
| `Xping.Core/Runs` (new) | `RunAssembler`, `RunInput`, `RunAssembly` (§5). |
| `Xping.Core/Diagnostics/DiagnosticCodes`, `docs/reference/diagnostics.md` | XPD036–XPD041 (§7). |
| `Xping.Evidence/Results` (new; Spec 020's shared helpers live here too) | `ResultReader` (`ListAsync`, `ImportAsync`), `ResultListing`, `ListedFile`, `ResultRead`, `ResultFile`, `ResultFileState`, `ResultPatternSyntax` (§4). |
| `Xping.Evidence/ImportDiagnostics` | XPD036, XPD037, XPD041 wordings. |
| Callers of `TestRun(Sessions)` | Rule tests and the Spec 004 test kit build runs with `RunAssembler`. |
| `samples/runs/`, `samples/README.md` | §8. |

No new dependency: globbing is Spec 005's (`Microsoft.Extensions.FileSystemGlobbing`, already in `Xping.Core`). No command changes: Specs 038–040 and 080 wire the reader and the assembler.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- How shards and legs reach one job in CI (provider docs, `init`, Spec 043).
- The environment key and which job parts it holds (Spec 024).
- Earlier CI attempts' sessions (Spec 082). Assembled here once loaded. Capture groups are read as §4.1 says (Spec 080 §6).

## 12. Risks

- **GitHub matrix legs without `--env` share a key** (Q4). Their sessions land in one environment. When their runner names or time ranges differ, a same-slot pair is indistinct (§5.5): visible (XPD038), never a false flaky. When they don't (JUnit imported in one aggregating job, which stamps one runner for all), legs read as reruns. Spec 008 §9 already requires JUnit and TRX to be imported in the job that ran them; XPD038 names `--env`.
- **Shards split by the environment key.** GitLab names parallel jobs `test 1/3`, `test 2/3`; if the key keeps the index, every shard is its own environment and nothing merges. Harmless for history (each is complete for its tests) but `check` then assembles one environment per shard. Spec 024 must leave the shard index out of job identity (breakdown updated).
- **A missing shard file is invisible** (§5.7). `check` then sees fewer tests, which no rule reads as a pass. A shard index and total in the session (GitLab `CI_NODE_INDEX`/`CI_NODE_TOTAL`, Azure DevOps `System.JobPositionInPhase`/`System.TotalJobsInPhase`) would make it visible; it is an additive optional field (Spec 001 §5), left until a team needs it.
- **Two writers that key one test differently** (Spec 002's documented exceptions: a custom display name, a converted argument) are not duplicates: the test appears under two keys, each run once. Teams should pass one format per run; XPD040 shows when they pass two.
- **Equal timing in one writer's two runs** (§5.4): a 0 ms test run twice by a writer without start times reads as one report given twice. Its outcome class was equal, so only the attempt count is lost.
- **An earlier attempt's runs are not recorded twice, and may be recorded never.** §6.2 projects only the run file's own run attempt. If the attempt-1 job that held a leg's results never ran `record` (it failed before), those runs are in no run file. Recording them under attempt 2 would double them whenever attempt 1 did record, which is worse.
- **Two assemblies with one FQN** (§6.2): the first with counted attempts is written, so which project's run lands under the shared FQN key can change between runs. Spec 002 §3 already accepts that such tests share history.
- **A walk over an old folder** reads old reports as this run's (§4.2.1). Their times are disjoint from today's, so with a target and assembly an old failure and today's pass read as a rerun. CI checkouts are fresh; locally, pass this run's folder.
- **A report cut before its root element** is rejected by every `CanRead` and only counted in XPD037 (info). Rare: writers open the root element first. An empty file is an error (§4.3).
- **Large walks.** A literal directory or `**` over a big tree reads 4 KiB of every file. Within Q24's 3 s import target for a typical CI results folder; Spec 038's benchmark measures it.

## 13. Conflicts found while writing this spec

- **Spec 004 §7.2** defined `TestRun` as a list of sessions and said rules group executions by key. Replaced by the assembled run (§3, §6.1); Spec 004 updated.
- **Spec 006 §5.2** grouped executions itself and kept "the first in input order" of duplicate attempts. It now takes Spec 023's tests and order (§6.2); Spec 006 updated.
- **Spec 001 §3.6** ordered evidence by run attempt → origin → number. Across sessions that puts a framework retry after a later step's failure; the order is now run attempt → session → origin → number (§5.6). Spec 001 and the breakdown updated.
- **Spec 020 §9** said Spec 023 finds missing shards. It finds partial sessions only; a missing file is not detected (§5.7). Spec 020 updated.
- **Spec 024** didn't say the shard index stays out of the key (§12). Breakdown updated.
- **Spec 022 §7.1** said Spec 023 tells legs sharing a key apart by target or not at all. §5.5 also uses runner names and time ranges; Spec 022 updated.
- **Spec 006 §5.2** projected every attempt of the job's sessions. It now keeps the run file's own run attempt (§6.2); Spec 006 updated.
- **Spec 001 §7** said legs and shards with byte-identical files get different session ids. Legs or shards that share a key don't; Spec 001 corrected, and §5.1 keeps both when their runners differ.
- **Spec 006 §15** defined the projection over raw sessions. It now takes an `EnvironmentRun`; Spec 006 updated.
- **Spec 002 §7** covers collisions within one session. §5.5 applies the same caution across sessions; Spec 002 points to it.

## 14. Implementation phases

Built on `feat/spec-023-run-assembly` off `main`, one branch per phase (`phase/spec-023-run-assembly/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §10 | Depends on |
|---|---|---|---|---|
| 1. Assembly | `1-assembly` | §3 (Core types), §5, §6.1, §6.2 (Spec 006's `RunProjection` switched to `EnvironmentRun`, `RunProjectionOptions.RunAttempt` added; closes FU-006-0002); XPD038–XPD040; `samples/runs/`; Spec 004 test kit moved to the new `TestRun`. | `Xping.Core.Tests/Runs`, `Xping.History.Tests/Projection` | — |
| 2. Reader | `2-reader` | §3 (Evidence types), §4, §6.3; XPD036, XPD037, XPD041. Fake importers first; the end-to-end case per real importer as each of Specs 020–022 lands. | `Xping.Evidence.Tests/Results` | 1 (Spec 022 phase 2 for stores) |
