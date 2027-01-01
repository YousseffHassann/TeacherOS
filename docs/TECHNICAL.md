# Muthabr — Technical Documentation

**Audience:** developers and operators.
**Stack:** ASP.NET Core Web API (.NET 11) · Angular 22 · SQL Server · Entity Framework Core.
**Architecture:** clean-architecture modular monolith, multi-tenant SaaS.

---

## 1. Solution layout

```
Muthabr/
├── src/
│   ├── Muthabr.Domain/          Entities and enums only. Zero dependencies.
│   ├── Muthabr.Application/     Use cases, DTOs, FluentValidation, port interfaces.
│   ├── Muthabr.Infrastructure/  EF Core/SQL Server, JWT, licensing, storage, AI, SMTP.
│   └── Muthabr.Api/             Controllers, middleware, composition root.
├── web/                           Angular 21 SPA (standalone components, signals, zoneless).
├── tools/Muthabr.LicenseGen/    Vendor-side serial-number generator (holds private key).
├── tests/Muthabr.UnitTests/     73 xUnit tests over the critical business rules.
├── docs/                          This documentation, user manuals, promotion.
└── docker-compose.yml             SQL Server 2022 for local development.
```

Dependency direction is strictly inward: `Api → Infrastructure → Application → Domain`.
The Application layer defines **ports** (interfaces); Infrastructure provides the
**adapters**. Swapping SQL Server, the AI vendor, file storage, or the email channel is
a DI registration, not a rewrite.

### Domain modules

| Module | Entities |
|---|---|
| Tenancy / Identity | `Tenant`, `User`, `Role`, `UserRole`, `RefreshToken`, `TeacherProfile` |
| Students / Parents | `Student`, `Parent`, `StudentParent`, `StudentQrCode` |
| Academics | `Subject`, `Course`, `Group`, `GroupStudent` |
| Lessons | `Lesson`, `LessonResource` |
| Attendance | `AttendanceSession`, `AttendanceRecord` |
| Assessments | `Assignment`, `AssignmentSubmission`, `Exam`, `ExamQuestion`, `ExamOption`, `ExamAttempt`, `ExamAnswer`, `AnswerPhoto` |
| Payments | `PaymentPlan`, `StudentSubscription`, `PaymentTransaction` |
| Notifications | `Notification`, `NotificationRecipient` |
| AI | `AiGeneration` |
| Arena | `Arena`, `ArenaQuestion`, `ArenaOption`, `ArenaPlayer`, `ArenaAnswer`, `StudentXpEvent` |

Six EF Core migrations build the schema incrementally:
`InitialCreate` → `AddAcademicStructure` → `AddLessonsAndAttendance` →
`AddAssessments` → `AddPaymentsAndNotifications` → `AddAiGenerations`.
Migrations apply automatically at API startup (`DbSeeder.SeedAsync`), which also seeds
roles, a platform admin, and (outside Production) a demo tenant.

---

## 2. Cross-cutting design

### Multi-tenancy — isolation by construction

Entities opt in via marker interfaces:

- `ITenantOwned` — `AppDbContext` applies a **global query filter** binding every read
  to the caller's `tenant_id` JWT claim (`TenantProvider`). No service can forget a
  `TenantId` predicate; a foreign id simply comes back as 404.
- `ISoftDeletable` — deletes are converted to `IsDeleted = true` by the
  `AuditSaveChangesInterceptor`, and filtered out globally.
- `PlatformAdmin` bypasses the tenant filter (`ITenantProvider.BypassTenantScope`).

The same interceptor stamps `CreatedAtUtc/CreatedBy/UpdatedAtUtc/UpdatedBy` on every
`IAuditable` entity from the authenticated principal.

### Generic repository + unit of work

`IRepository<TEntity>` (query/get/add/remove) and `IUnitOfWork` (save) are the only
persistence surface Application services see. `Repository<T>.Query()` returns a filtered
`IQueryable` so services keep full LINQ power while tenant/soft-delete rules stay
centralized. Lookups use `FirstOrDefaultAsync` rather than `FindAsync` so the global
filters always apply.

### Validation & error handling

- FluentValidation validators are injected into services and run with
  `ValidateAndThrowAsync` — validation lives in the Application layer, not controllers.
