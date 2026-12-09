---
spec: "062"
status: in-progress
depends_on: []
---

# Spec 062: Legacy Cleanup

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-062-legacy-cleanup). This file says exactly what to delete, reword and tighten, and which leftovers belong to other specs.
> Contract: none. Nothing here reaches a schema, `--format json`, a config file or an exit code. One user-visible change: `--verbose` and error output stop redacting four OAuth field names (§3.4).
> No new diagnostic, exit code, config key, option or schema change. One package upgrade (System.CommandLine 2.0.15 → 3.0.0); no new package.

## 1. Summary

The migration from `sdk-dotnet` and the dashboard (migration plan, Phases 2–3) brought code, comments and build settings shaped by the pilot: Xping Cloud, its login flow, the `report`/`where`/`clear` commands, the SDK's analyzer suppressions. Most of it is already assigned: Spec 060 deletes the triage engine and the store reads, Spec 061 the SDK's copies and the store interface, Spec 008 the old detectors, Spec 034 the Cloud glyphs, Spec 035 `PlainTextDialect` and `IHttpClientFactory`, Spec 058 the Azure DevOps skeleton (§3.6).

This spec covers what nobody owns:

- **Dead code** nothing calls today (§3.2).
- **Wording** that explains code by the pilot (§3.3), and four OAuth names in the secret patterns that only the Cloud login needed and that now redact ordinary words (§3.4).
- **Analyzer settings** copied from `sdk-dotnet` "so migrated code builds unchanged": a blanket `NoWarn` list, and an `.editorconfig` section header that silently scopes seven rules to `Internals/` folders only (§3.1).
- **System.CommandLine** 2.0.15 → 3.0.0 (§3.5).

Each deletion goes with the change that makes the thing dead. Where another spec's deletion leaves something unused (a package, an `InternalsVisibleTo`, a linked test file), that spec now says so (§8). The old CLI's code in `sdk-dotnet` moves to Spec 063 (§4.3), which removes it before Spec 061's sdk-dotnet work starts.

## 2. Conventions

| Term | Meaning |
|---|---|
| Delete | `git rm` the file, or remove the member. No shim, no `[Obsolete]`. |
| Reword | Change a comment or doc text only. No behaviour change. |
| Doomed file | A file another written spec deletes (§3.6). This spec doesn't fix analyzer findings in it; it suppresses them for the file (§3.1.3) and the suppression goes with the file. |
| Provenance header | The `// Copied from xping-dev/<repo>@<sha> <path>` lines under the SPDX header. Not legacy: they record where the code came from (migration plan §2). Kept while the file still derives from the copy. |

## 3. Inventory

Checked against `main` at `53d4ff4`. Every row was looked up with `grep` across `src/`, `tests/`, `docs/` and the build files. Analyzer counts come from a full build with the setting removed and warnings not treated as errors.

### 3.1 Build and analysis settings

#### 3.1.1 `.editorconfig`

The section `[**/Internals/**.cs]` sets `CA1812` to `none`. Every line after it up to the Triage section ("Code Quality Rules": `CA1031` silent, `CA1062` suggestion, `CA1303` silent, `CA1822` suggestion, `CA2007` silent, `IDE0005` warning, `IDE0055` warning) belongs to the same section, so those settings apply to `Internals/` folders only. Elsewhere `IDE0005` (unused `using`) is not enforced at all: `dotnet format --verify-no-changes` doesn't report it either, because its default severity is hidden.

| Item | Verdict |
|---|---|
| `[**/Internals/**.cs]` and its `CA1812` line | Delete. Without it the build reports no `CA1812`: every project with internal types has `InternalsVisibleTo`, which turns `CA1812` off anyway. |
| `CA1031`, `CA1062`, `CA1303`, `CA1822`, `CA2007` relaxations | Delete. With all of them removed the build reports none of these rules (`CA1031` is covered below). |
| `IDE0005`, `IDE0055` at `warning` | Move to `[*.cs]`. `IDE0055` reports nothing new. `IDE0005` reports 48 unused `using` directives today (17 in `src/`, 31 in `tests/`, about half in doomed files). Fix them with `dotnet format --diagnostics IDE0005`, doomed files included: removing a `using` needs no suppression. |
| `[src/Xping.Core/Triage/**.cs]` | Spec 060's (§3.5 there). |

