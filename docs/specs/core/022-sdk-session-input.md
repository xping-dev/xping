---
spec: "022"
status: in-progress
depends_on: ["001", "002", "008"]
---

# Spec 022: SDK Session Input & Local Store Discovery

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-022-sdk-session-input--local-store-discovery) (R4, Q13, Q21). This file says exactly what to build.
> Contract: `IEvidenceImporter` (Spec 001 §7). Projects: `Xping.Evidence` (`Sessions/`), `Xping.Session` (store path resolution), `Xping.Core` (three diagnostic codes). No schema change.

## 1. Summary

The Xping SDK writes one session v1 file per test host into the local store, `.xping/sessions/`. Those files are the richest input: exact case IDs, fingerprints, retries and the job that ran the tests. They are also the only input `check --local` needs (pre-spec §6). This spec fixes:

- how one session file is recognized and read (§4);
- what the importer keeps from the file and what it adds (§5);
- where the CLI finds the store (§6);
- which sessions in a store belong to the current run, in CI and locally (§7);
- what a store directory in `--results` means (§8).

Two rules of thumb, as in Specs 020 and 021: **stored values are never recomputed** (Spec 001 §1), and **a session is selected only on a positive sign that it belongs to this run**. Reading too little is visible; reading another run's results is not.

## 2. Conventions

As Spec 001 §2. Also:

| Term | Meaning |
|---|---|
| Session file | A session v1 document, plain JSON or gzip-compressed JSON. The SDK writes `session-<ticks>-<id>[-<tags>].json.gz` (`SessionFileName`). |
| Store | A directory with a `sessions/` subdirectory, as `LocalStorePathResolver` lays it out. The sessions directory is `<store>/sessions`. |
| Name time | The time in a session file's name: the session's `startedAt`, else `endedAt`, else when it was written (`SessionFileName.For`). |
| Start, end | A session's `startedAt`, else its name time; its `endedAt`, else its start. |
| CI mode | `ImportContext.Run` is set. Spec 008 gives a run only in CI; `--local` passes none. |

## 3. API (`Xping.Evidence/Sessions`)

```csharp
public sealed class SessionImporter : IEvidenceImporter
{
    public EvidenceFormat Format => EvidenceFormat.XpingSession;
    public bool CanRead(string path, ReadOnlyMemory<byte> head);                                   // §4.1
    public Task<ImportResult> ImportAsync(string path, ImportContext context, CancellationToken ct); // §4, §5
}

public static class SessionStores
{
    // The sessions directory a command reads when no --results or config `results` is given (§6).
    // explicitStore: the value of XPING_LOCAL_STORE, read by the caller. Never creates anything.
    public static string? Find(string startDirectory, string? explicitStore);

    // Whether a --results directory is a store (§8); returns its sessions directory.
    public static bool TryGetSessionsDirectory(string directory, [NotNullWhen(true)] out string? sessions);
}

public sealed class SessionStoreReader
{
    public SessionStoreReader(SessionImporter importer);
    public Task<StoreSelection> SelectAsync(string sessionsDirectory, ImportContext context, CancellationToken ct); // §7
}

public sealed record StoreSelection(
    IReadOnlyList<TestSession> Sessions,      // stamped, newest first
    IReadOnlyList<string> Files,              // the files they came from, same order
    IReadOnlyList<Diagnostic> Diagnostics);

// XPD034's reasons (§7.1), in the order the message lists them.
public enum SessionSkipReason { NoRunRecorded, AnotherRun, LaterAttempt, AttemptNotRecorded, Superseded }
```

- One session per file (Spec 001 §7). The SDK writes one per test host, so one `dotnet test` over a solution writes several.
- Pure and deterministic, as Spec 020 §3. `context.Clock` is not used: selection compares sessions with each other, never with now.
- Nothing here reads environment variables. The CLI reads `XPING_LOCAL_STORE` (`LocalSessionStore.StoreVariable` in `Xping.Session`, internal here and made public by Spec 061 §3; whichever of this spec and Spec 060 lands first moves it there from `LocalSessionStoreFactory`) and passes it in.
- Wiring the importer into `--results` auto-detection and the reader into the commands' default input is the commands' job (Specs 038–040).

## 4. Reading a file

### 4.1 Recognizing it (`CanRead`)

`true` when the head is a JSON object whose top level has both `schemaVersion` and `sessionId`, matched without case (Spec 001 §2). The head is gzip-inflated first when it starts with the gzip magic bytes (`1f 8b`); a cut-off stream inflates as far as it goes. The scan uses `Utf8JsonReader` with `isFinalBlock: false` and looks only at depth-1 property names. The path and extension are not used. Never throws.

