# Muthabr

Multi-tenant SaaS for private teachers and small education centers.
**Stack:** ASP.NET Core Web API (.NET 11) · Angular 22 · SQL Server · EF Core.

**Documentation:** [technical docs](docs/TECHNICAL.md) ·
[teacher manual](docs/manuals/teacher-manual.md) ·
[student manual (EN/AR)](docs/manuals/student-manual.md) ·
[parent manual (EN/AR)](docs/manuals/parent-manual.md) ·
[promotion kit](docs/PROMOTION.md)

## Repository layout

```
├── src/
│   ├── Muthabr.Domain/           # Entities, enums, domain rules (no dependencies)
│   ├── Muthabr.Application/      # Use cases, DTOs, FluentValidation, abstractions (ports)
│   ├── Muthabr.Infrastructure/   # EF Core/SQL Server, JWT, QR codes (adapters)
│   └── Muthabr.Api/              # Controllers, middleware, composition root
├── web/                            # Angular 21 SPA (standalone components, signals, zoneless)
├── tests/Muthabr.UnitTests/      # xUnit: billing, auth, QR rotation
└── docker-compose.yml              # SQL Server 2022
```

## Run it

```bash
# 1. SQL Server
docker compose up -d

# 2. API (http://localhost:5080, Swagger UI at /swagger)
dotnet run --project src/Muthabr.Api

# 3. SPA (http://localhost:4200)
cd web && npm start
```

Migrations and seed data run automatically at API startup.

**Seeded accounts**

| Account | Email | Password |
|---|---|---|
| Platform admin | `admin@muthabr.local` | `Admin123!` |
| Demo teacher | `teacher@demo.local` | `Teacher123!` |

## Security architecture

- **JWT access tokens (60 min) + rotating refresh tokens (14 days).** Refresh tokens are
  stored as SHA-256 hashes and revoked on every rotation; login failures never reveal
  whether the email exists.
- **Multi-tenancy by construction.** Entities marked `ITenantOwned` get an EF Core global
  query filter bound to the caller's `tenant_id` claim — no service can forget a
  `TenantId` predicate. `PlatformAdmin` bypasses the scope, soft-deleted rows are
  filtered the same way.
- **RBAC.** Roles: PlatformAdmin, CenterAdmin, Teacher, Assistant, Student, Parent — enforced
  by controller policies and mirrored by Angular route guards. An **Assistant** is a helper
  login the center owner creates (Account → Assistants); it always carries the Teacher role
  too, so it can do everything the owner can except see revenue on the dashboard or manage
  assistant accounts (the `CenterOwner` policy).
- **Central error handling.** All exceptions map to RFC 9457 ProblemDetails
  (validation → 400 with field errors, not-found → 404, conflicts → 409); internals never
  leak in 500s.

## Platform subscription (monthly, per center)

Every center pays Muthabr a monthly fee (this replaced the old serial-number license).
Approval starts a 30-day free trial; after the paid period plus a 7-day grace window,
`SubscriptionEnforcementMiddleware` answers 402 for every request from that center's
users (login, billing, health and the Paymob callbacks stay reachable, so the teacher can
still sign in and renew). Renewal is either **online** — Paymob hosted checkout on the
platform's own merchant account (`PlatformBilling:Paymob*` in configuration) — or
**manual**: the platform admin records an InstaPay/bank payment in **Admin → Centers**,
which also holds the per-center monthly price. Configuration lives under
`PlatformBilling` (default price, trial days, grace days, Paymob credentials).

## Student QR passes (monthly renewal)

Each student has a QR pass valid for one calendar month
(`GET /api/v1/students/{id}/qr-code`, printable PNG at `…/qr-code/image`). The code
embeds an opaque 256-bit token (`TOSQR1:<token>`) — no student data. Renewal is lazy:
the first request in a new month mints a fresh token; every older token is outside its
validity window and rejected on scan. Lost/leaked passes can be revoked instantly via
`POST …/qr-code/regenerate`. Teachers validate scans at
`POST /api/v1/attendance/qr-checkin` (UI: **QR Check-in** page).

