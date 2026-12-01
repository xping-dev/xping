# History

Xping keeps test execution history in your own repository, on the history branch (default `xping-history`). It holds keys, numbers and failure signatures, never text a test or a machine produced. Contract: [`schema/history.schema.json`](../../schema/history.schema.json). Design: [Spec 006](../specs/foundations/006-history-format.md).

## Layout

```
meta.json                 marks the branch as Xping history
runs/<name>.json          one file per CI job on the default branch, never edited
stats/state.json          compaction state
stats/tests/<xx>.json     per-test stats, 256 shards
```

Other files on the branch are ignored.

## Run files

`xping record` writes one run file per job: `runs/<commitSha>-<runId>-<jobAttempt>-<hash>.json`, where `hash` comes from the environment key, job name and matrix leg. Recording the same job twice gives the same name, so it is never counted twice.

A run file lists only tests that ran. Per test (key and build target):

| Outcome | When |
|---|---|
| `pass` | Every attempt passed. |
| `flaky` | The last attempt passed, an earlier one failed or timed out. |
| `fail` | The last attempt failed or timed out. |

Skipped, not-executed and inconclusive results aren't recorded. Neither are executions whose key two tests share. Retries are listed as `attempts`, with their failure signature.

**Never written:** failure messages (unless the excerpt below is on), stack traces, display names, source files and lines, assemblies, the runner name, custom properties, session IDs.

## Failure message excerpt

Off by default. Turn it on in `.xping.yml`:

```yaml
history:
  failureMessages: excerpt
```

Each failed attempt then keeps an excerpt of its message: secrets redacted, normalized like the failure signature (paths, URIs, GUIDs, numbers, hex and times replaced, lowercased), and cut to 200 characters including a trailing `…`.

Redaction is best effort. It can't know your CI's own masked values, which is why the excerpt is opt-in. Each match becomes `<secret>`; for `key=value` forms only the value. Patterns, in the order applied:

| Pattern | Catches |
|---|---|
| `-----BEGIN [A-Z ]*PRIVATE KEY-----` up to the matching `END` line or end of text | PEM keys |
| `://[^/\s:@]+:[^/\s@]+@` → `://<secret>@` | Credentials in URLs |
| `(?i)\b(bearer\|basic)\s+[A-Za-z0-9._~+/=-]{8,}` | Authorization headers, also after a key (`token: Bearer …`) |
| `(?i)[A-Za-z0-9_]*(password\|passwd\|pwd\|secret\|token\|api[_-]?key\|access[_-]?key\|accountkey\|client[_-]?secret\|sig\|sharedaccesskey)\s*[=:]\s*("[^"]*"\|'[^']*'\|[^\s;,&]+)` | `key=value` secrets, connection strings, prefixed and camelCase names (`DB_PASSWORD=`, `access_token=`, `dbPassword=`) |
| `\bgh[pousr]_[A-Za-z0-9]{36,}\b`, `\bgithub_pat_[A-Za-z0-9_]{20,}` | GitHub tokens |
| `\bgl[a-z]{1,6}-[A-Za-z0-9_-]{20,}` | GitLab tokens |
| `\b(AKIA\|ASIA)[A-Z0-9]{16}\b` | AWS access keys |
| `\beyJ[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]{5,}\.[A-Za-z0-9_-]*` | JWTs |
| `\bxox[abprs]-[A-Za-z0-9-]{10,}` | Slack tokens |
| `[A-Za-z0-9+/_-]{40,}={0,2}` | Long base64-like runs (Azure keys, SAS signatures) |

The list is fixed in code (`Xping.History.Projection.SecretRedaction`). New patterns may be added in a minor release.

TODO(spec 006 phase 3): stats files, the fold, and how to query history.
