# Re-run samples

Fixtures for Spec 081 (`docs/specs/core/081-rerun-commands.md`). `<case>.request.json` and `<case>.plan.json` are the planner's goldens; `xunit-v3/` is the project its integration tests run (Spec 081 §12).

## Recorded runs

Run by hand once, on 2026-12-10, since they need packages the repository doesn't restore. Image `mcr.microsoft.com/dotnet/sdk:10.0.404` (`sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff`, linux-arm64), SDK 10.0.404. Each loop ran the command, imported its results, planned a re-run of every failed test with `RerunPlanner`, ran the plan and imported its results. `<f>` is a results directory; `<filter>` is `FullyQualifiedName=<name>` per method, joined by `|`.

Each project had a pass, an assertion failure, a parameterized test with one failing case and a nested class's failure. xUnit added an inherited test. NUnit added a generic test method, fixtures with one and two type arguments, and one with constructor arguments, `Args(1,"a b")`.

Versions: xunit.v3 4.0.3 (xunit.runner.visualstudio 4.0.1 under VSTest), MSTest 4.5.3, NUnit 4.6.1 with NUnit3TestAdapter 6.3.1, Microsoft.NET.Test.Sdk 18.12.0, Microsoft.Testing.Extensions.TrxReport 2.5.3.

### Microsoft.Testing.Platform

| Project | Re-run | Outcome |
|---|---|---|
| **Mixed solution**: xUnit and MSTest, `dotnet test --solution Mixed.slnx` | A: `--no-build --filter <filter> --report-trx --results-directory <f>/1` | Exit 1. The three failed MSTest tests (and the passing case of one); nothing from xUnit |
| | B: `--no-build --filter-method <names> --report-xunit-junit --results-directory <f>/2` | Exit 1. The four failed xUnit tests (and the passing case of one); nothing from MSTest. So each failing test ran in exactly one invocation |
| NUnit with TrxReport (`EnableNUnitRunner`) | A | Exit 2. All seven failed tests |
| | B | Exit 5, nothing ran |
| xUnit with TrxReport | A and B | Exit 2 twice: both ran all four failed tests. Costs time only (Spec 081 §6) |
| xUnit, net10.0 and net9.0 | A | Exit 5, nothing ran |
| | B | Exit 2. All four tests in both targets, one JUnit file per target |
| All five in one solution | A and B | Every failed test ran. Four JUnit files written by parallel applications kept apart |

- The mixed solution's first run was one `dotnet test --project` per project: `--report-trx` and `--report-xunit-junit` on one command make each application reject the other's option.
- An unknown option: exit 5 before any test runs. A filter that matches nothing: exit 8.
- TRX names are `<project>_<target>_<arch>.trx`. xUnit's JUnit names are `<user>_<machine>_<timestamp>.junit.xml`, apart only by microseconds: no collision seen, none ruled out.
- MSTest's package brings TrxReport.

### VSTest

| Project | Outcome of the re-run (`--no-build --filter <filter> --logger trx --results-directory <f>/1`) |
|---|---|
| xUnit, net10.0 and net9.0 | Exit 1. All four failed tests in both targets |
| MSTest | Exit 1. All three failed tests |
| NUnit | Exit 1. All seven failed tests, `Two<Int32,String>` (sent as `%2C`) and `Args(1,"a b")` (sent as `%2C` and `%22`) included |
| The three in one solution, in parallel | Exit 1. Every failed test; four TRX files |
| NUnit as `V.NUnit.dll` | Exit 1. All seven, with the filter not encoded |

The first runs had `-- RunConfiguration.TreatNoTestsAsError=true RunConfiguration.ResultsDirectory=<f>`.

- **`FullyQualifiedName=<name>` selects every case** of a parameterized method in all three frameworks, and NUnit's generic method `Gen<T>`.
- **`FullyQualifiedName~<name>\(` breaks NUnit.** Its adapter parses the filter itself: an unbalanced `\(` ends the run under MTP (`TestFilterParserException: Unexpected Eof`, no tests) and VSTest (`Insufficient memory to continue the execution of the program`, no tests). So the planner doesn't send it.
- **Fixture arguments that crash NUnit's parser**: `CharArgs('(')`, `CharArgs(')')` and `QuoteArgs("a\"b")`, under VSTest and MTP (exit 7). Planned in batches of their own, they alone show as not re-run; `Args(1,"a b")` and every other test re-ran. Run after the table above, with those fixtures added to the NUnit project.
- **MSBuild encoding**: a raw `"` is an MSBuild error (MSB4177); `%22` works. A raw `,` worked too, and so does `%2C`. Given a `.dll`, `%2C` matches nothing.
- **Results directory**: `--results-directory` wins over a `.runsettings` file's; `-- RunConfiguration.ResultsDirectory=` wins over `--results-directory`.
- **TRX names**: `<user>_<machine>_<second>_<target>.trx`. Projects of one solution that finished in the same second got `[1]`, `[2]` (five runs).
- **MTP through VSTest's bridge** (`TestingPlatformDotnetTestSupport`, MSTest and xUnit): the SDK refuses to run it (`Testing with VSTest target is no longer supported by Microsoft.Testing.Platform on .NET 10 SDK and later`), so there is nothing to re-run. Older SDKs were not tried.

### `global.json`

`test.runner` is matched without case, the names `test` and `runner` with case (`TEST` gives VSTest). Comments and a byte-order mark are read. A trailing comma, a duplicate name, broken JSON or an unknown runner makes every `dotnet` command fail.