**Bulk cards.** `GET /api/v1/students/qr-cards[?groupId=]` returns every printable pass
of the month (all active center students, or one group) together with the center name
and logo; passes that don't exist yet are minted in the same call. The SPA prints them
as ID-style cards, 8 per A4 page, each carrying the teacher's own logo (uploaded once at
`PUT /api/v1/settings/branding/logo` — PNG/JPG/WebP ≤ 2 MB, stored under the private
storage root) next to the center name and the Muthabr mark.

## Center identity & lesson posters

The student and parent portals wear the **teacher's brand, not ours**. Under **Account
settings → Portal identity** the teacher picks an accent colour (or extracts it from the logo
with one click) and a bilingual tagline; the portal derives its whole `--brand*` token family
from that colour in both themes, so buttons, active links, ribbons and covers follow. The
portal header shows the center logo and name (`GET /api/v1/portal/branding`), with a monogram
tile in the accent colour when there is no logo yet.

Every lesson can carry a **poster** (`PUT /api/v1/lessons/{id}/poster`, PNG/JPG/WebP ≤ 3 MB,
downscaled in the browser first). Students see lessons as poster cards with a "new" ribbon
and a video-progress bar; locked lessons show a blurred cover behind a lock; the home page
opens with a "continue learning" card for the newest lesson with unwatched videos. Lessons
without a poster get a **generated cover** (accent-to-hashed-hue gradient plus the title's
monogram), so the grid never has an empty card. Posters and logos live in private storage
and are served through signed per-user URLs whose token expiry is aligned to the day — stable
enough to be browser-cached, and changed whenever the file is replaced.

## Protected lesson content (videos, PDFs, documents)

Uploaded lesson files are protected against link-sharing and casual downloading:

- Files live in a **private storage root** (`Storage:RootPath`, gitignored) under random
  GUID names — no static-file middleware ever serves them, so there is **no direct URL**.
- Playback requires a **grant**: `POST /api/v1/lessons/resources/{id}/access` checks the
  caller (teachers: tenant scope; students: active enrollment in the lesson's group and
  the lesson must be published) and returns a stream URL carrying an **HMAC token bound
  to that resource and that user, valid for 2 hours**. A shared URL dies the same
  afternoon; a tampered one fails constant-time signature checks.
- The stream endpoint supports HTTP Range (seeking) and serves inline only — there is
  deliberately **no download endpoint** for media. Uploads are whitelisted by extension
  (mp4/webm/pdf/docx/pptx/images, 500 MB cap) with server-assigned content types.
- The Angular player blocks context menu / download control / picture-in-picture and
  overlays a **moving watermark of the viewer's email**, deterring screen recording.

Honest limit: nothing on the open web can stop a determined screen recorder — that would
need platform DRM (Widevine/FairPlay). This design ensures there is simply no stealable
file URL, and any capture is watermarked with the viewer's identity.

## Arabic / English (i18n + RTL)

The SPA is fully bilingual. A runtime dictionary service ([i18n.ts](web/src/app/core/i18n.ts))
drives every label through the `| t` pipe; the toggle in the sidebar (and on the login
page) switches language instantly, persists the choice, and flips the whole document to
**RTL** for Arabic (`dir="rtl"` + logical CSS properties). Add keys in one file to extend.

**Validation messages localize too.** The SPA sends `Accept-Language` with every request;
the API's request-localization pipeline makes FluentValidation answer in Arabic (built-in
language pack + an Arabic display-name map in
[ValidationLocalization.cs](src/Muthabr.Api/Infrastructure/ValidationLocalization.cs))
and ProblemDetails titles follow suit. Custom rules carry both languages via
`ValidationMessages.L(en, ar)`.

## Theming (light / dark)

The design system is token-driven ([styles.scss](web/src/styles.scss)): every color in
the app is a CSS custom property defined once for light and once for dark
(`:root[data-theme='dark']`). [ThemeService](web/src/app/core/theme.ts) persists the
user's choice (defaults to the OS preference) and every shell — teacher, student portal,
family portal, login — has a 🌙/☀️ toggle. Typography is IBM Plex Sans Arabic (bundled,
covers Latin + Arabic).

