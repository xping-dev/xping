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
