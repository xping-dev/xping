---
spec: "063"
status: on-hold
depends_on: ["061"]
---

# Spec 063: Old Product Wind-Down

> **On hold (2026-12-03): waits on the Owner.** Its phase records work the Owner does outside this repository, so it waits on that work, not on other specs (PR #136). Set `status: ready` to release it.

> Scope settled in [`work-breakdown.md`](../work-breakdown.md#spec-063-old-product-wind-down). This file says what happens to each part of the old product, in which order, and who does it.
> Contract: none. Nothing here reaches a schema, `--format json`, a config file or an exit code of this repository.
> Stages A–E depend on nothing. F1 must land before Spec 061's sdk-dotnet branch; F2 waits on M2's release; F3 waits on Spec 061's SDK release.
> No new diagnostic, exit code, config key, option, package or schema change. The only code change is in `xping-dev/sdk-dotnet` (§9).

## 1. Summary

The old product is the Xping SDK's Cloud mode plus the hosted service behind it: the Portal at app.xping.io, the upload and API hosts, a GitHub App, Azure resources, the $99 pilot on the pricing page, and the 1.0.0-rc `Xping.Cli` that talked to it. The pre-spec (§11.12) says to freeze Cloud rather than run two products. This spec turns that into a checklist:

- **Freeze** the service now: no sign-ups, no sales, no deploys (§5, stage A).
- **Tell** anyone who has an account, with a date (stage B).
- **Shut down** the service, its hosts and the GitHub App (stage C).
- **Delete** every copy of customer data, and keep a record that it was done (stage D, §6).
- **Delete** the Azure resources until the bill is zero (stage E).
- Across repositories: **clean up** `sdk-dotnet` before Spec 061's SDK work, and **deprecate** the old packages on nuget.org once their successors ship (stage F, §8, §9).

Nothing here is published, sent or deleted by an agent. Every step is done by a person in the role named, and the "Done" column of §5 is filled in by the PR that records it.

## 2. Roles

Roles, not names. One person may hold several.

| Role | Does |
|---|---|
| **Owner** | Decides the open points (§14), sets T0 and the shutdown date, signs off each stage. |
| **Operator** | Has admin access to the Azure subscription(s), the service's databases and the dashboard repository. |
| **Privacy contact** | The person named as contact in the privacy policy. Answers export and deletion requests, keeps the deletion record (§6.5). |
| **Billing admin** | Has access to the billing provider and the invoices. |
| **DNS admin** | Has access to the `xping.io` zone and its registrar. |
| **Site owner** | Can change the xping.io marketing site and its legal pages. |
| **Package owner** | Owner of the `Xping` organisation on nuget.org (profile `xping-admin`, migration plan Phase 4). |
| **SDK maintainer** | Merges in `xping-dev/sdk-dotnet`. |
| **Maintainer** | Merges in this repository. |

## 3. Assumptions

This repository can't see the dashboard, the marketing site, the Azure subscription or the billing provider. What this spec assumes, from the migration plan (§1.2, §3, §5) and `NoCloudDependencyTests`, and the step that checks it:

| # | Assumption | Checked by |
|---|---|---|
| U1 | The service ran on Azure: Portal, DataGateway, DataCollector, Analytics (Azure Functions), Auth, Billing, Key Vault, Storage, Communication (email), Application Insights. | A2 |
| U2 | Its public hosts are `app.xping.io`, `upload.xping.io` and `api.xping.io`, as CNAME or A records into Azure (`*.azurewebsites.net` or similar). | A3 |
| U3 | `Xping.Sdk.*` 1.0.0-rc packages in Cloud mode upload test results to `upload.xping.io/v1` with an API key. `Xping.Cli` 1.0.0-rc logs in against `app.xping.io` and its `report` command enriched results from Cloud. Both hosts are compiled into packages that stay on nuget.org. | B1 |
| U4 | The service stored: user accounts (email, name, OAuth identities), organisations and projects, API keys, uploaded test sessions (test names, outcomes, durations, failure messages and stack traces, environment and CI metadata, PR context), derived analytics, and the provider credentials customers gave it for PR comments (GitHub App installations, GitLab and Azure DevOps tokens). | A4 |
| U5 | A billing provider holds the $99 pilot's customers, subscriptions and invoices. Which one is not known here. | A5 |
| U6 | The GitHub App is owned by the `xping-dev` organisation and used only by the old service (PR comments, and maybe sign-in). The new product installs no Xping app: a customer's history writer app (Spec 010 G1) is theirs. | A6 |
| U7 | The SDK's rc packages keep working when the upload host doesn't resolve: the upload fails and the test run goes on. Strict mode may turn a Cloud failure into a failed run. | B1, in the rc.8 source, before the notice is written. |
| U8 | The marketing site at `xping.io` is not in a repository this spec can edit. `docs.xping.io` is already served by `xping-dev/docs`, without Cloud pages (migration plan §8). | — |

If the inventory (A2–A6) or B1 contradicts an assumption, the Operator notes it in the step's row and the Owner decides whether the stage changes.

## 4. Gates and timeline

| Gate | Meaning | Unlocks |
|---|---|---|
| **T0** | The Owner decides O1–O4 (§14) and sets the shutdown date **TS**. The inventories (A2–A6) and A11's check run before it. | A7–A10, A11's policy update, stage B |
| **TS** | The shutdown date: O2's notice period after the notice email (B4; the notice page B3 when B4 is skipped). 30 days by default; never shorter than the terms of service require. | Stages C, D, E |
| **S1** | Spec 061's sdk-dotnet branch starts (its §11 step 2; it deletes the SDK's model and store copies). No release needed: the old CLI has no users. | §9 (sdk-dotnet cleanup), as its deadline |
| **R2** | The first release in which `xping check` works on GitHub (roadmap M2). No version is planned for it: an earlier alpha (Spec 061 O1) may take `2.0.0-alpha.1`. | §8.1 (CLI deprecation) |
| **R3** | The first `Xping.Sdk.*` release built on `Xping.Session` (Spec 061 §11 step 5). Its version is outside `1.0.0-rc.*` (for example `2.0.0-alpha.1`), so "rc" means "has Cloud mode" in every text here. It drops Cloud mode, so it ships only after the notice went out (B4, or B3 if B4 is skipped); the notice tells Cloud users not to upgrade before TS if they still want uploads. | §8.2 (SDK deprecation) |

Stages A–E don't wait for the new product: the old service has nothing the new one needs (migration plan §1.2 drops all of it). Stage F waits on S1, R2 and R3. The new product also waits on stage B once: R3 ships after the notice.

```text
T0 ── A freeze ── B notice ──(O2: 30 days by default)── TS ── C shut down ── D delete data ── E delete Azure ── zero bill

now, before S1 ── F1 sdk-dotnet cleanup      R2 ── F2 CLI deprecation      R3 ── F3 SDK deprecation
```

## 5. Checklist

The acceptance criteria. Each row gets a date in "Done" when it's done, by a PR to this file. "If none" rows say what to skip when the inventory finds no users or no data.

### Stage A: inventory, then freeze at T0

The inventories (A2–A6) and A11's check come first: they feed the decisions in A1. A7–A10 and A11's policy update follow A1.

| # | Step | Owner | Done |
|---|---|---|---|
| A1 | Decide O1–O4 from A2–A6 and A11; set T0 and TS; record them here. | Owner | |
| A2 | **Inventory Azure**: every subscription, resource group and resource, with its monthly cost (Cost Management, last 3 months). Include reservations, savings plans, budgets and alerts, and any resource outside the main group (DNS zones, Front Door, container registries, Log Analytics workspaces). List here by resource group, not by secret or connection string. Mark what must survive: the `xping.io` DNS zone and the hosting of xping.io, the notice page and anything else §7 keeps, if any of it is in Azure. | Operator | |
| A3 | **Inventory hosts**: every DNS record in `xping.io` that points at Azure or at the service, and every custom domain bound to an Azure resource. | DNS admin | |
| A4 | **Inventory data**: per store (each database, storage account, queue, Key Vault, Application Insights / Log Analytics, email service), what it holds, its backups (point-in-time, long-term retention, geo-redundant copies, soft delete) and their retention. Count, without exporting anything: accounts, organisations, projects with an upload in the last 90 days, active API keys, stored provider credentials, GitHub App installations. Record only the counts here. | Operator | |
| A5 | **Inventory third parties**: the billing provider, the email sender, the site's analytics, any support inbox or CRM. Per party: what it holds about Cloud users, and its deletion route. | Owner | |
| A6 | **Inventory listings**: the GitHub App (its installations count), any GitHub Marketplace or Visual Studio Marketplace listing of the old product. | Operator | |
| A7 | **Close sign-ups**: the Portal refuses new accounts and new organisations. If that needs a deploy, it is one of the few allowed until TS (§12). | Operator | |
| A8 | **Stop selling**: the home page says Cloud closes on TS and links the notice; remove the pricing page and the $99 pilot, the sign-up and log-in links and the "start" CTA (`xping.io/start`) from xping.io. Their URLs redirect (301) to the notice page (§10), so B3 is published first, the same day. | Site owner | |
| A9 | **Stop renewals**: cancel every pilot subscription at the end of its current period; no new charges after T0. Refunds per O3. | Billing admin | |
| A10 | **Freeze the dashboard repository**: no merges except A7, B3's banner and security fixes until TS; after stage E it is archived (E5). | Operator | |
| A11 | Check the terms of service and any pilot agreement for a notice period, refund or data-return clause (input to O2–O4); update the privacy policy and terms with §10's facts. | Owner, Site owner | |

### Stage B: notice (T0 + 7 days at most)

If A4 finds no accounts at all (or none with data, an active API key or a stored credential) and A5 no paying customer, skip B2, B4 and C7; B3 is always done.

| # | Step | Owner | Done |
|---|---|---|---|
| B1 | Check U3 and U7 in `sdk-dotnet` at `1.0.0-rc.8`: the rc SDK's behaviour when `upload.xping.io` doesn't resolve (strict mode included), and what the rc CLI sends to `app.xping.io` with a stored token. The notice says what users see; C3's notice host must not keep what the CLI sends (§7). | SDK maintainer | |
| B2 | Export the contact list for the notice from the user database: email and account name only, to a file kept by the Privacy contact. Used only for B4 and C7, deleted in D6. | Operator | |
| B3 | Publish the notice page (`xping.io/cloud`, §10) and a banner in the Portal linking to it. | Site owner, Operator | |
| B4 | Email every account owner the notice (§10). Send from the address users know. Keep the send log, not the content per user. | Privacy contact | |
| B5 | Answer export requests until TS (§6.3). | Privacy contact | |

### Stage C: shut down (at TS)

| # | Step | Owner | Done |
|---|---|---|---|
| C1 | Stop ingestion: the upload and API endpoints return errors, the queues stop, the Functions are disabled. | Operator | |
| C2 | Stop the Portal and Auth. Every session and API key is now useless. | Operator | |
| C3 | **DNS**: delete the records for `upload.xping.io` and `api.xping.io` (and any other service host from A3), so they don't resolve. Point `app.xping.io` at the notice page (§7). Do this **before** E1, so no record ever points at a deleted Azure name (§7). | DNS admin | |
| C4 | Delete the GitHub App (`xping-dev` → Settings → Developer settings → GitHub Apps → the app → Advanced → Delete). This uninstalls it everywhere and invalidates its tokens and private keys. Delete any OAuth app used only for sign-in the same way. | Operator | |
| C5 | Unpublish the Marketplace listings from A6. | Operator | |
| C6 | Check from outside: `upload.xping.io` and `api.xping.io` don't resolve; `app.xping.io` shows the notice; the GitHub App's page returns 404. | DNS admin | |
| C7 | Email the users from B2 that the service is closed and their data is being deleted by TS + 7 days, except the items with later end dates (§6.4). | Privacy contact | |

### Stage D: delete data (TS to TS + 7 days)

Details in §6.4. Each row is recorded in the deletion record (§6.5).

| # | Step | Owner | Done |
|---|---|---|---|
| D1 | Delete the stored provider credentials (GitLab and Azure DevOps tokens, GitHub App installation data) first, from the database and Key Vault. | Operator | |
| D2 | Delete every database, with its point-in-time and long-term-retention backups and geo copies. | Operator | |
| D3 | Delete every storage account's data, with soft-deleted blobs, versions and snapshots, and the queues. | Operator | |
| D4 | Delete Application Insights and Log Analytics data (the workspace, force-deleted, not soft-deleted). | Operator | |
| D5 | Purge Key Vault secrets and keys (purge after delete, where purge protection allows; otherwise record the date they expire). | Operator | |
| D6 | Delete the B2 contact list, the email service's contact data, and the site analytics' user-level data for Cloud users. | Privacy contact | |
| D7 | Ask each third party from A5 to delete Cloud users' data, except what the law requires to keep (invoices, §6.4). | Privacy contact | |
| D8 | Delete local copies: exports made for B5 (after their link expired), dumps or databases on developer machines, CI secrets of the dashboard repository. Each holder confirms in writing. | Operator | |
| D9 | Update the privacy policy: Cloud data deleted on <date>; each item kept past TS + 7 days (invoices, backups or vaults that can't be purged earlier, third parties still deleting) with its end date (§6.4). | Site owner | |

### Stage E: Azure to zero (after D)

| # | Step | Owner | Done |
|---|---|---|---|
| E1 | Keep what A2 marked to survive (the `xping.io` zone, the site's hosting) in a subscription that isn't closed: move it with an Azure resource move, which keeps the zone's name servers. If the zone is recreated instead, the DNS admin first points the registrar's NS records at the new zone and checks that every surviving name resolves through it (`dig NS xping.io`, C6); only then is the old zone deleted. Then delete every other resource group from A2 and check nothing else is left (`az resource list` shows only what survives). | Operator | |
| E2 | Cancel reservations and savings plans, or exchange them if the terms allow; remove budgets and alerts. | Operator | |
| E3 | After one full billing period, the invoice for each subscription is zero. Record the amount and period here. | Operator | |
| E4 | Cancel or close each subscription that holds nothing from A2's survivor list. | Operator | |
| E5 | Archive `xping-dev/dashboard` on GitHub, private. Delete its environments, deploy keys and secrets first. | Operator | |

### Stage F: cross-repo, gated on the new product

| # | Step | Gate | Owner | Done |
|---|---|---|---|---|
| F1 | sdk-dotnet cleanup (§9), from `followups/sdk-dotnet-cleanup.md`. | any time, before S1 | SDK maintainer | |
| F2 | Deprecate `Xping.Cli` 1.0.0-rc.1…rc.8 (§8.1), from `followups/nuget-deprecation.md`. | R2 | Package owner | |
| F3 | Deprecate `Xping.Sdk.*` 1.0.0-rc versions (§8.2), from the same draft. | R3 and TS | Package owner | |
| F4 | Delete each applied draft from `followups/` and record where it went in `followups/README.md` (Spec 062 §4.3). | after F1, after F2 and F3 | Maintainer | |
| F5 | xping.io home page: replace the old product with the new one, linking docs.xping.io and `xping-dev/xping`. Until then the home page keeps A8's text, and from TS says Cloud has closed. | R2 | Site owner | |
| F6 | `app.xping.io`: 12 months after TS, delete its DNS record, **before** the static host or its configuration changes; check from outside that it no longer resolves. | TS + 12 months | DNS admin | |

## 6. Customer data

### 6.1 Rules

- **No new copy.** Nothing is exported, backed up or archived "just in case". The only copies made are B2's contact list and B5's exports on request, each with a deletion step.
- **Counts, not content, in this repository.** Rows in §5 record counts, dates and resource names, never an email, an account, a test name or a credential.
- **Deletion includes backups.** A deleted database whose backups survive is not deleted (§6.4).
- **Credentials first.** Customers' provider tokens are the most harmful data held; D1 runs before everything else in stage D.

### 6.2 What the new product keeps

Nothing. The new product has no service (AGENTS.md, hard rules), so no Cloud data has anywhere to go, and none is migrated: v1 sessions don't read rc data (Spec 001 §6). The notice says so, so nobody waits for a migration.

### 6.3 Export

Offered on request until TS (O4): an organisation's owner gets the organisation's data; any other member gets only their own account data. A user writes to the Privacy contact; the Privacy contact confirms by a reply to the email address on the account (not the sender header) and checks in the database that the account owns the organisation. The Operator then exports that data (projects, sessions, test results) as JSON, one archive per request, shared through a link that expires after 7 days. The Privacy contact logs the request date, the account (in the log kept with the deletion record, not in this repository) and the delivery date. After TS, no exports: the data is gone. Nothing reads the export: the new product doesn't import it, and the SDK's local store already holds what the user ran locally.

### 6.4 Deletion

For each store from A4, in order D1–D9 (D9 last):

| Store | Deleted means |
|---|---|
| Databases | The database and its server deleted; long-term-retention backups deleted explicitly (they outlive the server); geo-replicas and geo-backups gone. If a backup can't be deleted before it expires, record its expiry date. |
| Storage | Containers, tables and queues deleted; soft-deleted items, versions and snapshots purged; then the account. |
| Logs and telemetry | Application Insights and Log Analytics workspaces force-deleted (no soft-delete window). |
| Key Vault | Secrets, keys and certificates deleted and purged; then the vault, purged. With purge protection on, record the date the retention ends. |
| Email service | Contact lists, suppression lists and send logs with addresses. |
| Billing provider | Customer records closed. **Invoices are kept** as long as tax law requires; that is the one retained item, and the privacy policy says so (§10). |
| Copies outside Azure | §5 D8. |

### 6.5 Deletion record

The Privacy contact keeps, outside this repository: per store, what was deleted, when and by whom, and any item kept with its reason and end date (invoices, backups that expire later). This repository records only that the record exists and its completion date (D-rows). It is the answer to a later "did you delete my data?".

## 7. Hosts and domains

| Host | After TS | Why |
|---|---|---|
| `upload.xping.io`, `api.xping.io`, any other service host | **No DNS record.** | rc SDKs and the rc CLI have these names compiled in (U3). A name that doesn't resolve receives nothing: no test data leaves a machine that still runs an rc package. |
| `app.xping.io` | CNAME to the static site, showing the notice page, for 12 months; then no record (F6), removed before the static host changes. | Bookmarks and old emails land on an explanation. The host serves the notice at `/` only and 404 elsewhere, with no request-body logging (B1 says what the rc CLI would send); otherwise `app.xping.io` gets no record either. |
| `xping.io` | Kept registered, auto-renew on, indefinitely. | If the domain lapsed, a new owner could serve `upload.xping.io` and receive data from rc packages that still run (U3). `docs.xping.io` and the new product's links live there too. |
| `docs.xping.io` | Unchanged (migration plan §8). | Already moved, without Cloud pages. |

**Order matters.** The DNS records go in C3, before the Azure resources in E1. A CNAME left pointing at a deleted `*.azurewebsites.net` (or similar) name can be claimed by anyone who creates a resource with that name, who would then receive the rc packages' uploads. C6 checks it; §11 lists it as the main risk.

## 8. NuGet packages

Neither is unlisted (migration plan Q4): a pinned version keeps restoring, and the deprecation warning says where to go. The drafts live in `followups/nuget-deprecation.md`.

### 8.1 `Xping.Cli` 1.0.0-rc.1…rc.8 (F2, at R2)

As drafted: reason **Legacy**, alternate `Xping.Cli` at the R2 version, the drafted message. Not at an earlier alpha (Spec 061 O1): its `check` is a stub, so it is not yet an alternative.

### 8.2 `Xping.Sdk.*` 1.0.0-rc versions (F3, at R3 and after TS)

New here. `Xping.Sdk.Core`, `.NUnit`, `.XUnit`, `.XUnit.V3`, `.MSTest`, every `1.0.0-rc.*` version each package lists on nuget.org, read off at F3 (the packages may not share one version list; R3 is outside that range, §4): reason **Legacy**, alternate the same package at the R3 version. Message (in the draft) says that Cloud mode ended on TS, that the rc versions write a session format the new CLI doesn't read, and that the R3 version writes local sessions for `xping`. It waits for both gates: before TS, Cloud mode still works; before R3, there is no alternative.

The SDK itself continues (Spec 061); only its rc versions are deprecated.

### 8.3 Not changed

`Xping.Core` 1.0.0-rc1 (old web-testing SDK) stays unlisted. The `Xping.*` ID prefix reservation (migration plan §5) is unaffected.

## 9. sdk-dotnet cleanup (F1)

As drafted in `followups/sdk-dotnet-cleanup.md`: delete the old `src/Xping.Cli` and its tests, its nuspec README and packing in `release.yml`, and the README's CLI sections. One PR in `sdk-dotnet`.

**Any time, and before S1.** The old CLI references `Xping.Sdk.Core` as a project (migration plan §3). Spec 061 §9 step 2 deletes the SDK's model, store and statistics copies, which the old CLI uses, so the old CLI stops building there and Spec 061's SDK tests can't go green. F1 merges into sdk-dotnet's main before that branch starts. Spec 061 §11 now says so. Spec 062 moved this cleanup here to wait for the first release; that wait served nothing (the old CLI has no users and the draft's README link works without a release), and it can't be met: the first release that matters to the SDK comes after Spec 061's branch starts.

Cloud wording in the SDK's README and package READMEs goes with the Cloud code, in Spec 061 §9 step 4, not here. The release with that change is R3, after the notice (§4).

## 10. Notice

One text, used for the notice page (B3), the email (B4) and the Portal banner. Facts it must contain; wording is the Owner's:

- Xping Cloud (app.xping.io) closes on **TS**. Sign-ups closed on T0.
- Billing: no renewals after T0; refunds per O3.
- All Cloud data (accounts, uploaded test results, stored tokens) is deleted by TS + 7 days, backups included, except items the privacy policy lists with their end dates (D9): invoices, as the law requires, and any backup or vault that can't be purged sooner.
- Export: on request to the Privacy contact until TS, as JSON (§6.3). Nothing migrates to the new product.
- What to do: remove `ApiKey`/`ProjectId`/Cloud mode from SDK configuration (B1 says whether strict mode would otherwise fail a run); revoke the GitLab or Azure DevOps tokens you gave Xping; the GitHub App is removed on TS, nothing to do.
- SDK versions newer than 1.0.0-rc (R3) have no Cloud mode: upgrading before TS ends uploads early.
- What comes next: a CI-native, open-source CLI that needs no account and sends no data anywhere; link to `xping-dev/xping` and docs.xping.io.
- Contact: the Privacy contact's address.

The site's **privacy policy and terms** get the same facts with the notice (A11): Cloud closes on TS, what will be deleted by when, what is kept (invoices). After stage D they say the deletion is complete and that the site itself is all that remains (D9).

## 11. Risks

- **Dangling DNS (subdomain takeover).** A service host left pointing at a deleted Azure name lets someone else receive rc packages' uploads, including test names and stack traces from customers' code. Mitigated by C3 before E1, and C6.
- **Domain lapse.** Same exposure for every host at once. Mitigated by keeping `xping.io` on auto-renew (§7).
- **Backups outliving deletion.** Long-term-retention backups and soft-deleted items survive their parent. §6.4 names each; anything that can't be deleted gets an expiry date in the deletion record.
- **Strict mode failing runs.** If U7 is wrong for strict mode, users with Cloud strict mode get failing test runs at TS. B1 checks; the notice tells them what to change.
- **Unknown processors.** A5 may miss a tool (a support inbox, a spreadsheet). D8's written confirmations are the backstop.
- **Paying customers.** The $99 pilot may carry terms with a notice period or refund clause (O2, O3).

## 12. Decisions

| Question | Decision |
|---|---|
| Freeze or shut down? | Shut down at a date (O1 confirms). A frozen service still costs money, holds customer data and credentials, and needs security patches; the acceptance criterion is a zero bill. |
| Deploys during the notice period | Only A7 (closing sign-ups), the B3 banner and security fixes. |
| Upload and API hosts | Removed from DNS, not redirected (§7). |
| `app.xping.io` | Notice page for 12 months, then removed (§7). |
| Keep `xping.io` | Yes, indefinitely (§7). |
| Data export | On request until TS, JSON, expiring link (§6.3; O4 confirms). No self-serve export: it would be a new feature in a frozen product. |
| Migrate Cloud data into the new product | No. Nothing reads it (Spec 001 §6), and the new product has no service. |
| Archive customer data | No. Only the deletion record (§6.5) and invoices are kept. |
| Dashboard repository | Archived, private (E5). Its code stays for reference; migrated parts already carry provenance headers here. |
| GitHub App | Deleted at TS (C4), not left installed. |
| Deprecate `Xping.Sdk.*` rc versions | Yes, at R3 and after TS (§8.2). Reverses the draft's "not deprecated", which predates Spec 061 dropping Cloud. |
| Unlist any rc version | No (migration plan Q4). |
| When does the sdk-dotnet cleanup land? | Any time, before Spec 061's sdk-dotnet branch starts (§9). |
| May the SDK drop Cloud before TS? | Yes, after the notice (R3, §4). Users who still want uploads stay on rc until TS; the notice says so. |
| Track progress | In §5 of this file, one PR per stage. |

## 13. Conflicts found while writing this spec

- **Spec 061 §11** switched `sdk-dotnet` to `Xping.Session` without mentioning the old CLI there, which references the SDK project and breaks when §9 of that spec deletes the copies. §11 step 2 now requires F1 first, and step 5 the notice (R3). Its §9 step 4 now also removes the Cloud wording from the SDK's READMEs.
- **`followups/sdk-dotnet-cleanup.md`** and **Spec 062** (§4.3, §6) waited on the first release; now before S1 (§9). Spec 062's decision row and the breakdown scope updated.
- **Spec 001 §6** said the pilot SDK had no users. True for what matters there (no local files to read); Cloud may still hold accounts and data. The A4 counts decide which rows of §5 apply; Spec 001 now says "no users whose files need reading".
- **`followups/nuget-deprecation.md`** named `2.0.0-alpha.1` as the CLI alternative (now the R2 version) and said the SDK rc versions are not deprecated (now §8.2, with its message).
- **`followups/README.md`** rows name the gates.
- **Migration plan** Phase 4 setup step 2 (old CLI versions) leaves the pre-tag list and points here; the Phase 5 draft rows name the gates.
- **Work breakdown** acceptance said "owner and date per item; Azure costs at zero": §5 is that checklist, with E3 as the zero-cost check.

## 14. Open points

Business decisions for the Owner, all needed at T0 (A1).

- **O1. Shut down, or keep Cloud running frozen?** Recommended: shut down at TS. Running it frozen keeps cost, customer data, stored tokens and patching duty, and fails the zero-cost criterion. Keep it only if a paying customer's contract requires it, and then only until that contract ends.
- **O2. Notice period.** Recommended: 30 days from the email, or the terms of service's notice period if longer. Shorter (not under the terms' period) if A4 finds no active account; longer (60–90 days) if a pilot customer relies on it daily.
- **O3. Refunds for the $99 pilot.** Recommended: refund the unused part of any prepaid period; no charges after T0. The alternative, letting paid periods run to their end, means TS waits for the last one.
- **O4. Offer data export?** Recommended: yes, on request until TS (§6.3); cheap when few accounts exist, and it answers a data-portability request the same way. The alternative, no export, needs the terms of service to allow it and is unfriendly to the people most likely to try the new product.

## 15. Implementation phases

Every step of §5 is done by a person in its role (§1); no agent publishes, sends or deletes anything. Work in this repository is built on `feat/spec-063-old-product-wind-down`, with one branch for the phase (`phase/spec-063-old-product-wind-down/1-record`) and a PR into the feature branch (AGENTS.md, Workflow).

| Phase | Branch suffix | Covers | Done when | Depends on |
|---|---|---|---|---|
| 1. Record | `1-record` | §5's "Done" column from the roles' records (counts, dates and resource names only, §6.1); F4's cleanup of `followups/` | Every §5 row has a date, or its "If none" skip noted; §6.5's record is noted as kept | — (after the roles of §2 finish stages A–F) |
