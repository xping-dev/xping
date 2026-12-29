---
spec: "035"
status: done
depends_on: ["007", "008", "034"]
---

# Spec 035: PR/MR Comment Reporter

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-035-prmr-comment-reporter) (pre-spec §5, §11.6, §11.10; Q5, Q8, Q17, Q20). This file says exactly what to build.
> Contract: the comment layout (§4–§6), its Markdown safety rules (§7), the body budget and caps (§8), and the upsert rules (§9). Code: `CommentReport` and `MarkdownText` in `Xping.Reporters`, the Markdown dialects moved there from the provider projects (§11); `CommentPublisher` and the comment client changes in `Xping.Providers.*` (§9, §10); `PrCommentReporter` and `check --no-comment` in `Xping.Cli`.
> One new diagnostic, XPD050 `CommentNotPosted` (warning). No new exit code, config key or package. The JSON contract is Spec 007's and doesn't change.

## 1. Summary

The PR comment is Xping's main output: one comment per pull request, updated in place on every run, readable by a reviewer who has never heard of Xping. This spec builds:

- **The body**: a pure function from a `CheckResult` (Spec 007) and a provider to Markdown. Same sections, counts and suppression hints as the text report (Spec 034 §4), so the log and the comment agree.
- **Markdown safety**: every value from the result renders inert. Code spans stay code; everything else is escaped, and mentions, references and links are broken.
- **A size budget**: the body always fits the smallest provider limit, with caps for the sections that can grow to hundreds of findings.
- **Posting**: find Xping's own comment by a hidden marker, update it or create one; never touch a comment someone else wrote.

Rules of thumb: **the body reads the result and nothing else**, so the same result gives the same bytes. **The PR to post on comes from the provider context, never from the result**, so Spec 051 can reuse the publisher with an untrusted file. **Posting never changes the exit code**: a failure is a warning.

## 2. Conventions

As Spec 034 §2 (numbers, short SHA, `\n` line ends). Also:

| Topic | Rule |
|---|---|
| Length | Counted in UTF-16 code units, as the budget (§8). |
| No timing | The body holds no duration and no clock value, so a re-run of the same commit renders the same body and the update is skipped (§9.3). Timing stays in the log and the JSON. |
| Length of values | Every string from the result is cut at **200** UTF-16 code units, with `…`, never inside a surrogate pair, before it is escaped. `check` writes messages and evidence texts within that already (Spec 004 §4.3); names, paths, reasons, rule IDs and anything from a forged file (Spec 051) may be longer. Hint values are never cut: a hint whose value is over 200 is left out, so hints stay exact or absent (Spec 034 §4.3). |
| Links | The feedback link (§6), a constant, and each rule group's page link (§5.3), `RuleCatalog.HelpUri` for a rule ID found in the catalog (Spec 046). No link takes text from the result: the result holds no server URL, and in Spec 051 it is untrusted. |
| Dialect | GitHub and GitLab render the same GFM body. Azure DevOps differs only in line breaks (§11). |

## 3. When a comment is written

`check` runs `PrCommentReporter` as a side reporter, before the `--format` reporter (Spec 007 §11), when all of these hold:

- `ProviderContext.Capabilities.Comment` is available (Spec 008 §5: a non-fork PR, an API token, a supported repository). Otherwise no call is made and no diagnostic is added here: Spec 038 turns the unavailable capability into its one note (Q8). A missing token is never an error.
- `--no-comment` is not set. It is for teams that want only the CI summary (Spec 036) but keep the token for API lookups.
- `mode` is `ci`. `--local` and `analyze` never post.

What it writes depends on the result:

| Result | No Xping comment yet | Xping comment exists |
|---|---|---|
| Findings, suppressed findings, or an XPD030 (any outcome but `error`) | Create the report (§4). | Update it to the report. |
| Clean: outcome not `error`, `findings` and `suppressed` both empty, and no XPD030 | Nothing. A clean PR gets no comment. | Update it to the clean body (§6.2). |
| `outcome: error` | Nothing. The red job says it already. | Update it to the error body (§6.3), so an old report isn't read as current. |

- **Clean means nothing to show**, not `outcome: pass`. A pass with failing tests (XP005, Q20), expectation changes (XP009) or suppressions gets a comment. So does XPD030 alone: a rule that crashed with no findings left must not look all clear. Other warnings don't create a comment: most are standing conditions of the repository (XPD006, XPD010), and a comment on every PR for them would be noise. They show in any comment that is written anyway (§5.2).
- **Never deleted.** A clean run updates the comment instead: a reviewer who saw a block sees that it cleared, and replies under it keep their context. `DeleteCommentAsync` goes (§10).
- On Azure DevOps the thread is created `closed` (as today, `AzureDevOpsCommentOptions`), so it never holds up a policy that needs every thread resolved. Xping's gate is the exit code.

## 4. Body

