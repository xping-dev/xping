# Plan: xping-dev/sdk-dotnet depends on the Xping.Session package

**Superseded by [Spec 061](../migration/061-session-writer-api.md).** That spec holds the public writer API (§3), what the SDK writes (§4), the changes in sdk-dotnet (§9) and the order across the two repositories (§11). The earlier draft of this plan is in git history.

Where each step of the draft went:

| Draft step | Now |
|---|---|
| 1. Public writer API (store facade, `TestIdentityBuilder`, serializer factory) | Spec 061 §3. No public serializer: sessions are written through `SessionDocument` and `LocalSessionStore`. |
| 2. API compatibility checks, schema test | Spec 061 §8. |
| 3. Producer | Spec 061 §4 (`SessionProducer.SdkDotnet`). |
| 3a. `run`, `environment`, `target`, case IDs | Spec 061 §4–§6. |
| 3b. Store location | Spec 061 §7. |
| 4. Publish | Spec 061 §11, open point O1. |
| 5–7. Reference the package, delete copies, keep the attribute | Spec 061 §9. |
| 8. Drop Cloud | Spec 061 §9 step 4 (decided; open point O2). |
| 9. Compatibility tests | Spec 061 §9 step 6, §12. |
