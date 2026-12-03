# Schemas

Public, versioned data contracts. Teams query these files directly, so a change to them is a contract change.

| File | `$id` | Status |
|---|---|---|
| [`session.schema.json`](session.schema.json) | `urn:xping:schema:session:v1` | v1.0 (Spec 001), unreleased |
| [`history.schema.json`](history.schema.json) | `urn:xping:schema:history:v1` | v1.0 (Spec 006), unreleased. One schema for the four files on the history branch (`kind`: `meta`, `run`, `state`, `shard`); embedded in `Xping.History`, which validates every file it reads |
| [`check-result.schema.json`](check-result.schema.json) | `urn:xping:schema:check-result:v1` | v1.0 (Spec 007), unreleased. What `xping check --format json` writes and `xping comment --from` reads. Describes exactly what its version writes (closed enums, closed objects); readers of a result follow Spec 007 §9 instead, so a later minor still reads |
| [`config.schema.json`](config.schema.json) | `urn:xping:schema:config:v1` | v1.0 (Spec 005), unreleased. Describes `.xping.yml`; embedded in `Xping.Core` and used to validate it |

Rules:

- Every document carries `schemaVersion` as `"major.minor"`. Within a major, changes are additive only: new optional properties, new enum values. Readers refuse a newer major and read any minor of their own. They ignore unknown properties and read an unknown optional enum value as absent; an unknown value in a required enum is read the cautious way (`session.schema.json`: the execution is skipped, or `state` reads as `partial`; Spec 001 §5. `history.schema.json`: the file is invalid; Spec 006 §4). Unlike the session schema, the history schema leaves its objects open, because readers validate every history file against it and a newer minor's properties must still pass.
- **Config is read strictly**, unlike the data files above: in `.xping.yml` an unknown key is an error unless the file is of a newer minor (then it is a warning and is ignored), and an unknown value of a known key is always an error (Spec 005 §5). A typo must never silently switch blocking off.
- Writers emit the current version only, never write `null` or placeholders, and drop properties marked `x-xping-sensitive` from anything that leaves the machine.
- A breaking change is a new major and a new file, and only comes with a CLI major.
- Until the first release these schemas change freely. Files from the pilot SDK (`Xping.Sdk.Core` 1.0.0-rc.x) are not read: a file without a valid `schemaVersion` is invalid input. The SDK is changed to write the current schema instead.
