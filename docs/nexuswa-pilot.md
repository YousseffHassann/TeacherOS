# NexusWa gateway

NexusWa runs as a second WhatsApp gateway **alongside** WaPilot, selected per center. WaPilot
remains the default and its code paths are untouched; a center on WaPilot behaves exactly as
before NexusWa existed, and the WaPilot credential columns are never shared with or modified
by the NexusWa path.

## How it is wired

- **Choice:** `Tenants.WhatsAppGateway` (nullable). `NULL`/`WaPilot` = classic path,
  `NexusWa` = the QR gateway. Two ways to set it:
  - **The teacher, self-service (the normal way):** the Account-settings card offers
    "Scan a QR code" vs "Use a WaPilot instance" whenever the server has NexusWa configured
    (`WhatsAppSettingsDto.NexusWaAvailable`); picking one calls
    `PUT /api/v1/settings/whatsapp/gateway` with `{ "gateway": "NexusWa" | "WaPilot" }`.
    Choosing NexusWa on a server without it configured is a 409. Switching keeps the other
    gateway's link saved — it is not an unlink — so switching back restores it.
  - **A platform admin, per center:** `PUT /api/v1/admin/tenants/{id}/whatsapp-gateway` with
    body `{ "gateway": "NexusWa" }` (`null` or `"WaPilot"` to revert), for forcing a center
    or attaching an existing instance (next bullet).
- **Attaching an existing instance:** Account settings can only *create* a fresh NexusWa
  instance. To put a center on a number that was linked from the NexusWa dashboard, pass its
  instance id in the same call: `{ "gateway": "NexusWa", "nexusWaInstanceId": "<id>" }`
  (rejected with 409 for any other gateway). Note that the center's **Unlink** button then
  logs *that* instance out on the platform — it does not merely detach it.
- **Topology:** TeacherOS is one NexusWa *tenant* (one server-level API key). Each center
  that links a number is one NexusWa *instance*, created by TeacherOS and stored in
  `Tenants.NexusWaInstanceId` — mirroring the existing one-number-per-center model.
- **Routing:** every send site resolves the center's gateway through
  `IWhatsAppSenderResolver`; with the flag unset the resolved route is the classic sender
  with the classic credentials.
- **Linking UX:** the same Account-settings card. With "Scan a QR code" chosen the
  paste-credentials form becomes a single "Connect & show QR" button; the server creates +
  starts the instance and the existing 15-second poll renders the rotating QR (NexusWa
  rotates it every 30–60 s; each poll refetches). The method selector is only shown while
  nothing is linked on the current gateway; Unlink brings it back.

## Configuration (`NexusWa` section — all empty = pilot off)

| Key | Env override | Meaning |
|---|---|---|
| `BaseUrl` | `NexusWa__BaseUrl` | Deployment host. Not public yet; initially a Cloudflare Tunnel hostname, expected to change — never hardcode. |
| `ApiKey` | `NexusWa__ApiKey` | Tenant API key (`nwa_live_…`), shown once at creation. |
| `WebhookSecret` | `NexusWa__WebhookSecret` | `whsec_…` returned once when registering the webhook. Empty = the webhook endpoint rejects everything (fail closed). |

ProductionGuards refuses to boot with exactly one of `BaseUrl`/`ApiKey` set.

**Staging (MonsterASP, `deploy-stg.yml`):** the deploy merges three `staging`-environment
secrets — `NEXUSWA_BASE_URL`, `NEXUSWA_API_KEY`, optional `NEXUSWA_WEBHOOK_SECRET` — into
`appsettings.Production.json`, the same way the CloudConvert key is injected, so a new tunnel
hostname or a rotated key is a secret edit plus a workflow re-run rather than a rewrite of
`APPSETTINGS_PRODUCTION`. With neither of the first two set the step is a no-op.

Webhook registration (once, against the NexusWa API): subscribe
`message.received`, `message.failed`, `instance.connected`, `instance.disconnected` to
`https://<teacheros-host>/api/v1/whatsapp/nexuswa/webhook`, then store the returned secret
as `NexusWa__WebhookSecret`. The handler verifies
`sha256=HMAC_SHA256(secret, timestamp + "." + rawBody)` in constant time, rejects
timestamps older than 300 s, and dedupes on the envelope id (`NexusWaWebhookEvents` table —
payload *hash* only, never the payload).

## Behaviour to know about

- **A `true` from a send means accepted (202 "Queued"), not delivered** — the same
  semantics WaPilot already has. No UI copy should claim delivery on the strength of it.
- **Idempotency:** every POST carries an `Idempotency-Key`; the only retry is a single
  429-with-`Retry-After` (≤ 30 s) replaying the same key.
- **Opt-out is never retried.** A `contacts.opted_out` refusal (or an opt-out
  `message.failed` webhook) is recorded in `WhatsAppOptOuts`, and the pilot sender skips
  recorded numbers before calling out. NexusWa is authoritative: TeacherOS only mirrors its
  signals and never clears platform-side state. Rows are per-center; surfacing them in the
  school UI is a follow-up.
- **`quota.exceeded` / `tenant.suspended`** are logged as errors and the message dropped —
  retrying cannot help until an operator acts.
- **Unlinking** (`DELETE /api/v1/settings/whatsapp` on NexusWa) logs the instance out and
  forgets its id; the instance itself stays on NexusWa (NexusWa cannot delete an instance
  that has conversations — its delete fails on a foreign key). Because instance names are
  the center slug and unique per NexusWa tenant, the next connect's create call answers
  `instances.name_taken`. The client then looks the instance up by name and **adopts it if
  the engine can still start it**; otherwise it creates a fresh instance named
  `<slug>-<yyyyMMddHHmm>` (NexusWa's own logout leaves the engine-side session gone and its
  start never re-creates it, so a logged-out row is dead — `engine.unavailable` — and the
  teacher would otherwise wait on a QR that never comes). Dead rows accumulate on the NexusWa
  dashboard; they don't count toward its instance quota.
- **`unavailable` state:** when a poll finds an instance that needs a start and NexusWa
  refuses it, the settings card shows a warning with Unlink instead of a "loading" QR.
  Unlink + Connect provisions afresh as above.

## Constraints

- NexusWa's M9 hardening is unfinished (security headers, encryption at rest for stored
  secrets, retention/GDPR endpoints, load testing). Now that any teacher can opt in, close
  those before promoting the option beyond test servers — or leave `NexusWa` unconfigured
  there, which hides the option entirely.
- The transport is an unofficial WhatsApp Web bridge: **link a spare SIM**, never a
  business-critical or personal number — automated numbers can be banned with no appeal.
  The card says so above the Connect button.
- Media messages are out of scope (TeacherOS only sends text today).
