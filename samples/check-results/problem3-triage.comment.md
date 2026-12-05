<!-- xping:check -->
### ✅ Xping: passed

**2 failing tests.**

<sub>Head `9a8b7c6` (`feature/loyalty-discount`) against `origin/main` `4f1c2a9`. 4 files changed, 1 of them a test. Results: 1 file, 214 executions. History: 377 runs.</sub><br>
<sub>Authorship unknown: base policy.</sub>

#### ❌ Failing tests (2)

❌ `Acme.Orders.Tests.InventoryTests.Reserve_ConcurrentOrders_KeepsStockConsistent` in `tests/Acme.Orders.Tests/InventoryTests.cs:42`<br>
Flaky on `main` \(6\.⁠1 %⁠\), not linked to this change:⁠ re\-⁠run \(history from another environment\)\.⁠

- `InventoryTests.Reserve_ConcurrentOrders_KeepsStockConsistent` failed with `System.InvalidOperationException` in the test\.⁠
- 23 of 376 runs on `main` failed first time \(6\.⁠1 %⁠\); 20 passed on retry\.⁠
- Verdict:⁠ re\-⁠run, from history on `main`\.⁠

❌ `Acme.Billing.Tests.DiscountTests.Apply_LoyaltyTier_ReducesTotal`<br>
Never failed in 377 runs on `main`, and this change touches it:⁠ investigate \(history from another environment\)\.⁠

- `DiscountTests.Apply_LoyaltyTier_ReducesTotal` failed with `System.InvalidOperationException` in the test\.⁠
- `src/Acme.Billing/Discount.cs` changed in this diff; it matches the test class's name\.⁠
- 0 failures in 377 runs on `main`\.⁠
- Verdict:⁠ investigate, from history on `main`\.⁠

<sub>Xping 0\.⁠4\.⁠0\+9a8b7c6 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
