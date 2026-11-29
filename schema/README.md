# Schemas

Public, versioned data contracts. Teams query these files directly, so a change to them is a contract change.

| File | `$id` | Status |
|---|---|---|
| [`session.schema.json`](session.schema.json) | `urn:xping:schema:session:v1` | Draft v1 |
| [`history.schema.json`](history.schema.json) | `urn:xping:schema:history:v1` | Draft v1 |

Rules:

- Every document carries `schemaVersion` as `"major.minor"`. Within a major, changes are additive only. Readers refuse a newer major, read a newer minor, and ignore unknown properties and enum values.
- A breaking change is a new major and a new file, and only comes with a CLI major.
- Until the first release these schemas change freely. Files from the pilot SDK (`Xping.Sdk.Core` 1.0.0-rc.x) are not read: a file without a valid `schemaVersion` is invalid input. The SDK is changed to write the current schema instead.