- One `GlobalExceptionHandler` maps exceptions to RFC 9457 ProblemDetails:
  `ValidationException` → 400 with per-field errors, `NotFoundException` → 404,
  `ConflictException` → 409, `ForbiddenAccessException` → 403,
  `AuthenticationFailedException` → 401, everything else → opaque 500 (internals never
  leak; the exception is logged with the request path).

### Authentication & authorization

- **JWT access tokens** (60 min, HMAC-SHA256, custom claims `sub`/`email`/`tenant_id`/`role`,
  inbound claim mapping disabled) + **rotating refresh tokens** (14 days, stored as
  SHA-256 hashes, revoked and replaced on every refresh; replay of a revoked token is
  logged as a security event).
- Passwords: ASP.NET Identity PBKDF2 hasher. Login failures are identical for unknown
  email vs wrong password (no account enumeration) and are audit-logged.
- **RBAC:** roles `PlatformAdmin`, `CenterAdmin`, `Teacher`, `Assistant`, `Student`, `Parent`
  enforced by controller attributes and mirrored by Angular route guards. Note: ASP.NET **ANDs**
  controller-level and action-level `[Authorize]` attributes — mixed-audience controllers
  (e.g. `LessonsController`) use a permissive class attribute with explicit per-action roles.
- **Assistant accounts.** The center owner creates helper logins under
  `settings/assistants`. An assistant is always `Teacher` **plus** the `Assistant` marker, so
  every existing Teacher check admits it unchanged; the restrictions are explicit denials keyed
  on the marker: `TeacherStatisticsService` returns zeroed revenue with `RevenueVisible=false`
  (the SPA hides the tiles/charts, the AI statistics tool omits the fields), and the
  `CenterOwner` policy (`AuthPolicies`, Teacher/CenterAdmin **and not** Assistant) guards the
  assistant-management endpoints; the service repeats the check as a backstop. On the SPA side
  `roleGuard` accepts `data.denyRoles` for the same reason. Deactivating, resetting the
  password or removing an assistant also revokes its refresh tokens.
- Portal queries (student/parent) resolve the caller's own profile from `UserId`
  server-side — ids in URLs can never reach another person's data.

### Platform billing — monthly per-center subscription

