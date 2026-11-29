# Samples

Fixtures for tests and documentation. Keep them small and realistic.

| File | What it is |
|---|---|
| `.xping.yml` | Sample configuration (format not final, see TODO in the file) |
| `results/basic.junit.xml` | JUnit report: 1 passed, 1 failed, 1 skipped |
| `results/basic.trx` | TRX report with the same three tests |
| `sessions/v1/minimal.json` | Session with required fields only, one passing execution |
| `sessions/v1/full.json` | Every session property at least once. Written byte-for-byte as the writer writes it (a test checks) |
| `sessions/v1/partial.json` | `state: partial`, an imported session with an overridden environment key |
| `sessions/v1/future-minor.json` | `schemaVersion: "1.7"` with unknown properties and enum values. Not schema-valid by design |
| `sessions/v1/future-major.json` | `schemaVersion: "2.0"`, which this version refuses |
| `sessions/invalid/*.json` | Files that are not sessions: truncated, and an integer `schemaVersion`. Each import gives XPD002 |
| `fake-importer/*.lines` | Input for the test-only importer that checks the importer contract (`<fqn> <outcome>` per line). `crlf.lines` keeps CRLF endings (`.gitattributes`) |
| `signatures/<dialect>/*.json` | Golden failure-signature cases (Spec 001 §4, §9), one folder per stack-trace dialect plus `none`. Each is `{ source, input, expected }`; `expected` pins the dialect, hash, quality and the frames read, or is `null` when there is nothing to sign. Python, Node and Ruby traces marked "Captured" came from real runs; the others follow the runners' documented output |
| `signatures/pairs.json` | Failures that must share a signature (`equal`) and failures that must not (`different`) |

Changing a signature fixture's `expected` changes stored history. Do it only with a signature version bump (Spec 001 §4, Versioning).
