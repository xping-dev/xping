# NuGet deprecation for the old packages

Two deprecations, steps F2 and F3 of [Spec 063](../migration/063-old-product-wind-down.md) (§8 there).

## `Xping.Cli` 1.0.0-rc.1 … 1.0.0-rc.8

Built from xping-dev/sdk-dotnet. Apply at gate R2: the first release in which `xping check` works on GitHub (no version planned: an earlier alpha with stub commands may take `2.0.0-alpha.1`), so the alternative works. An earlier alpha with stub commands is not enough.

nuget.org → Manage package `Xping.Cli` → Deprecation → select every `1.0.0-rc.*` version:

| Field | Value |
|---|---|
| Reason | **Legacy** |
| Alternate package | `Xping.Cli`, the R2 version (or "latest") |
| Custom message | see below |

Custom message (495 characters):

```text
The 1.0.0-rc builds of the xping CLI reported flaky tests from the Xping SDK's local store and Xping Cloud. Xping 2.x is a new CI-native tool that checks pull requests for weakened tests (removed assertions, loosened timeouts, skipped tests, mocked classes under test). It runs entirely in your CI and keeps history in your own repository. It needs no account and sends no data anywhere. Install: dotnet tool install -g Xping.Cli --prerelease. Source and docs: https://github.com/xping-dev/xping
```

Do **not** unlist the rc versions (Q4): people pinned to them keep restoring, and the deprecation warning tells them where to go.

## `Xping.Sdk.*` 1.0.0-rc versions

`Xping.Sdk.Core`, `Xping.Sdk.NUnit`, `Xping.Sdk.XUnit`, `Xping.Sdk.XUnit.V3`, `Xping.Sdk.MSTest`: every `1.0.0-rc.*` version each package lists on nuget.org (read off at F3; the five may not share one list). R3 is versioned outside `1.0.0-rc.*` (Spec 063 §4). Apply at gate R3 (the first SDK release built on `Xping.Session`, Spec 061 §11) and after the Cloud shutdown date TS. The SDK continues; only these versions are deprecated.

| Field | Value |
|---|---|
| Reason | **Legacy** |
| Alternate package | the same package, the R3 version |
| Custom message | see below; replace `<TS>` with the shutdown date |

```text
Xping Cloud closed on <TS>, so Cloud mode in these 1.0.0-rc builds no longer uploads anything, and the new xping CLI does not read the session files they write. Newer versions of the Xping SDK write local test sessions for the xping CLI (https://github.com/xping-dev/xping), which checks pull requests for weakened tests in your own CI. Remove ApiKey, ProjectId and Cloud mode from your configuration when you upgrade.
```

Do not unlist these either.

The unlisted `Xping.Core` 1.0.0-rc1 (old web-testing SDK) stays unlisted. When this repository publishes `Xping.Core` it will be a new 2.x version.
