# Diagnostics

Diagnostics say something about Xping's inputs: a file it couldn't read, part of a file it had to skip, or tests it can only key coarsely. They are not findings. They never block and can't be suppressed. An `error` on an input makes the command exit with code 2 (`InputError`, see [exit codes](exit-codes.md)).

Source: `src/Xping.Core/Diagnostics/DiagnosticCodes.cs`; a test keeps this page and the code in sync. Codes are never reused.

| Code | Name | Severity | When |
|---|---|---|---|
| XPD001 | `InputFormatUnknown` | error | No importer can read the file. |
| XPD002 | `InputUnreadable` | error | Malformed or truncated XML or JSON, an invalid `schemaVersion`, or a file that can't be opened. |
| XPD003 | `SchemaVersionUnsupported` | error | The file's major schema version is newer than this Xping. The message names both versions. |
| XPD004 | `ExecutionSkipped` | warning | One execution is unusable (for example, no test name or an outcome from a newer schema). The rest of the file is read. |
| XPD005 | `TestsWithoutFingerprint` | info | Once per imported file: N tests have no fingerprint and are keyed by their name, so a rename starts a new history. Names the first five. |
| XPD006 | `CaseIdUnsafe` | warning | Once per method whose cases can't be told apart: a display name cut short, an argument shown only as its type name, an unbalanced argument list, or two cases that printed alike. All its cases share one history; when even that can't split them, they get none. Names the test, the reason and an example display name. |
| XPD007 | `FingerprintConflict` | warning | A test's fingerprint markers disagree (an attribute and a `// xping:fp` comment, or two comments, with different values). Names the file and line and which value was kept. |
| XPD008 | `FileNotAnalyzed` | warning | One side of a changed test file wasn't analyzed (it doesn't parse, it is over the file cap or too large, no analyzer reads its language, or the analyzer failed). Names the file, the side and the reason. Its tests get no findings. |
