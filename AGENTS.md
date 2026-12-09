# AGENTS.md

Instructions for coding agents (and people) working in this repo. Keep it short: only what you can't infer from the code. If something here goes stale, fix it in the same change.

## What this is

`xping` is an open-source (MIT), CI-native CLI. It detects when tests are weakened (assertions removed, timeouts loosened, tests skipped, class under test mocked) and backs findings with execution history stored in the customer's own repo. Source of truth for requirements: `docs/specs/xping-redesign-prespec.md`. Migration status: `docs/specs/migration-plan.md`. Specs: index in `docs/specs/work-breakdown.md`; each spec's file is `docs/specs/<section>/NNN-name.md`.

Nothing is released yet. There is no compatibility contract: rename, reshape or delete APIs freely. No `[Obsolete]` shims. **Exception:** `schema/*.json` and the files they describe become a public contract at the first release, `2.0.0-beta.1` (additive within a major). Alphas carry no contract. Nothing from the pilot is kept readable: no reader for old SDK session files, no migration. Change the SDK instead.

## Hard rules

- **No data leaves the customer environment.** No Xping service, no telemetry, no outbound calls except to the CI provider's own API and git fetch/push with the repository the job runs for (the checkout's `origin`, Spec 011; the history branch, Spec 026). Never add an HTTP client for anything else. One exception, in `backfill`'s artifact download code only (Spec 055 §7.2, Spec 054 §7.1): a redirect in the provider API's own download response may be followed once, `https` only, to a storage host the provider documents for artifact downloads (the exact hosts are listed in those sections), without the token, under the same caps.
  - This rule governs what the `xping` CLI does at runtime. The install integrations (Specs 056, 057, 058) may also download Xping's own public release and what verifying it needs, from fixed sources only: `xping-dev/xping`'s GitHub releases and the asset storage they redirect to, the pinned, checksummed `gh` from `cli/cli` (057, 058), and the Sigstore and GitHub trust-root (TUF) hosts `gh attestation verify` loads (Q31; hosts in Spec 056 §12 O1, 057 §13, 058 §13). They send no customer data; Spec 056's job token goes only to GitHub (`api.github.com`), its CI provider. The CLI makes none of these calls.
- **Deterministic.** No LLM calls, anywhere.
- **No SDK dependency.** Never reference `Xping.Sdk.*`. The `[TestFingerprint]` attribute is matched by name, not by type.
- **Not Native AOT, not trimmed.** Roslyn relies on reflection.

## Commands

```sh
dotnet build                                          # warnings are errors
dotnet test                                           # Microsoft.Testing.Platform, all projects
dotnet test --project tests/Xping.Core.Tests          # one project
dotnet format --verify-no-changes                     # style check
dotnet run --project src/Xping.Cli -- --help          # run the CLI
dotnet publish src/Xping.Cli -c Release -r osx-arm64  # self-contained single-file binary
```

Before calling a change done: the build is clean and the affected test projects pass.

## Module boundaries

Enforced by `tests/Xping.Cli.IntegrationTests/ModuleBoundaryTests.cs`.

| Project | May reference |
|---|---|
| `Xping.Session` (netstandard2.0, published) | nothing |
| `Xping.Core` | Session |
| `Xping.Evidence`, `Xping.History`, `Xping.Analyzers.*`, `Xping.Reporters`, `Xping.Providers.Abstractions` | Core, Session |
| `Xping.Providers.GitHub` / `GitLab` / `AzureDevOps` | Providers.Abstractions |
| `Xping.Cli` | everything; nothing references it |

`Xping.Session` is consumed by the Xping SDK (netstandard2.0): no newer BCL APIs without a polyfill.

## Code style

Enforced by `.editorconfig` and `Directory.Build.props` (`AnalysisMode=All`, warnings as errors, nullable on). Beyond that:

- Every `.cs` file starts with:
  ```csharp
  // SPDX-License-Identifier: MIT
  // Copyright (c) Xping
  ```
- Package versions live only in `Directory.Packages.props`. A new dependency in a shipped project needs a reason in the PR.
- Public members need XML docs (the build enforces it).
- Comments explain *why*, not *what*.
- Suppress an analyzer only with a comment saying why.
- Unbuilt work is marked `TODO(spec)` with a pointer to what is missing.

## CLI contract

- Exit codes are defined once in `src/Xping.Core/ExitCodes.cs` and documented in `docs/reference/exit-codes.md`. A test keeps them in sync. Never reuse a code for a new meaning.
- Parse errors exit 64, not System.CommandLine's default 1 (1 means "blocked").
- `--format json` output is for agents: stable, documented, versioned.
- `docs/reference/rules/`, `config.md` and `commands.md` are generated. A change to a command, option, rule or config key runs `RegenerateReferenceDocs` (`dotnet test --project tests/Xping.Cli.Tests -- --filter-method "*.RegenerateReferenceDocs" --explicit only`) and commits the pages.

## Tests

- xUnit v3 on Microsoft.Testing.Platform. Test projects mirror `src/` one to one.
- Name tests for the behaviour, as a sentence: `ABadCommandLineIsAUsageError`.
- No network, no real CI environment variables, no sleeps. Fixtures go in `samples/`.

## Workflow

- Branch off `main`. Conventional commits: `feat(cli): …`, `fix(session): …`, `docs: …`, `ci: …`.
- Each spec is built on a feature branch off `main` (`feat/spec-001-session-schema`). If the spec has phases, each phase gets its own branch off the feature branch (`phase/spec-001-session-schema/1-model`; git can't nest a branch under another branch's name) and a PR into the feature branch. The feature branch merges into `main` only when the whole spec is done and its acceptance criteria pass.
- Exception: an `on-hold` spec built interactively may merge into `main` stage by stage, each after human review. Its status stays `on-hold` until every stage is done.
- Every phase PR leaves the feature branch building with its tests passing, so the feature branch is green at every merge and `main` is green when it lands.
- Code that diverges from a spec updates the spec in the same PR.
- Spec files live in `docs/specs/<section>/`, where `<section>` matches the spec's section in `work-breakdown.md`. Write a spec's file only when work on it starts, and link it from its section there. The number is the ID: moving a file never renumbers it. A spec that needs more than one file becomes a folder `NNN-name/` with a `README.md`.
- Never commit secrets, `bin/`, `obj/`, `artifacts/` or `.xping/`.
