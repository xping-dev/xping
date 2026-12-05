### ⚠️ Xping: passed with warnings

**1 warning.**

<sub>Pull request #218 in `acme/orders`. Head `c3d4e5f` (`perf/batch-timeout`) against `main` `4f1c2a9`. 1 file changed, 1 of them a test. Results: 1 file, 412 executions. History: 412 runs.</sub>

#### ⚠️ Warnings (1)

**XP002 Timeout loosened**

⚠️ `Acme.Orders.Tests.OrderServiceTests.OrderService_ProcessesBatch_Under250ms` in `tests/Acme.Orders.Tests/OrderServiceTests.cs:13`<br>
Timeout raised 8× \(250 ms → 2000 ms\); p99 236 ms over the last 100 of 412 runs; runner 1\.⁠7× slower:⁠ re\-⁠run, don't change the test\.⁠

- Timeout raised from 250 ms to 2000 ms \(8×\)\.⁠
- p99 236 ms over the last 100 of 412 runs on `main`\.⁠
- This run's runner was 1\.⁠7× slower than usual \(median of 120 tests\)\.⁠
- The old limit cleared p99 on `main`, and this runner was 1\.⁠7× slower:⁠ re\-⁠run, don't change the test\.⁠

<sub>To suppress: add `xping:ignore XP002: <why>` to the test.</sub>

<sub>Xping 0\.⁠4\.⁠0\+9a8b7c6 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
