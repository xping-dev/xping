# Follow-ups

| File | What | Format |
|---|---|---|
| [`backlog.yml`](backlog.yml) | Follow-ups from spec work: valid findings that belong to another spec or a later phase, each with the spec it targets. Added in the PR that found them; picked up when the target spec's phase starts. | `tools/docs/specs/001-spec-runner.md` §9 |

## Drafts for other repositories

Drafts prepared in Phase 5 of [the migration plan](../migration-plan.md). Once a draft is applied to its target, it is deleted here and its row says where it went (repository and commit), as for `docs-repo/` ([Spec 062](../migration/062-legacy-cleanup.md) §4.3).

| Draft | Goes to | Applied by |
|---|---|---|
| [`sdk-dotnet-cleanup.md`](sdk-dotnet-cleanup.md) | xping-dev/sdk-dotnet (old CLI code, package, README sections) | PR in sdk-dotnet, before Spec 061's sdk-dotnet branch starts ([Spec 063](../migration/063-old-product-wind-down.md) F1) |
| [`nuget-deprecation.md`](nuget-deprecation.md) | nuget.org, `Xping.Cli` 1.0.0-rc.1 … rc.8 and `Xping.Sdk.*` 1.0.0-rc | package owner, nuget.org UI ([Spec 063](../migration/063-old-product-wind-down.md) F2, F3) |
| [`sdk-on-xping-session.md`](sdk-on-xping-session.md) | superseded by [Spec 061](../migration/061-session-writer-api.md) | PRs in both repos |
| ~~`docs-repo/`~~ | **moved** to [xping-dev/docs](https://github.com/xping-dev/docs) (`8bec4bc`) | done 2026-11-26 |
| [`action/`](action/) | new public repo `xping-dev/action`: install-only action, [Spec 056](../integrations/056-github-action.md) | copy to the new repo's root |
| [`action-tests/`](action-tests/) | new public repo `xping-dev/action-tests`: the action's tests and lint, [Spec 056](../integrations/056-github-action.md) §9 | copy to the new repo's root |
| [`gitlab-component/`](gitlab-component/) | new public project on gitlab.com | copy to the new project's root |