#### 3.1.2 `Directory.Build.props`

`NoWarn` for every project: `1701;1702;CA1010;CA1031;CA1056;CA1710;CA1711;CA1716;CA1848;CA1873`, with the comment "Same suppressions as sdk-dotnet, so migrated code builds unchanged." For test projects: `CA1515;CA1707;CA2007;CA1859;xUnit1051`, with "the tests migrated from sdk-dotnet predate xUnit v3's TestContext cancellation token".

| Rule | Hits today | Verdict |
|---|---|---|
| `1701`, `1702` | — | Keep (SDK defaults for assembly-binding notes). |
| `CA1010`, `CA1710`, `CA1711` | 0 | Delete. |
| `CA1716` | 1, `DurationFormatterTests` | Delete; the file goes (§3.2). |
| `CA1056` | 1, `PullRequestContext` (doomed, Spec 008) | Delete; pragma in the doomed file. |
| `CA1031` | 32 sites. Survivors (4): `XpingApp` (the two top-level handlers, the cancelled one included: its `when` filter doesn't satisfy the rule), `StaticAnalysis` (an analyzer failure makes the file's tests unknown, Spec 018), `SourceLocationLookup` (best-effort PDB read). Doomed (27): `EnvironmentDetector` (15), the three PR detectors and the composite (5), `EnvironmentDetectorTests` (6), `FindingCoordinator` (1, Spec 060). Deleted here (1): `SystemEnvironmentVariableProvider` (§3.2). | Delete from `NoWarn`. Each survivor gets `[SuppressMessage("Design", "CA1031", Justification = "…")]` on the method, saying why every exception is caught there (the comment already in the `catch` is the reason). Later code that catches everything does the same; that is the point. |
| `CA1848`, `CA1873` | 46 and 28. Survivors: in `JsonSessionStore` only the calls in `Write` and `TryReadDocument` (3; the other 6 are in `ReadRecent`, `Summarize`, `ListNewestFirst`, `Delete` and `TryRewriteFile`, which Spec 060 §3.3 deletes), `StoreRetention` (1), `AzureDevOpsVcsProvider` (1), `PullRequestEnvironment` (2; Spec 008 §12.2 keeps it, renamed `ProviderEnvironment`), `VerboseLoggerProviderTests` (6). Doomed: the PR detectors, `EnvironmentDetector`, and the six calls in `JsonSessionStore`'s doomed members. | Delete from `NoWarn`. The 7 surviving calls in `src/` log through `[LoggerMessage]` source-generated methods (the generator ships in `Microsoft.Extensions.Logging.Abstractions`, already referenced, and works for `Xping.Session`'s netstandard2.0 target); the containing classes become `partial`. Messages, levels and event IDs stay as they are. `VerboseLoggerProviderTests` drives `ILogger.LogInformation` on purpose: a file-level suppression with that reason. |
| Test `CA1515`, `CA2007`, `CA1859` | — | Keep, with their reasons (public test classes; no `ConfigureAwait` in tests; internal services called through their interface). The `xUnit1051` comment, the only one naming `sdk-dotnet`, goes with the rule. |
| Test `CA1707` | 272 test names with `_`, 74 outside doomed files. Survivors: the three `*VcsProviderContractTests` (44) and `FailureSiteExtensionsTests`, `TestOutcomeExtensionsTests`, `PullRequestEnvironmentTests` (9; the last is kept by Spec 008 with its helper). Deleted here: `StackFrameLookupTests` (15), `DurationFormatterTests` (9). Doomed (195): every other test file in `Xping.Providers.Abstractions.Tests/Environment` and `/PullRequest`. | Delete from `NoWarn`. Rename survivors to sentences (AGENTS.md, Tests): `IsFailure_FailingOutcome_ReturnsTrue` → `AFailingOutcomeIsAFailure`, and so on. |
| Test `xUnit1051` | 121. Survivors: the three `*VcsProviderContractTests` (42). Doomed: `EnvironmentDetectorTests`, `NoOpEnvironmentDetectorTests`. | Delete from `NoWarn`. Survivors pass `TestContext.Current.CancellationToken`. |
| (new) Test `CS1591` | — | Add, and set `GenerateDocumentationFile` to `true` for test projects. `IDE0005` only runs when the compiler produces documentation; today test projects turn it off, so the build would instead warn that `IDE0005` can't run. Test classes need no XML docs. |

