---
spec: "050"
status: ready
depends_on: ["008", "011", "019", "027", "038", "039", "047"]
---

# Spec 050: PR Authorship Detection

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-050-pr-authorship-detection) (pre-spec §11.3, Q18). This file says exactly what to build.
> Contract: `AuthorshipDetector` and its agent catalog in `Xping.Core/Authorship`; `AuthorshipVerdict` stays in `Xping.Core/Policy` (Spec 019 §3). Inputs from Spec 011's change set (commits, changed here) and Spec 008's context (PR author, added here). Recorded fixtures in `samples/authorship/`. Projects: `Xping.Core`, `Xping.Providers.GitHub`, `Xping.Cli` and their tests.
> No new diagnostic, exit code, option, config key or package. No provider API call. No public schema change: the signal `kind`s are an open set Spec 007 §5 already leaves to this spec.

## 1. Summary

Spec 019 applies the `policy.agents` overlay only when the run is an agent run, and until now every CI run was `unknown`. This spec decides, deterministically and from data `check` already has, whether a PR came from a coding agent:

- reads, with the one `git log` call Spec 011 already makes, each commit's author and committer email and its `Co-authored-by` trailers (§3.1);
- reads, on GitHub, the PR author from the event file (§3.2);
- matches them, the head branch name and the PR description against a fixed catalog of known agents (§4);
- returns `agent` when anything matched, `human` when commits were read and nothing matched, `unknown` when there was nothing to read, with one signal per agent and kind (§5).

Rules of thumb: **any signal makes it `agent`** (Q18: the overlay only raises levels, so a forged signal only makes a PR stricter and a stripped one gives the trusted base policy); **match identities, never names** (a person may be called Devin or Claude); **output names only catalog values** (never a person's name, email, login or a branch name).

## 2. Conventions

As Spec 004 §2. "Email" is the address only, trimmed and lower-cased with `ToLowerInvariant`. "A GitHub noreply address" is `<id>+<login>@users.noreply.github.com` or `<login>@users.noreply.github.com`; its login is the part between the optional `<digits>+` and `@`. Logins compare ordinal ignoring case, as GitHub's do. "A bot login" ends in `[bot]`: only GitHub Apps have one, so a person can't take it.

## 3. Inputs

### 3.1 Commits (Spec 011, changed)

Spec 011 §8 reads commit messages for Spec 004's `PullRequestText`. The same call now reads what this spec needs, so there is no second walk of the range:

```
git log --first-parent --no-merges -n 250 --reverse -z
        --format=%ae%x00%ce%x00%(trailers:key=Co-authored-by,valueonly,unfold,separator=%x1f)%x00%B
        <range> --
```

- Range, order, cap, merge exclusion and the rule-2 deepening are Spec 011 §8's. `--first-parent` is new there, for this spec: without it, a merge of the target branch into the PR branch can list the target's commits (an earlier agent PR, say) when the shallow boundary cuts the merge's other parent, and a human PR would read as `agent`. With it, only the head's own line is walked. Commits brought in by merging another branch into the PR branch are missed, which gives the base policy.
- Output is split on NUL, one trailing empty token dropped, and read in groups of four: author email, committer email, co-authors, message. Any other token count (not expected: git rejects NUL in these fields) gives no commits and a verbose log line, as Spec 011 §8 does when the merge base is never found.
- `%ae` and `%ce`, not `%aE`/`%cE`: the repository's `.mailmap` is PR-controlled and doesn't rewrite what is matched.
- Co-authors are git's own trailer parse (`key=` matches `Co-authored-by` in any case; git takes the last paragraph as trailers only when it is all trailers, or at least 25% trailers with one git knows, so a co-author line mixed with plain lines in one paragraph is missed; phase 1 compares this with GitHub's reading on the recorded PRs and pins it in `ACoAuthorInAMixedParagraphIsMissed`), split on U+001F. Each value keeps only the address inside its last `<…>`; a value without one is dropped. At most 20 per commit, each address at most 320 code units (longer ones dropped). Git parses the whole message, so Spec 011's 8 192-unit message cut never drops a trailer.
- **Only a complete walk counts.** In a shallow clone, the first-parent walk from H can run past the PR's fork point into older target commits when M was found through a merge's other parent and the clone is cut below the fork point. Spec 011 §8 sets `ChangeSet.CommitsComplete` only when the first parent of the oldest commit on the walk is an ancestor of M (`git rev-list --first-parent <range>`, the same range as the `git log`, so `H^1..H^2` under rule 2; then `git merge-base --is-ancestor <oldest>^ M`; a missing parent at the shallow boundary is incomplete). The CLI passes the commits to the detector only when it is set; otherwise an empty list, so commits give no signal and no `human` (§5.1). In a shallow clone the check is strong but not a proof: if the walk passes the fork point and stops at an older commit that M reaches by another path (a side branch forked below the fork point and merged recently), it passes (§12). A full clone makes it exact. Messages still feed `PullRequestText`, as before: they are evidence only.
- Messages are trimmed and cut as Spec 011 §8 says. A commit with an empty message stays in `Commits` (it still has an author); only `PullRequestText` leaves empty messages out.

