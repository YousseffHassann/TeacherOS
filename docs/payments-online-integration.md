# Online Payments (Paymob) — Security-First Design & Implementation Plan

> Kashier was added alongside Paymob later and shares the crediting rules described here: see [kashier.md](kashier.md).

**Status:** Proposal for review · **Author:** design workflow · **Date:** 2026-07-19
**Scope:** Let parents/students pay tuition online via **credit/debit cards, InstaPay, Vodafone Cash, Orange Cash** using **Paymob** — each center collecting into **its own** Paymob merchant account. Gateway-confirmed payments auto-create `PaymentTransaction` rows so they flow into the **existing** balance/gating logic.

> This document is the deliverable of a multi-agent design + adversarial-security review. Section 9 lists the security findings that reshaped the design; they are already folded into the sections above it. **Do not implement the "happy path" without the fixes in §9.**

---

## 1. Decisions (locked with you)

| Decision | Choice | Why |
|---|---|---|
| Gateway | **Paymob** (Unified Intention API + Unified Checkout) | One integration covers cards, InstaPay, Vodafone/Orange/Etisalat Cash, ValU. Best-documented EG PSP with HMAC-signed webhooks and a sandbox. |
| Merchant model | **Per-tenant** — each center connects its own Paymob account | Funds settle directly to the center; the platform **never holds/routes money**, so no CBE payment-aggregator / PSP license is triggered. |
| Card-data posture | **Hosted checkout only** (no card form in our app) | Keeps us at **PCI-DSS SAQ A** — no PAN/CVV ever touches our API or Angular. |
| Crediting authority | **Server-to-server webhook only** | The browser redirect is spoofable and is used for UX status only. |
| Integration into existing model | **Additive** — a verified webhook writes one `PaymentTransaction` | Reuses `PaymentService` balance/gating unchanged **for credits** (refunds need a change — see §9.1). |

### The one line we must never cross
The platform must **never receive, hold, pool, or route** tuition funds, and must never do split-payments or platform-level wallets/balances. Every intention uses the **tenant's own Secret Key**, so money settles to the center's Paymob account. Crossing this line converts us into a payment aggregator that legally requires a Central Bank of Egypt PSP license.

---

## 2. How it fits the existing architecture

Muthabr is .NET 11 Clean Architecture (`Domain` → `Application` → `Infrastructure` → `Api`). The integration follows the existing **port/adapter** convention exactly:

- **Ports** (interfaces) live in `src/Muthabr.Application/Abstractions/` — like `IEmailSender`, `IWhatsAppSender`.
- **Adapters** (HTTP/crypto) live in `src/Muthabr.Infrastructure/` and are wired in `DependencyInjection.cs`.
- **Per-tenant credentials** mirror the existing WhatsApp settings pattern (`WhatsAppSettingsController` + `IWhatsAppSettingsService`), **but encrypted at rest** (WhatsApp stores its token in plaintext; a charge-creating Paymob secret must not).
- **HMAC verification** reuses the repo precedent `HmacStreamTokenService` (HMAC + `CryptographicOperations.FixedTimeEquals`).
- **Background reconciliation** uses **Hangfire** (already referenced) with the `IExecutionContextOverride` tenant-scoping pattern from `DocumentIngestionJob`.
- The webhook is `[AllowAnonymous]` and lands under `api/` — verified safe: `AddAuthorization()` has **no fallback policy**, and the SPA `MapFallbackToFile` regex already excludes `api/`.

---

## 3. Payment methods & Paymob mechanics (web-verified)

**Unified Intention flow (current, recommended):**
1. Backend loads the **tenant's** Secret Key + integration IDs and `POST https://accept.paymob.com/v1/intention/` with header `Authorization: Token <SECRET_KEY>` and body: `amount` (in **cents/piastres**, EGP 50.00 → `5000`), `currency:"EGP"`, `payment_methods:[<integration IDs as ints>]`, `billing_data{first_name,last_name,email,phone_number}`, `items[]`, `special_reference` (our order ref), `notification_url`, `redirection_url`, `extras`.
2. Response (`201`) returns `client_secret` (**1-hour, one-time**), `id` (intention id), `intention_order_id` (appears in webhooks as `obj.order.id`).
3. Redirect the payer to **Unified Checkout**: `https://accept.paymob.com/unifiedcheckout/?publicKey={PUBLIC_KEY}&clientSecret={CLIENT_SECRET}`. They pick a method and pay there.
4. **Two callbacks fire:**
   - **Transaction Processed callback** — server-to-server `POST` to `notification_url`, fields nested under `obj`. **This is the sole authority for crediting.**
   - **Transaction Response callback** — browser redirect to `redirection_url`, same data as flat query params. **UI only; never credit from it.**

