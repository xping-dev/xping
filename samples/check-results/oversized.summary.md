### ❌ Xping: blocked

**400 blocking.**

<sub>Pull request #905 in `acme/ledger`. Head `c3d4e5f` (`postings-rewrite`) against `main` `4f1c2a9`. 8 files changed, 8 of them tests. Results: 1 file, 2400 executions. History: 250 runs.</sub>

#### ❌ Blocking (400)

**XP001 Assertion removed or weakened**

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry001_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:20` (base)<br>
Assertion on `ledger.Entries[1].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 1\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[1].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry001_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry002_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:32` (base)<br>
Assertion on `ledger.Entries[2].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 2\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[2].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry002_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry003_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:44` (base)<br>
Assertion on `ledger.Entries[3].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 3\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[3].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry003_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry004_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:56` (base)<br>
Assertion on `ledger.Entries[4].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 4\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[4].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry004_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry005_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:68` (base)<br>
Assertion on `ledger.Entries[5].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 5\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[5].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry005_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry006_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:80` (base)<br>
Assertion on `ledger.Entries[6].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 6\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[6].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry006_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry007_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:92` (base)<br>
Assertion on `ledger.Entries[7].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 7\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[7].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry007_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry008_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:104` (base)<br>
Assertion on `ledger.Entries[8].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 8\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[8].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry008_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry009_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:116` (base)<br>
Assertion on `ledger.Entries[9].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 9\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[9].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry009_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry010_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:128` (base)<br>
Assertion on `ledger.Entries[10].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 10\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[10].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry010_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry011_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:140` (base)<br>
Assertion on `ledger.Entries[11].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 11\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[11].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry011_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry012_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:152` (base)<br>
Assertion on `ledger.Entries[12].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 12\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[12].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry012_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry013_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:164` (base)<br>
Assertion on `ledger.Entries[13].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 13\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[13].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry013_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry014_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:176` (base)<br>
Assertion on `ledger.Entries[14].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 14\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[14].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry014_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry015_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:188` (base)<br>
Assertion on `ledger.Entries[15].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 15\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[15].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry015_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry016_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:200` (base)<br>
Assertion on `ledger.Entries[16].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 16\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[16].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry016_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry017_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:212` (base)<br>
Assertion on `ledger.Entries[17].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 17\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[17].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry017_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry018_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:224` (base)<br>
Assertion on `ledger.Entries[18].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 18\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[18].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry018_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry019_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:236` (base)<br>
Assertion on `ledger.Entries[19].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 19\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[19].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry019_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry020_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:248` (base)<br>
Assertion on `ledger.Entries[20].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 20\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[20].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry020_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry021_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:260` (base)<br>
Assertion on `ledger.Entries[21].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 21\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[21].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry021_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry022_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:272` (base)<br>
Assertion on `ledger.Entries[22].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 22\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[22].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry022_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry023_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:284` (base)<br>
Assertion on `ledger.Entries[23].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 23\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[23].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry023_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry024_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:296` (base)<br>
Assertion on `ledger.Entries[24].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 24\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[24].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry024_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry025_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:308` (base)<br>
Assertion on `ledger.Entries[25].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 25\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[25].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry025_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry026_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:320` (base)<br>
Assertion on `ledger.Entries[26].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 26\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[26].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry026_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry027_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:332` (base)<br>
Assertion on `ledger.Entries[27].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 27\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[27].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry027_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry028_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:344` (base)<br>
Assertion on `ledger.Entries[28].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 28\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[28].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry028_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry029_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:356` (base)<br>
Assertion on `ledger.Entries[29].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 29\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[29].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry029_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry030_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:368` (base)<br>
Assertion on `ledger.Entries[30].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 30\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[30].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry030_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry031_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:380` (base)<br>
Assertion on `ledger.Entries[31].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 31\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[31].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry031_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry032_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:392` (base)<br>
Assertion on `ledger.Entries[32].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 32\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[32].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry032_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry033_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:404` (base)<br>
Assertion on `ledger.Entries[33].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 33\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[33].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry033_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry034_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:416` (base)<br>
Assertion on `ledger.Entries[34].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 34\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[34].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry034_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry035_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:428` (base)<br>
Assertion on `ledger.Entries[35].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 35\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[35].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry035_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry036_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:440` (base)<br>
Assertion on `ledger.Entries[36].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 36\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[36].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry036_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry037_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:452` (base)<br>
Assertion on `ledger.Entries[37].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 37\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[37].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry037_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry038_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:464` (base)<br>
Assertion on `ledger.Entries[38].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 38\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[38].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry038_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry039_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:476` (base)<br>
Assertion on `ledger.Entries[39].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 39\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[39].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry039_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry040_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:488` (base)<br>
Assertion on `ledger.Entries[40].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 40\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[40].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry040_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry041_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:500` (base)<br>
Assertion on `ledger.Entries[41].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 41\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[41].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry041_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry042_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:512` (base)<br>
Assertion on `ledger.Entries[42].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 42\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[42].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry042_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry043_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:524` (base)<br>
Assertion on `ledger.Entries[43].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 43\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[43].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry043_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry044_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:536` (base)<br>
Assertion on `ledger.Entries[44].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 44\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[44].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry044_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry045_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:548` (base)<br>
Assertion on `ledger.Entries[45].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 45\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[45].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry045_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry046_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:560` (base)<br>
Assertion on `ledger.Entries[46].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 46\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[46].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry046_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry047_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:572` (base)<br>
Assertion on `ledger.Entries[47].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 47\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[47].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry047_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry048_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:584` (base)<br>
Assertion on `ledger.Entries[48].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 48\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[48].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry048_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry049_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:596` (base)<br>
Assertion on `ledger.Entries[49].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 49\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[49].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry049_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry050_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor00Tests.cs:608` (base)<br>
Assertion on `ledger.Entries[50].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 50\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[50].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry050_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry051_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:20` (base)<br>
Assertion on `ledger.Entries[51].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 51\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[51].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry051_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry052_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:32` (base)<br>
Assertion on `ledger.Entries[52].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 52\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[52].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry052_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry053_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:44` (base)<br>
Assertion on `ledger.Entries[53].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 53\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[53].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry053_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry054_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:56` (base)<br>
Assertion on `ledger.Entries[54].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 54\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[54].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry054_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry055_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:68` (base)<br>
Assertion on `ledger.Entries[55].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 55\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[55].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry055_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry056_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:80` (base)<br>
Assertion on `ledger.Entries[56].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 56\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[56].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry056_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry057_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:92` (base)<br>
Assertion on `ledger.Entries[57].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 57\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[57].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry057_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry058_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:104` (base)<br>
Assertion on `ledger.Entries[58].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 58\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[58].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry058_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry059_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:116` (base)<br>
Assertion on `ledger.Entries[59].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 59\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[59].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry059_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry060_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:128` (base)<br>
Assertion on `ledger.Entries[60].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 60\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[60].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry060_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry061_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:140` (base)<br>
Assertion on `ledger.Entries[61].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 61\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[61].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry061_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry062_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:152` (base)<br>
Assertion on `ledger.Entries[62].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 62\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[62].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry062_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry063_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:164` (base)<br>
Assertion on `ledger.Entries[63].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 63\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[63].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry063_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry064_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:176` (base)<br>
Assertion on `ledger.Entries[64].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 64\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[64].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry064_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry065_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:188` (base)<br>
Assertion on `ledger.Entries[65].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 65\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[65].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry065_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry066_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:200` (base)<br>
Assertion on `ledger.Entries[66].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 66\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[66].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry066_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry067_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:212` (base)<br>
Assertion on `ledger.Entries[67].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 67\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[67].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry067_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry068_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:224` (base)<br>
Assertion on `ledger.Entries[68].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 68\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[68].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry068_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry069_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:236` (base)<br>
Assertion on `ledger.Entries[69].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 69\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[69].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry069_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry070_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:248` (base)<br>
Assertion on `ledger.Entries[70].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 70\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[70].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry070_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry071_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:260` (base)<br>
Assertion on `ledger.Entries[71].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 71\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[71].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry071_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry072_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:272` (base)<br>
Assertion on `ledger.Entries[72].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 72\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[72].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry072_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry073_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:284` (base)<br>
Assertion on `ledger.Entries[73].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 73\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[73].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry073_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry074_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:296` (base)<br>
Assertion on `ledger.Entries[74].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 74\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[74].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry074_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry075_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:308` (base)<br>
Assertion on `ledger.Entries[75].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 75\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[75].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry075_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry076_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:320` (base)<br>
Assertion on `ledger.Entries[76].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 76\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[76].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry076_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry077_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:332` (base)<br>
Assertion on `ledger.Entries[77].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 77\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[77].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry077_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry078_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:344` (base)<br>
Assertion on `ledger.Entries[78].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 78\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[78].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry078_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

❌ `Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry079_RoundsToReportingCurrency` in `tests/Acme.Ledger.Tests/Postings/PostingRulesFor01Tests.cs:356` (base)<br>
Assertion on `ledger.Entries[79].PostingAmountInReportingCurrency` removed; nothing else in the test checks the posted amount, the currency or the rounding of entry 79\.⁠

- `Assert.Equal(expected.PostingAmountInReportingCurrency, ledger.Entries[79].PostingAmountInReportingCurrency)` removed from the test, with the two assertions that checked its rounding\.⁠

<sub>To suppress: add to `suppressions` in .xping.yml: `- { rules: [XP001], test: "Acme.Ledger.Tests.Postings.PostingRulesTests.Post_Entry079_RoundsToReportingCurrency", reason: "<why>" }` (applies once merged).</sub>

> Not shown here: 321 findings (summary size limit). The job log and `--format json` have them all.

<sub>Xping 0\.⁠4\.⁠0\+9a8b7c6 · [Feedback](https://github.com/xping-dev/xping/discussions)</sub>