`ChangeSet.CommitMessages` becomes `ChangeSet.Commits` (§8). The CLI builds `PullRequestText.CommitMessages` from the non-empty messages, in order. Spec 011 §8 and §10 updated.

Git ≥ 2.30 (Spec 011 §9) has every `%(trailers)` option used here.

### 3.2 The PR (Spec 008, changed)

| Fact | GitHub Actions | GitLab CI | Azure Pipelines |
|---|---|---|---|
| Head branch | `PullRequest.HeadBranch` (Spec 008) | the same | the same |
| Description | `PullRequest.Description` (Spec 008) | the same | the same, filled by Spec 048's PR text lookup when a token is configured |
| Author | `PullRequest.Author`, new: `pull_request.user.login` and `.type == "Bot"` from the event file, on `pull_request` and `pull_request_target`; `null` on `workflow_run` (its `pull_requests[]` has no user) | — | — |

`PullRequest.Author` (`PullRequestAuthor?`: `Login`, `IsBot`): a login must match `^[A-Za-z0-9_-]{1,100}(?:\[bot\])?$` (Enterprise Managed Users have `_`); anything else, or a missing `user`, reads as `null` **without** XPD020: only catalog logins matter here, and nothing else needs the field. It is never stamped into the session (Spec 001: no author), never logged, and reaches output only as a catalog login (§5.3). Spec 008 §3, §4 and §13 updated.

No other provider data is read. GitLab has no MR author variable (`GITLAB_USER_LOGIN` is whoever started the pipeline), and Azure DevOps' PR response (`createdBy`) names no known agent account; neither is worth a call or a field until one does (§12). `GITHUB_ACTOR` is the last pusher, which the commits already cover.

### 3.3 Per command

| Command | Commits | PR facts |
|---|---|---|
| `check` in CI (Spec 038) on a PR | the change set's | `ProviderContext.PullRequest` |
| `check` in CI on a push, schedule or other run without `PullRequest` | — | detection doesn't run: `AuthorshipVerdict.Unknown`. A push is no PR (as Spec 083 §5.2), and a squash-merged agent PR must not raise levels on the default branch. |
| `check` without a provider context (unsupported CI, `--base`, Spec 038) | the change set's | none |
| `check --local` (Spec 039) | `M..HEAD`'s | none; `--agent` skips detection |
| `analyze` (Spec 027) | the tuple's | none; `--agent` / `agent: true` skips detection |
| no change set (Spec 038's run without a diff) | — | detection doesn't run: `AuthorshipVerdict.Unknown` |
| a merge queue (`RunEvent.MergeQueue`: GitHub `merge_group`, GitLab merge train) | — | detection doesn't run: `AuthorshipVerdict.Unknown`. The range may hold other PRs' commits (a group, or earlier cars of a fast-forward train, Spec 011 §16), and one agent PR would make every later one `agent`. The PR's own pipeline already ran with its verdict. |

The local branch name isn't read: a developer names branches freely, and the skill passes `--agent` anyway (Spec 044).

## 4. The agent catalog

### 4.1 Rows

`AgentCatalog` is a data table in code, one row per agent. Every cell is checked by phase 1 against a recorded PR (§7) or the vendor's documentation, and a cell without a source is left out; the values below are the starting list to verify, not settled facts.

| Agent (display name) | Emails | Bot logins | Other GitHub logins (PR author, `type: Bot`) | Branch prefix | Marker line (shown as) |
|---|---|---|---|---|---|
| Claude | `noreply@anthropic.com` | `claude[bot]` | — | `claude/` | `Generated with [Claude Code](` (`Generated with Claude Code`) |
| Copilot | `198982749+copilot@users.noreply.github.com` | `copilot-swe-agent[bot]` | `Copilot` | `copilot/` | — |
| Cursor | `cursoragent@cursor.com` | — | — | `cursor/` | — |
| Devin | — | `devin-ai-integration[bot]` | — | `devin/` | — |
| Codex | — | `chatgpt-codex-connector[bot]` | — | `codex/` | — |
| Jules | — | `google-labs-jules[bot]` | — | — | — |
| Aider | `noreply@aider.chat` | — | — | — | — |

Not agents, and not in the catalog: dependency and automation bots (`dependabot[bot]`, `renovate[bot]`, `github-actions[bot]`), review bots, and any `[bot]` login not listed. Their PRs are `human` (§5.1): they run a fixed program, not a model, and Q18's overlay is for model-written changes. Open point (§12).

Adding or fixing a row is a data edit with a fixture (§7) and a release; config can't add rows in v1 (Spec 005 §6.7).

### 4.2 Matching

Per commit, an identity is the author email, the committer email and each co-author address. An identity matches a row when:

1. it equals one of the row's emails; or
2. it is a GitHub noreply address whose login equals one of the row's bot logins.

A non-bot login (`Copilot`) is matched in an email only through the row's exact address, which carries the account id: a person's account could have that login on another host or before GitHub reserved it, and the id can't be reused. Names (`%an`, the trailer's name part) are never read. GitHub Enterprise Server noreply addresses (`users.noreply.<host>`) aren't matched: app ids and logins differ per instance. For the same reason `pullRequestAuthor` is matched only when `ServerUrl` is `https://github.com`.