Every center pays Muthabr monthly (this replaced the serial-number license). The
tenant carries `SubscribedUntilUtc` (+ optional `PricePerStudentEgp`; the monthly fee = billable students × that price); each payment is a
`PlatformPayment` row. Approval grants a 30-day trial; `SubscriptionEnforcementMiddleware`
(after authentication — the paying unit is the tenant from the caller's claims) answers
**402** with a ProblemDetails once the paid period plus a 7-day grace window are over.
`/api/v1/auth`, `/api/v1/billing`, health/docs and the Paymob callbacks stay exempt so an
expired center can sign in and renew; per-tenant state is cached for 60 s and invalidated
on payment. Renewal paths: Paymob hosted checkout on the platform's own merchant account
(`PlatformBilling:Paymob*`, HMAC-verified webhook at `/api/v1/billing/paymob/webhook`,
same trust model as tenant payments), or a manual payment recorded by the PlatformAdmin
(`/api/v1/admin/tenants/{id}/billing/payments`). The SPA shows a renewal banner during
the last 14 days and throughout grace, and routes 402s to `/billing` (staff) or
`/blocked` (students/parents).

### Student QR passes — monthly rotation

Each student gets an opaque 256-bit token valid for one calendar month
(`StudentQrCodes`). Renewal is lazy: the first request in a new month mints a fresh
token; all older tokens fall outside their validity window and fail on scan. Passes can
be revoked/regenerated instantly. Scanning (`TOSQR1:<token>` payload, rendered by
QRCoder) resolves the student and can mark them Present in an open attendance session.

**Bulk card sheet.** `StudentQrCodeService.GetOrCreateCardSheetAsync(groupId?)` loads
every printable student (active, approved, not online-only; optionally one group's active
enrollments), fetches the month's live passes in one query, mints the missing ones in the
same unit of work, and returns card DTOs plus the center identity from
`CenterBrandingService`. Payment state is deliberately not on the cards (they are printed
once a month; the scan enforces fees). The center logo lives in private storage
(`Tenants.LogoStoragePath` / `LogoContentType`, category `center-logos`), is validated by
extension **and** magic bytes (`ImageSignature`; SVG excluded), and is embedded in the
sheet DTO as a `data:` URL so the print page needs no per-card image requests.

### Center identity & lesson posters

`Tenant.BrandAccentColor` (`#rrggbb`), `BrandTagline`/`BrandTaglineAr` and the existing logo
form the portal identity. `CenterBrandingService.GetPortalAsync` serves it to every role of
the center at `GET /api/v1/portal/branding`; `UpdateIdentityAsync` validates the hex and the
tagline length. `Lesson.PosterStoragePath`/`PosterContentType` hold the optional cover
(`LessonPosterService`: extension whitelist + magic bytes via `ImageSignature`, 3 MB cap,
storage category `lesson-posters`, the old file deleted only after the replacement commits).

Both images render in plain `<img>` tags, so they follow the exam-figure model — an
`[AllowAnonymous]` endpoint authorized by an HMAC stream token bound to the owner id and the
user (`GET /api/v1/lessons/{id}/poster?token=`, `GET /api/v1/portal/branding/{tenantId}/logo?token=`).
`SignedImageUrls` adds two image-specific twists: the token expiry is aligned to the UTC day
boundary (24–48 h), so every URL issued during one day is byte-identical and
`Cache-Control: private, max-age=86400` actually hits; and a `v=` tag hashed from the stored
path busts the cache when the file is replaced. Posters are deliberately not gated like
resources: a locked lesson still shows its cover (blurred client-side) — that is the teaser.
The SPA derives the whole `--brand*` token family from the accent (`core/brand-accent.ts`,
tuned per theme) and paints it on the portal shell element; lessons without a poster get a
deterministic generated cover (`app-lesson-cover`: accent → hashed-hue gradient + monogram).

### Protected lesson content (videos, PDFs)

Server-side rules (in `LessonResourceService` / `LocalFileStorage`):

1. Files live under a private storage root (`Storage:RootPath`) with random GUID names —
   never mapped to any public URL; path traversal is structurally impossible.
2. Playback requires a **grant**: teachers within their tenant; students only for
   published lessons of groups they're actively enrolled in.
3. Grants are HMAC-SHA256 tokens bound to `(resource, user)` with a 2-hour lifetime
   (`HmacStreamTokenService`, key derived from the JWT signing key, constant-time
   comparison). A shared URL dies within hours; a tampered one fails verification.
4. Streaming supports HTTP Range (video seeking) and serves inline only — a download
   endpoint for media deliberately does not exist. Uploads are whitelisted by extension
   with server-assigned content types (3 GB cap). The SPA sends a raw file body to
   `/resources/file` so uploads stream directly to private storage without multipart buffering.

Client-side deterrence (`ProtectedPlayer`): no download control, no PiP, context menu
blocked, and a **moving watermark of the viewer's email** over video/images. Grants
auto-renew mid-playback preserving position. *Honest limit:* screen recording cannot be
prevented without platform DRM; this design ensures there is no stealable URL and any
capture identifies the leaker.

### Live lessons

A `LiveSession` is one broadcast of a lesson (`LiveSessionService`). The app carries no
video — it decides who may watch, tells the students, and keeps the outcome. Two providers:

- **YouTube** — the teacher's own stream; the app stores and embeds the link. On end the
  link becomes a `Link` resource. Free, and only as private as an unlisted link.
- **Cloudflare** — the platform's own Stream account behind `ILiveStreamGateway`
  (`CloudflareStreamGateway`), available to a center only when `Tenant.ProtectedLiveEnabled`
  is set by a platform admin, since the provider bills the platform per minute. Each host
  gets one reusable live input (`LiveChannel`; RTMPS, automatic recording, signed URLs
  only) that is enabled only while their session runs. Playback URLs carry an RS256 token
  signed locally with the account's Stream signing key, so a whole class joining costs no
  provider call. Browser (WebRTC) ingest is deliberately unused: Stream neither records it
  nor serves it over HLS.

Rules worth knowing before changing anything:

1. **Joining** (`/live/{id}/join`) is the only door to a stream. It applies
   `LessonAccessService` — the same rule as a resource grant, extracted so both share it —
   plus `IPaymentService.CanAttendSessionAsync`, the fee rule of the QR pass at the door.
2. **Presence is earned.** The player's heartbeat (every 30 s, only while visible/playing)
   adds wall-clock time; a gap over 90 s is time away. At the end a viewer is present if
   they followed half the session (`RequiredSeconds`: measured against the longest viewer
   when a session was left open, never under 5 minutes). It has to be earned because
   `AttendanceService.RecordOnlineAttendanceAsync` marks them present (`CheckinMethod.Online`,
   on that day's sheet for the lesson) and so credits the lesson's videos as watched —
   which opens the next lesson.
3. **A protected recording is a normal Video resource** with `StreamVideoId` instead of
   `StoredPath`. `GrantAccessAsync` hands out a signed HLS URL (`ResourceAccessDto.Hls`)
   after the usual checks, so view limits, watch tracking and the progression gate apply;
   `ProtectedPlayer` plays it through hls.js (lazy chunk). Attendees are credited with it
   when it arrives, which is after they were marked present. Deleting the resource deletes
   the video at the provider.
4. **Recordings arrive late.** A session ends `Pending`; `SyncRecordingAsync` saves what
   the provider finished (matching by the session's time window on the host's input) when
   staff open the lesson and from the `LiveSessionMaintenanceJob` (every 2 min; it also
   ends sessions left running for 8 h). The job is scheduled after the startup migration
   and is non-fatal by design — Hangfire needs the database to exist.
5. The live state is **polled**, not pushed (teacher panel 10 s, student page 30 s): no
   new SignalR hub, so shared-hosting connection limits are untouched.

### Rate limiting & hardening

- `auth` policy: 15 req/min per IP on all `/api/v1/auth/*` (brute-force protection).
- `ai` policy: 10 generations/min per user.
- `ProductionGuards` refuses to boot in Production with dev secrets (JWT key, SA
  password, default admin password, billing checkout enabled without merchant
  credentials) — fail-fast with named offenders.
- HSTS + `RequireHttpsMetadata` outside Development; forwarded-headers support for
  reverse proxies; security headers on every response (nosniff, DENY; deny-all CSP and
  `no-referrer` on the API); Swagger is Development-only.
- The app shell's referrer policy is `strict-origin-when-cross-origin` (header **and** a
  `<meta name="referrer">` in `index.html`), not `no-referrer`: YouTube refuses to play an
  embed that is not told which site embeds it (player "Error 153"). The iframe's own
  `referrerpolicy` attribute is not enough — WebKit (all iPhone browsers) applies the page's
  policy to frames a script inserts, which is how Angular builds them. The meta tag exists
  because the service worker serves `index.html` from cache with the headers it first arrived
  with; a header-only change never reaches an installed app until the file itself changes.

### Notifications

`INotificationService` persists in-app rows (`NotificationRecipients` = the inbox) and
then calls `INotificationDispatcher` for extra channels. The shipped dispatcher is
`SmtpNotificationDispatcher` (off by default; BCC delivery; best-effort — SMTP failure
never breaks the triggering request). Flows: announcements (group or tenant-wide),
payment reminders (overdue families), homework reminders (non-submitters), and
**automatic absence alerts to parents** fired only on transitions into Absent.

**Web Push** is one more leg of the same dispatcher (`WebPushNotificationDispatcher`), so
every notification type gets it without touching the feature that raised it. A device opts
in from the browser; `PushSubscriptions` holds one row per device (endpoint + the keys the
payload is encrypted to), re-pointed at whoever signs in on that device and removed at
sign-out. Sending is detached from the request (`WebPushDelivery`, own DI scope, 8 parallel
sends) and prunes devices the push service reports gone. Three decisions worth knowing:
the subscribe endpoint only accepts the browser vendors' push hosts, because the server
POSTs to whatever is stored; `push/unsubscribe` is anonymous by design, the unguessable
endpoint being the credential, so it still works once the session is dead; and the payload
is the JSON shape Angular's service worker displays on its own (`notification` +
`data.onActionClick`). Off until `WebPush` holds a VAPID key pair.