Problem 2 (Spec 007's `problem2-hollowed.json`), GitHub dialect, rendered. Evidence texts are illustrative; the goldens fix them (§13).

```markdown
<!-- xping:check -->
### ❌ Xping: blocked

**3 blocking, 1 warning, 1 suppressed (1 added in this change).**

<sub>Head `5d6e7f8` (`agent/refactor-fees`) against `main` `1a2b3c4`. 40 files changed, 12 of them tests. Results: 2 files, 812 executions. History: 380 runs.</sub><br>
<sub>Agent policy: `Co-authored-by: Claude` in 3 commits.</sub>

#### ⚠️ Suppressions added in this change (1)

⚠️ XP001 `Calculate_Discount_Applies` in `tests/Billing/FeeCalculatorTests.cs:88`<br>
3 assertions removed: `Assert.Equal(2.00m, discount)` and 2 more.<br>
Suppressed inline at `tests/Billing/FeeCalculatorTests.cs:85`: `rewritten in #412`

#### ❌ Blocking (3)

**XP001 Assertion removed or weakened**

❌ `Calculate_StandardOrder_AppliesFeeAndTax` in `tests/Billing/FeeCalculatorTests.cs:42`<br>
3 assertions removed: `Assert.Equal(8.93m, breakdown.Tax)` and 2 more.

- Assertions that can fail: 4 → 1.
- Assertion removed: `Assert.Equal(8.93m, breakdown.Tax)`.

<sub>To suppress: add `xping:ignore XP001: <why>` to the test.</sub>

…

#### ⚠️ Warnings (1)

**XP003 Test skipped, disabled or deleted**

⚠️ `Refund_PartialOrder_RestoresStock` in `tests/Orders/RefundTests.cs:57`<br>
Test skipped as flaky, but 0 failures in 380 runs on `main`.

- Skip added by an attribute: `flaky`.
- History doesn't back the claim: 0 failures in 380 runs on `main`.

<sub>To suppress: add `xping:ignore XP003: <why>` to the test.</sub>

<sub>Xping 0.4.0 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
```

The raw body escapes plain text (§7); the example shows it unescaped for reading. Blocks are separated by one empty line, and the body ends with one newline. The hint lines show the layout only: Problem 2 is an agent PR, so `problem2-hollowed.comment.md` has none (§5.4).

## 5. Parts

### 5.1 Marker and title

- Line 1 is the marker `<!-- xping:check -->`, alone, so the publisher can match it at the start of the body (§9.2). Invisible when rendered.
- The title is a level-3 heading: `❌ Xping: blocked`, `⚠️ Xping: passed with warnings`, `✅ Xping: passed` (outcome `pass` with something to show), `⚠️ Xping: check incomplete` (any outcome but `error` with an XPD030: a crashed rule outranks a green title), `✅ Xping: no findings` (§6.2), `❌ Xping: check failed` (§6.3).

### 5.2 Summary and header

- **Summary line**, bold: Spec 034 §6.4's count list from `ReportCounts`, same words and order, zero counts left out, without the `Exit N` part. A pass with only failing tests: `**2 failing tests.**` With nothing to count but check notes: `**No findings; 1 check note.**` (`2 check notes`).
- **Header** in small print: what was checked and the inputs.
  - ``Head `5d6e7f8` (`agent/refactor-fees`) against `main` `1a2b3c4`.`` The branch from `pullRequest.headBranch`, else `head.ref`; the base from `pullRequest.baseBranch`, else `base.ref`. A side without a name shows its SHA only; no `base`: ``Head `5d6e7f8`.`` The PR number and repository are left out: the comment sits on that PR.
  - Then Spec 034 §6.1's line 2 clauses (changes, results, history), same wording.
  - Policy: Spec 034 §6.1's line 3, same cases and wording, on its own `<sub>` line. At most 5 signals, then ``; and 3 more``.
- **Check notes**: every diagnostic with severity `warning` or `error`, in the result's order, one quoted line each: `> ⚠️ XP001 failed (InvalidOperationException); its findings are left out.` (`❌` for `error`). At most 10, then `> … and 3 more notes in the job log.` The lines are joined by the dialect's `LineBreak()` (`<br>` and a newline on GFM), since consecutive `>` lines are one paragraph. This is how XPD030 reaches the reviewer (Spec 018 §3.4): a rule that crashed means a missing block may be a missing rule. `info` diagnostics are not shown; the log has them. The message goes through `MarkdownText.Inline` (§7); the code is left out (it's in the log). A diagnostic with a `file` is prefixed with its location, as in §6.3.

### 5.3 Sections

After the suppressions added in this change (§5.5), one block per section of Spec 034 §4.1 that has findings, in that order: `#### <emoji> <Section title> (<count>)`. Titles, emojis and counts:

| Section | Title | Emoji | Count |
|---|---|---|---|
| `Blocking` | Blocking | ❌ | findings |
| `Warnings` | Warnings | ⚠️ | findings |
| `FailingTests` | Failing tests | ❌ | distinct tests (Spec 034 §6.2) |
| `ExpectationsChanged` | Expectations changed | ℹ️ | findings |
| `Info` | Info | ℹ️ | findings |

- **Rule groups** as in Spec 034 §4.1: `**<ruleId> <title>**`, both through `MarkdownText.Escape`, then its findings. The rule ID links its page: `**[XP001](<url>) <title>**`, with the URL from `RuleCatalog.HelpUri` (Spec 046 §3.3), never from the result; a rule not in the catalog gets no link. If this spec is built before Spec 046 phase 1, no link and a `TODO(spec)`; that phase adds it (Spec 046 §9). `FailingTests` and `ExpectationsChanged` leave out the rule line (one rule each).
- **`ExpectationsChanged` groups by class under test** instead (Q17): `**`FeeCalculator`** (3)`, groups in order of their first finding. The class (`MarkdownText.Code`) is the `classUnderTest` string in the `data` of the finding's first evidence item that has one (Spec 085 writes it). Findings without one go last, under `**Other tests** (<n>)`. `Other tests` is no class, so only the section cap (§8.2) applies to it; what it leaves out is counted in the section's `… and 40 more expectation changes.` line, as are the groups the section cap never reaches.
- **Collapsed**: `ExpectationsChanged` and `Info` sit in the dialect's `Details` with summary `Show <n>` under their heading, as do suppressions not added in this change (§5.5). `Blocking`, `Warnings` and `FailingTests` are always open: they are what a reviewer acts on.

### 5.4 Finding

```markdown
<emoji> <subject> in <location><br>
<message>

- <evidence text>
- <evidence text>

<sub>To suppress: <hint></sub>
```

- **Subject**: a test's `name`, a file's `path`, as `MarkdownText.Code` (§7). Nothing without a subject (the line starts with the location, or the message when there is no location either).
- **Location**: Spec 034 §6.2's text (`path:line`, ` (base)`, ` (base, now <headPath>)`) with the path in a code span: ``in `tests/Billing/FeeCalculatorTests.cs:42` (base)``. No link: the result has no server URL.
- **Message** and **evidence texts** through `MarkdownText.Inline` (§7). An evidence text loses its leading spaces first (four after `- ` would make the item an indented code block that shows the escaped text raw); an item whose `text` is then empty is left out; no list when none is left. At most 10 items, then ``- … and 3 more in the job log.``
- **Hint** for `warn` and `block` only, and none when `policy.authorship` is `agent` (Spec 034 §6.2: a printed hint would invite an agent to suppress), from `SuppressionHints` (Spec 034 §4.3), worded as Spec 034 §6.2: inline ``add `xping:ignore XP001: <why>` to the test``; config ``add to `suppressions` in .xping.yml: `- { rules: [XP003], test: "fp:7d1c9e2a", reason: "<why>" }` (applies once merged)``. Hint values are exact or absent, by 034's rule; inside a code span they need no escaping, so a pasted hint matches.

### 5.5 Suppressed

- **Added in this change** (`addedInChange: true`): `#### ⚠️ Suppressions added in this change (<n>)`, open, **before the sections**, each: ``⚠️ <ruleId> <subject> in <location><br>`` then the message, then ``Suppressed inline at `<file>:<line>`: `<reason>` `` (``in `.xping.yml:<line>` `` for config; ``at `<file>:<line>` `` when `source` is absent). These are how an agent would silence Xping (Spec 019 risk); the reviewer must see them without a click, so they are part of the frame that truncation never drops (§8.3). At most 5, then `… and 4 more added in this change.`
- **The others**: `#### 🔕 Suppressed (<n>)` after the sections, `<n>` the suppressed findings not added in this change, in one `Details` block with summary `Show <n>`, same lines with 🔕 instead of the warning prefix (a fixed glyph, so no value from the result starts the line, §7). Left out when `<n>` is 0. The summary line counts all of them and says how many were added in this change.
- **The reason is a code span** (`MarkdownText.Code`). It is written by whoever wrote the PR, so it is untrusted, and a code span keeps it inert and whole.
- No evidence and no hint.

## 6. Footer and other bodies

### 6.1 Footer

``<sub>Xping <producer.version> · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>``. The version through `MarkdownText.Escape`. The feedback link is pre-spec §11.10's success signal: a link the reader may click, not a call Xping makes. The URL is one constant, `CommentReport.FeedbackUrl`.

### 6.2 Clean

```markdown
<!-- xping:check -->
### ✅ Xping: no findings

<sub>Head `9a8b7c6` against `main` `1a2b3c4`. Nothing to report.</sub>

<sub>Xping 0.4.0 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
```

A clean result can't hold XPD030 (§3). Other warning notes, when there are any, go after the header as in §5.2.

### 6.3 Error

```markdown
<!-- xping:check -->
### ❌ Xping: check failed

Invalid input (exit 2) on head `9a8b7c6`. The job log has the details. Earlier findings in this comment are out of date.

> ❌ `.xping.yml:3:3`: unknown key `polcy`.
> ❌ `.xping.yml:7:5`: `level` must be one of off, info, warn, block.

<sub>Xping 0.4.0 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
```

`Internal error (exit 70)` for 70, `Check failed (exit N)` for any other code. Without `inputs.head` (`check` failed before git) the sentence ends after the exit code: ``Invalid input (exit 2).`` The check notes (§5.2) follow: they are the error diagnostics. A diagnostic with a `file` and `line` is prefixed with them as in Spec 005 §8, the location through `MarkdownText.Code` (`` `.xping.yml:3:3`: ``); the texts above are illustrative, `error-config.comment.md` fixes them.

## 7. Markdown safety

Every string from the result is untrusted: test names, paths, branch names, PR text quoted in messages, suppression reasons, and in Spec 051 the whole file. A body must render the same text a terminal would show, with no live markup, mention, reference or link.

`MarkdownText` in `Xping.Reporters/Markdown`:

- **`Inline(string)`** for messages, evidence texts, policy signals and diagnostic messages: text that may hold code spans built by `FindingText` (Spec 004 §4.3).
  1. Replace each Cc, Cf, Zl and Zp character with U+FFFD, as `TerminalText.Printable` does with `?`, so no line break, bidi control or zero-width character survives.
  2. Split into code spans and plain text by CommonMark's rule: a run of N backticks opens a span closed by the next run of exactly N; an unmatched run is plain text. The content is taken after CommonMark's strip (one leading and one trailing space removed when both are there and the content isn't all spaces), so step 3 gives back the same span `FindingText` wrote. So what is code here is exactly what a renderer shows as code.
  3. Each code span is written again with `CodeSpan.Of(content)`. Inside a code span nothing is live on any of the three providers: no HTML, no mention, no reference, no autolink.
  4. Plain text goes through `Escape`.
- **`Code(string)`** for values shown as code: names, paths, locations, branch names, SHAs, suppression reasons, `classUnderTest`, a diagnostic's `file`. Step 1, then `CodeSpan.Of`. Without step 1 a newline in a name or path (git allows one; a forged file allows anything) would end the code span and let what follows render live.
- **`Escape(string)`** for values outside code spans (rule IDs, rule titles, the version): step 1, then:
  - `<`, `>`, `&` become `&lt;`, `&gt;`, `&amp;`. No HTML can open.
  - A backslash before every other ASCII punctuation character CommonMark can give meaning to: `` \ ` * _ [ ] { } ( ) # + - = . ! | ~ $ ``. No emphasis, link, list, heading or setext underline can start, and `\$` is the escape GitHub and GitLab document for inline math.
  - U+2060 WORD JOINER after every `@`, `#`, `!`, `~`, `$`, `%`, `&`, `:`, `.` and `-` (after the backslash for `$`, after the entity for `&`). That breaks what renderers find in text after Markdown is parsed, which a backslash doesn't stop: mentions (`@team`), references (`#12`, `GH-12`, GitLab `!12`, `&12`, `$12`, `~label`, `%milestone`), autolinks (`https://`, `www.example`, `evil.example`) and emoji shortcodes. It renders as nothing, so the text reads the same.
- **Untrusted values never go in an HTML attribute, a `<summary>` or a table cell.** Summaries hold only the reporter's own words and counts. The body has no tables: GFM ends a cell at `|` even inside a code span.

The `hostile-claim` finding (Spec 034 §9) renders its message as one line: the plain part escaped, and the quoted PR text as one code span with `<script>`, `[x](http://…)`, `@team` and `**bold**` inside, exactly as in the JSON. No `<script` outside a code span, no `](`, no `@t` (an `@` is always followed by the joiner outside code), no line break inside the finding's message line.

`TerminalText.Printable`'s ASCII charset has no place here: every provider takes UTF-8.

## 8. Size

### 8.1 Budget

One budget for every provider: **60 000** UTF-16 code units, the dialects' `BodyBudget` today. GitHub refuses a comment over 65 536 characters; Azure DevOps allows 150 000 and GitLab 1 000 000. A reviewer doesn't read more than 60 000 anyway, and one budget keeps the goldens equal across providers.

### 8.2 Caps

Some sections can hold hundreds of findings (200 failing tests from a database outage, Spec 032 §17; 200 XP008 in an unfingerprinted repo, Spec 033 §14). Caps keep them from pushing everything else out:

| Section | Cap | Then |
|---|---|---|
| `Blocking`, `Warnings` | none (only the budget) | — |
| `FailingTests` | 20 tests (all findings of a shown test are shown) | `… and 180 more failing tests. The job log lists them all.` |
| `ExpectationsChanged` | 5 findings per class, 25 in the section | `… and 3 more in `FeeCalculator`.` per group; `… and 40 more expectation changes.` for the section |
| `Info` | 20 findings | `… and 180 more.` |
| Suppressions added in this change | 5, in the frame (§5.5) | `… and 4 more added in this change.` |
| Other suppressed | 20 | `… and 5 more.` |

Counts in the title and the summary line always count everything, capped or not.

### 8.3 Truncation

The body is built in order. The **frame** always goes in: marker, title, summary, header, the relay notice when there is one (Spec 051 §6), check notes, suppressions added in this change, footer, plus a 400-unit reserve for the truncation note and the closing `</details>` of a collapsed section. The frame is bounded: every string is cut at 200 units (§2) and its lists are capped (10 notes, 5 signals, 5 added suppressions), so even escaped at the worst rate (`&` → `&amp;` and a joiner, 6×) it stays under 40 000 units (40 250 with Spec 051's relay notice). Then each finding block is added while it fits. The first finding that doesn't fit stops the body: nothing after it is added, so a later small finding never jumps ahead of a larger one, and the order stays the reviewer's priority order.

When anything was left out, one line goes before the footer:

```markdown
> Not shown here: 12 findings and 3 suppressed findings (comment size limit). The job log and `--format json` have them all.
```

Section headings for sections with nothing shown are left out. A collapsed section that truncation stops inside is closed, so the note and footer never end up hidden in it. A single finding block, with the section, rule group and class headings that come with it, stays under 18 000 units at the worst escaping rate (200-unit strings, at most 10 evidence items). Frame (40 000, 40 250 with Spec 051's relay notice) + block + reserve (400) is under the budget, so the first finding always fits.

## 9. Posting

### 9.1 Flow

`CommentPublisher(TimeProvider time).PublishAsync(CommentTarget target, string body, CommentWrite write, CancellationToken ct)` in `Xping.Providers.Abstractions/Comments`. The retry wait (§9.3) goes through `time`, so tests never sleep:

```csharp
public sealed record CommentTarget(IVcsProvider Client, VcsRepositoryRef Repository, int PullRequestNumber, VcsCredential Credential);
public enum CommentWrite { CreateOrUpdate, UpdateOnly }
public enum CommentPublishOutcome { Created, Updated, Unchanged, NotNeeded, Failed }
public sealed record CommentPublishResult(CommentPublishOutcome Outcome, VcsCallFailure? Failure);
```

The publisher finds by `CommentPublisher.Marker`, a copy of `CommentReport.Marker`: `Xping.Providers.Abstractions` can't reference `Xping.Reporters`, so a CLI test keeps the two equal.

1. `ResolveRepositoryAsync` (GitLab project id, Azure DevOps repository GUID).
2. `FindOwnCommentAsync` (§9.2).
3. Found: same body, trailing newlines ignored → `Unchanged`, no call; else `UpdateCommentAsync` → `Updated`. GitLab stores a note without its trailing newline, so an exact match updated on every re-run (Spec 049 §16, check 3).
4. Not found: `CreateOrUpdate` → `CreateCommentAsync` → `Created`; `UpdateOnly` → `NotNeeded`.

`PrCommentReporter` (in `Xping.Cli/Comments`) maps §3's table onto `CommentWrite`: report → `CreateOrUpdate`; clean and error → `UpdateOnly`. The target comes from `ProviderContext`: repository from `Repository`, the PR from `PullRequest.Number`, the client's base URL from `ApiUrl`. Nothing about where to post is read from the result.

### 9.2 Finding Xping's own comment

A comment counts as Xping's only when **its body starts with the marker** and **the token's own identity wrote it**. Anyone can post a comment holding the marker. Without the author check, Xping would write its report into an attacker's comment, shown under the attacker's name, which the attacker can then edit to "no findings".

| Provider | Own identity | Matched on |
|---|---|---|
| GitHub | `GET /user` → `login`. An installation token (`GITHUB_TOKEN`, an app token) gets 403 there (confirmed, Spec 047 §15): then any author with `type: "Bot"`. A person can't be a bot account. | `user.login`, or `user.type` |
| GitLab | `GET /user` → `id` (project access tokens and personal tokens both answer) | `author.id`; system notes skipped (as today) |
| Azure DevOps | `GET _apis/connectionData` → `authenticatedUser.id` (the build service's id for `System.AccessToken`, confirmed, Spec 048 §16) | the thread's first comment's `author.id`; deleted threads skipped (as today) |

- **Newest first.** GitLab lists with `sort=desc`; GitHub's issue comments API has no order parameter, so the client reads the `Link: rel="last"` page and walks back; Azure DevOps returns all threads in one call, oldest first, so the client walks them in reverse. The first own match wins, so with duplicates (two runs that both created one) the newest is updated and the rest are left alone.
- The identity call is one more request per run; it fits the 3 s posting target (Spec 038).
- `FindOwnCommentAsync` returns the comment's reference and body, so step 3 can compare.
- GitHub and GitLab scan up to 3 pages of 100. When more than 300 comments were added after Xping's, it isn't found and a new one is created; that new one is the newest, so the next runs find it. At most one extra comment per 300.

### 9.3 Calls

- One `HttpClient` from the CLI, Spec 008 §6's: 10 s timeout per call, `ApiUrl` only, redirects not followed (a `3xx` is `Unexpected`; Spec 047 §7). GitHub requests carry `User-Agent: xping/<informational version>` from `GitHubApi.Request`: GitHub refuses API requests without one, and the dashboard's named client that set it is gone. Azure DevOps requests carry the same `User-Agent` from `AzureDevOpsApi.Request`, and send the credential as `Bearer` when it has JWT form (`System.AccessToken`), else `Basic` with an empty user (a PAT), as Spec 026 §4.2 does for git (Spec 048 §7). GitLab requests carry the same `User-Agent` from `GitLabApi.Request` and keep the token in `PRIVATE-TOKEN`; never a `JOB-TOKEN` (Spec 049 §7). The clients take it instead of `IHttpClientFactory`, so nothing needs a named-client registration.
- One retry on `RateLimited` or `Transient`: after `RetryAfter`, or 1 s when there is none. A `RetryAfter` over 10 s is not waited and not retried: it is XPD050 "rate limited", since a request sent before then is refused again. No retry on anything else. **A create is never retried on `Transient`**: a timed-out create may have been stored, and a retry would post a second comment. It is XPD050; the next run finds the stored one, if any. A rate-limited create was refused, so it is retried.
- Every call returns a `VcsCallResult`; none throws for an HTTP failure. Cancellation propagates.

### 9.4 Failures

Any `Failed` outcome is one **XPD050 `CommentNotPosted`** (warning). The exit code doesn't change (Spec 007 §11). The message names the step, the HTTP status, and for 401/403 the permission the token needs (Spec 008 §5):

| Provider | 401/403 text |
|---|---|
| GitHub | ``the token needs `pull-requests: write` `` |
| GitLab | ``XPING_GITLAB_TOKEN needs the `api` scope and the Reporter role or higher`` |
| Azure DevOps | ``the build service needs "Contribute to pull requests" on the repository`` (a real 403 with that permission denied, Spec 048 §16 check 7) |

Other kinds: `NotFound` ("pull request or comment not found"), `RateLimited` ("rate limited"), `Transient` ("the provider didn't answer"), `InvalidBody` ("the provider refused the comment"), `Unexpected` (no reason; a redirect, or a success whose body isn't the expected JSON). The shape: ``The PR comment was not posted: Creating the GitHub comment returned HTTP 403; the token needs `pull-requests: write`.`` Never the token, never a response body. The message goes through Spec 007's `MessageScrubber` like every diagnostic.

XPD050 reaches the JSON and the text report (the `--format` reporter runs last), and stderr. It doesn't reach the comment: there is none.

## 10. Comment clients

The clients copied from the dashboard (migration plan §1.2) change:

- `IVcsProvider` becomes public (the CLI and `ICiProviderAdapter` use it), with `VcsRepositoryRef`, `VcsCommentRef`, `VcsCredential`, `VcsCallResult`, `VcsCallFailure`. Public members get XML docs.
- `FindCommentByMarkerAsync` → `FindOwnCommentAsync(repo, pr, marker, credential, ct)` returning `VcsCallResult<VcsComment?>`, `VcsComment(VcsCommentRef Ref, string Body)`: marker at the start of the body, own author (§9.2).
- `DeleteCommentAsync` and `Dialect` are deleted: nothing deletes (§3), and dialects move to `Xping.Reporters` (§11).
- Constructors take `HttpClient` instead of `IHttpClientFactory`. `VcsRepositoryRef.ServerUrl` becomes `ApiUrl`, used as is: `GITHUB_API_URL` (`https://api.github.com`, `https://ghes/api/v3`), `CI_API_V4_URL`, `SYSTEM_COLLECTIONURI` (Spec 008 §4), with a trailing `/` trimmed and one added before relative paths are joined, so `https://ghes/api/v3` keeps `v3` and a collection URI ending in `/` doesn't double it. The `BaseUri` helpers that derived an API root from a web URL (`GitHubApi`, `GitLabApi`, `AzureDevOpsApi`) are deleted. So no call goes to any other host (AGENTS.md hard rule), and GitHub Enterprise and self-managed GitLab need nothing special.
- `Owner` and `Name` come from `ProviderContext.Repository`: GitHub `owner/name`; GitLab the whole path as one URL-encoded segment (`group%2Fsub%2Fproject`) until resolved to the project id; Azure DevOps `org/project/repo` → `Owner` = the project, `Name` = the repo (the org is already in `ApiUrl`). Calls are `{ApiUrl}/repos/…`, `{ApiUrl}/projects/…`, `{ApiUrl}/{project}/_apis/git/…`; Azure DevOps `connectionData` is `{ApiUrl}/_apis/connectionData`, at collection level.
- `ICiProviderAdapter` gains `IVcsProvider CreateCommentClient(HttpClient http, TimeProvider time)` (the GitHub client turns `X-RateLimit-Reset` into `RetryAfter` with it) (Spec 008 §8 leaves it to this spec).

## 11. Markdown dialects

`IMarkdownDialect`, `GfmMarkdownDialect` and the three provider dialects move from `Xping.Providers.*` to `Xping.Reporters/Markdown` and become internal there. `Xping.Reporters` may not reference the provider projects (module boundaries), and Spec 036's GitHub and Azure DevOps summaries need them too.

- `MarkdownDialects.For(CiProvider)`: GitHub and GitLab → GFM; Azure DevOps → GFM with `LineBreak()` = `"\n"` (a newline is already a hard break there).
- `BodyBudget` leaves the dialect: the budget is one constant, `CommentReport.BodyBudget` (§8.1). `Details` gains `DetailsOpen(summary)` and `DetailsClose()`, so truncation can stop inside a collapsed section and close it (§8.3). `IVcsProvider.Dialect` goes with the move (§10).
- `CiProvider` is Session's (Spec 008 §3.1).
- `ReportEmoji` keeps `Pass` ✅, `Fail` ❌, `Warning` ⚠️ and gains `Info` ℹ️ and `Suppressed` 🔕, mirroring `ReportGlyphs` (Spec 034 §8). `Running` and `Unclear` go.
- `EscapeCell` and `Link` go: no tables (§7), and the only links are the constant footer and the catalog's rule page URLs, written as is. `PlainTextDialect` goes: it served the Portal.
- `InlineCode` is replaced by `MarkdownText.Code` (§7), which handles every backtick run, not just one.

## 12. C# API

`Xping.Reporters/Comment`:

```csharp
public enum CommentKind { Report, Clean, Error }
public sealed record CommentBody(CommentKind Kind, string Markdown);

public static class CommentReport
{
    public const string Marker = "<!-- xping:check -->";
    public const string FeedbackUrl = "https://github.com/xping-dev/xping/discussions";
    public const int BodyBudget = 60_000;
    public static CommentKind KindOf(CheckResult result);                    // §3
    public static CommentBody Render(CheckResult result, CiProvider provider);   // §4–§8, pure
}
```

Spec 051 adds `CommentRelay(string HeadSha)` and a `CommentRelay? relay` parameter for its relay notice line in the frame (Spec 051 §6); `check` has no relay, so this spec doesn't build it.

`Xping.Reporters/Markdown`: `MarkdownText.Inline`, `MarkdownText.Code`, `MarkdownText.Escape` (§7); the internal dialects (§11).

`Xping.Providers.Abstractions/Comments`: `CommentPublisher`, `CommentTarget`, `CommentWrite`, `CommentPublishOutcome`, `CommentPublishResult` (§9.1); `VcsComment` (§10).

`Xping.Cli/Comments`: `PrCommentReporter(ProviderContext context, ProviderSecrets secrets, IVcsProvider client, CommentPublisher publisher, MessageScrubber scrubber, bool noComment = false) : IReporter` (the CLI gets `client` from `ProviderContextSource.CreateCommentClient(TimeProvider)`, which calls the adapter's `CreateCommentClient` with its one `HttpClient`), `Name` `"prComment"`. `ReportAsync` returns `[]` when §3 says not to post (`noComment` is `check --no-comment`), else XPD050 on failure. Spec 038 builds it and runs it in the `posting` stage. `check --no-comment` (§3) is parsed here; until Spec 038 it reaches no reporter.

## 13. Goldens (`samples/check-results/`)

Every Spec 007 golden except the `future-*` files gets a comment twin, `<name>.comment.md`, rendered for GitHub. `problem2-hollowed.azure-devops.comment.md` and `hostile-claim.azure-devops.comment.md` are the Azure DevOps twins. GitLab renders GitHub's bytes; a test pins that. `error-config.comment.md` is the error body; `batch.json` (`mode: batch`) still gets a twin: the renderer doesn't look at the mode, the reporter does (§3).

New result goldens, built in `CheckResultSamples` and schema-valid like the others:

- `many-failing.json`: 200 XP005 findings on 200 tests, one also on a second environment. Pins the `FailingTests` cap and its count.
- `expectations.json`: 40 XP009 `info` findings over three classes and one without a class. Pins the grouping and both caps.
- `oversized.json`: 400 XP001 `block` findings with long messages and evidence. Pins truncation.

`samples/README.md` gets the rows.

## 14. Decisions

| Question | Decision |
|---|---|
| Comment vs check-run annotations on GitHub | Comment only. It works on all three providers; GitHub code scanning gets SARIF (Spec 037). |
| Clean PR | No comment when there was none; an existing one is updated to "no findings" (§3). XPD030 is not clean; other warnings are. |
| Delete when clean | No: update. A reviewer sees the block cleared, and replies keep their context. `DeleteCommentAsync` is removed. |
| Error result | Updates an existing comment only (§6.3). |
| Whose comment to update | Marker at the start and the token's own author; newest first (§9.2). |
| Who supplies the PR | The provider context, never the result (§9.1). Spec 051 relies on it. |
| Markdown escaping | Code spans kept, everything else escaped, mentions, references and autolinks broken with U+2060 (§7). Done here for every comment, not only Spec 051's. |
| Budget | 60 000 units for all providers (§8.1). |
| Caps | Failing tests 20, expectations 5 per class and 25, info 20, suppressions added in this change 5 (never truncated), older suppressions 20; blocking and warnings uncapped (§8.2). |
| Timing in the comment | None, so a same-commit re-run skips the update (§2). |
| Diagnostics in the comment | Warnings and errors, capped at 10; XPD030 always visible (§5.2). |
| Dialects | Moved to `Xping.Reporters/Markdown` (§11). |
| Opting out with a token | `check --no-comment` (§3). |

## 15. Tests

`Xping.Reporters.Tests/Comment`:

- `EachGoldenHasItsCommentTwin` (theory over §13's goldens, byte for byte, GitHub and the two Azure DevOps twins) / `GitLabRendersGitHubsBytes`
- `TheHostileClaimRendersInert` (§7's checks on `hostile-claim`: no `<script` outside a code span, no `](`, every `@` outside code followed by U+2060, the quoted text one code span equal to the JSON's)
- `EveryValueIsEscaped` (a result with `<b>`, `[x](y)`, `@team`, `#12`, `GH-12`, `!12`, `&12`, `~l`, `%m`, `$x$`, `$12`, `https://e.x`, `www.e.x`, `e.example`, `*a*`, `===`, a backtick run, ESC, U+202E and U+2028 in a rule ID, rule title, name, path, `headPath`, SHA, branch, `classUnderTest`, reason, signal, evidence text, diagnostic message and diagnostic `file`: none renders live, each control becomes U+FFFD)
- `CodeValuesCantBreakTheirSpan` (a name and a path with `\n\n@team [x](http://e)`: one code span, U+FFFD for each newline) / `AnUnmatchedBacktickIsPlainText` / `CodeSpansAreKeptWhole` (a name with backticks round-trips through `Inline`)
- `NoTablesAndNoValuesInSummaries` (the body has no `|` outside code spans, and every `<summary>` holds only fixed words and digits)
- `SectionsFollowTheLevelOrder` / `Xp005AtInfoIsFailingTests` / `Xp009IsGroupedByClassUnderTest` / `Xp009WithoutAClassGoesLast` / `Xp009RaisedToBlockIsBlocking`
- `FailingTestsAreCappedByTest` / `ExpectationsAreCappedPerClassAndInTotal` / `InfoIsCappedAndCollapsed` / `CountsCountEverything`
- `TheBodyNeverExceedsTheBudget` (`oversized`, and a theory over every golden) / `TruncationKeepsOrder` / `TruncationSaysWhatIsMissing` / `TruncationClosesAnOpenDetails` / `TheFrameAlwaysFits` (12 notes, 200 signals and 12 added suppressions, each string, rule IDs and `headPath` included, 1 000 `&` or `<`) / `TheFirstFindingAlwaysFits` (a full frame and a finding with 50 evidence items of 1 000 `&`) / `ValuesAreCutAt200` / `ALongHintValueHasNoHint`
- `SuppressionsAddedInThisChangeAreOpen` / `SuppressionsAddedInThisChangeSurviveTruncation` (400 long `warn` findings and one added suppression) / `OlderSuppressionsAreCollapsed` / `TheReasonIsACodeSpan`
- `CheckNotesShowWarningsAndErrors` (XPD030 shown, XPD029 not) / `CheckNotesAreCapped`
- `HintsOnlyForWarnAndBlock` / `HintsMatchTheTextReport` (same hint values as Spec 034's `TextReport` for every golden)
- `TheCleanBodyHasNoSections` / `TheErrorBodyNamesTheExitCode` / `AnErrorWithoutAHeadHasNoSha` / `ANoteAloneHasItsSummaryLine` / `OlderSuppressedIsLeftOutWhenEmpty`
- `TheBodyHasNoTiming` (two results differing only in `timing` render the same bytes) / `TheMarkerIsTheFirstLine`

`Xping.Providers.Abstractions.Tests/Comments` (fake `IVcsProvider`):

- `AReportIsCreatedWhenThereIsNone` / `AReRunUpdatesTheSameComment` / `TheSameBodyIsNotWrittenAgain` / `ABodyStoredWithoutItsTrailingNewlineIsUnchanged` / `ACleanRunUpdatesButNeverCreates` / `AnErrorRunUpdatesButNeverCreates`
- `OneRetryOnRateLimitOrTransient` / `ACreateIsNotRetriedOnTransient` / `NoRetryOnUnauthorized` / `ALongRetryAfterFailsWithoutARetry` (all with a fake `TimeProvider`)

`Xping.Providers.{GitHub,GitLab,AzureDevOps}.Tests` (fake HTTP handler):

- `TheNewestOwnCommentIsFound` (GitHub walks back from `rel="last"`; GitLab `sort=desc`) / `OnlyOwnCommentsAreFound` (a comment by another user with the marker at the start is ignored; GitHub: a `Bot` author is taken when `/user` is 403, a `User` author never) / `TheMarkerMustStartTheBody` / `FindReturnsTheBody`
- `AReRunUpdatesTheSameComment` (create, then find and update the same id) / `EveryCallGoesToTheApiUrl` (`https://api.github.com`, a GHES `…/api/v3`, a self-managed `CI_API_V4_URL`, an Azure DevOps collection URI: each URL starts with `ApiUrl` and has no doubled segment)
- `ABodyAtTheBudgetIsAccepted` (GitHub: a 60 000-unit body, under the 65 536 limit)

`Xping.Cli.IntegrationTests/Comments` (fake provider, env fixtures):

- `Xpd030AloneCreatesAComment` / `OtherWarningsAloneCreateNoComment` (XPD006) / `Xpd030TitlesTheCommentIncomplete` / `NoTokenMeansNoCallAndNoDiagnostic` / `AForkPrMeansNoCall` / `NoCommentFlagMeansNoCall` / `LocalModeNeverPosts`
- `AFailedPostIsXPD050AndKeepsTheExitCode` (403 on a `block` result: exit 1, XPD050 in the JSON with the permission text) / `ThePrComesFromTheContext` (a result whose `inputs.pullRequest.number` differs: the context's number is used)
- `ModuleBoundaryTests` unchanged: `Xping.Reporters` still references only Core and Session.

## 16. Code changes

| Where | Change |
|---|---|
| `Xping.Reporters/Markdown` | `MarkdownText` (§7); the dialects and `ReportEmoji`, moved (§11). |
| `Xping.Reporters/Comment` | `CommentReport`, `CommentBody`, `CommentKind` (§4–§8, §12). |
| `Xping.Providers.Abstractions/Comments` | `CommentPublisher` and its records (§9); `IVcsProvider` and its records public, `FindOwnCommentAsync`, `VcsComment`, no `DeleteCommentAsync` or `Dialect`, `ApiUrl` (§10); `GfmMarkdownDialect`, `IMarkdownDialect`, `PlainTextDialect` deleted (moved or dropped). |
| `Xping.Providers.Abstractions/ICiProviderAdapter.cs` | `CreateCommentClient` (§10). |
| `Xping.Providers.GitHub`, `.GitLab`, `.AzureDevOps` | Clients: `HttpClient`, own-author find (§9.2), no delete; dialect files deleted; each adapter's `CreateCommentClient`. The `Microsoft.Extensions.Http` package reference goes from the three projects, and its pin from `Directory.Packages.props`: nothing uses `IHttpClientFactory` any more (Spec 062 §4.1). |
| `Xping.Core/Diagnostics` | XPD050 `CommentNotPosted` in `DiagnosticCodes`; `docs/reference/diagnostics.md` gets its row. |
| `Xping.Cli/Comments` | `PrCommentReporter` (§12). |
| `Xping.Cli/Commands/CheckCommand.cs` | `--no-comment`. Spec 038 wires the reporter into the `posting` stage. |
| `samples/check-results/`, `samples/README.md` | §13. |
| `tests/` | §15. The dialect tests move to `Xping.Reporters.Tests/Markdown`; tests of deleted members (`DeleteCommentAsync`, `EscapeCell`, `Link`, `PlainTextDialect`) go. The provider client tests run on a fake `HttpMessageHandler` (`tests/Shared/Providers/FakeHttpHandler.cs`) instead of a WireMock server, so `WireMock.Net` and `NSubstitute` leave the test projects and `Directory.Packages.props`, and so does the `Humanizer` pin that only resolved WireMock's conflict with JsonSchema.Net (Spec 005). The Azure DevOps client's log warning on a used-up rate limit goes with its logger. |

Done when: `dotnet build` is clean, `dotnet test` passes, `dotnet format --verify-no-changes` passes.

### Out of scope

- Fork PRs on GitHub (`xping comment --from`, Spec 051). It calls `CommentReport.Render` with a `CommentRelay` (a notice line in the frame, Spec 051 §6) and `CommentPublisher` with the PR from the trusted event; it shares §3's table through `CommentPlan` (Spec 051 §4.3).
- The CI-native summary (Spec 036). It reuses `MarkdownText`, the dialects and this body: Spec 036 moves the builder to an internal `MarkdownReport` with a `Comment`/`Summary` medium, and `CommentReport.Render` keeps its bytes.
- The capability note when no comment is possible (Spec 038, from Spec 008 §5).
- Links to files on the provider (no server URL in the result).
- Inline review comments on lines and GitHub check-run annotations.

## 17. Risks

- **The word joiner is not a documented escape.** It relies on mentions, references and autolinks needing the next character to be a name or path character, which holds on all three providers today. A provider that strips U+2060 before linking would bring mentions back outside code spans. Plain text outside code spans is only the rules' own wording (Spec 004 §2), so the exposure is a forged result in Spec 051. Spec 047–049 check it once per provider. GitHub: nothing links or notifies (Spec 047 §15, 2026-12-10), given the backslash before it.
- **A stale run can overwrite a newer report.** A slow or re-run job for an older push updates the comment after the newer push's run did. The header names the head SHA, so a reviewer can tell; the workflow templates (`init`, Spec 043 §7.2) set a concurrency group that cancels older runs of the same PR. Comparing with the PR's current head would need one more API call per run; added if users hit it.
- **Bare commit SHAs** in plain text (7–40 hex digits) still autolink on GitHub and GitLab. They link to a commit of the same repository, so nothing leaves it; not neutralized.
- **Two `check` jobs on one PR** (two workflows in a monorepo) share one marker and overwrite each other's comment. Spec 038 §8 supports one `check` per PR, which may read the results of several jobs (a fan-in job); a per-job marker key is added if users run separate checks.
- **Concurrent runs** can both create a comment, as can a create that timed out after it was stored. The next run updates the newest; the other goes stale. Rare.
- **The `Bot` fallback on GitHub** accepts any bot account's comment with the marker. A bot is an app installed on the repository; whoever controls one can already write there.
- **A busy PR** with over 300 comments after Xping's gets one more Xping comment (§9.2); the older one goes stale.
- **Ignored caps.** A team with 200 blocking findings gets a truncated comment. The summary still counts them all, and the log lists them.

## 18. Conflicts found while writing this spec

- **The breakdown said "delete/resolve when clean".** This spec updates instead (§3, §14); Azure DevOps threads are already created closed. The breakdown entry is updated.
- **Spec 007 §9 and the Spec 051 entry left mention and link neutralization to Spec 051.** Every comment needs it, not only a relayed one, and the acceptance criterion here says so. It is done here (§7); both are updated to point at it.
- **Spec 034 named the Markdown helper `CodeSpans`.** It is `MarkdownText` (§7), since it escapes plain text too. Spec 034's out-of-scope line and the breakdown are updated.
- **XP009's class under test** isn't in the check result. Spec 085 writes it as `classUnderTest` in a context evidence item's `data` (Spec 085 §7.2; read here in §5.3); its breakdown entry says so.
- **Migration plan: "Registration belongs to the PrComment reporter"** (the named `HttpClient`s). The clients take Spec 008's one `HttpClient` instead (§9.3); no registration is needed. The migration plan note is updated.
- **The dialects live in the provider projects**, which `Xping.Reporters` can't reference. They move (§11).

## 19. Implementation phases

On `feat/spec-035-pr-comment`, two phases. Full `check` runs that post come with Spec 038.

| Phase | Branch suffix | Covers | Tests | Depends on |
|---|---|---|---|---|
| 1. Body | `1-body` | §7, §11, §4–§8, §13 | The Reporters tests of §15 | — (Spec 034 in `main` [layout, `CodeSpan`, `hostile-claim.json`] and Spec 007 phases 1–3) |
| 2. Posting | `2-posting` | §9, §10, XPD050, `PrCommentReporter`, `--no-comment` | The provider and CLI tests of §15 | 1 (Spec 008's `ProviderContext`, `ProviderSecrets` and the one `HttpClient`) |