| Signal kind | Matches when |
|---|---|
| `commitAuthor` | a commit's author or committer email matches the row (one count per commit) |
| `coAuthoredBy` | one of a commit's co-author addresses matches the row (one count per commit) |
| `generatedMarker` | a line of a commit message or of the PR description, trimmed, with one leading `🤖` and whitespace after it removed, starts with the row's marker (ordinal). Counted per commit, plus once for the description |
| `branchPrefix` | the head branch starts with the row's prefix (ordinal ignoring case) |
| `pullRequestAuthor` | the PR author's login equals one of the row's bot logins, or one of its other logins with `IsBot` |

Branch names and descriptions are untrusted (Spec 008 §4.4): only compared, never quoted (§5.3).

## 5. The verdict

### 5.1 Authorship

```
agent    if any signal matched (§4.2)
human    else, if at least one commit was read
unknown  else
```

A human finishing an agent's branch is `agent` (Q18): one agent commit on the walk is enough. The walk is first parent only (§3.1): when a human's `git pull` merges the agent's commits in as a merge's second parent, they aren't seen, and only PR facts (branch, author, description) can still say `agent`. A PR with more than 250 commits is judged on its newest 250 (Spec 011 §8); an agent seen only in older ones is missed, which gives the base policy, the trusted minimum. A PR whose commits couldn't be listed (Spec 011 §8's rule-2 case) is `unknown` unless a PR fact matched.

### 5.2 Signals

One `PolicySignal` per (kind, agent) that matched. Order: kind in this order: `pullRequestAuthor`, `commitAuthor`, `coAuthoredBy`, `generatedMarker`, `branchPrefix`; then catalog row order. `agentFlag` (Specs 039, 027) is the only other kind; this spec never makes it. `human` and `unknown` carry no signals.

Which agents matched is in the signal texts; `AuthorshipVerdict` gets no agent list (§11).

### 5.3 Text

Built with `FindingText` (Spec 007 §5). Every quoted value is a catalog value (a marker in its "shown as" form, §4.1); `<n> commits` is `1 commit` for one.

| Kind | Text |
|---|---|
| `pullRequestAuthor` | ``PR opened by `Copilot`.`` (the catalog login that matched) |
| `commitAuthor` | ``Authored or committed by `Devin` in 2 commits.`` |
| `coAuthoredBy` | ``` `Co-authored-by: Claude` in 3 commits.``` (Spec 007 §5's example) |
| `generatedMarker` | ``` `Generated with Claude Code` in the PR description and 2 commits.``` (either part alone when the other is zero) |
| `branchPrefix` | ``Branch name starts with `copilot/`.`` |

Reporters render them as Spec 034 §6.1 says.

## 6. Trust

- **Spoofing.** Anyone can write a trailer, an email or a branch name. Forging one makes the PR stricter; stripping one (rebasing away trailers, renaming the branch, a human opening the agent's PR) gives the base policy. Both are Q18's design. A team that wants every PR at the agent level sets the base policy there.
- **Privacy.** Emails and logins are compared in memory and never written: not in the result, the session, history or the verbose log. Output names only catalog values. Fixtures are scrubbed (§7.2).
- **No outbound calls, no models.** Every input comes from git or the provider context Spec 008 already read (AGENTS.md hard rules).

## 7. Fixtures

### 7.1 Cases

`samples/authorship/<case>/`: `commits.json` (an array of `{ authorEmail, committerEmail, coAuthors[], message }`, as §3.1's parse gives them), `pull-request.json` (`{ headBranch?, author?: { login, isBot }, description? }`, absent for git-only cases) and `expected.json` (`{ authorship, signals[] { kind, text } }`).

| Case | Source | Expected |
|---|---|---|
| `claude-code` | a public PR made with Claude Code (trailer and marker) | `agent`, `coAuthoredBy` and `generatedMarker` |
| `claude-action` | a public PR from the Claude GitHub Action | `agent`, `commitAuthor` and `branchPrefix` |
| `copilot-agent` | a public PR from Copilot's coding agent | `agent`, `coAuthoredBy`, `branchPrefix` (§7.3: the PR and its commits are by the person who assigned the issue) |
| `devin` | a public Devin PR | `agent`, `commitAuthor`, `branchPrefix` |
| `cursor` | a public PR from a Cursor background agent | `agent`, `coAuthoredBy`, `branchPrefix` |
| `codex`, `jules`, `aider` | a public PR each | `agent` with their rows' kinds |
| `human-finishes-agent` | `claude-code` plus later human commits | `agent` |
| `dependabot` | a public Dependabot PR | `human`, no signals |
| `human` | a public PR by a person | `human`, no signals |
| `no-commits` | no commits, PR facts without a match | `unknown` |
| `lookalike-addresses` | `devin@example.com`, a co-author `claude@example.com`, a noreply address of the person `devin-ai-integration` (no `[bot]`) | `human` |
| `marker-in-text` | the marker inside a sentence, not at a line start | `human` |

A row with no public PR to record from gets a hand-written case from the vendor's documentation, marked so in `samples/authorship/README.md`.

### 7.2 The recorder

`samples/authorship/recorder/record.sh <owner/repo> <pr> <case>`, run by a maintainer, never in CI or tests: `git fetch` of `pull/<pr>/head` and the base into a temp clone, then Spec 011 §8's exact `git log` over `merge-base..head`, and `gh api` for the PR's head branch, `user.login`, `user.type` and body. Its scrub step:

- every email that matches no catalog row under §4.2 (rows match by email or by a bot login's noreply address) → `person-<n>@example.com`, one `n` per address in order of first appearance (names are never read, §3.1);
- a PR author login not in the catalog → `person-<n>`;
- the head branch → the matched catalog prefix plus `branch-<n>` (`copilot/branch-1`), or `branch-<n>` when no prefix matched;
- messages and the description: replaced by the catalog markers they matched (§4.2), each alone on a line and cut right after the marker (`🤖 Generated with [Claude Code](`), plus one placeholder line `Message <n>.`; nothing else of the original text is kept, since it may hold names;
- the source repository and PR number are not stored.

`--check` fails when any email outside `@example.com` that matches no catalog row (§4.2), any login outside `person-<n>` and the catalog, or any head branch other than an optional catalog prefix plus `branch-<n>`, is left. The test `TheFixturesAreScrubbed` does the same.

### 7.3 Context fixture

One recorded GitHub event, `samples/providers/github/pr-copilot/`, recorded with Spec 047 §3.2's recorder on a PR Copilot's coding agent made in Spec 047's throwaway repo, from an issue assigned to it. Its `expected.json` has `pullRequest.author` `{ login: maintainer, isBot: false }`: GitHub makes the person who assigned the issue the author of the PR and of its commits (recorded 2026-12-10), so neither `pullRequestAuthor` nor `commitAuthor` sees Copilot there. What's left is the `copilot/` branch and the trailer ``Co-authored-by: copilot-swe-agent[bot] <198982749+Copilot@users.noreply.github.com>``, which §4.1's row matches by its exact address. A PR authored by a bot account is the hand-written `pr-bot`. The Copilot account is GitHub's, not a person's: its login and id are kept by the scrub, and Spec 047 §3.3's scrub test allows them.

## 8. C# API

```csharp
// Xping.Core/Changes: CommitInfo and ChangeSet.Commits / CommitsComplete are Spec 011 §10's (changed by this spec, §3.1).

// Xping.Core/Authorship
public sealed record PullRequestFacts(string? HeadBranch, string? AuthorLogin, bool AuthorIsBot, string? Description);

public static class AuthorshipDetector
{
    // Pure. commits: oldest first, as Spec 011 gives them. pullRequest: null outside a PR run.
    public static AuthorshipVerdict Detect(IReadOnlyList<CommitInfo> commits, PullRequestFacts? pullRequest);
}

internal static class AgentCatalog { /* §4.1's rows; Spec 047's scrub test names `Copilot` itself */ }

// Xping.Providers.Abstractions (Spec 008 §3, changed)
public sealed record PullRequestAuthor(string Login, bool IsBot);   // PullRequestRef.Author
```

`AuthorshipVerdict` (Spec 019 §3) is unchanged and now owned here. The CLI maps `ProviderContext.PullRequest` to `PullRequestFacts` (`Xping.Core` doesn't reference the providers).

## 9. Tests

`Xping.Core.Tests/Authorship`:

- `EveryFixtureGivesItsVerdict` (theory over `samples/authorship/`, `expected.json` compared after JSON round-trip) / `TheFixturesAreScrubbed` (§7.2's rules on recorded cases; hand-written cases, listed in the README, may hold lookalike addresses such as `lookalike-addresses`' and may hold only `@example.com` addresses, catalog addresses, and noreply addresses whose login is a catalog bot login or the lookalike placeholder `devin-ai-integration`)
- Matching: `AnAgentEmailMatches` (any case) / `ABotLoginInANoreplyAddressMatches` (with and without the id) / `ACopilotLoginWithAnotherIdDoesNotMatch` / `ALoginWithoutBotDoesNotMatchABotRow` / `AGhesNoreplyAddressDoesNotMatch` / `ACommitterMatchesLikeAnAuthor`
- PR facts: `AnAgentBranchPrefixMatches` / `APrefixInsideTheNameDoesNotMatch` (`fix/claude/x`) / `APersonCalledCopilotIsNotTheBot` (`IsBot: false`) / `TheMarkerMatchesInTheDescription` / `TheMarkerMustStartALine` / `TheRobotEmojiIsOptional`
- Verdict: `AnySignalIsAgent` / `AHumanCommitAfterAnAgentCommitIsStillAgent` / `CommitsWithoutASignalAreHuman` / `NoCommitsAndNoSignalIsUnknown` / `APrFactAloneIsAgentWithoutCommits` / `DependabotIsHuman` / `AnUnknownBotIsHuman`
- Signals: `OneSignalPerKindAndAgent` / `SignalsComeInKindThenCatalogOrder` / `CountsSayOneCommit` / `NoSignalQuotesInput` (a branch, description, email and login full of backticks, `@team` and URLs: no signal text holds any of them) / `TheTextIsAFindingTextSentence`
- Catalog: `EveryRowHasAFixture` / `NoRowMatchesAnotherRowsIdentity` / `EmailsAreLowerCase`

`Xping.Core.Tests/Changes` (Spec 011 §14, changed): `EmptyMessagesAreDropped` becomes `AnEmptyMessageKeepsItsCommit`; against `TempGitRepo`: `AuthorAndCommitterEmailsAreRead` / `ACoAuthorInAMixedParagraphIsMissed` / `AShallowWalkPastTheForkPointIsIncomplete` (the review's case: target merged into the PR branch, clone cut below the fork point) / `ACompleteWalkIsComplete` / `CoAuthorTrailersAreParsedByGit` (any key case, folded lines, a `Co-authored-by` line mid-message ignored) / `NamesAreNeverRead` (author `Devin`, co-author `Claude <person@example.com>`: no catalog identity reaches `CommitInfo`) / `ACoAuthorWithoutAnAddressIsIgnored` / `AMergedTargetBranchListsNoTargetCommits` (target merged into the PR branch at depth 1: only the PR's commits) / `MailmapDoesNotRewriteEmails` / `ALongMessageKeepsItsTrailers` (a 20 000-unit message) / `PullRequestTextLeavesOutEmptyMessages`.

`Xping.Providers.GitHub.Tests/Context`: `ThePrAuthorComesFromTheEvent` / `ABotAuthorIsABot` / `AWorkflowRunHasNoAuthor` / `AnEmuLoginIsRead` / `AMalformedLoginIsNullWithoutXPD020`; `pr-copilot` reads through §3.3 of Spec 047.

`Xping.Cli.Tests`: `CheckPassesTheDetectedVerdict` (a fake context with an agent branch and an overlay: `applied: agent`) / `LocalAgentFlagSkipsDetection` / `LocalDetectionUsesCommitsOnly` / `AnIncompleteWalkPassesNoCommits` / `AMergeQueueIsUnknown` / `APushIsUnknown` / `AGhesPrAuthorIsNotMatched` / `ARunWithoutADiffIsUnknown`.

No test touches the network; recorded files only (AGENTS.md).

## 10. Code changes

| Where | Change |
|---|---|
| `Xping.Core/Changes` | `CommitInfo`; §3.1's `git log` format and parse; `ChangeSet.Commits`. |
| `Xping.Core/Authorship` | New: `AuthorshipDetector`, `PullRequestFacts`, `AgentCatalog`. |
| `Xping.Core/Policy` | `AuthorshipVerdict`'s comment points here. |
| `Xping.Providers.Abstractions` | `PullRequestAuthor`; `PullRequestRef.Author`. |
| `Xping.Providers.GitHub` | The reader fills `Author` (§3.2). |
| `Xping.Cli/Check`, `Xping.Cli/Analyze` | Build `PullRequestText` from `Commits`; call `Detect` instead of passing `AuthorshipVerdict.Unknown` (Specs 038 §4.6, 039 §4.6, 027 §5.4). |
| `samples/authorship/`, `samples/providers/github/pr-copilot/` | §7; a row in `samples/README.md`. |

### Out of scope

- Rows or patterns from config (Spec 005 §6.7).
- PR authors on GitLab and Azure DevOps (§3.2).
- Any provider API call, and any guess from code style, timing or message wording.
- Whether a suppression an agent PR adds can lift a `block` (Spec 019 §13; open point in §12).

## 11. Decisions

| Question | Decision |
|---|---|
| Where commit identities come from | Spec 011's one `git log`, extended (§3.1). No second walk, no provider call. |
| Trailer parsing | Git's own (`%(trailers)`): GitHub's reading, the full message, no parser to maintain. |
| Identities | Emails and bot logins only; names never (§4.2). |
| Non-bot logins (`Copilot`) | Matched only with `IsBot` as PR author, or through the exact id-bearing noreply address (§4.2). |
| PR facts | Head branch and description on every provider; the author only from GitHub's event file (§3.2). |
| Dependency and automation bots | Not agents: `human` (§4.1). |
| Unknown `[bot]` logins | Not agents (§4.1). |
| `human` vs `unknown` | `human` when commits were read and nothing matched; `unknown` when there was nothing to read (§5.1). Both get the base policy (Q18). |
| An agent name field (breakdown "agent (name)") | No: signal texts name the agents, and nothing consumes a separate list. Spec 007 unchanged. |
| Output text | Catalog values only, never input (§5.3). |
| Local branch name | Not read (§3.3). |
| New diagnostics | None. A malformed PR author is `null` without XPD020 (§3.2). |
| Commits merged into the PR branch | Not walked (`--first-parent`, §3.1), and an incomplete shallow walk gives no commits: a target-branch commit must never make a human PR `agent`. |
| Merge queues | `Unknown`: their range may hold other PRs' commits (§3.3). |

## 12. Risks and open points

- **The catalog goes stale.** Agents change identities, trailers and branch names. A miss gives the base policy; a fix is a data row and a release ("Why separate", breakdown). Phase 1 verifies every cell (§4.1).
- **Branch prefixes are the weakest signal.** A person's `cursor/scroll-fix` or `claude/…` branch makes the PR `agent`, which only matters when the team has an overlay, and the signal says why. Open point: keep prefixes (recommended: they catch agents that sign commits as the user, such as Codex), or drop them.
- **Automation bots are `human`.** Open point: should Dependabot, Renovate and unknown `[bot]` logins get the agent overlay? Recommended: no; they don't write tests, and a team that wants them stricter can say so when config rows arrive.
- **Agent-added suppressions.** Spec 019 §13 lets a new `xping:ignore` with a reason lift a `block` on an agent PR, visibly. Open point carried from Spec 019: should new suppressions in agent PRs stop lifting a `block`? Recommended: not in v1; revisit with the dataset study (pre-spec §11.5), since a stricter rule also blocks agents that suppress correctly.
- **GitLab and Azure DevOps have no PR author.** Agents there are found by commits, branch and description only. Add a field when an agent account is known there.
- **More than 250 commits, a range that can't be listed, or an incomplete shallow walk** (Spec 011 §8, §3.1): judged on what was read, or on PR facts alone (§5.1).
- **Commits pulled in through a merge** (a human's `git pull` of the agent's branch) aren't walked (§5.1). Accepted: walking second parents is what let target-branch commits in, and a missed agent gives the base policy.
- **Markers past Spec 011's 8 192-unit message cut are missed.** Trailers aren't (git parses the full message), but a marker line at the end of a very long message is. Accepted: the trailer usually sits in the same commit.
- **A shallow walk can pass the completeness check wrongly** in one shape (§3.1): the walk runs past the fork point and stops at an older commit a recently merged side branch of the target reaches. Its target commits then count. Rare, needs a shallow clone, and only raises levels; a full clone or Spec 011's deepening avoids it.
- **Merge queues are `unknown`** (§3.3): the agent overlay doesn't apply in a GitHub merge group or a GitLab merge train, only on the PR's own pipeline.
- **Fixtures from public PRs** hold other people's commits. Only catalog identities and marker lines survive the scrub, and the source isn't stored (§7.2).

## 13. Conflicts found while writing this spec

- **Spec 011 §8** read messages only; the authors and trailers come from the same call now (§3.1). `CommitMessages` became `Commits`, and an empty message no longer drops its commit. Its walk accepted target-branch commits after a shallow-cut merge because "messages are evidence only, never a level"; authorship changes levels, so the walk is now `--first-parent`. Spec 011 §8, §10, §13 and §14 updated.
- **Spec 038 §4.6 and Spec 019 §3** said `Unknown` only without a diff. Pushes and merge queues are `Unknown` too, and commits count only with `CommitsComplete` (§3.1, §3.3). Updated.
- **Spec 004 §7.5** described commit messages without the first-parent walk. Updated.
- **Spec 007 §5, Spec 019 §7 and Spec 034 §6.1** said signal texts quote commit text. They quote catalog values only (§5.3). Updated.
- **Spec 083 §5** explained `unknown` on a push by the missing PR text. Commits exist on a push, but `stats` passes `Unknown` on purpose: a push is no PR. Wording updated.
- **Spec 008 §3** dropped the PR author (Q18: "authorship is Spec 050's"), but GitHub's event file is the only free source of it. `PullRequest.Author` added, GitHub only (§3.2); Spec 008 §3, §4 and §13 updated, and the breakdown's Spec 008 and 011 entries.
- **Spec 001 §3.2 and the breakdown's Spec 001 entry** said authorship comes "from the provider API at check time". It comes from git and the event file, with no call (§3). Wording updated.
- **Spec 047 §3.3**'s scrub test allowed only placeholder logins; the `pr-copilot` fixture needs a catalog login (§7.3). Updated.
- **Spec 019 §3** owned `AuthorshipVerdict` "until Spec 050 is written". The shape stays, unchanged; its comment now points here. Updated.
- **The breakdown** asked for "agent (name)" and "keep to git metadata where possible" with dependencies 008 and 011. No separate name (§11); git plus the event file. Scope line and dependencies updated.

## 14. Implementation phases

Built on `feat/spec-050-pr-authorship` off `main`, one branch per phase (`phase/spec-050-pr-authorship/<n>-<name>`), each with a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Tests from §9 | Depends on |
|---|---|---|---|---|
| 1. Detector | `1-detector` | §3.1, §4, §5, §7.1, §7.2, §8 except the provider part: `CommitInfo`, `CommitInfo` and the `git log` change (Spec 011 §8, §10; unless Spec 011 was built with them), the detector, the catalog verified row by row, the fixtures and recorder. | `Authorship`, `Changes`. | — (Spec 011 built; Spec 019 phase 1 [`AuthorshipVerdict`]) |
| 2. Wiring | `2-wiring` | §3.2, §3.3, §7.3, §10's provider and CLI rows. | `Context`, `Cli`. | 1 (Spec 008 phase 2, Spec 047 phase 1; Specs 038, 039, 027 built) |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes, every catalog cell has a fixture or a documented source, and `check` on a PR with an agent commit and a `policy.agents` overlay reports `applied: agent`.