Chat messages ride the same delivery through `IChatPushNotifier` (`WebPushChatNotifier`):
`ChatService` picks the other side — the participant for a staff reply, the tenant's active
Teacher/CenterAdmin users for a portal message — and the push is tagged per conversation so a
thread keeps one alert (`renotify` buzzes again). Taps go to `/inbox?chat=<id>`, which the SPA
forwards to the account's own chat page (staff: that thread of the shared inbox).

**Lesson discussion alerts.** `LessonCommentService` raises `LessonComment` (a reply → the
replied-to author; a student's post → the tenant's active Teacher/CenterAdmin users; never the
author) and `LessonCommentReaction` (a *first* reaction → the comment's author; switching emoji
does not alert again). Both relate to the lesson and are in-app only
(`NotificationTypes.IsInAppOnly`): the composite dispatcher stops after Web Push, so no email,
Telegram or WhatsApp message per comment. Reactions under one lesson share a push tag, so a
well-liked comment updates one alert silently instead of buzzing per like. Taps go to
`/inbox?comments=<lessonId>`, and the inbox page opens the same link. Sending is best-effort:
a failure is logged and never fails the post. The thread DTO names who reacted with each emoji
(`ReactedBy`).

**App-icon badge.** Every payload also carries a top-level `appBadge`: the recipient's unread
notifications plus unread chat messages (`AppBadgeCounter`, sharing `ChatUnreadQueries` with
the nav badge). Delivery therefore builds one payload per recipient and runs under an
`IExecutionContextOverride` for the recipients' tenant, since chat threads are tenant-filtered.
The registered worker is `web/public/sw.js`, which `importScripts` Angular's `ngsw-worker.js`
and adds one `push` listener calling `navigator.setAppBadge` — the only custom worker code.
While the app is open, `core/app-badge.ts` mirrors the shell's two counters onto the icon
and clears it at sign-out.

