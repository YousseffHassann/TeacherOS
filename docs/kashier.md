# Kashier payments (card, wallet, Basata kiosk)

Kashier runs alongside Paymob. Each center connects its **own** Kashier account under
**Settings → Online payments → Kashier**, and the money goes straight to that account. A center can
connect Paymob, Kashier or both; families see every method that is switched on.

Written against <https://developers.kashier.io> (December 2026). It has been tested against a local
stand-in built from those docs, **not yet against Kashier itself** — see "Before going live".

## Switching it on (platform)

| Setting | Value |
|---|---|
| `Payments__Kashier__Enabled` | `true` |
| `Payments__Kashier__ServerIpAddress` | this server's public outbound IPv4 — centers must add it to their secret key's allow-list |
| `Payments__KeyProtection__Keys__<id>`, `Payments__KeyProtection__ActiveKeyId` | a real master key; Production refuses to start with the `dev` one |
| `App__PublicWebUrl` | the public HTTPS address — Kashier sends its webhooks there |

Switching it off stops new payments only. Payments already started, including kiosk codes already
handed out, are still credited.

## Connecting a center

1. Merchant ID (`MID-…`) from the Kashier dashboard.
2. A secret key with **Payment sessions: Write** and **Transactions: Read**, with our server's IP on
   its allow-list.
3. The **Payment API key** for the same mode (test or live).
4. For kiosk payments, ask Kashier to enable **Basata** on the account.

There is no webhook to register: every payment carries its own callback address.

If any provider is connected in Live, only Live accounts are offered, so a test card can never settle
a real balance.

## How it works

| | Card / wallet | Kiosk |
|---|---|---|
| Start | `POST {api}/v3/payment/sessions` | `POST {fep}/v3/orders`, `GENERATE_CODE` / `BASATA` |
| Family sees | Kashier's hosted page | a code and its expiry on `/pay/return?reference=…` |
| Paid when | webhook `pay` / `SUCCESS` | the same — generating a code also reports `SUCCESS`, and is ignored |

- **Webhook** — `POST /api/v1/payments/kashier/webhook`, verified with the center's Payment API key
  (`x-kashier-signature`). The body lists its own signed fields, so `KashierCallback` accepts only
  plain field names and insists that amount, currency, reference, status and transaction id are signed.
- **Crediting** — `GatewayPaymentSettlement`, shared with Paymob. Only the amount stored by our server
  is credited, once. A transaction reported "pending" and later "paid" under the same id is credited.
- **Lost webhooks** — `KashierReconciliationJob` asks Kashier about pending payments every 10 minutes.
  A payment expires 72 hours after its checkout or code lapses; a later webhook still credits it.
- **Paying twice** — codes can't be cancelled. Asking again returns the unpaid code if the amount is
  unchanged, and the payment page warns about an unpaid code.
- **Removing an account** is refused while a kiosk code can still be paid, because its webhook could no
  longer be verified.
- **Refunds** are made in the Kashier dashboard. The webhook records them; a full refund closes a
  purchased lesson, a partial one does not.

## Before going live

Kashier says kiosk payments may not work in its sandbox, so plan one small real payment per method.

- [ ] Card and wallet payment in test mode: the balance clears and the receipt arrives.
- [ ] A real kiosk code, paid at a Basata outlet. **Check how long codes stay valid** — the only example
      in Kashier's docs shows an expiry earlier than its creation time. An expiry in the past is treated
      as unknown, and the page then says "pay as soon as you can".
- [ ] A refund from the dashboard: it appears in the student's history.
- [ ] If Kashier adds its fee to what the family pays, the webhook amount won't match ours and the
      payment is recorded as a mismatch, **not credited**. Keep fees on the merchant side.
