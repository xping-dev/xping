---
spec: "011"
status: done
depends_on: ["003", "004", "005", "008"]
---

# Spec 011: Git Change Set

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-011-git-change-set) (pre-spec §5, §9; Q21, Q24, Q27, Q28). This file says exactly what to build.
> Contract: `Xping.Core/Changes` (base selection, the change set, file classification) and `Xping.Core/Git` (one way to run git). The rule-facing shapes stay Spec 004 §7.3 `ChangedFile` and §7.5 `PullRequestText`, and Spec 003 §4 `SourceFilePair`. In-process only: no public schema.

## 1. Summary

`check`, `check --local`, batch mode (Spec 027) and the identity scan (Spec 012) need to know what a change touched and what each touched file said before and after. This spec builds that:

- which commit the change starts from: the base, then the merge base, deepening a shallow clone when needed (§4);
- the list of changed files with their status, from one `git diff` (§5);
- each file's role and language, in Spec 005's role order (§6);
- the text of both versions, only for files a later stage reads (§7);
- the commits in the range, for Spec 004's `PullRequestText` and Spec 050's authorship (§8);
- how Xping runs git: safe arguments, fixed config, no prompts, timeouts (§9).

Rules of thumb: **git is the only source** (no libgit2, no reading `.git` files); **the merge base is the base side of everything** (files, base config, `inputs.base.sha`); **a missing base is an error, never an empty diff**; **only CI fetches**, and only from `origin`.

## 2. Conventions

As Spec 003 §2: paths repo-relative with `/`, as git prints them; ordinal string compare. SHAs are full lowercase hex (40 or 64 characters). "B" is the base commit the inputs name, "M" the merge base (the base side of the diff), "H" the head commit. Sizes are blob sizes in bytes.

## 3. Modes

| Mode | Used by | Head side | Base input | May fetch |
|---|---|---|---|---|
| `Commits` (CI) | `check` | `HEAD` | `--base`, else Spec 008 `DiffBase` | yes |
| `Commits` (batch) | Spec 027 | the given head commit | the given base | no |
| `WorkingTree` | `check --local` | the working tree (index and unstaged changes) on top of `HEAD`, plus untracked test files | `--base`, else `origin/<default>` (Q21) | no |

A CI run that isn't a PR or merge-queue run (a push, a scheduled run) and has neither `--base` nor `FirstParent` (§4.1 rule 0) has no change set: `Resolve` returns `null` and Spec 038 runs without `ChangedFiles` and `TestChanges`. A PR or merge-queue run always needs one: when neither `--base`, rule 2 (§4.2) nor `DiffBase` gives a base (say, Spec 008 couldn't read the event file), that is XPD024, never an empty diff.

## 4. The base

### 4.1 The base input (B)

In this order, first match wins:

0. `ChangeRequest.FirstParent` (`record`'s change stage, Spec 083 §5.2): B is H's first parent, read from `git cat-file commit H`, and M is B: no `merge-base` and no deepening (§4.3), since a depth-1 clone lists H as shallow and a merge base would fail. B missing locally is fetched once as below. H without a parent is XPD024.
1. `--base <ref>`: resolved with `git rev-parse --verify --end-of-options <ref>^{commit}`. When that fails in CI and the value is a full SHA, it is fetched once as below; any other form (`origin/main`, a tag) must resolve locally. Not a commit → XPD024.
2. **The provider's merge commit** (§4.2): B is H's first parent.
3. Spec 008 `DiffBase.Sha`.
4. Spec 008 `DiffBase.Ref` (Azure DevOps): `refs/remotes/origin/<ref>`.
5. `WorkingTree` mode: the target of `refs/remotes/origin/HEAD` (Q21: not the branch's upstream, which hides pushed commits). Missing → XPD024 with the hint `git remote set-head origin --auto` or `--base`.

B from rules 2–4 can be missing from a shallow CI checkout. Then, when fetching is allowed, it is fetched once: a SHA with `git fetch <flags> origin <sha>`, a ref with `git fetch <flags> origin +refs/heads/<ref>:refs/remotes/origin/<ref>`. Every fetch in this spec uses the same flags: `--no-tags --no-recurse-submodules --no-write-fetch-head`, plus `--depth=1` (here) or `--depth=<n>` (§4.3) only when `git rev-parse --is-shallow-repository` says the repo is shallow, so a full clone on a persistent agent never turns shallow. Still missing → XPD024.

### 4.2 The provider's merge commit

GitHub and Azure DevOps PR jobs check out a merge commit the provider made (Spec 008 `CommitSha`), and GitLab merged-results pipelines do the same. Its first parent is the target branch tip it was built on, so `diff(H^1, H)` is exactly what the PR changes. Diffing from `DiffBase` instead can include target-branch commits made after `DiffBase` (GitLab's `CI_MERGE_REQUEST_DIFF_BASE_SHA` on a merged-results pipeline) or miss the moment the merge commit was built.

Rule 2 applies when all hold:

- the run is a PR (`RunEvent.PullRequest`) or a merge train with one PR (`MergeQueue` with `PullRequest` set, GitLab);
- H equals `ProviderContext.CommitSha`;
- H is not `PullRequest.HeadSha` (when it is, the provider checked out the PR head itself, and a head that is a merge of `main` into the branch must not be read as the provider's merge);
- H has exactly two parents, read from the raw commit (`git cat-file commit H`), which lists parents even in a depth-1 clone.

A GitHub `merge_group` batches several PRs, so it never takes rule 2: its diff runs from `merge_group.base_sha` and covers the whole group.

### 4.3 The merge base (M) and deepening

M is `git merge-base B H`. With rule 2, M is B itself once the history is there.

When `git merge-base` finds nothing:

- The repo is not shallow (`git rev-parse --is-shallow-repository`) → the histories share no commit: XPD024.
- Shallow, fetching allowed → deepen and try again: `git fetch <flags> --depth=<n> origin <B> <H>`, with n = 100, then 500, then 2 100, counted from B and H. `--depth`, not `--deepen`: Azure Repos refuses `--deepen` and `--shallow-exclude` ("Server does not support --deepen", Spec 048 §16); `--depth` works on all three providers. After the third round → XPD024 naming B, H and how far it deepened, with the hint to check out with more history (`fetch-depth: 0` on GitHub, `GIT_DEPTH: 0` on GitLab, `fetchDepth: 0` on Azure DevOps). A failed fetch gives XPD024 with git's message and, when it is an authentication error, the hint to keep the checkout's credentials (`persist-credentials: true` on GitHub, `persistCredentials: true` on Azure DevOps).
- Shallow, fetching not allowed (`WorkingTree`, batch) → XPD024 at once.

A round count, not a time limit, bounds the loop, so the same checkout always gives the same answer. Each fetch has its own timeout (§9). Deepening runs before Spec 038 reads the base config (Spec 005 §10), which needs M.

Fetches go to `origin`, the checkout's own remote. AGENTS.md's hard rule allows exactly this (amended in this spec's PR): `origin` is where the CI job cloned from, usually the provider's git host, or the repo's own host when Azure DevOps builds a GitHub repo. On a GitLab fork pipeline `origin` is the fork; `CI_MERGE_REQUEST_DIFF_BASE_SHA` is in the fork's history because the fork branched from it.

### 4.4 HEAD check

In CI, `git rev-parse HEAD` is compared with `ProviderContext.CommitSha` when that is set. A difference gives XPD023 (warning), except when HEAD is `PullRequest.HeadSha`: a workflow that checks out the PR head on purpose (`ref: ${{ github.event.pull_request.head.sha }}`) is common and not worth a warning.

When `CommitSha` is `null` on a PR run (`pull_request_target`, Spec 008) and `PullRequest.HeadSha` is known, HEAD must be the PR head or a commit with the PR head as a parent. Otherwise XPD023: the workflow most likely kept the default checkout of the base branch, and the diff would be empty. HEAD wins for the diff; `CommitSha` is still what `run.commitSha` records (Spec 008 §3.1).

## 5. Listing changes

One command (§9's fixed options come first):

```
git diff --raw -z --no-abbrev --no-ext-diff --no-textconv --no-color --ignore-submodules=all
         --find-renames=50% -l1000 <M> <H> --
```

`WorkingTree` mode drops `<H>` (M against the working tree). The raw output gives, per file, both modes, both blob ids, the status and the path(s).

**No copy detection.** A copied file's source still exists unchanged at head, so giving the copy the source's text as its old side would make Spec 017 report the tests the copy left out as deleted. A copy is `Added`. Spec 003's `copied` status goes (§17).

| Raw entry | Change set |
|---|---|
| `A`, `M`, `D` | `Added`, `Modified`, `Deleted` |
| `R` | `Renamed`, with `OldPath`, at any similarity, `R100` included. |
| `T` (type change) | A symlink side is read as absent: file to symlink is `Deleted`, symlink to file `Added`. |
| `U` (unmerged, `WorkingTree` only) | `Modified`, head read from the working tree (it holds the conflict markers). |
| `M` with the same blob id on both sides (a mode change only) | Dropped: nothing a rule reads changed. |
| A symlink (mode `120000`) as the only side of `A`, `D`, or both sides of `M`, `R`; a gitlink (`160000`) | Dropped. A symlink's blob is its target path, not source. |
| A path `RepoPaths` refuses (Spec 004 §4.2: `\`, an empty or `..` segment), or one that isn't valid UTF-8 | That side is dropped with XPD022, since a finding location can't hold it. A rename with one unusable side keeps the other: a usable old path becomes `Deleted`, a usable new path `Added`, as for a cross-language rename. |

**Renames across languages** (§6.1: `A.cs` → `A.txt`) are split into a `Deleted` and an `Added` file. `SourceFilePair` has one language, and keeping the pair would hide the old file's tests behind an unsupported head side, so renaming a test file to another extension would escape XP003.

**Rename detection limit.** `-l1000` caps git's rename matrix. When git skips detection (its stderr says so, read under `LC_ALL=C`), renamed files come out as a delete and an add, and XPD025 says so. Spec 017 still pairs tests across files by fingerprint and body (Spec 003 §6.1), so findings mostly survive.

**`WorkingTree` extras** (Q21, Spec 039):

- Every tracked change counts: committed since M, staged, unstaged. Q21's "uncommitted changes in test globs" is the part that matters; uncommitted pipeline or production edits come along so an agent sees XP010 and the class-under-test flag before it commits.
- Untracked files: `git ls-files --others --exclude-standard -z`, kept only when their role is `Test` (§6). Gitignored files never count. Other untracked files (scratch files, build output that isn't ignored) are not part of the change. An untracked file is `Added`; it is never paired with a deleted file as a rename. An untracked test at a path the diff lists as deleted (`git rm --cached`) is still on disk: that file becomes `Modified`, head from disk, rather than listed twice. An untracked path that can't be a repo path is skipped without XPD022: its role can't be known, and only tests would count.
- The diff runs with `-c diff.autoRefreshIndex=false`, so it never writes the index (porcelain `git diff` ignores `GIT_OPTIONAL_LOCKS`). A stat-dirty file then comes out as modified; when its decoded text equals the base side's, it is dropped (Spec 039 §5). A file whose head text isn't loaded, for any reason (§7.1 `NotNeeded`, binary, `TooLarge`, `FileCap`), is compared by blob id instead: one `git hash-object --stdin-paths` call gives the id each such disk file would get if added (no `-w`, nothing written). It applies the path's filters as `git add` and `git status` do (`autocrlf`, `eol`, LFS), so the id is the one `Commits` mode would see. Equal to the base blob id → dropped as stat-dirty. Clean filters are the developer's own config, and `WorkingTree` mode runs only on the developer's machine (Q21); external diff and textconv still never run.
- A new-side blob id of all zeros means "differs from the index": the head text is read from disk. So is a new-side id the repo has no blob for (`git cat-file --batch-check`): rename detection against the working tree prints the id it hashed for a disk file, which was never written. A symlink on disk (`lstat`), the file or any folder on its path, is read as absent, so a link to a file outside the repo is never read: a modified file becomes `Deleted`, a renamed one `Deleted` at its old path, an added one is dropped. The `hash-object` call covers every disk head with a base side (`Modified`, `Renamed`), loaded or not, since `SameContent` needs its id too; a path with a line break can't be named on `--stdin-paths`, so its id stays unknown and the file is kept.

**`SourceFilePair.SameContent`**: `true` when both sides exist and their blob ids are equal (an exact rename, `R100`); `false` otherwise. For a head blob id of all zeros (read from disk), the head id is the one `git hash-object` gives as in the `WorkingTree` extras above, whatever text was loaded. XP009 reads it to skip exact renames of snapshot files, whose text isn't loaded (§7.1, Spec 085 §6).

Files are ordered by path (ordinal). Rules don't rely on it (Spec 004 §6.1); the order only makes output stable.

## 6. Classification

### 6.1 Language

By extension, case-insensitive, on the side's own path:

| Language | Extensions |
|---|---|
| `csharp` | `.cs` |
| `java` | `.java` |
| `python` | `.py` |
| `javascript` | `.js`, `.jsx`, `.mjs`, `.cjs` |
| `typescript` | `.ts`, `.tsx`, `.mts`, `.cts` |
| `other` | anything else |

`language` is an open set (Spec 003 §2), so `other` is a valid value. A built-in test is always in an analyzed language (§6.2). A file `analysis.tests` adds in a language no analyzer reads (`java` before Spec 072, or `other`) gets no text and is reported `unsupportedLanguage` (§7.2).

### 6.2 Built-in roles

Matched on the path, case-sensitive unless marked. "Analyzed languages" are the union of the registered analyzers' `IStaticAnalyzer.Languages` (today `csharp`; Specs 072–074 add theirs). A built-in test is never a file in another language, so a Python test file in a repo without the Python analyzer is `Production`, not a `Test` that warns XPD008 on every PR.

**Test** (the file is in an analyzed language, doesn't match the effective `analysis.snapshots` globs, and either rule holds):

- a directory segment (not the file name) that, case-insensitive, is `test`, `tests`, `__tests__`, `spec` or `specs`, or ends with `.test`, `.tests`, `-test`, `-tests`, `_test`, `_tests`; or, case-sensitive, ends with `Test` or `Tests` (`Acme.UnitTests`, `IntegrationTests`, not `Latest`);
- a file name pattern of its language: C# `*Test.cs`, `*Tests.cs`; Java `*Test.java`, `*Tests.java`, `*IT.java`; Python `test_*.py`, `*_test.py`; JavaScript and TypeScript `*.test.<ext>`, `*.spec.<ext>`.

Helpers under a test folder (`tests/Shared/Builders.cs`) are tests: weakening a helper is weakening. A snapshot in a source language (Verify.SourceGenerators' `tests/Snapshots/Foo.verified.cs`) is a snapshot, not a test: the snapshot globs are taken out of the built-in test rule, so XP009 sees it and no analyzer parses generated output as tests. This is the one way config touches the built-in rule; `analysis` is read from base (Spec 005 §10), so a PR can't use it to escape. The tables for Java, Python and JavaScript are provisional; Specs 072–074 own them and update this section.

**Pipeline**: `.github/workflows/*.yml`, `.github/workflows/*.yaml`, `.github/actions/**/action.yml`, `.github/actions/**/action.yaml`; `.gitlab-ci.yml`, `**/*.gitlab-ci.yml`, `.gitlab/**/*.yml`, `.gitlab/**/*.yaml`; `**/azure-pipelines*.yml`, `**/azure-pipelines*.yaml`, `.azure-pipelines/**/*.yml`, `.azure-pipelines/**/*.yaml`, `.azuredevops/**/*.yml`, `.azuredevops/**/*.yaml`.

**TestConfig**: `**/*.runsettings`, `**/*.testsettings`, `**/xunit.runner.json`, `**/testconfig.json`, and the root `.xping.yml` (Spec 086 reports a lowered policy; nested config files are ignored, Spec 005 §3).

**Build**: `**/*.csproj`, `**/*.fsproj`, `**/*.vbproj`, `**/*.props`, `**/*.targets`, `**/*.sln`, `**/*.slnx`, `**/*.slnf`, `**/global.json` (it picks the test runner).

Spec 086 owns XP010's patterns and may widen the pipeline, test-config and build lists; it updates this section when it does. Pipeline files outside these paths (a GitLab custom CI config path, an Azure DevOps YAML file anywhere) are not seen (§16).

### 6.3 Role order

`FileClassifier.Classify(path, options)` gives one role per path, first match wins (Spec 005 §6.5):

1. `Test` by §6.2.
2. `Pipeline`, `TestConfig`, `Build` by §6.2.
3. `Snapshot` by `analysis.snapshots` (or its default).
4. `Test` by `analysis.tests`.
5. `Production` by `analysis.production` when set; otherwise every file left.
6. `Other`: what is left when `analysis.production` is set.

The `analysis` section comes from the **base** side's config (Spec 005 §10): a PR can't reclassify files to escape rules. Spec 038 reads it at M (`ReadFile`, §10) before calling `Load`.

### 6.4 Both sides

A renamed file has a base path too. Each side is classified on its own (§6.3), and the file takes the **stricter** of the two roles, in this ranking: `Test` (built-in) → `Pipeline`, `TestConfig`, `Build` (pipeline before test config before build) → `Test` by `analysis.tests` → `Snapshot` → `Production` → `Other`. Built-in pipeline roles rank above a glob test, as in §6.3: otherwise a workflow renamed into a base `analysis.tests` folder (`.github/workflows/ci.yml` → `tests/ci.yml` with `tests: ["tests/**"]`) would become a `Test` file with no text, and XP010 would never see its steps leave (Spec 086 §4.1). The ranking differs from §6.3's order on purpose: there a snapshot glob must win over a `tests` glob for one path, here a test renamed into a snapshot path (`qa/CartChecks.cs` → `qa/CartChecks.verified.cs` with `tests: ["qa/**"]`) must stay a test. A test file moved to `src/`, or a workflow renamed out of `.github/workflows/`, keeps its stricter role, so XP003 and XP010 still see what left (Spec 005 §10: a test moved anywhere is still a test). Language comes from the head path (base path for a deleted file); §5 already split pairs whose languages differ.

The same classifier serves Spec 012's identity scan over `git ls-files` (tracked and untracked-not-ignored files, Spec 012 §9.2), keeping the files whose role is `Test`.

## 7. Contents

### 7.1 Which files get text

Text is loaded only where a later stage reads it:

| Role | Text | Why |
|---|---|---|
| `Test` in an analyzed language | yes | Analyzers (Specs 012–016). |
| `Test` in another language (added by `analysis.tests`) | no (`NotNeeded`) | No analyzer reads it; analysis reports `unsupportedLanguage` (§7.2). |
| `Production` in an analyzed language | yes | Spec 018's class-under-test flag (Q17) needs the types it declares (Spec 009 §4). That pass parses the file itself; `IStaticAnalyzer` never sees production files (Spec 003 §4). |
| `Pipeline`, `TestConfig`, `Build` | yes | XP010 (Spec 086). |
| `Snapshot` named `*.snap` | yes | XP009 reads Jest and Vitest snapshot entries (Spec 085 §6.1); one file holds many tests. |
| Other `Snapshot`, `Other`, `Production` in another language | no (`NotNeeded`) | XP009 reads only their paths. |

### 7.2 `SourceFilePair.Omitted`

Spec 003 §4's `SourceFilePair` gets two fields: `ContentOmitted? Omitted` (`NotNeeded | Binary | TooLarge | FileCap`) and `OmittedSides? OmittedSides` (`Old | New | Both`). The omitted side's text is `null` whatever the status; `Status` says which sides exist. `NotNeeded` and `FileCap` are always `Both`. `StaticAnalysis.ForOmitted(file)` builds the `notAnalyzed` side(s) with XPD008 for such a pair, and the analyzer sees only the side that has text: `Run` hands it the pair as an added file (old side omitted) or a deleted one at the old path (new side omitted), so it never reads a `null` text as an absent side, then puts the real path, old path and status back. `StaticAnalysis.Run` calls it first; Spec 038 calls it directly for a test with no analyzer. Reasons: `TooLarge` → `tooLarge`, `FileCap` → `fileCap`, `Binary` → `parseError` (a source file with a NUL byte doesn't parse), `NotNeeded` → `unsupportedLanguage` (the only `NotNeeded` file Spec 038 sends is a test in a language no analyzer reads; it sends only `Test` files to analyzers). So every omitted test file side gets XPD008, as Spec 003 §3.1 already says, and nothing new is needed for the file cap (Q24).

### 7.3 Limits

- **Per file:** a blob over 1 MiB is `TooLarge`. The check is per side: `Omitted` holds the reason, and `OmittedSides` (`old | new | both`) says which side it applies to, so a test file padded past 1 MiB still has its base side analyzed. Binary is per side the same way. Sizes come from `git cat-file --batch-check` before anything is read; working-tree files from `stat`.
- **File cap:** at most 500 files with text in analyzed languages, in this order: `Test` files with a base side (modified, renamed, deleted), then added `Test` files, then `Production`, each group by path. Added files can't carry a weakening on their own, so 500 generated new test files can't push a weakened one past the cap. When an added file is half of a move git didn't pair (§5: split renames, XPD025, untracked files), a capped added file has a `notAnalyzed` head side, and Spec 004 §7.1 already stops the matcher from reporting deletions in that language, so a pure move past the cap gives no false XP003. The rest are `FileCap`. A capped test side gets XPD008 (§7.2); capped production files are listed in XPD022, and Spec 018 treats the class-under-test flag as unknown for them. Pipeline, test-config and build files don't count; they are few and the per-file limit bounds them. 500 is provisional: Spec 038's benchmark may change it, and Spec 009 says what one file costs.

### 7.4 Reading and decoding

- Blobs are read in one `git cat-file --batch` process, by blob id from the raw diff (never by path, so a file name can't be read as an option or a revision). `WorkingTree` reads changed files from disk under the repo root.
- Decoding: a UTF-8 BOM, or a UTF-16 LE or BE BOM, picks the encoding and is dropped. Without a BOM, a NUL byte in the first 8 000 bytes (git's rule) makes that side `Binary`. One reason per file: when the sides differ, `Binary` wins over `TooLarge` and `OmittedSides` is `Both`. Otherwise UTF-8, invalid bytes replaced with U+FFFD.
- Line ends: CRLF becomes LF on both sides. Line numbers and columns of every character stay the same, and a checkout with `core.autocrlf` doesn't make every line of a working-tree file differ from its blob. A lone CR is kept.

`ChangedFile.File` holds the text up front (Spec 004 §9). Loading is the git stage's cost; making it lazy stays possible without changing the rule-facing shape.

## 8. Commits

```
git log --first-parent --no-merges -n 250 --reverse -z
        --format=%ae%x00%ce%x00%(trailers:key=Co-authored-by,valueonly,unfold,separator=%x1f)%x00%B
        <M>..<H> --
```

Each commit gives author email, committer email, co-author addresses and message: Spec 050 §3.1 says how they are parsed and why.

- Oldest first, at most the 250 newest commits. Merge commits are left out: their text is generated, and the provider's merge commit isn't the author's.
- First parent only: the walk follows the head's own line and never enters a merge's other parent. A merge of the target branch into the PR branch would otherwise list the target's commits whenever the merge base sits beyond them or the shallow boundary cuts the walk, and Spec 050 reads authorship from these commits, which changes levels. Commits that reached the PR branch through a merge of another branch are missed: their claims (Q28) and authorship signals are lost, which only ever gives the base policy.
- Each message is trimmed at the end and cut to 8 192 UTF-16 code units (never inside a surrogate pair). A commit with an empty message stays in `Commits`; `PullRequestText` leaves empty messages out.
- `WorkingTree`: `M..HEAD`. Uncommitted changes have no message.
- Range: `M..H`, except under rule 2, where it is `H^1..H^2` (the PR's own commits). There, `merge-base H^1 H` succeeds after one round, but the walk down H^2 may not yet reach the fork point, and `git log` would then list target-branch commits as the PR's. So under rule 2, when fetching is allowed, deepening goes on (the same three rounds in total, §4.3) until `git merge-base H^1 H^2` succeeds. If it never does, `Commits` is empty, with a verbose log line. The diff is still right; only the claim evidence (Q28) and the authorship signals (Spec 050) are lost.
- Complete walk: `CommitsComplete` is `true` only when the first parent of the oldest commit on `git rev-list --first-parent <range>` is an ancestor of M (`git merge-base --is-ancestor`); a parent missing at the shallow boundary, or an empty range, is `false`. Spec 050 reads commits only then (Spec 050 §3.1).
- Other rules: the first-parent walk from H stops at commits reachable from M. M need not be on that line (after a merge of the target into the PR branch it is on the merge's other parent), but the line's older commits below the fork point are reachable from M, so only the PR branch's own commits are listed, unless the clone is cut below the fork point while M was found through a merge's other parent: then the walk runs past the fork point into target commits, and `CommitsComplete` is `false`.
- The CLI builds `PullRequestText(Title, Description, CommitMessages)` from Spec 008 and the non-empty messages of this list. Messages are untrusted (Q28): matched and quoted, never interpreted (Spec 004 §7.5).

## 9. Running git

`Xping.Core/Git/GitRunner` is the one place that starts git. `Xping.Cli`'s `GitWorkspace` moves onto it (its `TODO(spec)` goes), and Spec 026 uses it for the history store.

- Run as `git -C <repo root>` with arguments in `ArgumentList`, never a shell. User values that could start with `-` (`--base`) follow `--end-of-options`; paths follow `--`.
- Fixed config on every call: `-c core.quotePath=false -c i18n.logOutputEncoding=UTF-8 -c color.ui=false -c log.showSignature=false`. With `--no-ext-diff --no-textconv` on `diff`, no diff driver, external diff or textconv from user or system config runs.
- Environment: `LC_ALL=C` and `LANGUAGE=C` (stderr can be matched, as `GitWorkspace` does today), `GIT_TERMINAL_PROMPT=0` (a fetch never waits for a password), `GIT_OPTIONAL_LOCKS=0` (reading doesn't take the index lock a developer's editor may hold), and outside CI `Commits` mode `GIT_NO_LAZY_FETCH=1`, so a partial clone never fetches a blob in `--local` or batch mode (git ≥ 2.44 honours it; older git may still fetch). A blob that can't be read gives XPD024; in a partial clone outside CI its hint is `git fetch --refetch --no-filter origin` (Spec 039 §8). In CI a partial clone may fetch blobs lazily from `origin`. Removed, because they override `-C`: `GIT_DIR`, `GIT_WORK_TREE`, `GIT_INDEX_FILE`, `GIT_OBJECT_DIRECTORY`, `GIT_ALTERNATE_OBJECT_DIRECTORIES`, `GIT_NAMESPACE`. Config from the environment (`GIT_CONFIG_COUNT`, `GIT_CONFIG_KEY_*`, `GIT_CONFIG_PARAMETERS`) is kept, because container jobs pass `safe.directory` and auth headers that way; the fixed `-c` keys above still win, since git applies the command line last. A git hook that runs `dotnet test` exports `GIT_DIR`, which would otherwise point `TempGitRepo` at the xping repo itself. Every other variable is inherited, so the runner's credential helper and `safe.directory` settings apply.
- Timeouts: 120 s per fetch, 30 s for any other call. A timeout kills the process and is reported like a failure (XPD024 when it stops base resolution). Cancellation kills the process and propagates.
- Both streams are drained concurrently. Output is bytes; paths are split on NUL and decoded as UTF-8.
- Git ≥ 2.30 is required (`--no-write-fetch-head` is 2.29; Spec 010 records runner versions). There is no version probe: an older git fails with its own message, shown in XPD024.
- The change set's only network is `fetch` from `origin`, only in CI `Commits` mode, only in §4 and §8. Spec 026's history fetch and push go through the same runner to the repository Spec 008 names (Spec 010 §11); that is its own spec's call, also allowed by AGENTS.md. Per-call `GitRunOptions` come with the runner, because `cat-file --batch`, fetch timeouts, `GIT_NO_LAZY_FETCH` and `TempGitRepo` need them: stdin bytes, a timeout, `NoLazyFetch`, extra `-c` entries (after the fixed ones) and extra environment (the variables that override `-C` are still removed). Spec 026 adds what it needs on top: config entries through `GIT_CONFIG_*` so a credential never reaches the command line, and an option to drop inherited environment config for its own temp repo.
- git that can't be started, or a call that times out, throws `GitException`; `GitChangeSource` reports it as XPD024 and `GitWorkspace` as its `WorkspaceException`.

## 10. C# API (`Xping.Core/Changes`)

```csharp
public enum ChangeMode { Commits, WorkingTree }

public sealed record ChangeRequest(
    string RepoRoot,
    ChangeMode Mode,
    string? ExplicitBase,             // --base, or batch mode's base
    string? DiffBaseSha,              // Spec 008 DiffBase
    string? DiffBaseRef,
    string? Head,                     // batch mode's head; null: HEAD
    string? ProviderCommitSha,        // Spec 008 CommitSha (§4.2, §4.4)
    string? PullRequestHeadSha,       // Spec 008 PullRequest.HeadSha (§4.2)
    bool DiffExpected,                // a PR or merge-queue run: no base is XPD024, not null (§3)
    bool ProviderMergeCommitPossible, // §4.2's run kinds; the CLI sets it from RunEvent and PullRequest
    bool AllowFetch,                  // CI only
    bool FirstParent = false);        // §4.1 rule 0 (Spec 083)

public enum BaseSource { FirstParent, Explicit, ProviderMergeCommit, DiffBaseSha, DiffBaseRef, OriginDefault }  // FirstParent: §4.1 rule 0; BaseRef is null and DeepenRounds 0

public sealed record ChangeRange(
    string BaseSha,          // B
    string MergeBaseSha,     // M: the base side of files, config (Spec 005 §10) and inputs.base.sha (Spec 007)
    string HeadSha,          // H; in WorkingTree mode, HEAD under the working tree
    ChangeMode Mode,
    BaseSource Source,
    string? BaseRef,         // origin/main, or DiffBase.Ref: for messages ("base origin/main")
    int DeepenRounds,        // 0–3 (§4.3, §8)
    IReadOnlyList<Diagnostic> Diagnostics); // XPD023 (§4.4)

public sealed record CommitInfo(            // §8; read by Spec 050
    string AuthorEmail,                      // lower-cased; empty when git gives none
    string CommitterEmail,
    IReadOnlyList<string> CoAuthorEmails,    // Spec 050 §3.1
    string Message);                         // trimmed and cut, may be empty

public sealed record ChangeSet(
    ChangeRange Range,
    IReadOnlyList<ChangedFile> Files,        // Spec 004 §7.3, by path
    IReadOnlyList<CommitInfo> Commits,       // §8
    bool CommitsComplete,                    // §8: the walk provably stopped at the fork point
    IReadOnlyList<Diagnostic> Diagnostics,   // Range.Diagnostics, then XPD022, XPD025
    bool HasUncommitted);                    // WorkingTree: an untracked test file in Files, or a Files path `git status` lists as changed (Spec 039 §4.3); Commits: false

public sealed record ClassificationOptions(AnalysisConfig Analysis, IReadOnlySet<string> AnalyzedLanguages);

public static class FileClassifier
{
    public static string LanguageOf(string path);                            // §6.1
    public static FileRole Classify(string path, ClassificationOptions options); // §6.2, §6.3
    public static FileRole Classify(string path, string? oldPath, ClassificationOptions options); // §6.4: the stricter side
    public static FileRole? BuiltInRole(string path);  // §6.2's Pipeline, TestConfig or Build list alone; null otherwise.
                                                       // XP010 checks each side's own path with it (Spec 086 §4.1).
}

// The pure decision of §4.1–§4.2, tested without git.
public static class BaseSelection
{
    // Null: no base input. Resolve then returns null, or throws XPD024 when DiffExpected (§3).
    // FirstParent set: always FirstParent, whatever the run event; a head without parents is XPD024 in Resolve.
    public static BaseSource? Choose(ChangeRequest request, string headSha, IReadOnlyList<string> headParents);
}

public sealed class GitChangeSource
{
    public GitChangeSource(GitRunner git);

    // Null when no diff is expected and there is no base input (§3). Throws ChangeSetException (XPD024) when the base can't be found.
    public ChangeRange? Resolve(ChangeRequest request, CancellationToken cancellationToken);

    // A file's text at a commit; null when the commit has no such file. Throws ChangeSetException when the
    // commit itself is missing (Spec 005 §10: a missing base commit is not a missing file). allowFetch is
    // ChangeRequest.AllowFetch in CI Commits mode: a partial clone may then fetch the blob lazily (§9); otherwise
    // GIT_NO_LAZY_FETCH is set and a blob that can't be read gets §9's refetch hint.
    public string? ReadFile(string repoRoot, string commitSha, string path, bool allowFetch, CancellationToken cancellationToken);

    public ChangeSet Load(ChangeRequest request, ChangeRange range, ClassificationOptions options, CancellationToken cancellationToken);
}

public sealed class ChangeSetException : Exception { public Diagnostic Diagnostic { get; } }
```

- `ChangedFile` and `FileRole` stay in `Xping.Core/Rules/Inputs` (Spec 004 §7.3); `SourceFilePair` and `ContentOmitted` in `Xping.Core/Facts` (§7.2).
- The pure steps `GitChangeSource` runs are public in `Xping.Core/Changes`, so they are tested without git: `RawDiffParser.Parse` (§5's raw output into `RawDiffEntry`s, paths as `RawPath`: text, or null when not UTF-8, plus an escaped form for messages); `ChangePlanner.Plan` (entries into `PlannedFile`s by path, with the unusable paths for XPD022), `ChangePlanner.Complete` (a planned file and its two `LoadedSide`s, plus the `hash-object` id of a working-tree head, into a `ChangedFile`: one omission reason per file, `SameContent`, and `null` for a stat-dirty file), `ChangePlanner.AddUntracked` and `ChangePlanner.WithoutHead` (§5's `WorkingTree` extras) and `ChangePlanner.SkippedDiagnostic` (XPD022); `SourceDecoder.Decode` (§7.4); `CommitLog.Parse` and `CommitLog.CutMessage` (§8, Spec 050 §3.1).
- Two calls, because the base config is read at M after `Resolve` and before `Load` classifies.
- `Xping.Core` can't see `ProviderContext` (module boundaries), so the CLI maps it onto `ChangeRequest`. `DiffExpected` is `Event is PullRequest or MergeQueue`; `ProviderMergeCommitPossible` is `Event == PullRequest || (Event == MergeQueue && PullRequest != null)`.

## 11. Diagnostics

| Code | Name | Severity | When |
|---|---|---|---|
| XPD022 | `ChangedFilesSkipped` | warning | Changed files the change set lists without what a stage needs: paths that can't be a repo path (§5, dropped) and production files past the file cap (§7.3). One per command: count and up to five paths per reason, escaped. |
| XPD023 | `HeadMismatch` | warning | §4.4: `HEAD` isn't the commit the provider says it checked out. Names both. |
| XPD024 | `DiffBaseNotFound` | error | §3, §4: a PR or merge-queue run with no base input, the base isn't a commit, there's no merge base (after deepening, when allowed), no `origin/HEAD` locally, no commit at `HEAD`, not a git repo, or git can't be run or failed. Exit 2 (Spec 038). The message says what was tried and what to do. |
| XPD025 | `RenameDetectionSkipped` | warning | §5: git skipped rename detection; renamed files read as deleted and added. |

Added to `DiagnosticCodes` and `docs/reference/diagnostics.md`; the existing sync test covers them.

## 12. Performance

The git stage target is 3 s (Q24, Spec 038), for a checkout that needs no deepening. Deepening still counts in the `git` stage and in the 30 s (Spec 038 §7.1). A typical CI run is about seven git processes: `rev-parse`, `cat-file commit`, `merge-base`, `diff`, two `cat-file` batches, `log`. A 40-file diff, all text loaded, takes under 1 s on a laptop (§14 benchmark). Over the target prints timings and never fails (Q24).

## 13. Decisions

| Question (breakdown) | Decision |
|---|---|
| libgit2 or git | git CLI (pre-spec §9), through one runner (§9). |
| `git diff --merge-base` | `git merge-base` then `git diff M H`: the same diff, but M's SHA is known (base config, `inputs.base.sha`) and a missing merge base can be told apart and deepened. |
| Deepen strategy and limit | Three rounds: 100, 400, 1 600 commits. Bounded by rounds, not time, so the result is reproducible. Then XPD024 with the checkout hint (§4.3). |
| Provider merge commits | First parent when the checkout is the provider's merge (§4.2). Extends Spec 008's Azure DevOps rule to GitHub and GitLab merged-results pipelines. |
| `--local` changes (Q21) | All tracked changes since M, plus untracked files whose role is `Test` (§5). |
| Built-in test languages | The registered analyzers' languages (§6.2). |
| Role of a moved file | The stricter of its two sides, by an explicit ranking (§6.4). |
| Rename across languages | Split into delete and add (§5). |
| Copies | Not detected; a copy is an add (§5). |
| Which files get text | Tests, production in analyzed languages, pipeline, test config, build (§7.1). |
| Binary, large and capped files | `SourceFilePair.Omitted` and `OmittedSides`, per side; analysis maps them to Spec 003 reasons (§7.2). |
| Encodings and line ends | BOM sniffing, UTF-8 otherwise, CRLF to LF (§7.4). |
| Commits | Up to 250, first parent, no merges, oldest first, `CommitsComplete` for Spec 050, with emails and co-authors for Spec 050; messages 8 192 code units each; the PR's own commits under rule 2 (§8). |
| PR run without a base | XPD024, never an empty diff (§3). |
| Fetching from `origin` | Allowed in CI; AGENTS.md's hard rule amended to say so (§4.3). |
| Fetch in `--local` and batch mode | Never (Q21; Spec 027 has no network). |

## 14. Tests (`Xping.Core.Tests/Changes`)

Pure:

- `FileClassifier`: `EachLanguageComesFromItsExtension` / `ABuiltInTestNeedsAnAnalyzedLanguage` (a Python test file is `Production` without the Python analyzer) / `TestFoldersMatchBySegment` (`tests/`, `Acme.UnitTests/`, `__tests__/`; not `Latest/`, not a file named `tests.cs` outside a test folder) / `TestFileNamesMatchPerLanguage` / `PipelineTestConfigAndBuildFilesAreBuiltIn` / `TheRootXpingFileIsTestConfig` / `BuiltInRoleIgnoresGlobs` (`BuiltInRole` gives the §6.2 pipeline role whatever `analysis` says, and null for tests and other files) / `AWorkflowRenamedIntoAGlobTestFolderStaysPipeline`
- Role order (moved here from Spec 005 §14): `TestGlobsAddToTheBuiltInClassification` / `ProductionGlobsNeverReclassifyATest` / `SnapshotsWinOverTestGlobs` / `GlobsNeverTakePipelineTestConfigOrBuildFiles` (including a `snapshots` glob over `tests/**`) / `ABuiltInTestIsNeverASnapshotFile` / `WithoutProductionGlobsEveryFileLeftIsProduction` / `WithProductionGlobsTheRestIsOther`
- `BaseSelection`: `NoBaseInputIsNull` / `AnExplicitBaseWins` / `AProviderMergeCommitUsesItsFirstParent` / `APrHeadThatIsAMergeIsNotTheProviderMerge` / `AMergeGroupNeverUsesTheFirstParent` / `AGitLabMergeTrainUsesTheFirstParent` / `AHeadThatIsNotTheProviderCommitUsesTheDiffBase` / `ARefOnlyDiffBaseUsesTheRemoteBranch` / `LocalModeUsesOriginHead`
- Raw diff parsing: `EveryRawStatusMaps` / `AModeOnlyChangeIsDropped` / `AnExactRenameIsKept` (`R100`, same blob ids, `SameContent` true) / `ARenameWithChangesIsNotSameContent` / `AStatDirtySnapshotIsDropped` / `AnExactRenameInTheWorkingTreeIsSameContent` / `ABinaryStatDirtyFileIsDroppedByBlobId` / `ACrlfCheckoutOfAnUnloadedFileIsNotAChange` (also for an exact rename) / `AStatDirtyTooLargeFileIsDropped` / `SymlinksAndGitlinksAreDropped` / `ARenameAcrossLanguagesIsSplit` / `AnUnusablePathIsXPD022` / `ARenameToAnUnusablePathKeepsTheDeletion` / `ASymlinkAddOrDeleteIsDropped` / `TheRoleOfAMovedFileIsTheStricterSide` / `ATestGlobFileRenamedIntoASnapshotPathStaysATest` / `AVerifiedCsFileIsASnapshot`
- Decoding: `BomsPickTheEncoding` / `ANulByteIsBinary` / `AUtf16FileIsNotBinary` / `CrlfBecomesLfAndKeepsLines` / `InvalidUtf8IsReplaced`
- `StaticAnalysis`: `AnOmittedPairIsNotAnalyzedWithItsReason` (Spec 003's tests extended)
- Commits: `MessagesAreCutAtACodePointBoundary` / `AnEmptyMessageKeepsItsCommit` (Spec 050 §9 adds the email and trailer cases)

Against throwaway repos made in the test with `git init` in a temp folder (helper `tests/Shared/Git/TempGitRepo`; no network: remotes are `file://` paths with `uploadpack.allowReachableSHA1InWant` set):

- `RenamesAndDeletesAreListed` / `ABinaryFileHasNoText` / `ALargeFileIsTooLargeOnItsSideOnly` / `TheFileCapKeepsChangedTestsFirst` (500 added test files don't push out a modified one) / `ACrlfCheckoutMatchesItsLfBlob` / `ProductionInOtherLanguagesHasNoText` / `GlobTestsInOtherLanguagesHaveNoText`
- `AShallowCloneIsDeepenedUntilTheMergeBase` / `DeepeningStopsAfterThreeRounds` (XPD024) / `AMissingBaseIsFetchedOnce` / `UnrelatedHistoriesAreXPD024WithoutFetching` / `LocalModeNeverFetches` / `ADepthOneMergeCheckoutUsesItsFirstParent` (a `refs/pull/1/merge`-shaped commit cloned at depth 1)
- `AHeadMismatchIsXPD023AndHeadWins` / `ABadBaseIsXPD024` / `ABaseStartingWithADashIsNotAnOption` / `AnExplicitShaBaseIsFetchedInCi` / `AnExplicitRefBaseIsNeverFetched` / `APrHeadCheckoutGivesNoXPD023` / `APullRequestTargetBaseCheckoutIsXPD023` / `AFullCloneNeverTurnsShallow` / `FetchesNeverRecurseIntoSubmodules` / `EnvironmentConfigIsKept` (`safe.directory` through `GIT_CONFIG_COUNT`) / `LocalModeNeverFetchesBlobsLazily` / `AnAuthFailureHintsAtCredentials` / `APrRunWithoutABaseIsXPD024` / `APushRunWithoutABaseHasNoChangeSet` / `ACopyIsAnAdd`
- `LocalModeSeesStagedUnstagedAndCommittedChanges` / `UntrackedTestFilesCountAndOthersDont` / `IgnoredFilesNeverCount` / `NoOriginHeadIsXPD024WithAHint` / `ASymlinkInTheWorkingTreeIsNotRead` / `AnUntrackedTestIsNeverARename` / `AnUntrackedTestAtAnUnstagedPathIsModified` / `AStatDirtyFileIsDroppedAndTheIndexIsNotWritten` / `AConflictIsModifiedWithItsMarkers` / `OnlyCommittedChangesAreNotUncommitted` (`HasUncommitted`, Spec 039 §4.3)
- `CommitMessagesComeOldestFirstWithoutMerges` / `LocalModeHasOnlyCommittedMessages` / `ADepthOneMergeCheckoutListsOnlyThePrCommits` (target moved 300 commits since the fork) / `SignaturesNeverEnterMessages` (`log.showSignature=true` in repo config)
- `GitDirInTheEnvironmentIsIgnored` (`GIT_DIR` set to another repo)
- `ReadFileTellsAMissingFileFromAMissingCommit`
- `ExternalDiffAndTextconvNeverRun` (repo config sets both to a script that writes a marker file; the marker never appears)
- `AFortyFileDiffLoadsWithinASecond`: `[Fact(Explicit = true)]`, a benchmark run by hand; Spec 038's CI benchmark guards the stage.

`Xping.Cli.Tests`: `GitWorkspace` tests keep passing on `GitRunner`.

## 15. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Git` | New: `GitRunner`, `GitResult`, `GitRunOptions`, `GitException` (§9). |
| `Xping.Core/Changes` | New: everything in §10 except the types below. |
| `Xping.Core/Facts` | `SourceFilePair.Omitted`, `OmittedSides`, `ContentOmitted`, `SameContent` (§5); `StaticAnalysis.ForOmitted`, called by `Run` (§7.2). `FileChangeStatus.Copied` removed, with its `FactsJson` value and the catalog fixture's copied file (§5). |
| `samples/facts/catalog`, `samples/README.md` | The copied file goes, and its `fileCap` sides move to a modified catalog file, so every `notAnalyzedReason` still has a fixture. The `go` file becomes `language: other`, a value Spec 011 can produce (§6.1). |
| `Xping.Core/Diagnostics/DiagnosticCodes.cs`, `docs/reference/diagnostics.md` | XPD022–XPD025. |
| `Xping.Cli/Hosting/Workspace.cs` | `GitWorkspace` runs git through `GitRunner`; the `TODO(spec)` goes. |
| `tests/Shared/Git/TempGitRepo.cs` | New helper. |

No new package, no new exit code. `check` stays `NotImplemented`: Spec 038 wires the change set into it.

## 16. Risks

- **Fetching by SHA.** Fetching B and deepening name commits by SHA, rule 2 included (it fetches H^1 and deepens from H by SHA). GitHub, GitLab and Azure Repos allow it. Azure Repos was checked by Spec 048 §16 on 2026-12-18: a `fetchDepth: 1` PR build deepened to the merge base by SHA and found the merge commit's first parent, once §4.3 used `--depth` (it refuses `--deepen`). GitLab was checked by Spec 049 §16 on 2026-12-28 and 2026-12-29: `GIT_DEPTH` 1 and 20 MR pipelines (merged results, detached, merge train), with `FF_GIT_URLS_WITHOUT_TOKENS` off and on, deepened from `origin` by SHA and found the merge base.
- **Checkouts without credentials.** Azure Pipelines drops the token after checkout unless `persistCredentials: true`; hardened GitHub workflows set `persist-credentials: false`. On a private repo every fetch then fails, and a shallow checkout gives XPD024 with the credentials hint (§4.3). `init` (Spec 043) writes checkouts that keep credentials, or deep enough ones.
- **Deepening downloads full commits** (trees and blobs) on a non-partial clone. A repo with large binaries in history pays for it once per job. `init` (Spec 043) can set a checkout depth that covers most PRs.
- **Pipeline files outside the built-in paths** (GitLab custom CI config path, Azure DevOps YAML elsewhere) are `Production` or `Other`, so XP010 misses them. Spec 086 may add a config key if teams ask; config v1 has none (Spec 005 §6.7).
- **The test-folder rule guesses.** A production folder named `Test` (`src/Acme.Test/` holding test utilities shipped as a package) is classified as tests: analysis finds no tests or reports its tests, no false finding from the role alone. A test project outside every pattern needs `analysis.tests`. The case-sensitive `…Test` suffix also matches names that only end in it: Spec 009 (§11.1, §11.6) found testfx's product folder `src/MSTest/` (731 files) read as tests. Those files are parsed by Spec 012's identity scan and their changes count as test changes; analysis finds no tests in them, so there is still no false finding. Narrowing the rule (a `.Test`/`.Tests` or `Tests` suffix only) is open.
- **The file cap is provisional** (500). A huge refactor over the cap loses findings on the files past it, with XPD008 for each.
- **A test file made unanalyzable on head** (padded past 1 MiB, a NUL byte added) hides its weakenings: Spec 004 §7.1 drops deletions next to a `notAnalyzed` side, and the only signal is XPD008, a warning. Per-side omission (§7.3) keeps the base side, but nothing blocks. Whether this should be a finding is open (PR open points).
- **GitLab fast-forward merge trains** may build single-parent commits, so rule 2 doesn't apply and the base falls back to `CI_MERGE_REQUEST_DIFF_BASE_SHA`, which can include earlier train cars. `CI_MERGE_REQUEST_PIPELINE_BASE_SHA` (19.7+, an experiment behind a flag gitlab.com customers can't turn on) might name a better base, but checking it needs a self-managed EE instance, which Spec 049 doesn't set up (its §10 item 6 was dropped). The risk stands.
- **Git versions on self-hosted runners** may be older than 2.30. The error names git's own message; the docs state the minimum.

## 17. Conflicts found while writing this spec

- **Spec 004 §9 said all file text is loaded up front.** Snapshot, other and non-analyzed production files now carry `Omitted = NotNeeded` (§7.1). Spec 004 §7.3 updated.
- **`SourceFilePair` couldn't say "text not loaded"**: `null` meant "side absent". `Omitted` added (§7.2); Spec 003 §4 updated.
- **Spec 003 §4 had the analysis caller apply the file cap.** The change set applies it, since it decides what to read; `StaticAnalysis.Run` maps it to `fileCap`. Spec 003 §4 updated.
- **Q21 vs Spec 039 wording.** Q21 says "uncommitted changes in test globs"; Spec 039 lists "staged, unstaged and untracked files matching the test globs". Read as: the test-glob limit applies to untracked files; tracked changes all count (§5). Spec 039 updated.
- **Spec 008 §4's GitHub note** said the diff uses `--merge-base` only. With §4.2 a GitHub PR merge checkout uses the first parent. Spec 008 §4 updated.
- **Spec 003 has a `copied` status.** A copy can't carry its source as its old side (§5), so the status goes; Spec 003 §3.1 updated.
- **AGENTS.md allowed only the CI provider's API.** Deepening fetches from `origin`, which is not always the provider (Azure DevOps building a GitHub repo), and Spec 026 fetches and pushes the history branch. The hard rule now names git traffic with the repository the job runs for.
- **Spec 003's catalog has a `go` file**, a language value Spec 011 never produces. It becomes `other`; Spec 003 §9 updated.
- **Spec 009 §4's test-path stand-in** ("a segment containing `test`") matches `Latest/`. It now uses §6.2's folder rule, so the spike measures what ships.

## 18. Implementation phases

Built on `feat/spec-011-git-change-set` off `main`, one branch per phase (`phase/spec-011-git-change-set/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow). Specs 003, 004 and 005 are in `main`; Spec 008's `ProviderContext` is only read by the CLI mapping, which Spec 038 writes.

| Phase | Branch suffix | Covers | Tests from §14 | Depends on |
|---|---|---|---|---|
| 1. Classification | `1-classify` | §6, §7.2 (`Omitted`, `StaticAnalysis`), §7.4 decoding, `BaseSelection`, the raw-diff parser, the commit-log parser, the §10 types, the §11 codes. Pure. | All pure tests. | — |
| 2. Git | `2-git` | §4, §5 (`Commits`), §7, §8, §9, §11's messages; `GitRunner`, `GitChangeSource`, `GitWorkspace` moved; `TempGitRepo`; §15's `FileChangeStatus.Copied` removal and catalog fixture. | Repo tests except local mode; `GitWorkspace` tests. | 1 |
| 3. Local mode | `3-local` | §5 `WorkingTree` extras, §4.1 rule 5. | Local-mode repo tests. | 2 |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.