### AI tools

`IAiCompletionProvider` is the vendor seam. `AnthropicCompletionProvider` uses the
official Anthropic C# SDK (default model `claude-opus-4-8`, adaptive thinking); a
deterministic `StubCompletionProvider` serves clearly-labeled samples when no key is
configured, keeping the feature demoable offline. (Question-bank extraction is the exception: with
no key it uses the free `RuleBasedQuestionParser`, see docs/question-bank.md.) `AiToolsService` builds the prompts
(exam generation demands strict JSON parsed into the exam builder's payload; fences and
type-spelling variations are tolerated), grounds parent messages/insights in the
student's **live** attendance/grades/payment facts, and records every generation
(success or failure) in `AiGenerations`. Output language follows a request parameter
(`en`/`ar`). All output is a draft the teacher edits — nothing auto-publishes.

### AI essay grading

`EssayGradingService` scores essay answers against the teacher's **model answer**
(`ExamQuestion.CorrectAnswer` for `Essay` questions — the marking guide students never
see). The model answer is the opt-in: an essay without one stays manual, exactly like a
short answer without an expected value. One `EssayGradingJson` call grades every eligible
answer of an attempt; the reply (`{"grades":[{index, points, feedback}]}`) is parsed
tolerantly — unknown indexes or non-numeric points leave that answer pending, points are
clamped to `[0, max]` and rounded to half steps, blank answers score 0 without a call.
The score lands in `ExamAnswer.AwardedPoints` so totals and the attempt status update at
once (a finalized standalone exam notifies parents as with teacher grading), but the
answer is stamped `GradedBy = Ai` with `AiSuggestedPoints`/`AiFeedback`/`AiGradedAtUtc`
and shows as **"AI graded · review"** until the teacher saves (or confirms) a score — that
flips it to `GradedBy = Teacher`, and a later AI pass never overwrites a teacher score
(the optional `regradeAiGraded` flag re-scores only earlier AI grades). Triggers: a
Hangfire `EssayGradingJob` enqueued after every student submit with pending answers, and
the teacher's `POST /exams/{id}/ai-grade` (whole exam; a spent quota stops the pass and
is reported) / `POST /exams/attempts/{id}/ai-grade`. Model answers stay editable on frozen
exams via `PUT /exams/{id}/questions/{qid}/model-answer`. The student's passed-quiz review
strips the model answer and the AI's notes.