After this, `src/` projects have `NoWarn` `1701;1702` and test projects `CA1515;CA2007;CA1859;CS1591`, each with its reason. The comment no longer mentions `sdk-dotnet`.

#### 3.1.3 Doomed files

A doomed member in a kept file (`JsonSessionStore`'s reads and deletes, Spec 060 §3.3) gets `#pragma warning disable` before it and `restore` after it, with the same comment. A doomed file still in `main` when this spec's phase 2 lands gets one line under its headers: `#pragma warning disable <codes> // Deleted by Spec <NNN> §<n>.`, listing only the codes that fire in it (an unused suppression is itself reported, `IDE0079`). The pragma goes with the file. If the other spec lands first, there is nothing to do. Today the list is: `EnvironmentDetector.cs` (`CA1031`, `CA1848`, `CA1873`), `PullRequestContext.cs` (`CA1056`), `AzureDevOpsPullRequestDetector.cs`, `CompositePullRequestContextDetector.cs`, `GitHubPullRequestDetector.cs`, `GitLabPullRequestDetector.cs` (`CA1031`, `CA1848`, `CA1873`), and in `Xping.Providers.Abstractions.Tests` `EnvironmentDetectorTests.cs` (`CA1031`, `CA1707`, `xUnit1051`), `NoOpEnvironmentDetectorTests.cs` (`CA1707`, `xUnit1051`), `EnvironmentInfoBuilderTests.cs` and every `PullRequest/` test file with underscore names except `PullRequestEnvironmentTests.cs` (`CA1707`), all Spec 008 §12.1; `FindingCoordinator.cs` (`CA1031`, Spec 060 §3.1).

#### 3.1.4 As built (phase 2)

`main` had moved on by the time phase 2 ran. What changed from the counts above:

- No doomed file or doomed `JsonSessionStore` member was left (Specs 008 and 060 deleted them first), so no pragma was added. `PullRequestEnvironment` and `AzureDevOpsVcsProvider` no longer log: the `[LoggerMessage]` survivors in `src/` are 6, in `JsonSessionStore` (5) and `StoreRetention` (1).
- `Xping.Cli` gained about 40 `CA1873` hits after this spec was written. They already go through `[LoggerMessage]`, but pass computed arguments (`Redaction.Scrub(ex.ToString())`, interpolated strings, `Milliseconds(…)`). CA1873 flags a computed argument to a `[LoggerMessage]` method even inside `if (logger.IsEnabled(…))`; it accepts the guard only for the `LoggerExtensions` methods. Each call is now behind an `IsEnabled` check, with the argument computed into a local first. Messages, levels and event IDs are unchanged.
- `CA1711` was not 0: `ReportCounts.SuppressedNew` is renamed `SuppressedInChange`, and the History tests' xUnit collection `ProcessEnvironmentCollection` is renamed `ProcessEnvironmentTests`.
- `xUnit1051` also fired in `FingerprintAddFixtureTests` and `AttributeClassFileTests`; they pass `TestContext.Current.CancellationToken` too. `LogCommandTests` logs through a `[LoggerMessage]` method.
- With documentation generated for test projects, `CS1573` reported `HistorySizeGenerator`'s record, which documented one parameter of many; the note moved into its summary.
- The `catch (Exception)` sites in `Xping.Cli` that already carried a `#pragma warning disable CA1031` with a reason keep it. Only the four survivors without one got `[SuppressMessage]`.

### 3.2 Dead code

| Item | Users today | Verdict |
|---|---|---|
| `src/Shared/DurationFormatter.cs`, `tests/Xping.Session.Tests/Shared/DurationFormatterTests.cs` | None. It formatted the old `report`'s "(+10s overhead)". | Delete. |
| `Xping.Session/Diagnostics/StackFrameLookup.cs`: `Frames`, `FirstMatch`, `Shorten`, `DeclaringType`, `Member` and their private helpers | Tests only. They were the SDK adapters' failure-site classification; the SDK keeps its own copy (Spec 061 §3, §9). | Delete. `DeclaredMethod` (and `LastBracketedName`, which it calls) is the only member in use, by `DotNetFrameReader`: it moves there as a private method, and the file goes. Its behaviour stays covered by `StackFrameExtractorTests`' async (`<PlacingAnOrder>d__5.MoveNext`) and lambda (`<>c__DisplayClass4_0.<Place>b__0`) cases. `StackFrameLookupTests` goes. |
| `Xping.Providers.Abstractions/Environment/Internals/SystemEnvironmentVariableProvider.cs` | None: the CLI registers `Hosting/ProcessEnvironment` for `IEnvironmentVariableProvider`. Nothing reported it because the project has `InternalsVisibleTo`. | Delete. `IEnvironmentVariableProvider` stays (Spec 008 §12.2). |
| `src/Shared/ArgumentValidation.cs` | One call: `EnvironmentInfoBuilder` (`properties.RequireNotNull()`, through `Xping.Session`'s `InternalsVisibleTo`). | Delete. That call becomes `ArgumentNullException.ThrowIfNull(properties)` (`Xping.Providers.Abstractions` is net10.0); the file is doomed anyway (Spec 008). |
| `src/Shared/Polyfills/CallerArgumentExpressionAttribute.cs` | Only `ArgumentValidation`. | Delete with it. The other polyfills are used by the compiler (`init`, `required`, nullability attributes) and stay. |

Members of the kept `Xping.Session/Diagnostics` files are all in use: `StackFrameExtractor`, `MessageNormaliser` (signatures, Spec 006's excerpt), `FrameworkNamespaces` and the dialect readers (signatures), `RepositoryRoot` and `SourceLocationLookup` (public SDK API, Spec 061).

### 3.3 Wording

| Where | Today | Reword to |
|---|---|---|
| `Xping.Cli/Hosting/CancelKeyHandler.cs` remarks | `login` closes its listener; `report`, `where` and `clear` never look at the token; the `clear` prompt. | The rule without the old commands: a command that watches the token enters a cooperative section and stops cleanly (`check` and `backfill` exit 130 this way, Specs 038 and 052); for any other command, and for a second press, the process ends. |
| `Xping.Cli/Hosting/VerboseLoggerProvider.cs` remarks | "a `--json` document" | "`--format json` output". |
| `tests/Xping.Cli.Tests/Hosting/VerboseLoggerProviderTests.cs` | Categories `Xping.Cli.Auth`, `Xping.Sdk.Core.Uploader`; `MessagesAndExceptionsAreScrubbed` logs `sent code={Code}` and expects it redacted, which §3.4 stops. | `Xping.Cli.Commands` for the CLI's own category, and `Xping.History` for one outside `Xping.Cli.*`. The scrub test logs `sent token={Token}` instead. |
| `Xping.Cli/Hosting/Redaction.cs` header and pattern comments | "the rest of Auth/ is not migrated"; "a token response body, or the stored credential record … (IXpingSerializer writes camelCase)"; the look-behind explained with `code=` against `error_code=`. | The provenance line stays; "Auth/" and the credential record go; the look-behind example becomes `token=` against the unlisted `csrf_token=`. The `TODO(spec)` is Spec 008 §7's. If Spec 007 phase 1 has moved the patterns to `SecretScrubber`, reword there. |
| `Directory.Build.props` comments | "Same suppressions as sdk-dotnet…", "the tests migrated from sdk-dotnet…" | §3.1.2. |
| `Xping.Session/SessionSchema.cs`, `Serialization/SessionDocument.cs`, `docs/reference/diagnostics.md` (XPD003), `schema/README.md` | "the pilot SDK's files", "the pilot's `0.1`". | Name what a reader can check: files written by `Xping.Sdk.*` 1.0.0-rc packages (no `schemaVersion`, or `0.1`). "Pilot" is internal vocabulary; these texts are read by SDK users. |
| `Xping.Providers.Abstractions/Comments/VcsCredential.cs` ("The dashboard's version also carried a kind…"), `Xping.Providers.AzureDevOps/AzureDevOpsCommentOptions.cs` ("Replaces the dashboard's `PrReportOptions.AzureDevOps` section") | Explained by the dashboard's types. | What the type is for here. Both types survive Spec 035. |
| `tests/Xping.Session.Tests/Store/LocalStorePathResolverTests.cs` comment on `WithoutARepositoryTheSdkAndTheCliShareTheProjectsFallback` | "`xping report` and `xping where` never found what the SDK wrote". | "the CLI never found what the SDK wrote" (Spec 022 reads the store). |
| `docs/specs/migration-plan.md` Phase 3 follow-up ("Many migrated comments still explain choices in terms of Xping Cloud") and the System.CommandLine deviation ("Upgrade separately") | Open notes. | The Cloud-era follow-up points here. The System.CommandLine deviation row is removed once the 3.0.0 upgrade (§3.5) lands: it is no longer a deviation. |

Comments that name Xping Cloud, the Portal or the dashboard in doomed files (`EnvironmentDetector`, the PR detectors, `EnvironmentDetectorOptions`, `EnvironmentInfoBuilder`, `PlainTextDialect`, `ICiProviderAdapter`'s `TODO(spec)`, `LocalAnalysisConstants`, `Severity`, `EvidenceLevelResolverTests`, `ReportGlyphs.NotEqual`) are not reworded: their files or members go (§3.6). Generic uses of "report" (a test framework's report, a JUnit report) are not pilot wording and stay.

### 3.4 Secret patterns

`Redaction` (or `SecretScrubber`, if Spec 007 phase 1 has landed) carries the Cloud login's OAuth fields in its form-field and JSON-member patterns: `code`, `state`, `device_code`, `code_verifier`, and the camelCase `deviceCode`, `codeVerifier` of the stored credential record. The CLI has no OAuth flow, and two of them are ordinary words: `code=2` in a message is redacted today, and so would `"state": "cancelled"` be in a quoted capture summary (Spec 080 §5.2).

| Item | Verdict |
|---|---|
| `code`, `state`, `device_code`, `code_verifier`, `deviceCode`, `codeVerifier` | Delete from both patterns. |
| `token`, `access_token`, `refresh_token`, `id_token`, `client_secret` and their camelCase forms, `Authorization` and `X-API-Key` headers, JWTs, registered values | Keep: generic secret shapes, cheap to keep. |
| `RedactionTests` | Drop the Cloud examples (`xpg_live_…` keys, `client_id=xping-cli`, `/callback?code=`, the "stored record" test name; the dotted-name case `Xping.Cli.Auth failed in System.Net.Http` becomes `Xping.Cli.Commands failed in System.Net.Http`); keep one case per kept pattern; add `ExitCodesAndStatesAreNotSecrets` (`code=2`, `"state": "cancelled"` are kept). |

### 3.5 System.CommandLine

`Directory.Packages.props` pins 2.0.15 (migration plan: "written against 2.0. Upgrade separately"). 3.0.0 (published 2026-11-10) targets net10.0 with no dependencies. Checked: with 3.0.0 the solution builds clean and `Xping.Cli.Tests` (130) and `Xping.Cli.IntegrationTests` (46) pass unchanged.

| Item | Verdict |
|---|---|
| `System.CommandLine` | 3.0.0. Do it before the command specs (038–044, 052, 080, 083, 084) add their options, so none is written twice. The behaviours `XpingApp` depends on stay pinned by the existing tests: parse errors exit 64 with a scrubbed message, `--version` prints SemVer without build metadata, no arguments or bare `help` shows help and exits 64, the parser installs no Ctrl+C handler (`ProcessTerminationTimeout = null`) and no default exception handler. |
| `.github/dependabot.yml` | Its `System.*` major-update ignore (meant for runtime-line packages) also hid System.CommandLine majors. Narrow it, and the `microsoft-extensions` group's `System.*` pattern, to `System.Text.Json` and `System.Reflection.Metadata`, the `System.*` packages that follow the .NET 10 line; keep `Microsoft.Extensions.*`. System.CommandLine then gets its own PRs, majors included. |

### 3.6 Owned by other specs

Not done here. Listed so nobody does them twice, and so §5's sweep knows what may still be in `main`.

| Leftover | Owner |
|---|---|
| `Xping.Core/Triage`, ten statistics helpers, the store's reads, `ReportWindow`, `LocalSessionStoreFactory`, the Triage `.editorconfig` section, the Windows performance filter | Spec 060 |
| `ILocalSessionStore`, `SourceLocationLookup.Relativize` (and its "uploading" remark), `AssemblyDebugInfo.RepositoryRoot`, the SDK's copies and its Cloud uploader (in `sdk-dotnet`) | Spec 061 |
| `EnvironmentDetector` and friends, `PullRequest/*`, the second `CiProvider`, the adapters' "Phase 3 migration" `TODO(spec)`s, `Redaction`'s CI token shapes | Spec 008 |
| `Redaction` patterns → `SecretScrubber`, placeholder `[redacted]` → `<secret>`, Spec 006's `SecretRedaction` merged | Spec 007 |
| `ReportGlyphs`/`TerminalText` moved, Cloud-era glyphs removed | Spec 034 |
| `PlainTextDialect` ("the Portal"), `IHttpClientFactory`, dialects moved, `DeleteCommentAsync` | Spec 035 |
| `integrations/azure-devops/` skeleton and its README row | Spec 058 (phase 1) |
| `followups/action/`, `followups/gitlab-component/` rewritten | Specs 056, 057 |
| `Commands/*` `TODO(spec)` stubs and `NotImplemented` calls | Each command's spec (§4.2) |
| `xping-dev/sdk-dotnet`'s old CLI (`followups/sdk-dotnet-cleanup.md`), `Xping.Cli` 1.0.0-rc deprecation, app.xping.io and the rest of the old product | Spec 063 |

### 3.7 Kept on purpose

| Item | Why |
|---|---|
| Provenance headers | §2. |
| `NoCloudDependencyTests` | The guard for the first hard rule; its host pattern names the old Cloud hosts on purpose. |
| `CancelKeyHandler.EnterCooperative` | Unused today, needed by every command that exits 130 (Specs 038, 052). |
| AwesomeAssertions | In use. Moq goes with its last user (Spec 008, §8). WireMock.Net, NSubstitute and the `Humanizer` pin that resolved a WireMock/JsonSchema.Net conflict went with Spec 035 §16: the provider client tests use a fake HTTP handler. |
| Codecov upload in `ci.yml` | The repository's own CI, not the product: the hard rule is about the customer's environment. |
| `docs/specs/provenance/` commit maps | History of the extraction. |
| New-product types not yet used outside their tests (`InMemoryHistoryStore`, `RunProjection`, the facts model, `IRule`, …) | Built ahead of their consumers by Specs 003–006; not legacy. |

## 4. Rules for later work

### 4.1 Delete with the change that makes it dead

A spec whose deletion leaves a package, an `InternalsVisibleTo`, a linked file, a `NoWarn` entry or a polyfill without a user removes it in the same PR. `AnalysisMode=All` doesn't catch these: an unused `PackageReference`, `InternalsVisibleTo` or `<Compile Include>` link builds fine, and `CA1812` is off in every assembly with `InternalsVisibleTo`. §8 lists the ones found for Specs 008, 035 and 060.

### 4.2 Exit code 69

`NotImplemented` (exit 69) exists for command stubs. Each command spec removes its own `NotImplemented.Report` call. The spec that removes the last one also deletes `Commands/NotImplemented.cs` and retires 69: the constant goes from `ExitCodes`, `docs/reference/exit-codes.md` moves it to a "Retired codes, never reused" list, and the sync test checks that no live code uses a retired value. Tests that need "a command still not implemented" (`VerboseIsAcceptedOnEveryCommand`, Spec 042 §13) switch to a real command. O1 asks whether to retire 69 or keep it for future stubs.

### 4.3 Drafts for other repositories

A draft in `docs/specs/followups/` is deleted from this repository once applied to its target, and its row in `followups/README.md` says where it went (repository and commit), as `docs-repo/` already does. Applied by: Spec 056 (`action/`, `action-tests/`), Spec 057 (`gitlab-component/`), Spec 058 (`azure-devops-task/`), Spec 063 (`sdk-dotnet-cleanup.md`, `nuget-deprecation.md`). `sdk-on-xping-session.md` is deleted when Spec 061 is done: it only points at Spec 061. The rule is stated in `followups/README.md`, which each of these specs edits when it applies its draft; their own files are not changed here (§8).

## 5. Tests

Nothing new beyond `ExitCodesAndStatesAreNotSecrets` (§3.4) and the renamed tests. Done when:

- `dotnet build` is clean, `dotnet format --verify-no-changes` passes, `dotnet test` passes for every project.
- `Directory.Build.props`: `NoWarn` is `1701;1702` for `src/` and `CA1515;CA2007;CA1859;CS1591` for tests, each with a reason that doesn't name `sdk-dotnet`. `.editorconfig` has no `Internals` section, and `IDE0005` is a warning for every `.cs` file.
- `grep -rn "DurationFormatter\|StackFrameLookup\|SystemEnvironmentVariableProvider\|ArgumentValidation\|CallerArgumentExpression" src tests --include='*.cs' --include='*.csproj'` finds nothing.
- `grep -rniE "xping cloud|\bportal\b|dashboard|xping (report|where|clear)|xping\.cli\.auth|uploader|xpg_live|device_?code|code_?verifier|the pilot" src tests --include='*.cs'` finds only provenance headers (`Copied from` or `Adapted from xping-dev/dashboard@…`), `NoCloudDependencyTests`, the CI log section's `Xping report: <outcome>` title and its tests (Spec 036 §7.3: the current product's wording, not the old `report` command), and files §3.6 assigns to a spec not yet in `main`. `grep -rni "pilot" docs/reference schema --include='*.md'` finds nothing.
- `Directory.Packages.props` has System.CommandLine 3.0.x.

## 6. Decisions

| Question | Decision |
|---|---|
| Fix analyzer findings in code another spec deletes? | No. Suppress per file with the spec's name (§3.1.3); the line goes with the file. Fixing 15 catch-alls in `EnvironmentDetector` that Spec 008 deletes is wasted work, and keeping the global `NoWarn` until then lets new code in the meantime grow the same findings. |
| `CA1031`: global suppression or per site? | Per site, with a reason. Four deliberate catch-alls survive, in three files; a later spec that adds one (Spec 018's rule isolation) writes its reason too. |
| `CA1848`/`CA1873`: suppress or `[LoggerMessage]`? | `[LoggerMessage]`: 6 surviving calls in `src/` (§3.1.4), the analyzer's own fix, and it works on netstandard2.0. Tests keep a scoped suppression. |
| `IDE0005` in tests? | Yes, with documentation generation on and `CS1591` off. The build showed no other documentation warning in tests. |
| Drop the OAuth field names? | Yes (§3.4). No flow produces them, and `code`/`state` over-redact. Token and secret names stay. |
| System.CommandLine 3.0 now or later? | Now: it's a drop-in today, and every command spec adds options to the tree. |
| The sdk-dotnet cleanup (breakdown scope) | Moved to Spec 063, with the rest of the old product's cross-repo steps. It lands before Spec 061's sdk-dotnet work (Spec 063 §9), not with this spec's feature branch. |
| Provenance headers | Kept (§2). |
| Delete the `samples/` or `docs/specs/provenance/` history | No. Samples are the new product's; the commit maps are history. |

## 7. Risks

- **Merge conflicts with Specs 060, 061 and 008** in `JsonSessionStore` (logging), the store and the detectors (pragmas, `using`s). Mechanical; whichever lands second rebases. Phase 2 lists the doomed files as they are in `main` when it starts.
- **A pragma in a doomed file that survives.** If Spec 008 or 060 changes its plan and keeps a file, its pragma names a deletion that won't happen. §5's sweep and the pragma's spec reference make it visible.
- **System.CommandLine 3.0 behaviour not covered by tests** (help layout, response files, suggestions). Spec 046 renders help from the tree and adds goldens; until then help output is checked by `XpingAppTests` only.
- **Fewer redacted words.** A secret in a field literally named `code` or `state` is no longer masked. The CLI handles no such secret; registered values (`Redaction.AddSecret`) are still masked wherever they appear.

## 8. Conflicts found while writing this spec

- **Breakdown scope.** "Delete unused `Session/Diagnostics` stack-frame code" is only `StackFrameLookup`'s unused members (§3.2); the rest is in use. The sdk-dotnet cleanup moves to Spec 063 (§6). Both entries are updated.
- **Spec 008 §12.1** deletes the last users of Moq (`Xping.Providers.Abstractions.Tests` `Environment/` and `PullRequest/`) and of `Xping.Session`'s `InternalsVisibleTo` for `Xping.Providers.Abstractions` and its tests (`IXpingSerializer`, through the detectors and `GitHubEventPayload`). A row now removes them: the package, its `Directory.Packages.props` pin and the `Moq` entry of dependabot's `test` group; each `InternalsVisibleTo` whose removal still builds.
- **Spec 035 §16** replaces `IHttpClientFactory` with `HttpClient` in the three clients, which leaves `Microsoft.Extensions.Http` without a user. Its row now removes the package from the three provider projects and `Directory.Packages.props`.
- **Spec 060 §3.5** deletes `FailureModeProviderTests`, the only user in `Xping.Core.Tests` of `RealFailureSamples.cs`, which `Xping.Core.Tests.csproj` links from `Xping.Session.Tests`. A row now removes the link.
- **Spec 063** gains the sdk-dotnet cleanup and the deletion of its two drafts once applied (§4.3).
- **Not edited here:** Specs 056, 057, 058 and 061 (their drafts' deletion, §4.3; the rule is in `followups/README.md`) and the command specs (§4.2: edited once O1 is decided, by the spec that removes the last stub; Spec 042 §13's `VerboseIsAcceptedOnEveryCommand` note then changes too).
- **Migration plan**: the Cloud-era comments follow-up points here; the System.CommandLine deviation row is removed once the upgrade lands; `followups/README.md` states §4.3 and names Spec 063 for `sdk-dotnet-cleanup.md`.

## 9. Open points

- **O1. Exit code 69 after the last stub.** Recommended: retire it (§4.2): a documented code nothing returns misleads scripts, and a later unfinished command can stay hidden instead of shipping as a stub. The alternative keeps `NotImplemented` for future stubs; then §4.2 does nothing.

## 10. Implementation phases

Feature branch `feat/spec-062-legacy-cleanup`. No phase depends on another spec. Phase 2 starts after phase 1 is merged into the feature branch: tightening `NoWarn` fires on files phase 1 deletes. Phase 3 can run in parallel with either.

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Dead code and wording | `1-dead-code` | §3.2, §3.3, §3.4. | Build, format and tests green; §5's first grep finds nothing. | — |
| 2. Analysis settings | `2-analysis` | §3.1: `.editorconfig`, `NoWarn`, `CA1031` reasons, `[LoggerMessage]`, test renames and cancellation tokens, doomed-file pragmas as of `main` at the time. | Build, format and tests green with the §5 settings. | 1 |
| 3. System.CommandLine | `3-commandline` | §3.5. | Build and tests green on 3.0.x; dependabot narrowed. | — (alongside 1 or 2) |

The feature branch merges into `main` when §5 holds in full.