**Per method:**

| Method | Selected via | Payer experience | Timing |
|---|---|---|---|
| **Cards** (incl. Meeza) | Card integration ID | Card form on Paymob's hosted page, 3-D Secure OTP | Usually synchronous |
| **Vodafone / Orange / Etisalat Cash** | Wallet integration ID | Enters wallet mobile number → push/OTP approves on their phone | **Async** — can settle seconds–minutes later |
| **InstaPay** | InstaPay integration ID | Redirect/handoff to bank-app / InstaPay | **Async** |

> ⚠️ **Async methods (wallets, InstaPay) may not fire the processed webhook as reliably as cards.** The Hangfire reconciliation job (§6) is therefore **mandatory**, not a nicety — and §9.2 covers a real "dropped forever" hole it must close. **Verify per-method webhook firing in the tenant's sandbox before GA.**

**Credentials a center supplies** (stored per tenant): Secret Key (backend), Public Key (browser), **HMAC Secret** (webhook verification), Integration IDs (per method), and API Key **only if** we ship refunds. All except HMAC Secret + API Key differ between **test** and **live**.

**HMAC (SHA-512):** computed over a fixed **20-field** concatenation of the `obj.*` values, **no delimiter**, booleans lowercase, nulls empty, compared as lowercase hex. Exact order:
`amount_cents, created_at, currency, error_occured` *(Paymob's misspelling — verbatim)*`, has_parent_transaction, id, integration_id, is_3d_secure, is_auth, is_capture, is_refunded, is_standalone_payment, is_voided, order.id, owner, pending, source_data.pan, source_data.sub_type, source_data.type, success`.

---

## 4. Data model

All new entities implement `ITenantOwned` (inherit the global tenant query filter automatically). Enums are persisted `HasConversion<string>().HasMaxLength(20)` per repo convention.

### 4.1 `PaymobAccount` — per-tenant merchant credentials *(dedicated entity, not columns on `Tenant`)*
Chosen over bloating `Tenant` because it needs rotation metadata, environment coexistence, and its own audit surface.

| Field | Notes |
|---|---|
| `Id`, `TenantId` | `ITenantOwned` |
| `Environment` | `Test` \| `Live` |
| `IsEnabled` | kill switch per tenant |
| `PublicKey` | **plaintext** (non-secret, `egy_pk_…`) |
| `SecretKeyEnc`, `HmacSecretEnc` | **ciphertext** via `ISecretProtector` |
| `ApiKeyEnc` | **deferred to the refund-initiation workstream (D1)** — not stored in v1 |
| `PreviousHmacSecretEnc`, `PreviousHmacValidUntilUtc` | HMAC-rotation overlap window (§9.13) |
| `CardIntegrationId`, `WalletIntegrationId`, `InstaPayIntegrationId`, `MeezaIntegrationId` | `int?` |
| `WebhookRouteToken` | opaque, unique — defense-in-depth path segment |
| `LastValidatedAtUtc`, `LastValidationResult` | onboarding health |

Constraints: `UNIQUE(TenantId, Provider, Environment)`, `UNIQUE(WebhookRouteToken)`.

### 4.2 `PaymentIntent` — the server-authoritative pending order *(written before redirect)*

| Field | Notes |
|---|---|
| `Id`, `TenantId`, `StudentId`, `StudentSubscriptionId?` | |
| `SpecialReference` | `UNIQUE`, a fresh **v4 Guid**; sent as `special_reference`, echoed back as `order.merchant_order_id`. **See §9.9 — this field is *unsigned*.** |
| `IntentionId`, `IntentionOrderId` | Paymob ids; `IntentionOrderId` == signed `obj.order.id` (the **trust anchor**, §9.9) |
| `IntendedAmountCents` | **`long`** — the ONLY authoritative amount for anti-tamper reconciliation |
| `CurrencyCode` | must be `EGP` (§9.11) |
| `Status` | `Pending \| Paid \| Failed \| Expired \| Refunded` |
| `Method?`, `ClientSecretExpiresAtUtc`, `PaidAtUtc`, `FailureReason?`, `PaymentTransactionId?` | |

### 4.3 `PaymentGatewayEvent` — inbound-webhook idempotency + audit ledger

| Field | Notes |
|---|---|
| `Id`, `TenantId`, `PaymentIntentId?` | |
| `GatewayTransactionId` | `obj.id`; **`UNIQUE(Provider, GatewayTransactionId)`** — primary dedupe key |
| `PayloadHash` | SHA-256 of the raw body — **store the hash, never the body** (PII + masked PAN) |
| `HmacValid, Success, Pending, IsRefunded, IsVoided, AmountCents, CurrencyCode` | extracted scalars |
| `Outcome` | `Credited \| Duplicate \| IntentNotFound \| AmountMismatch \| CurrencyMismatch \| Pending \| Failed \| HmacRejected \| Refund \| Void` |
| `ResultingPaymentTransactionId?`, `ReceivedAtUtc`, `ProcessedAtUtc?` | |

### 4.4 `PaymentTransaction` — **existing, extended additively**

Add two nullable columns; every existing field/semantic is untouched so `PaymentService` keeps working for credits:
- `PaymentIntentId : Guid?` (FK, `Restrict`)
- `GatewayTransactionId : string?` (`obj.id`)

Indexes enforcing **exactly-once credit** (with the §9.3/§9.8 corrections baked in):
- `UNIQUE(GatewayTransactionId) WHERE GatewayTransactionId IS NOT NULL`
- `UNIQUE(PaymentIntentId) WHERE PaymentIntentId IS NOT NULL AND Amount > 0` — **credit rows only**, so a later negative refund row against the same intent is allowed (§9.8).

A gateway credit row is shaped identically to what `PaymentService.RecordAsync` produces: `Amount = obj.amount_cents/100`, `CurrencyCode='EGP'`, `PaymentMethod='Paymob:<sub_type>'`, `ReferenceNumber=obj.id`. Existing offline (cash) rows leave both new columns null and are ignored by the filtered indexes.

**Migration:** `AddOnlinePayments` — 3 tables + 2 columns + filtered unique indexes; regenerate `AppDbContextModelSnapshot`. Do not hand-edit; regenerate via `dotnet ef migrations add`.

---

## 5. End-to-end flow

```
Parent/Student (portal)                Backend (tenant-scoped)                 Paymob
──────────────────────                 ───────────────────────                 ──────
1. Open "Pay now"  ───────────────────▶ GET  /portal/payments/context
                                         (server computes outstanding balance)
2. Confirm         ───────────────────▶ POST /portal/payments/create-intent
                                         · authorize payer→student (§9.5-9.7)
                                         · amount = server-computed balance (no client amount)
                                         · persist PaymentIntent(Pending, IntendedAmountCents)
                                         · POST /v1/intention/ (tenant Secret Key) ─────────▶ 201 {client_secret, order_id}
3. Redirect to Unified Checkout ◀──────  { checkoutUrl }
4. Pay on Paymob's hosted page ──────────────────────────────────────────────────────────▶ (card OTP / wallet push / InstaPay)
5. Browser redirect to /pay/return?reference=…   (UI status only — NEVER credits)
                          POST notification_url  ◀─────────────────────────────────────────  Transaction Processed callback
                                         WEBHOOK (AllowAnonymous):
                                         · resolve intent by special_reference (IgnoreQueryFilters)
                                         · load THAT tenant's HMAC secret; verify HMAC-SHA512 (FixedTimeEquals)
                                         · fail-closed on any decrypt/verify error (§9.10)
                                         · reconcile: obj.order.id==IntentionOrderId (§9.9) AND
                                           amount_cents==IntendedAmountCents AND currency AND integration_id∈tenant
                                           AND is_standalone_payment/captured (§9.4)
                                         · scope writes via IExecutionContextOverride(tenantId)
                                         · IF intent.Status==Pending: create ONE PaymentTransaction
                                           + PaymentGatewayEvent, flip intent→Paid, single SaveChanges
                                         · duplicate/concurrent → unique-index collision → 200 (no double credit)
6. /pay/return polls GET /portal/payments/{ref}/status  ──▶ Paid → receipt (NotificationService)
```

**Reconciliation (Hangfire, ~every 10 min):** for each tenant with intents not yet settled, inquire Paymob and run the **same idempotent credit path** — catches missed webhooks and late async wallet/InstaPay settlements (§6, §9.2).

---

## 6. Reliability & reconciliation

- **Recurring dispatcher** selects distinct `TenantId`s owning unsettled intents, enqueues a per-tenant worker (fresh DI scope + own `IExecutionContextOverride`, the `DocumentIngestionJob` shape).
- Worker inquires each intent via Paymob and feeds any gateway-confirmed success into the **same** credit path — the unique `GatewayTransactionId` makes it race-safe against a webhook arriving simultaneously.
- **Poll for a full settlement window (≥72h), decoupled from `client_secret` expiry (§9.2).** `client_secret` expiring (1h) only means "can't start a *new* checkout" — the payment can still complete later. Mark an intent `Expired`/`Failed` **only after** a gateway inquiry confirms no success/pending exists.
- **Inbound reversal callbacks** (`is_refunded`/`is_voided`) are handled in v1 even though refund *initiation* is deferred (§9.12).
- **"Paid but not credited" alerting is mandatory** (§9.14): any `HmacRejected`/`AmountMismatch`/`CurrencyMismatch`/`Rejected` outcome raises a Serilog Warning **and** an in-app notification to the owning CenterAdmin, surfaced on an admin activity view with an "investigate / credit anyway" action.

---

## 7. Secrets, onboarding & observability

### 7.1 Encryption at rest — one canonical protector
A single `ISecretProtector` port (`Protect`/`Unprotect`) with **one** adapter (the four design agents proposed two incompatible backends — §9.16 forbids letting them coexist). Non-negotiables regardless of backend:
- **Persisted across redeploys & protected at rest** — the Docker branch makes an ephemeral key ring a critical footgun (§9.10, §9.15).
- **Master key from env/KMS**, never `appsettings` under source control, **never the JWT signing key** (§9.15) — `HmacStreamTokenService` reuses the JWT key today; do **not** copy that here.
- **Fail-closed:** a decrypt failure must reject the webhook (401/never credit) — it must never fall through to unverified crediting.
- **Startup self-test:** `Protect`→`Unprotect` round-trip at boot so a broken ring fails fast.
- `ProductionGuards.Enforce` gains a check: refuse to boot in Production if payments are enabled with an empty/dev master key (mirrors the existing `DevSigningKeyMarker` check).

**Chosen backend (D3 — settled):** an **AES-256-GCM `ISecretProtector`** that encrypts each center's Paymob secrets directly with a **master key from configuration/environment** (`Payments:KeyProtection`). Ciphertext is a keyed, versioned envelope — fresh CSPRNG nonce per call, with the key id embedded so the master key can be rotated without orphaning older ciphertext; GCM's auth tag makes `Unprotect` fail-closed. Data Protection is **not** used (it has no env-var symmetric-key ring protector, and nothing else in the app needed it). A dev key ships in `appsettings.json`; `ProductionGuards` refuses it — Production supplies a real 32-byte key via env (`Payments__KeyProtection__Keys__<id>=<base64>` + `Payments__KeyProtection__ActiveKeyId=<id>`).

### 7.2 Onboarding (`api/v1/settings/paymob`, Teacher/CenterAdmin — mirrors WhatsApp)
- `PUT` validates **environment/key-prefix agreement** (Live ⇒ `egy_sk_live_`/`egy_pk_live_`; Sandbox ⇒ `_test_`) and runs a **live throwaway EGP 1.00 intention** to prove the Secret Key + Integration IDs are valid and matched — this catches Paymob's #1 bug (test key + live integration id → 404). HMAC secret is confirmed by the sandbox test-payment (only a real callback proves it).
- `GET` returns **masked** status only (configured, environment, last-4, integration IDs, last-validated) — **never** a secret.
- `DELETE` clears secrets + disables online payments.
- `POST …/rotate-hmac` begins an overlap-window rotation (§9.13).

### 7.3 Log hygiene (§9.17)
Register a Serilog whitelist masking policy for `SecretKey`/`HmacSecret`/`ApiKey`/`hmac`/`clientSecret`; never log whole credential/option/DTO objects; the webhook logs only `obj.id`/order id/tenant id/outcome — **never** the raw body, the `hmac`, `source_data.pan`, or the `Authorization` header.

---

## 8. Frontend touchpoints (Angular, `web/`)

- **Wire the Phase-6 slot:** `ChildOverviewDto` gains `OutstandingBalance` + `CanPayOnline` (keep `OverduePayments`); `StudentDashboardDto` gains `OutstandingBalance`, `CurrencyCode`, `CanPayOnline`. Populated in `ParentPortalQueries`/`StudentPortalQueries` (`CanPayOnline` from an `IPaymobSettingsService.IsConfigured` check).
- **New pages:** `portal-pay.ts` (student, self), `family-pay.ts` (parent, `:studentId`), and a shared `pay-return.ts` that reads **only our own** `?reference=` and polls status (never trusts Paymob redirect params).
- **Teacher "Send pay link":** on the overdue list in `payments-page.ts` — `create-intent(studentId)` then copy/share the checkout URL (reuses the existing WhatsApp share). Amount is server-computed; the teacher never types it.
- **Receipt:** add `NotificationType.PaymentReceipt = 7` (enum currently ends at `System = 6`) and `NotificationService.SendPaymentReceiptAsync`, called by the webhook after crediting.
- **Consent (§9.18):** a privacy-notice acknowledgement at the pay-now step (name/phone/email are forwarded to Paymob — Egypt PDPL). Source `billing_data` from existing Student/Parent records rather than duplicating PII.

---

## 9. Security review findings — folded into the design

The adversarial red-team produced these. **Ordered by severity.** Each is already reflected above; this section is the audit trail and the "definition of done" for security.

### Critical
**9.1 — Refunds/chargebacks do not re-lock time-based gating.** `PaymentService.GetPaidThroughUtcAsync` anchors paid-through to `MAX(PaymentDateUtc)` and is **sign-blind**; for `OneTime` it returns `null` (unrestricted) if *any* payment exists. A compensating **negative** transaction dated "now" pushes paid-through *forward* → a parent can pay, get the child unlocked, then charge back and keep monthly/quarterly/one-time access. **Fix:** make gating refund-aware — pick the paid-through anchor from `Amount > 0` non-reversed rows; treat `OneTime` as settled only when **net paid > 0**; ideally set an explicit re-lock on reversal. ⚠️ **This means the "zero changes to existing gating" property holds for credits only — refund support requires editing `PaymentService`.**

**9.2 — Async wallet/InstaPay payment dropped forever.** If a wallet/InstaPay webhook is missed *and* the intent was swept to `Expired` (1h `client_secret` window), reconciliation never re-examines it (it polls only `Pending`) → money captured, student never credited/unlocked. **Fix:** decouple `client_secret`-expiry from "unpayable"; keep polling ≥72h; the webhook must never reject solely because `Status==Expired` (status is advisory; idempotency is the unique `GatewayTransactionId`).

**9.10 / 9.15 — Ephemeral key ring → HMAC-bypass or lost payments.** No `PersistKeysTo…` exists in the repo today; on the Docker branch the Data Protection ring is container-ephemeral. After a redeploy `Unprotect()` throws → either every webhook fails HMAC forever (paid students locked out) **or**, if any catch-path skips verification, the anonymous webhook credits **without a signature** (anyone with a `special_reference` unlocks a non-payer). **Fix:** persisted+protected ring (or KMS master key); **fail-closed** webhook; boot-time round-trip self-test; `ProductionGuards` master-key check.

### High
**9.3 — Double-credit via distinct `obj.id` for one order.** Auth+capture, pending→settled, and retries each carry a *different* `obj.id`, so `UNIQUE(GatewayTransactionId)` alone doesn't stop two credits for one order; the per-intent index was never populated. **Fix:** set `PaymentIntentId` on the credit row, gate crediting on `intent.Status == Pending` (flip to `Paid` in the same `SaveChanges`), and keep the `Amount > 0` filtered-unique on `PaymentIntentId`.

**9.8 — The per-intent unique index would block the refund row.** A compensating negative refund row naturally carries the same `PaymentIntentId` → the `UNIQUE(PaymentIntentId)` insert is rejected and the webhook's race handler swallows it as a "duplicate." **Fix (already in §4.4):** make that index `WHERE Amount > 0`, so credits are unique per intent but a negative refund row is allowed; distinguish a credit-key violation from an ordinary duplicate.

**9.9 — Lookup key `merchant_order_id` is NOT HMAC-signed.** Tenant/intent/amount selection keys off `obj.order.merchant_order_id`, which is **not** in the 20 signed fields (the signed field is `order.id`). A payer can replay their own validly-signed payload with `merchant_order_id` swapped to another equal-amount intent. **Fix:** require the **signed** `obj.order.id == PaymentIntent.IntentionOrderId` as a **mandatory, fail-closed** condition; treat `merchant_order_id` as a candidate lookup only.

**9.5 — Cross-tenant webhook confusion (path token vs body reference).** `/webhook/{routeToken}` (tenant A) plus a body `special_reference` (tenant B) with no binding, and ambiguity over which tenant's HMAC secret authenticates. **Fix:** the **intent** is the single source of truth — take `TenantId`/`StudentId`/`IntendedAmountCents`/HMAC secret from the resolved intent's tenant; additionally require the `WebhookRouteToken`'s tenant to equal the intent's tenant; reject on mismatch. Never source the HMAC secret from the path token.

**9.6 — `ResolveAndAuthorizePayerAsync` is the only authz on payer endpoints; pin it.** **Fix:** Student ⇒ ignore any supplied id, resolve strictly by `Student.UserId == currentUser.UserId`; Parent ⇒ require a `StudentParent` link with **both** `ParentId == caller.Parent.Id` **and** `StudentId == target`; Teacher/CenterAdmin ⇒ load via the tenant-filtered repo (cross-tenant ⇒ NotFound). Add IDOR tests per role.

**9.7 — PlatformAdmin leaks every center's balances.** `BypassTenantScope => PlatformAdmin` disables the global filter, and PlatformAdmin is refused only on `create-intent`. **Fix:** refuse PlatformAdmin on **all three** payer endpoints (context, create-intent, status) — never rely on the global filter for a role that bypasses it.

**9.11 — EGP assumed while `PaymentPlan.CurrencyCode` is free-form.** A non-EGP plan → owed "100" is sent as `10000` cents **as EGP**; the anti-tamper check passes (both sides EGP) and the student unlocks having paid a fraction. **Fix:** reject online payment for any plan/subscription whose currency ≠ `EGP`; reconcile the intent currency against the plan currency; tighten `CreatePlanRequestValidator`.

**9.12 — `is_refunded`/`is_voided` follow-up callbacks dropped with no audit.** These arrive whether or not we built refund *initiation*. **Fix:** handle them in v1 — record a `Refund`/`Void` `PaymentGatewayEvent`, set `PaymentIntent.Status=Refunded`, write the compensating negative row (per 9.8), and re-lock gating (per 9.1).

### Medium
**9.4 — Crediting doesn't require capture.** `is_auth && !is_capture` (authorized, not captured) would credit. **Fix:** require `is_standalone_payment==true` (or a completed capture) for the sale integrations in scope; reject/hold auth-only.

**9.13 — HMAC rotation modeled in only some components.** **Fix:** the verifier tries the current secret, then `PreviousHmacSecret` while `PreviousHmacValidUntilUtc` is in the future — each via `FixedTimeEquals`.

**9.14 — Business-mismatch returns 200 with money stranded silently.** **Fix:** mandatory Serilog Warning **and** in-app CenterAdmin notification + admin reconciliation view (see §6).

**9.17 — No log-masking policy exists yet.** **Fix:** §7.3.

**9.18 — PDPL: no consent/privacy-notice capture point.** **Fix:** §8 consent step; minimize PII.

**9.20 — Bind `integration_id` + `order.id` to the resolved intent** (within-tenant mis-credit / replay). Covered by the 9.9 + §5 reconciliation conditions.

**9.21 — `StudentParent` is not `ITenantOwned`** — the parent-child authz join carries no tenant filter, and it's about to become load-bearing for money. **Fix:** add `ITenantOwned` (+`TenantId`) to `StudentParent`, or codify that every authz use anchors on a tenant-owned `Parent.Id`. Prefer adding `ITenantOwned`.

### Low
**9.16 — Two incompatible encryption backends proposed.** Ship exactly one protector over the encrypted columns (§7.1).
**9.30 — `IntendedAmountCents` typed `int` in one component.** Standardize on **`long`** everywhere; long-to-long comparison.
**9.31 — Keep `special_reference` / `WebhookRouteToken` CSPRNG (Guid v4), fail-closed** so the existence/timing oracle stays negligible; no human-readable reference scheme.
**9.32 — Don't store the API Key until refunds ship** (least privilege); keep the masked-PAN concatenation string out of logs.

---

## 10. Testing strategy

- **HMAC vector test:** `PaymobHmacPayload` reproduces a known 20-field concatenation + SHA-512 (including the `error_occured` misspelling, lowercase bools, empty `source_data.pan` for wallets).
- **Idempotency:** same `obj.id` twice → exactly one `PaymentTransaction`; two *different* `obj.id`s for one `special_reference` → exactly one credit (9.3). *Note:* EF InMemory ignores filtered-unique indexes — assert these on **SQLite/relational**, not InMemory.
- **Anti-tamper:** amount/currency/`order.id` mismatch → no credit, event recorded, 200.
- **Authorization/IDOR:** student→other student, parent→unlinked child, PlatformAdmin→any (9.5–9.7) all rejected with no balance leak.
- **Fail-closed crypto:** decrypt failure → webhook rejects, never credits (9.10).
- **Refund re-lock:** pay Monthly, add full negative reversal dated later → `IsPaymentCurrentAsync == false` (9.1); credit-then-refund persists **both** rows (9.8).
- **Gating regression:** an online credit unlocks QR attendance/materials exactly like a cash row.

---

## 11. Decisions (locked 2026-07-19)

| # | Decision | Locked choice |
|---|---|---|
| **D1** | Refund scope in v1 | ✅ **Process inbound `is_refunded`/`is_voided` callbacks + gating re-lock (9.1, 9.12) in v1.** Defer the refund-*initiation* UI and storing the Paymob **API Key** to a follow-up workstream (smallest secret footprint). |
| **D2** | Self-service granularity | ✅ **Pay full outstanding balance only.** The client never sends an amount; the server charges the whole balance. Closes the token-payment-unlocks-a-month exploit (9.5). Per-subscription payment is a later, coverage-aware addition. |
| **D3** | Encryption backend + master-key home | ✅ **AES-256-GCM `ISecretProtector`** keyed from an **environment-variable master key** (`Payments:KeyProtection` — keyed/rotatable envelope, fresh nonce, fail-closed). Data Protection removed (no env-symmetric ring protector; nothing else used it). Dev key in `appsettings.json`, refused in Production by `ProductionGuards`; real key via `Payments__KeyProtection__Keys__<id>` + `ActiveKeyId`. |
| **D4** | Test + Live coexistence | ✅ Allow one Test **and** one Live `PaymobAccount` per tenant (`UNIQUE(TenantId, Provider, Environment)`). |
| **D5** | `StudentParent` isolation | ✅ **Add `ITenantOwned` + `TenantId`** (backfilled from the linked student) so the global tenant filter covers it (9.21). One-time backfill migration. |
| **D6** | SPA origin for `redirection_url` | ✅ Reuse **`AppOptions.PublicWebUrl`** → `{PublicWebUrl}/pay/return?reference=…`. No new config. |

**Still needs an infra owner** (not a blocker for Phase A code, only for storing *real* secrets): the D3 master-key location.

---

## 12. Phased rollout (feature-flagged, sandbox-first)

1. **Phase A — schema + crypto, dark.** Entities, migration, `ISecretProtector` (+ persisted key ring + `ProductionGuards`), settings endpoints. Feature flag **off**. No payer-facing surface.
2. **Phase B — single-tenant sandbox.** One pilot center enters **test** keys; run real card **and** wallet **and** InstaPay test payments to **verify per-method webhook firing** and reconciliation. Validate HMAC, idempotency, anti-tamper, fail-closed.
3. **Phase C — limited live pilot.** A few centers on **live** keys, capped, with the reconciliation + alerting dashboards watched.
4. **Phase D — GA.** With a **kill switch** that stops *new* intentions while still crediting in-flight webhooks (never drop money).

**Definition of done for "secure enough to take real money":** every Critical + High in §9 closed and covered by a test; sandbox proves all four methods webhook + reconcile; key ring persisted/protected with a boot self-test; log masking verified.