---

### Muthabr Arena (live games + XP league)

`ArenaService` is a host-driven state machine — Draft → Lobby → Question ⇄ Reveal → Finished —
and the single writer: REST calls from the host move it, students only answer, and every
transition is pushed to the room through the `IArenaRealtimeNotifier` port (SignalR
`ArenaHub` at `/hubs/arena`, addressed to the players' `user:{id}` groups plus the
center's `staff:{tenantId}` group, so a connection never proves membership and a guessed
arena id yields nothing). Push is an enhancement: `GET /arena/{id}/state` rebuilds any screen
after a load or reconnect and carries `serverTimeUtc` so countdowns follow the server's
deadline. The clock is authoritative — `QuestionEndsAtUtc` plus a 1.5 s grace refuses late
answers regardless of the client; a unique index on (player, question) blocks double taps.
While a question is open, the state a student receives hides correctness entirely (no
`lastCorrect`/`lastPoints`, and the score is frozen at the start of the question), so a
reload cannot leak the answer before the reveal. Points are `XpRules.QuestionPoints`
(full marks for an instant correct answer sliding to half at the deadline, +10 % per streak
step up to five); `FinishAsync` ranks players, writes `StudentXpEvent` rows
(`XpRules.AwardsFor`: played, correct×10, champion/podium, perfect, streak ≥ 5, fastest correct
of the room), notifies parents through `INotificationService.NotifyArenaResultAsync`
(`NotificationType.ArenaResult`), and pushes the podium. Levels, badges and league ranks are
computed from the ledger on every read (`XpService`) — nothing stored can drift. Question
sources: hand-typed, an exam (MCQ/true-false copied, open formats skipped), approved bank
questions, or the existing exam generator restricted to tap-to-answer formats (offline stub
included). Questions lock once the game starts; arenas soft-delete.

## 3. API surface (route groups)

Base: `/api/v1`. All routes JWT-protected unless noted; teacher routes require
Teacher/CenterAdmin/PlatformAdmin.

| Group | Highlights |
|---|---|
| `auth` | register, login, refresh (rotation), logout — anonymous, rate-limited |
| `dashboard` | teacher summary (live overdue-payments + missing-homework counts) |
| `students` | CRUD, parents link/unlink, monthly QR (`/qr-code`, `/qr-code/image`, `/qr-code/regenerate`), bulk card sheet (`/qr-cards[?groupId]`), payment status, subscriptions, portal-account |
| `settings/branding` | center name + logo for printed cards: `GET`, `PUT /logo` (multipart, PNG/JPG/WebP ≤ 2 MB), `DELETE /logo` |
| `settings/assistants` | owner-only (`CenterOwner` policy): list/create/update assistants, `/activate`, `/deactivate`, `/reset-password` (temporary, must change on next login), `DELETE` (soft) |
| `parents` | CRUD, children, portal-account |
| `subjects`, `courses`, `groups` | CRUD; group enrollment (`/groups/{id}/students`, idempotent, capacity-enforced, drop preserves history) |
| `lessons` | CRUD, resource upload/link/delete, `/resources/{id}/access` (grant, any authenticated + enrollment check), `/resources/{id}/stream` (anonymous + token) |
| `live` | staff: `/live/options`, `POST /lessons/{id}/live` (go live), `/live/{id}/ingest` (RTMPS server + key), `/live/{id}/end`; staff + students: `GET /lessons/{id}/live` (204 when none), `/live/{id}/join` (playback), `/live/{id}/heartbeat`; students: `/live/mine`; platform admin: `PUT admin/tenants/{id}/protected-live` |
| `attendance` | sessions CRUD-lite, bulk mark (upsert), `/sessions/{id}/qr-checkin`, `/student/{id}` summary, standalone `/qr-checkin` |
| `assignments` | CRUD, submissions roster (missing students included), grade, `/submit` (Student role), `/remind` |
| `exams` | builder CRUD (questions freeze once attempted; essay model answers stay editable via `/questions/{qid}/model-answer`), `/start` + `/submit` (Student; enqueues AI essay grading), `/results`, attempt review + `/grade/{questionId}`, AI grading `/{id}/ai-grade` + `/attempts/{id}/ai-grade` |
| `grades` | per-student combined summary |
| `payments` | plans, record, transactions, `/overdue` (computed live), `/send-reminders` |
| `notifications` | `/my`, unread-count, mark read, `/announcements`; web push: `/push/config` (enabled + VAPID public key), `/push/subscriptions` (register this device, idempotent), `/push/unsubscribe` (anonymous, by endpoint) |
| `reports` | `/groups` (attendance %, homework completion %, exam average) |
| `ai` | 5 generators + `/history` — rate-limited |
| `student-portal`, `parent-portal` | role-scoped dashboards and "my" resources |
| `billing` | `/subscription`, `/checkout`, Paymob webhook/return; admin billing under `admin/tenants/{id}/billing` |
| `arena` | staff: CRUD, `/questions` (replace), `/questions/from-exam/{examId}`, `/questions/from-bank`, `/questions/generate` (AI, rate-limited), host controls `/open` `/next` `/reveal` `/finish`, `/results`; students: `/open` (games for my groups), `/join` (code), `/{id}/join`, `/{id}/answer`; both: `/{id}/state`; league: `/xp/me`, `/xp/students/{id}` (staff, or the linked parent), `/xp/groups/{id}` |