## Tests

```bash
dotnet test          # xUnit suite: billing state machine, QR rotation, auth flows, payments
```

## Roadmap status

**Phase 1 — done:** auth + refresh rotation, tenancy, RBAC, error handling, monthly
per-center platform billing, monthly student QR passes, student CRUD.

**Phase 2 — done:** full parent CRUD + student↔parent linking (with relationship types),
subjects, course CRUD, group CRUD with capacity + schedule, bulk student enrollment
(idempotent, capacity-enforced, drop/re-activate with history), Angular pages for all of
it. Deferred: `CourseTeachers` assignment (solo-teacher tenants don't need it; add via
migration when center multi-teacher management lands).

**Phase 3 — done:** lessons (CRUD, publish/draft, group or course-wide visibility),
protected resource uploads + token-guarded streaming (see above), external links,
attendance sessions with a fast-entry roster grid, bulk mark upsert, QR-scan check-in
that marks Present directly in a session, per-student attendance summary widget.
Plus cross-cutting: full Arabic/English UI with RTL.

**Phase 4 — done:** assignments (CRUD, due dates, text submissions with late detection,
resubmit-until-graded, grading roster including missing students, score+feedback) and the
exam engine (builder with MCQ / true-false / short-answer / essay, availability windows,
duration with deadline enforcement, one-attempt rule, auto-grading of objective questions,
manual grading with total recompute, results analytics with per-question stats). Student
portal accounts can be created from the student page (Student role, tenant-bound). Grade
summaries combine assignment + exam percentages. Exam questions freeze once attempts exist.

**Phase 5 — done:** student portal (`/portal`: dashboard, published lessons with the
protected watermarked player, assignment submission with resubmit-until-graded, exam
taking with a live countdown + auto-submit at the deadline, grades) and parent portal
(`/family`: per-child attendance, missing-homework count, average grade, latest grades,
payment placeholder). Portal accounts for students *and* parents are created from the
teacher app. Routing is role-aware: each role lands on and is confined to its own area
(staff → `/dashboard`, Student → `/portal`, Parent → `/family`). Every portal query
resolves the caller's own profile server-side — ids in URLs can't reach other people's
data.

| Demo portal logins | Email | Password |
|---|---|---|
| Student (Ali) | `ali@student.local` | `Student123` |
| Parent (Mona) | `mona@parent.local` | `Parent123` |

**Phase 6 — done:** payments (plans with monthly/quarterly/one-time cycles, student
subscriptions, transaction recording, **live-computed** paid/partial/unpaid status and
overdue list — expected = elapsed periods × plan amount, never a stale flag),
notifications (in-app inbox with bell in all three layouts behind an
`INotificationDispatcher` abstraction for future email/WhatsApp; announcements to a group
or everyone; payment reminders to overdue families; homework reminders to non-submitters;
**automatic absence alerts to parents** on transitions into Absent), and reports
(per-group attendance rate, homework completion, exam average). Teacher dashboard and
parent portal overdue/missing counts are now real.

**Phase 7 — done:** AI tools behind a provider abstraction (`IAiCompletionProvider`):
exam generator (strict-JSON output parsed straight into the exam builder as a **Draft**),
homework generator (creates a draft assignment), lesson summary generator, parent-message
drafts and student insights (both grounded in the student's **live** attendance/grades/
payment facts). Every output is editable before use — nothing auto-publishes or
auto-sends. All generations are stored as history. Endpoints are rate-limited
(10 generations/min/user). Output language follows the UI (Arabic or English).

**AI provider:** the real integration uses the official Anthropic C# SDK
(model `claude-opus-4-8`, adaptive thinking). Set `ANTHROPIC_API_KEY` (or `Ai:ApiKey`)
to enable it; without a key a deterministic **stub provider** returns clearly-labeled
sample output so the whole flow works offline. `Ai:Provider` can force
`Anthropic`/`Stub`/`Auto`.

**Phase 8 — done:** production hardening on top of what the architecture already
guaranteed (tenant isolation, RBAC, validation, ProblemDetails, audit columns):