`sessionId` is what tells a session from Stryker's report, which also has a top-level `schemaVersion`. Writers put `schemaVersion`, `producer` and `sessionId` first (Spec 001 §3.1), so both are in the first 4 KiB. A hand-edited file that moves them later is not auto-detected (XPD001 from the command); it can still be read through a store (§7).

### 4.2 Reading it

1. Read the bytes once. Inflate them when they start with the gzip magic.
2. `SessionDocument.Read` (Spec 001 §5): major 1, any minor, unknown properties ignored.
3. Map failures with `ImportDiagnostics.FromException`, as every importer does:
   - corrupt gzip, malformed or truncated JSON, a missing or invalid `schemaVersion` → XPD002, no session;
   - a newer major → XPD003, no session;
   - an empty file → XPD002.
4. Each execution `SessionDocument` skipped (an unknown required enum from a newer minor) → XPD004 (`ImportDiagnostics.Skipped`). The rest is read.

`ImportAsync` does not call `CanRead`: whatever it is given, it reads as a session, and anything that isn't one fails in step 2 or 3. XPD001 comes only from the command's auto-detection, when no importer's `CanRead` accepts a file (as Specs 020, 021).

There is no reader for pilot SDK files (Spec 001 §6). A pilot file has no valid `schemaVersion`, so it is XPD002 like any other invalid file.

## 5. The session

| Property | Value |
|---|---|
| `producer` | The file's, as written (`xping-sdk-dotnet`, or whoever wrote it). Any producer is read. |
| `sessionId` | The file's. It is stored and unique per SDK write, so importing one file twice gives one id. Not derived (§12). |
| `startedAt`, `endedAt`, `state` | The file's. |
| `run`, `environment` | `SessionStamping.Stamp` (Spec 001 §7 as changed by Spec 008 §9): the context's `run` wins field by field, except that the file's `run.runAttempt` is kept when the file has one and its `provider` and `runId` equal the context's (the attempt of this run that ran the tests, §7.1; Spec 008 §9 updated), and Spec 082 §5 admits it: this or a lower attempt only when it names no other commit or repository, never a higher one (XPD084). A file from another run takes the context's run whole, attempt included; the file's `environment` wins whole, because the SDK ran in the job that ran the tests; `--env` sets only the leg and the key, for sessions of the context's job (Spec 024 §7). |
| `executions` | The file's, unchanged. |

**Identity is stored, never rebuilt.** `key`, `keyKind`, `fingerprint`, `caseId`, `caseIdSource`, `indistinct` and the failure `signature` are taken as written (Spec 001 §1). The session is not passed through `TestSessionBuilder` again, so Spec 002 §7's case resolution doesn't run twice (Spec 002 §7: "Sessions read from disk are not resolved again"). In particular:

- **The SDK's case ID is used as is** (Q13). `caseIdSource: producer` is never re-derived from `displayName`. A `displayName` case ID the SDK wrote is used as is too.
- **No fingerprint lookup.** `context.Fingerprints` is ignored. The SDK knows each test's fingerprint and declaring type (Spec 002 §6.3). A .NET test with only a comment marker is keyed by name in SDK sessions (Spec 002 §6.2, Runtime).
- **No signature rebuild.** `context.RepositoryRoot` is not used.

**Diagnostics** besides §4.2: `ImportDiagnostics.TestsWithoutFingerprint` gives one XPD005 for the file (Spec 002 §9). No XPD006: the producer already resolved its cases, and its notes are not in the file.

Sensitive fields (`failure.message`, `failure.stackTrace`, `environment.runner.name`) stay in the in-memory session. Writers whose output leaves the machine drop them (Spec 001 §3.9).

## 6. Finding the store (`SessionStores.Find`)

In this order; the first that applies wins:

