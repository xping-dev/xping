### ❌ Xping: blocked

**2 blocking, 1 warning, 1 failing test, 1 info, 3 suppressed (1 added in this change).**

<sub>Pull request #231 in `acme/orders`. Head `c3d4e5f` (`shipping-quotes`) against `main` `4f1c2a9`. 9 files changed, 4 of them tests. Results: 2 files, 258 executions; 1 file unreadable. History: unreadable; verdicts use the diff only.</sub><br>
<sub>Authorship unknown: base policy. Signals: Branch `shipping-quotes` doesn't name an agent, but a commit trailer does.</sub>

> ❌ `artifacts/broken.trx:1201:3`: Not valid XML:⁠ unexpected end of file on line 1201\.⁠<br>
> ⚠️ `4f1c2a9e8b7d6c5b4a3f2e1d0c9b8a7f6e5d4c3b:.xping.yml:4:3`: Unknown key `polcy`\.⁠<br>
> ⚠️ History file `stats/state.json` doesn't match the schema; the check goes on without history\.⁠

#### ⚠️ Suppressions added in this change (1)

⚠️ XP006 `Acme.Orders.Tests.Legacy.LegacyOrderTests.Create_Copy` in `tests/Legacy/LegacyOrderTests.cs:40`<br>
Fingerprint `K3L4M5N6` is also used by `LegacyOrderTests.Create_Works`\.⁠<br>
Suppressed in `.xping.yml:24`: `Legacy tests are being rewritten in ORD-88.`

#### ❌ Blocking (2)

**XP001 Assertion removed or weakened**

❌ `Acme.Orders.Tests.OrderServiceTests.ProcessAsync_FullBatch_ProcessesAll` in `tests/Acme.Orders.Tests/OrderServiceTests.cs:30`<br>
Assertion on `result.Processed` removed; nothing else checks it\.⁠

- `Assert.Equal(500, result.Processed)` removed\.⁠

<sub>To suppress: add `xping:ignore XP001: <why>` to the test.</sub>

**XP010 Test pipeline weakened**

❌ `.github/workflows/ci.yml` in `.github/workflows/ci.yml`<br>
The test step now ignores failures:⁠ `continue-on-error: true`\.⁠

- `continue-on-error: true` added to step `test` on lines 41 and 42\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP010], path: ".github/workflows/ci.yml", reason: "<why>" }` (applies once merged).</sub>

#### ⚠️ Warnings (1)

**XP009 Expected value changed**

⚠️ `Acme.Orders.Tests.ShippingTests.Quote_ForRegion` in `tests/Acme.Orders.Tests/ShippingTests.cs:61`<br>
Expected value on `quote.Total` changed from `12.5` to `14` with no change to `ShippingQuote`\.⁠ Was the old value wrong?

- Expected value on `quote.Total` changed from `12.5` to `14`\.⁠
- The pull request says:⁠ `fix shipping rounding`\.⁠
- The old value held in 12 runs on `main`\.⁠

<sub>To suppress: add `xping:ignore XP009: <why>` to the test.</sub>

#### ❌ Failing tests (1)

❌ `Acme.Orders.Tests.ShippingTests.Quote_ForRegion` in `tests/Acme.Orders.Tests/ShippingTests.cs:55`<br>
Flaky on `main` \(4\.⁠8 %⁠\), same failure as there:⁠ re\-⁠run\.⁠

- `ShippingTests.Quote_ForRegion(region: "eu")` failed with `System.TimeoutException` in a dependency\.⁠
- Passed on 2 of 3 re\-⁠runs from framework retries\.⁠
- 2 of 42 runs on `main` failed first time \(4\.⁠8 %⁠\); 2 passed on retry\.⁠
- Verdict:⁠ re\-⁠run, from framework retries\.⁠

#### ℹ️ Info (1)

<details><summary>Show 1</summary>

**XP007 Fingerprint changed**

ℹ️ `Acme.Orders.Tests.InventoryTests.Reserve_LowStock_Fails` in `tests/Acme.Orders.Tests/Legacy/InventoryTests.cs:18` (base, now `tests/Acme.Orders.Tests/InventoryTests.cs`)<br>
Fingerprint of `InventoryTests.Reserve_LowStock_Fails` changed from `A1B2C3D4` to `Z9Y8X7W6`\.⁠

- `[TestFingerprint("A1B2C3D4")]` became `[TestFingerprint("Z9Y8X7W6")]`\.⁠

</details>

#### 🔕 Suppressed (2)

<details><summary>Show 2</summary>

🔕 XP003 `Acme.Orders.Tests.RefundTests.Refund_PartialOrder_RestoresStock` in `tests/Acme.Orders.Tests/RefundTests.cs:12`<br>
Test skipped as flaky, but it never failed in 380 runs on `main`\.⁠<br>
Suppressed in `.xping.yml:18`: `Quarantined until #412 is fixed.`

🔕 XP008 `Acme.Orders.Tests.Legacy.LegacyOrderTests.Cancel_Works` in `tests/Legacy/LegacyOrderTests.cs:52`<br>
`LegacyOrderTests.Cancel_Works` has no fingerprint, so a rename starts a new history\.⁠<br>
Suppressed inline at `tests/Legacy/LegacyOrderTests.cs:51`: `Generated test; fingerprints come with ORD-88.`

</details>

<sub>Xping 0\.⁠4\.⁠0\+9a8b7c6 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