Interactive docs: `/swagger` (Development only).

---

## 4. Frontend architecture

- Angular 21, standalone components, **signals + zoneless** change detection, lazy
  routes per feature.
- `core/` holds the typed API clients (`api.services.ts`), models, `TokenStore`,
  `AuthService` (signal state + role-aware `homeUrl()`), an auth interceptor (bearer +
  single-flight 401 refresh), guards (`authGuard`, `guestGuard`, `roleGuard` —
  wrong-role users bounce to their own home), the notification bell, and **i18n**.
- **i18n/RTL:** runtime dictionaries (~450 keys × en/ar) in `core/i18n.ts`, exposed via
  the impure `| t` pipe; switching language flips `document.dir`/`lang` and persists.
  Add new UI strings in both dictionaries.
- A public landing page at `/` (`features/marketing`, copy in `landing-content.ts`, guest-guarded so
  signed-in users bounce to their home) with Sign in and Create-your-center calls to action;
  registration creates the tenant and waits for platform approval, so the page never calls it a "demo".
- Three layouts: teacher sidebar shell (`/`), student portal (`/portal`), parent portal
  (`/family`). `ProtectedPlayer` handles all protected media (grants, renewal, watermark).
- Dev proxy-free: `environment.apiUrl` points at `http://localhost:5080/api/v1`;
  production builds should point at the public API origin.
- **Installable app (PWA):** production builds ship `manifest.webmanifest`, icons and
  Angular's service worker (`ngsw-config.json`; off under `ng serve`). The worker prefetches
  the whole app bundle, so the shell opens offline and a deploy cannot strand an open tab on
  deleted chunks. Three root services start in `App`: `AppInstall` (home-screen prompt),
  `PushNotifications` (keeps this device's push subscription attached to the signed-in
  account) and `AppUpdate` (finds a newer build and switches to it at the next page change,
  never mid-page). `/inbox` is the tap target of every push and redirects to the role's own
  notifications page; a live-lesson push adds `?lesson=<id>`, which sends a student straight
  to that lesson instead, and a comment or reaction push adds `?comments=<id>`, which opens
  that lesson's discussion (`/portal/lessons/:id#comments` or `/lessons/:id#comments`; the
  comments block scrolls itself into view).
- **Service-worker gotcha:** the worker answers page navigations with `index.html` before
  they reach the server. Anything the *server* must answer when opened as a page (an API
  redirect such as the Paymob return, `/hubs`, `/health`) is excluded under `navigationUrls`
  in `ngsw-config.json` — keep that list in step with the SPA fallback in `Program.cs`.
  Protected media adds `ngsw-bypass` to skip the worker entirely.

---

## 5. Configuration reference

Environment-variable form uses `__` separators (e.g. `Jwt__SigningKey`).

