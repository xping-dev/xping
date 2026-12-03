# Cleanup in xping-dev/sdk-dotnet

The CLI now lives in xping-dev/xping. sdk-dotnet keeps only the SDK. No README banner: the old CLI has no users to redirect.

Any time, and before Spec 061's sdk-dotnet branch starts (gate S1, [Spec 063](../migration/063-old-product-wind-down.md) §9): the old CLI references `Xping.Sdk.Core`, whose model and store that branch deletes. One PR in sdk-dotnet:
- **`src/Xping.Cli`, `tests/Xping.Cli.Tests`:** delete. The code continues in xping-dev/xping with its history.
- **`nuspec/README.Cli.md`** and any packing of `Xping.Cli` in `release.yml`: delete, so sdk-dotnet can no longer publish `Xping.Cli`.
- **README:** remove the "CLI commands" section and the CLI parts of "Two ways to run Xping"; link xping-dev/xping instead.