- **Fail-fast production guards** — the app refuses to boot with
  `ASPNETCORE_ENVIRONMENT=Production` while any development secret is still in place
  (dev JWT signing key, dev SA password, default admin password, or platform-billing
  checkout enabled without merchant credentials), naming each offender. Crashing loudly
  beats running exposed.
- **Transport & headers** — HSTS outside Development, `RequireHttpsMetadata` in
  production, forwarded-headers support for nginx/traefik, and baseline security headers
  on every response (`nosniff`, `X-Frame-Options: DENY`, deny-all CSP and
  `Referrer-Policy: no-referrer` on the API; the app shell sends its origin only, which
  embedded players such as YouTube require). Swagger/OpenAPI is Development-only.
- **Brute-force protection** — `/api/v1/auth/*` is rate-limited to 15 requests/min per
  IP (verified: 429 after the window fills). AI endpoints stay at 10 generations/min/user.
- **Email channel** — `SmtpNotificationDispatcher` behind the existing
  `INotificationDispatcher` (config section `Smtp`, off by default, BCC delivery,
  best-effort: SMTP failure logs and never breaks the triggering request).
- **Observability** — `/health` now checks SQL connectivity; Serilog writes rolling
  daily files to `logs/` (14-day retention) with `UserId`/`TenantId` stamped on every
  request-completion line; failed logins and revoked-refresh-token replays are logged
  as security audit events.

**Phase 9 — Muthabr Arena (live games + XP league):** a Kahoot-style game mode built on
the pieces above. The teacher builds a game from an existing exam, the question bank, an
AI prompt (works offline with the stub) or by hand, then opens a **lobby** on the
projector (`/arena/{id}/host`): a six-digit join code, live roster, per-question countdown
bar, auto-reveal when the clock hits zero or everyone has answered, answer distribution,
a running leaderboard and a confetti podium. Students play on their phones
(`/portal/arena`): games open for their group appear with one tap, or they type the code;
four big colour/shape tiles, and correctness is only pushed at the reveal, so nothing can be
read off a neighbour's screen. Scoring is speed-scaled with a streak bonus, the server clock
is authoritative (late answers are refused), and every transition is pushed over a SignalR
hub (`/hubs/arena`) with a REST `state` endpoint as the source of truth for reconnects.
Finishing a game writes an append-only **XP ledger** per student (played, correct, podium,
champion, perfect run, hot streak, lightning) that drives levels, badges, a per-group
league table (teacher list page and student portal), the student's home tile, a card on the
parent's family portal, and a **positive parent notification** ("Ali finished #2 of 18 in
today's Arena and earned 240 XP") — the first message home that is good news. Teachers get
per-question accuracy and the hardest question on the results page.

## Production deployment checklist

Set these as environment variables (never in appsettings.json) — the boot guard enforces
the first four:

| Variable | Value |
|---|---|
| `Jwt__SigningKey` | random 64+ chars |
| `ConnectionStrings__Default` | production SQL Server, non-SA login |
| `Seed__AdminPassword` | strong initial admin password |
| `PlatformBilling__PaymobSecretKey` … | platform Paymob merchant credentials, if online renewal is on (optional) |
| `Payments__Kashier__Enabled` + `Payments__Kashier__ServerIpAddress` | to let centers accept cards, wallets and Basata kiosk cash through their own Kashier account (optional; `docs/kashier.md`) |
| `ANTHROPIC_API_KEY` | for real AI generation (optional) |
| `Smtp__Enabled` + `Smtp__Host` … | to turn on email notifications (optional) |
| `WebPush__PublicKey` + `WebPush__PrivateKey` | to turn on notifications on phones/browsers for the installable app (optional; generate once and keep — `docs/deployment.md` §8) |
| `Cors__AllowedOrigins__0` | your SPA's public origin |

Also: terminate TLS at a reverse proxy (forwarded headers are already honored), back up
the SQL volume (`muthabr-sql-data`) and the `storage/` directory together, and build
the SPA with `npm run build` pointing `environment.apiUrl` at the public API origin.
