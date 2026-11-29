# Diagnostics

Diagnostics say something about Xping's inputs: a file it couldn't read, or part of a file it had to skip. They are not findings. They never block and can't be suppressed. An `error` on an input makes the command exit with code 2 (`InputError`, see [exit codes](exit-codes.md)).

Source: `src/Xping.Core/Diagnostics/DiagnosticCodes.cs`; a test keeps this page and the code in sync. Codes are never reused.

| Code | Name | Severity | When |
|---|---|---|---|
| XPD001 | `InputFormatUnknown` | error | No importer can read the file. |
| XPD002 | `InputUnreadable` | error | Malformed or truncated XML or JSON, an invalid `schemaVersion`, or a file that can't be opened. |
| XPD003 | `SchemaVersionUnsupported` | error | The file's major schema version is newer than this Xping. The message names both versions. |
| XPD004 | `ExecutionSkipped` | warning | One execution is unusable (for example, no test name or an outcome from a newer schema). The rest of the file is read. |
