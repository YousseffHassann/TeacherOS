# NexusWa pilot gateway

NexusWa is being **evaluated, not adopted**. It runs as a parallel WhatsApp gateway behind a
per-center flag that is **off by default**; WaPilot remains the primary gateway and its code
paths are untouched. Turning the flag off for a center restores exactly the pre-pilot
behaviour — the WaPilot credential columns are never shared with or modified by the pilot.

## How it is wired

- **Flag:** `Tenants.WhatsAppGateway` (nullable). `NULL`/`WaPilot` = classic path,
  `NexusWa` = pilot. Flip it per center as a platform admin:
  `PUT /api/v1/admin/tenants/{id}/whatsapp-gateway` with body `{ "gateway": "NexusWa" }`
  (`null` or `"WaPilot"` to revert).
- **Topology:** TeacherOS is one NexusWa *tenant* (one server-level API key). Each center
  that links a number is one NexusWa *instance*, created by TeacherOS and stored in
  `Tenants.NexusWaInstanceId` — mirroring the existing one-number-per-center model.
- **Routing:** every send site resolves the center's gateway through
  `IWhatsAppSenderResolver`; with the flag unset the resolved route is the classic sender
  with the classic credentials.
- **Linking UX:** the same Account-settings card. For a flagged center the paste-credentials
  form becomes a single "Connect & show QR" button; the server creates + starts the
  instance and the existing 15-second poll renders the rotating QR (NexusWa rotates it
  every 30–60 s; each poll refetches).

## Configuration (`NexusWa` section — all empty = pilot off)

| Key | Env override | Meaning |
|---|---|---|
| `BaseUrl` | `NexusWa__BaseUrl` | Deployment host. Not public yet; initially a Cloudflare Tunnel hostname, expected to change — never hardcode. |
| `ApiKey` | `NexusWa__ApiKey` | Tenant API key (`nwa_live_…`), shown once at creation. |
| `WebhookSecret` | `NexusWa__WebhookSecret` | `whsec_…` returned once when registering the webhook. Empty = the webhook endpoint rejects everything (fail closed). |

ProductionGuards refuses to boot with exactly one of `BaseUrl`/`ApiKey` set.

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
- **Unlinking** (`DELETE /api/v1/settings/whatsapp` while flagged) logs the instance out and
  forgets its id; re-connecting creates a fresh instance. The old instance remains on the
  NexusWa side (logged out) — clean up from its dashboard if that bothers anyone.

## Pilot constraints

- **Pilot traffic only.** NexusWa's M9 hardening is unfinished (security headers,
  encryption at rest for stored secrets, retention/GDPR endpoints, load testing). Do not
  move a center's production notifications onto it until those close.
- The transport is an unofficial WhatsApp Web bridge: **link a spare SIM**, never a
  business-critical or personal number — automated numbers can be banned with no appeal.
- Media messages are out of scope (TeacherOS only sends text today).