| Section | Keys | Notes |
|---|---|---|
| `ConnectionStrings` | `Default` | SQL Server; dev default targets docker-compose |
| `Jwt` | `Issuer`, `Audience`, `SigningKey` (≥32 chars, validated at start), `AccessTokenMinutes` | Signing key also derives the stream-token key |
| `PlatformBilling` | `DefaultPricePerStudentEgp`, `TrialDays`, `GraceDays`, `PaymobEnabled`, `PaymobSecretKey/PublicKey/HmacSecret/IntegrationIds/Environment` | Monthly per-center subscription priced per billable student; Paymob* is the platform's own merchant account |
| `Payments:Kashier` | `Enabled`, `ServerIpAddress` | Lets centers connect their own Kashier account (card, wallet, Basata kiosk). Off by default; see `docs/kashier.md` |
| `Storage` | `RootPath` | Private content root — never expose statically |
| `Ai` | `Provider` (Auto/Anthropic/Stub), `ApiKey`, `Model` | `ANTHROPIC_API_KEY` env var also honored |
| `Smtp` | `Enabled`, `Host`, `Port`, `UseSsl`, `UserName`, `Password`, `FromAddress`, `FromName` | Email channel, off by default |
| `WebPush` | `PublicKey`, `PrivateKey`, `Subject` | VAPID pair for phone/browser notifications; both empty = off. Generate once and keep (`docs/deployment.md` §8) |
| `LiveStream:Cloudflare` | `AccountId`, `ApiToken`, `CustomerCode`, `SigningKeyId`, `SigningKeyPem` | The platform's Cloudflare Stream account for protected live lessons; all five or none (`docs/deployment.md` §9). Empty = YouTube links only |
| `Seed` | `AdminEmail`, `AdminPassword` | First-boot platform admin |
| `Cors` | `AllowedOrigins` | SPA origins |
| `Serilog` | standard | Console + rolling files `logs/muthabr-*.log`, 14-day retention, UserId/TenantId on request lines |

---

## 6. Operations

**Run locally**

```bash
docker compose up -d                                # SQL Server 2022
dotnet run --project src/Muthabr.Api              # http://localhost:5080 (+ /swagger)
cd web && npm start                                 # http://localhost:4200
dotnet test                                         # 73 tests
```

Migrations + seeding run at API startup. Seeded logins:
`admin@muthabr.local/Admin123!`, `teacher@demo.local/Teacher123!`, and demo portal
accounts `ali@student.local/Student123`, `mona@parent.local/Parent123`.

**Health & logs** — `GET /health` includes SQL connectivity. Logs: console + `logs/`
(daily rolling, 14 files). Failed logins, revoked-token replays, and email dispatch
failures are logged explicitly.

**Backups** — snapshot the Docker volume `muthabr-sql-data` and the `storage/`
directory **together** (resource rows reference stored paths).

**Production deployment** — see the checklist in the repository README (env vars the
boot guard enforces, TLS at the reverse proxy, SPA build).

---

## 7. Testing

An xUnit suite (EF InMemory + real service implementations) covering the rules that
would hurt most if silently broken: the billing state machine (trial, grace boundary,
extension math), QR monthly rotation and revocation, auth flows and refresh rotation,
group enrollment (idempotency, capacity, tenant safety, drop/reactivate), attendance
upsert + QR marking + summary math, exam auto-grading per question type, manual-grade
recompute, attempt windows, assignment late/resubmit/grading rules, payment dues
computation per billing cycle, and AI exam-JSON parsing.

---

## 8. Extension points

| Port | Shipped adapter | Swap for |
|---|---|---|
| `IAiCompletionProvider` | Anthropic SDK / offline stub | any LLM vendor |
| `INotificationDispatcher` | SMTP (off by default) | WhatsApp/SMS/push |
| `IFileStorage` | Local disk | S3/Azure Blob (streaming endpoint needs a ranged-read variant) |
| `IQrCodeImageGenerator` | QRCoder PNG | any renderer |
| `IStreamTokenService` | HMAC | alternative schemes |
| `IArenaRealtimeNotifier` | SignalR `ArenaHub` | any push transport (no-op default keeps tests silent) |

Deliberately deferred (schema-compatible via a future migration): `CourseTeachers`
multi-teacher assignment, lesson files on cloud storage, exports, WhatsApp channel.