1. **`XPING_LOCAL_STORE` set and not blank:** `LocalStorePathResolver.ResolveExplicit` (a relative value is anchored as the SDK anchors it: the root, else the nearest project directory; where `ResolveExplicit` would fall back to the process's working directory, `ResolveForRead` uses `startDirectory`, so the result never depends on where the process started). Its `sessions/` directory, whether it exists or not: a named store that is missing is not replaced by a guess.
2. **The repository's store:** `<root>/.xping/sessions`, where `<root>` is `RepositoryRoot.Find(startDirectory)`, when that directory exists. When the profile fallback (step 3) exists too, the SDK has written to both (it falls back whenever the checkout is read-only at write time): the one whose newest session file has the later name time wins, the repository's on a tie.
3. **The profile fallback** the SDK used when the checkout was read-only or had no root: `LocalStorePathResolver.ProfileFallback(key)`'s `sessions/`, when it exists. `key` is chosen as `Resolve` chooses it: `<root>`, else the nearest directory with a project file (`*.csproj`, `*.fsproj`, `*.vbproj`), else `startDirectory`. Without a root, the CLI finds the SDK's folder only when it runs from the test project's directory; otherwise `XPING_LOCAL_STORE` names it.
4. Otherwise `null`: no store. What a command does without results is its own (Specs 038, 039).

`startDirectory` is the command's target directory: `--directory`, else the working directory. `Find` never creates a directory and never probes for write access, unlike `LocalStorePathResolver.Resolve`, which the SDK calls before writing. A new `LocalStorePathResolver.ResolveForRead(startDirectory, explicitStore)` implements steps 1–3 and shares the fallback key with `Resolve`, so the CLI computes the same hashed folder the SDK wrote to.

**The SDK and the CLI must agree on `<root>`.** Today `RepositoryRoot.Find` takes the nearest directory with `.git`, `*.sln` or `*.slnx`. A solution file below the repository root (`src/Shop.sln`) then makes the SDK write to `src/.xping`, where the CLI, started at the root, never looks. Changed: **the nearest `.git` (directory or file) wins over any solution file.** A `*.sln` or `*.slnx` counts only when no `.git` is found on the whole walk. The nearest `.git` still wins over an enclosing one, so a submodule keeps its own store (`RepositoryRootTests.TheNearestMarkerWinsOverAnEnclosingOne`). The SDK picks this up through `Xping.Session` (Spec 061).

The change also moves the root `SourceLocationLookup` makes `identity.source.file` relative to: under `src/Shop.sln`, `Shop/CartTests.cs` becomes `src/Shop/CartTests.cs`. That is what Spec 001 §3.5 asks for (repo-relative) and what JUnit and TRX imports give (they use the git work tree root). .NET signatures are unaffected: `dotnet` frames carry no paths (Spec 001 §4). A tree inside a larger repository (a home directory tracked by `~/.git`) now resolves to that repository's root, as `git` itself does. Accepted (§15).

## 7. Selecting the current run (`SessionStoreReader.SelectAsync`)

A store keeps up to 50 runs per test assembly for 30 days (`LocalStoreOptions`). Most of them are not the run being checked. Selection walks the session files (`SessionFileName.SearchPattern`; `.tmp` files are a write in progress and never match) newest first by name time, ties by file name ordinal ascending, and reads each with the importer's read (§4.2), **before stamping**: stamping puts the context's run on every session, which would hide where it came from.

For every file read:

- Unreadable (any XPD002 or XPD003 case of §4.2) → one XPD033 warning naming the file and the reason. Not an error: a damaged file in a cache the SDK manages must not block a check. It never starts, joins or breaks a run (§7.2); its name time is ignored.
- A name that matches the pattern but whose time `SessionFileName.TryParseStartedAt` can't read (a hand-copied `session-backup.json.gz`) → XPD033, not opened. The SDK never writes one.
- No executions → skipped silently, as the store's own reads do. It neither starts nor breaks the run.
- XPD004s of a selected session are kept; those of a session not selected are dropped with it.

A sessions directory that doesn't exist (a named store not written yet) gives an empty selection with no diagnostic; the command reports that it has no results. A directory that can't be listed (IO or access error) gives an empty selection and one XPD033 naming the directory.

Selected sessions are then stamped (§5) and get XPD005 per file, in walk order.

### 7.1 CI mode: the run's own sessions

In CI the store should hold only this run's sessions: checkouts are fresh and `.xping/` is ignored by git. A self-hosted runner that keeps its workspace keeps older runs too. So the sign is positive: a session is selected when its own `run` says it is from this run.

A session **matches** when all of these hold:

1. It has a `run`.
2. Its `run.provider` and `run.runId` equal the context's.
3. Its `run.runAttempt` is absent on both sides, or present on both and at most the context's. Present on one side only is no match (reason `attempt not recorded`): it means the SDK's detection and Spec 008's disagree. GitHub's "Re-run failed jobs" re-runs only the failed legs; the legs that passed keep their attempt-1 sessions, and an aggregating job of attempt 2 must still read them.
4. **Newest attempt per project.** Among matching sessions with the same `environment.key`, an execution of an earlier attempt is dropped when a later attempt's session covers the same `(identity.assembly, target)` pair (an absent assembly never matches, as in §7.2); a session left with no executions is dropped. A re-run leg's attempt-1 sessions left in a self-hosted workspace give way to its attempt-2 sessions. A leg that wasn't re-run keeps attempt 1, even when it shares its key with the re-run leg: GitHub matrix legs share one key unless `--env` sets it, since the SDK sees no leg name (Spec 008 §4); a leg running another target or project is not covered, so it is never dropped. Stamping keeps each session's own attempt (§5), so history and XP005 see which attempt ran the tests (Spec 001 §3.6).

Only GitHub has a run attempt (Spec 008 §3.1). On GitLab and Azure DevOps both sides are absent, so a re-run of the same pipeline in an uncleaned self-hosted workspace also matches the earlier attempt's sessions (§15).

**Sessions without a `run`.** In a re-run (the context's attempt above 1) they are dropped before selection (Spec 082 §5.1, `noAttempt`): they can't be placed in an attempt. Otherwise: when at least one session matches, sessions without a `run` are not selected. When none matches but some have no `run`, those are selected by the local rule (§7.2) and one XPD035 warning says so. A containerized test step without the CI variables writes such sessions (Spec 008 §15), as does an SDK that doesn't detect the provider. Reading the latest of them is better than reading nothing; the warning makes the guess visible.

The job is not compared. Sessions of other jobs of the same run are legitimate input: matrix legs that upload their `.xping/` to one `check` or `record` job (Spec 008 §9), or two jobs sharing a self-hosted workspace. Their own `environment` (which wins, §5) keeps each under its job's key, and Spec 023 assembles them per environment. Legs of one GitHub matrix job share a key (no leg name, Spec 008 §4), so a job rule couldn't tell them apart anyway; Spec 023 §5.5 never reads them as one test's retries without proof (target, runner name, time range), and makes the test indistinct otherwise (its Q4 risk).

Every selected session is kept. One job may run tests in several steps, or one project for two targets; duplicates and retries across sessions are Spec 023's.

When any session was not selected, one XPD034 (warning) for the store gives the counts per reason (`no run recorded`, `another run`, `a later attempt`, `attempt not recorded`, `superseded by a newer attempt`; `SessionSkipReason`). It counts whole sessions: run-less sessions dropped in a re-run count as `no run recorded`, and a session that a newer attempt covers only in part is selected with its other executions and not counted. Run-less sessions the local rule leaves out (XPD035's case) are not counted, as locally. A warning, because fresh CI checkouts rarely hold other runs: when it shows, the user should know, above all when nothing was selected (a downloaded `.xping/` from another run, or SDK detection drift). It says that files passed with `--results` are read without selection (only Spec 082 §5's attempt check applies to them). When nothing was selected, the command sees no results, as with an empty store.

### 7.2 Local mode: the latest run

Locally the store holds every run the developer made, on every branch. Q21: only the latest run is current; local sessions are never history. "Run" means one test invocation, which writes one session per test host. The SDK writes no invocation id (§12), so the run is found by time:

1. The **anchor** is the readable session with executions that comes first in the walk (the newest name time). `floor` is its start.
2. A session **joins the run** when its end is at or after `floor − 2 minutes`. Each join sets `floor` to the earlier of `floor` and the joiner's start. This repeats until no more session joins, so the result doesn't depend on reading order: a long project that started before a short, older one and ended after the anchor started still joins.
3. **Files not opened.** A test host session longer than 24 hours is not supported. So a file whose name time is before `floor − 2 minutes − 24 hours` can't join (its end is at most 24 hours after its name time) and is not opened; the walk stops at the first such file, re-checking as `floor` moves.
4. **Newest per project.** Within the run, taken newest start first, an execution whose `(identity.assembly, target)` pair already appears in a newer selected session is dropped; a session left with no executions is dropped. An absent target counts as one more value. An absent assembly is unique to its session: such executions are never dropped for another session's, since nothing says they are the same project. A session dropped this way still moved `floor` in step 2: it was part of the activity.

The 2-minute gap is measured from one session's end to the run's earliest start so far, so long test projects don't break a run, and parallel test hosts overlap. Step 4 is what makes a quick re-run safe: a developer who re-runs one project a minute later chains with the previous run, but only the newer session of that project is read. Projects the re-run didn't cover keep their sessions from moments before. A run on another branch more than 2 minutes before is never read.

No XPD034 in local mode: not reading older runs is the point. Spec 039 §6 compares the ends of the sessions it read with the modification times of the changed files.

`.xping/capture/` is not a store and is never selected this way. Its groups are selected by Spec 080 §6.2, which reuses §7.1's rules on each group's `summary.json` and widens XPD034 and XPD035 to the capture folder; Spec 080 §6.3 decides when a group replaces the store.

## 8. `--results` and stores

- **A file** given in `--results` or matched by a glob (`.xping/sessions/*.json.gz`) is read with the importer, without selection; only Spec 082 §5's attempt check applies. Its errors are errors (XPD002, XPD003; exit 2, Spec 001 §7). That is the way to read sessions §7 doesn't select.
- **A directory** that `SessionStores.TryGetSessionsDirectory` accepts is a store and goes through §7: a directory named `.xping` with a `sessions/` subdirectory, even an empty one, or a directory named `sessions` holding at least one `session-*.json.gz`. `.xping/capture/` is neither. Passing `.xping` reads its `sessions/` through this selection and its `capture/` through Spec 080 §6.2's group selection, both; an empty `sessions/` gives an empty store selection. A directory with other names (`results/` holding `junit.xml` and a `sessions/` folder) is not a store: Spec 023 expands it, and the session files in it are read as files, without selection, so nothing in it is silently skipped.
- **Any other directory** is expanded by Spec 023 like any other result path.
- **No `--results` and no config `results`:** the commands read the store `SessionStores.Find` gives, through §7 (Spec 005 §6.3's default discovery). In CI, this run's capture groups replace both config `results` and the store when there are any (Spec 080 §6.3). JUnit and TRX files are never discovered; they must be named.

The same session read twice (a store and a glob over the same file) has one `sessionId`; Spec 023 keeps it once.

## 9. Shared code

| Where | What |
|---|---|
| `Xping.Session/Diagnostics/RepositoryRoot` | `Find`: the nearest `.git` wins; `*.sln`/`*.slnx` only when no `.git` is found (§6). |
| `Xping.Session/Store/Internals/LocalStorePathResolver` | `ResolveForRead(startDirectory, explicitStore)` (§6, no create, no probe); `ProfileFallback(root)` split out of `Resolve` so both use one key. |
| `Xping.Session/Store/Internals/SessionFileName` | Reused as is: `SearchPattern`, `TryParseStartedAt`. |
| `Xping.Session.csproj` | `InternalsVisibleTo` `Xping.Evidence` and `Xping.Evidence.Tests`: the store layout stays internal (Spec 061 §3); the SDK writes only through `LocalSessionStore`. |
| `Xping.Evidence/ImportDiagnostics` | `StoredSessionUnreadable(path, reason)` and `SessionsDirectoryUnlistable(directory, reason)` (XPD033), `StoredSessionsNotSelected(store, counts)` (XPD034; `counts` per `SessionSkipReason`, a public enum in `Xping.Evidence.Sessions`), `StoredSessionsSelectedByTime(store, count)` (XPD035). |

The existing `ILocalSessionStore` reads (`ReadRecent`, `ReadEach`) are not used: they drop the reason a file was unreadable and read sessions for the old triage windows. Spec 060 deletes them.

## 10. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD002 | existing | error | A session file passed as a file (§8) is corrupt, truncated, empty or has no valid `schemaVersion`. No session. |
| XPD003 | existing | error | A session file passed as a file has a newer major. No session. |
| XPD004 | existing | warning | An execution `SessionDocument` skipped (§4.2). |
| XPD005 | existing | info | Once per imported file: tests keyed by name (§5). |
| **XPD033** | `StoredSessionUnreadable` | warning | A file in a store can't be read (any XPD002 or XPD003 case), a file's name has no readable time, or the sessions directory can't be listed (§7). Names the file or directory and the reason. A file is skipped and the rest of the store is read; a directory that can't be listed gives no sessions, and the message says so. |
| **XPD034** | `StoredSessionsNotSelected` | warning | CI mode, once per store: sessions not from this run, or superseded by a newer attempt, were not read (§7.1). Counts per reason; points to `--results`. |
| **XPD035** | `StoredSessionsSelectedByTime` | warning | CI mode, once per store: no session records this run, so the latest run of sessions without a `run` was read by time (§7.1). Names the count and the likely cause (a test step without the CI variables). |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the sync tests cover them.

## 11. Fixtures (`samples/sessions/`)

| Path | Content |
|---|---|
| `sdk/<case>.input.json` | Hand-written SDK-shaped sessions: a parameterized test with `caseIdSource: producer` whose `displayName` would parse to another case ID; a fingerprinted and an FQN-keyed test; a framework retry; an `indistinct` pair; a CI `run` and `environment`; a local one with neither. Spec 061 §10 replaces them with files the SDK writes (§13); its local file has a host-only `environment` and no `run`. |
| `sdk/<case>.session.json` | The expected stamped session per fixture, under the fixed context of Spec 020 §13. |
| `stores/<case>/files.json` | One store per case: a list of `{ fileName, session }` entries, `session` naming a file in the case folder (a session JSON file, or any other text for an unreadable one). The test gzips each into a temp `sessions/` directory under its `fileName`, so cases stay readable in review. A test checks that each name's time is its session's `startedAt`, else `endedAt`. |
| `stores/<case>/expected.json` | The context (`run`, or `null` for a local run; the environment is always Spec 020 §13's) and the expected selection: `sessions` (`{ id, executions }` in order), `latestEnd` (the latest `endedAt`, else `startedAt`, of the selected sessions), `diagnostics` (`{ code, file }`, `file` being the file name, or `.` for the sessions directory). |
| `invalid/` | Existing; plus `corrupt.json.gz` (bad gzip) and `pilot-v0.json` (a pilot SDK file, no `schemaVersion`). |

Store cases: a solution run of three projects overlapping in time; three projects run one after another with 1-minute gaps; a run, a 10-minute gap, an older run; a re-run of one project 30 s after a full run; two targets of one project in one run; a project with no `assembly`; a newest file with no executions; an unreadable file inside the run; an undated session (named by write time); a long project that started before an older short one and ended after the anchor started; CI: this run, another run, another job of the same run (selected), a re-run where only one leg ran again (attempt 1 of the others kept, attempt 1 of the re-run leg superseded), a later attempt, only sessions without a `run` (XPD035), a mix of matching and run-less sessions, an attempt recorded on one side only; a file name without a time; an empty store. A missing `sessions/` directory, an unlistable one and files too old to open are built by their tests, not fixtures.

Update `samples/README.md`.

## 12. Decisions

| Question | Decision |
|---|---|
| Session id | The file's (§5). It is already a stored, unique id; deriving one would give the same SDK session two ids when two jobs import it. Spec 001 §3.1 updated. |
| Identity | Stored values as written; no case resolution, fingerprint lookup or signature rebuild (§5). Q13: the producer's case ID wins. |
| CI selection | By the session's own `run`: provider, run id and attempt (§7.1); not the job. The breakdown's "tag" is the CI run id: a positive sign every SDK session written in CI carries (Spec 061). |
| Local selection | By time: a chain with a 2-minute gap, newest session per project (§7.2). The breakdown's "time window". No tag: nothing gives the SDK an invocation id. Spec 061 can add one later, as a new optional field; selection would then prefer it. |
| Unreadable store files | XPD033 warning, skipped (§7). An explicit file is still an error (§8). |
| Store root | Nearest `.git` beats a solution file (§6), so the SDK and the CLI agree. |
| Discovery default | Only the store is discovered; result files must be named (§8). |
| `.xping/capture/` | Not a store; Spec 080 §6. |
| New codes | XPD033, XPD034, XPD035 (§10). |
| CI attempts | Same run id, attempt at most the context's, a later attempt supersedes an earlier one only for the same environment key and (assembly, target); the file's attempt is kept for this run (§7.1, §5). |
| Run-less sessions in CI | Read by the local rule only when nothing matches the run, with XPD035 (§7.1). |

## 13. Tests (`Xping.Evidence.Tests/Sessions`, `Xping.Session.Tests`)

**Importer**
- `EverySdkSampleImportsToItsExpectedSession` / `ImportingTheSameSessionFileTwiceGivesTheSameSession`
- `ASessionFileIsRecognizedPlainOrGzipped` / `JUnitTrxAndStrykerAreNotSessions` / `CanReadNeverThrows` (cut-off gzip, binary noise, empty head)
- `TheProducersCaseIdIsUsedAsIs` (the `displayName` would give another)
- `StoredKeysAndSignaturesAreNeverRebuilt` (a key that the builder would build differently stays)
- `TheFingerprintLookupIsNotApplied`
- `TheFilesSessionIdIsKept`
- `TheFilesEnvironmentWinsAndTheContextsRunIsStamped`
- `APilotFileIsXPD002` / `ACorruptGzipIsXPD002` / `ANewerMajorIsXPD003` / `ANewerMinorsUnknownOutcomeIsXPD004`
- `FqnKeyedTestsGiveOneXPD005`

**Store discovery**
- `XpingLocalStoreWins` / `AMissingNamedStoreIsNotReplaced`
- `TheRepositoryStoreIsFound` / `TheProfileFallbackIsFoundWhenTheRepositoryHasNone` / `NoStoreIsNull`
- `FindingAStoreCreatesNothing`
- `AGitRootWinsOverANestedSolution` / `ASolutionCountsOnlyWithoutGit` / `SourceFilesAreRelativeToTheGitRootUnderANestedSolution`
- `WithoutARootTheProfileFallbackIsKeyedByTheProjectDirectory` / the existing `TheNearestMarkerWinsOverAnEnclosingOne`
- `ADirectoryIsAStoreOnlyAsXpingOrSessions` / `AResultsFolderWithASessionsSubfolderIsNotAStore`
- `ARelativeNamedStoreIsAnchoredAtTheStartDirectory` / `TheCaptureDirectoryIsNotAStore`

**Selection** (from `stores/`)
- `EveryStoreCaseSelectsItsExpectedSessions`
- Local: `ASolutionRunIsReadWhole` / `AGapEndsTheRun` / `AReRunReadsOnlyTheNewerSessionOfItsProject` / `TwoTargetsOfOneProjectAreBothRead` / `OlderFilesAreNotOpened` (counts opens)
- Local: `ALongProjectThatOverlapsTheAnchorJoinsWhateverTheReadingOrder` / `FilesTooOldToJoinAreNotOpened`
- CI: `OnlyThisRunsSessionsAreSelected` / `OtherJobsOfTheRunAreSelected` / `LegsThatWerentReRunKeepTheirFirstAttempt` / `AReRunLegsEarlierAttemptIsSuperseded` / `TheFilesAttemptIsKeptWhenStampedOnlyForThisRun` / `AnAttemptOnOneSideOnlyIsNoMatch` / `ALegSharingTheKeyIsNotSupersededUnlessCovered` / `RunlessSessionsAreReadByTimeOnlyWhenNothingMatches` (XPD035) / `AnUnparsableFileNameIsXPD033` / `ASessionWithoutARunIsNotSelectedInCI` / `NotSelectedSessionsGiveOneXPD034`
- `ExecutionsWithoutAnAssemblyAreNeverDeduplicated` / `AnEmptySessionsDirectoryUnderXpingIsAnEmptyStore`
- `TheNewerOfTheRepositoryAndProfileStoresWins`
- `AMissingSessionsDirectoryIsAnEmptySelection` / `AnUnlistableDirectoryIsXPD033`
- `AnUnreadableStoreFileIsXPD033AndTheRestIsRead` / `AnEmptySessionNeitherStartsNorBreaksARun`
- `SelectionReadsTheFilesRunBeforeStamping`

## 14. Code changes

| Where | Change |
|---|---|
| `Xping.Evidence/Sessions` (new) | `SessionImporter` (§3–§5), `SessionStores` (§6, §8), `SessionStoreReader`, `StoreSelection` (§7). |
| `Xping.Evidence/ImportDiagnostics` | XPD033, XPD034, XPD035 wordings. |
| `Xping.Session/Store/LocalSessionStore` | `internal const string StoreVariable = "XPING_LOCAL_STORE"` (public from Spec 061), moved from `Xping.Cli/Services/LocalSessionStoreFactory`, unless Spec 060 phase 2 already moved it (phase 1 here). |
| `Xping.Evidence/EvidenceFormat` | Drop the `TODO(spec 022)` remark: every format but Stryker (Spec 068) has its importer. |
| `Xping.Session/Diagnostics/RepositoryRoot` | §6: `.git` beats a solution file. Also moves `SourceLocationLookup`'s root (§6). |
| `Xping.Session/Store/Internals/LocalStorePathResolver` | `ResolveForRead`, `ProfileFallback` (§9). |
| `Xping.Session/Xping.Session.csproj` | `InternalsVisibleTo` for `Xping.Evidence` and its tests. |
| `Xping.Core/Diagnostics/DiagnosticCodes`, `docs/reference/diagnostics.md` | XPD033, XPD034, XPD035. |
| `samples/sessions/`, `samples/README.md` | §11. |
| `tests/Xping.Evidence.Tests`, `tests/Xping.Session.Tests` | §13. |

No new dependency. No command changes: Specs 038–040 wire the importer and the reader.

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- SDK changes, the public writer API (Spec 061).
- Merging sessions across inputs, duplicates and retries across files (Spec 023).
- `.xping/capture/` groups and choosing between them and the store (Spec 080 §6).
- The "results predate your changes" warning itself (Spec 039).
- Expanding `--results` globs and non-store directories (Spec 023).

## 15. Risks

- **The SDK must write `run` in CI** with the same values Spec 008 reads (`provider`, `runId`, `runAttempt`), and its `environment` (Spec 008 §9). The SDK can't reference `Xping.Providers.Abstractions`; it detects the provider with Spec 024's `EnvironmentCapture.DetectProvider`, which a test keeps in step with the adapters' markers, and a file with no job read in CI takes the context's environment (Spec 024 §7.1). A drift selects nothing, visibly (XPD034 names the reason), never another run. Spec 061's acceptance test compares the SDK's `run` with Spec 008's context on the same environment.
- **The SDK must write `target`** when one project runs for several targets. Without it, §7.2 step 4 reads two targets' sessions as one project re-run and drops the older one. Spec 061 updated.
- **The 2-minute gap is a guess.** Too short splits a sequential solution run with slow builds between projects (only the newest projects are read; the rest look missing). Too long chains a run from another branch. Step 4 limits the harm to projects the latest run didn't cover. Phase 2 measured this repository's solution (13 test projects, xUnit v3 on MTP, `dotnet test Xping.slnx --report-xunit-trx`, TRX start and finish times): run in parallel (the default), every host started within 0.15 s of the first and they overlapped, so no gap; run one at a time (`--max-parallel-test-modules 1`), the gaps between one host's finish and the next one's start were 0.4–0.6 s. `dotnet test` on MTP builds everything before the first host starts, so builds never fall between hosts. VSTest was not measured (no VSTest solution could be restored offline); under VSTest, `dotnet test` on a solution can build a project between two test hosts, so its gaps can include build time. The constant stays 2 minutes: two orders of magnitude above what was measured, and the margin is for VSTest builds and slow machines.
- **A run on another branch inside the gap** is read for projects the latest run didn't cover. Rare; Spec 039's staleness warning covers the common case of stale results.
- **No run attempt on GitLab and Azure DevOps.** A re-run of the same pipeline in a self-hosted workspace that isn't cleaned reads the earlier attempt's sessions too (§7.1). Spec 023 sees the same tests twice in one environment. Hosted runners and the default workspace cleaning avoid it; a provider attempt in the schema (Spec 008 `JobAttempt`) would need a new optional `run` field and is left for later.
- **Run-less sessions read by time in CI** (XPD035) may include an older run left in a self-hosted workspace, as locally. The warning names it.
- **An enclosing repository takes the root** (§6). A project with no `.git` of its own under a repository (a dotfiles repo tracking `~`) uses that repository's store, so unrelated projects there share one store and a local run of one can chain with the other's (§7.2). Accepted: it is what `git` reports, and `XPING_LOCAL_STORE` separates them.
- **Another job's sessions in a shared self-hosted workspace** are read with the current job's (§7.1). Each keeps its own environment key, so nothing mixes; `record` may then write a job's results in two run files. `record` keeps only its own job's environments unless `--fan-in` is set (Spec 040 §7.1), so a sibling with another job name is left out with XPD060; same-name siblings (legs, shards) still pass, which §7.1 there accepts.
- **Self-hosted CI stores can be large.** CI mode reads every session file, since only the content says which run it is. Bounded by the SDK's retention (100 MB). If it costs more than Q24's import budget, the walk can stop at files named before the job started (Spec 008 `JobStartedAt`) in a later change.
- **Results are as trustworthy as the run.** A pull request controls its tests and so its session files, as it controls its JUnit. Nothing here is a security boundary.

## 16. Conflicts found while writing this spec

- **Spec 001 §3.1** says importers derive `sessionId` for JUnit and TRX; it was silent on sessions. The session importer keeps the file's (§12); Spec 001 §3.1 updated.
- **Spec 005 §6.3** says the default discovery is Spec 023's. The store part is this spec's (§8); Spec 005 updated to name both.
- **Spec 039 / Q21** say "the newest session". The SDK writes one session per test host, so the newest session is one project of a solution run. "Latest run" (Q21's words) is read as the newest group of sessions (§7.2); Spec 039 updated. Q21's intent (only the latest run, never history) is unchanged.
- **`RepositoryRoot.Find`** let a nested solution file decide the SDK's store, so the CLI could not find it. Changed (§6).
- **Spec 061** didn't say the SDK writes `run`, `environment` and `target`. Selection and stamping need them (§15); Spec 061 and `followups/sdk-on-xping-session.md` updated.
- **Spec 008 §9** lets the context's `run` win field by field. For session files the file's `runAttempt` is kept (§5), so an attempt-1 leg read by an attempt-2 job stays attempt 1. Spec 008 §9 updated.
- **Spec 008 §15** expects run-less sessions in CI from containerized steps to be stamped and used. §7.1 reads them by time when nothing matches the run (XPD035).
- **Stamping.** Today's `SessionStamping` merges the environment field by field, the context first. This spec relies on Spec 008 §9 (the file's environment wins whole), so it depends on Spec 008 phase 1.

## 17. Implementation phases

Built on `feat/spec-022-sdk-session-input` off `main`, one branch per phase (`phase/spec-022-sdk-session-input/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §13 | Depends on |
|---|---|---|---|---|
| 1. Importer | `1-importer` | §3 (`SessionImporter`), §4, §5, §10 (existing codes); `InternalsVisibleTo`; `sdk/` and `invalid/` fixtures. | Importer | — (Spec 008 phase 1 [stamping, §16]) |
| 2. Store | `2-store` | §6–§9, XPD033, XPD034, XPD035; `RepositoryRoot` change; `ResolveForRead`; `stores/` fixtures. Measures real solution runs for the 2-minute gap (§15). | Store discovery, Selection | 1 |
