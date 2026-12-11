# Deploying Muthabr to shared Windows hosting (FTP)

The staging pipeline (`.github/workflows/deploy-stg.yml`) builds the API and the
Angular frontend into **one IIS site** — the SPA is served from the API's
`wwwroot`, so there is no CORS and only one host to pay for (or not pay for).
Every push to the `stg` branch deploys automatically.

## 1. Pick a host

Any Windows/IIS host with FTP and SQL Server works. Realistic free options:

| Host | Free? | Notes |
|------|-------|-------|
| **MonsterASP.NET** (recommended) | Free tier, no card | .NET 11 runtime required for the framework-dependent deploy (check the panel), MSSQL database included, FTP + control panel. Best truly-free option. |
| SmartASP.NET | 60-day trial, then paid | The classic choice; same FTP workflow works unchanged. |
| Azure App Service F1 + Azure SQL free tier | Free, needs card | More setup; use Web Deploy/OIDC instead of FTP if you go this way. |

### MonsterASP quick path

1. **Websites → your site** — note the site name (`siteNNNN`) and public URL
   (`https://siteNNNN.runasp.net`; free SSL is included). You can attach a
   custom domain later.
2. **FTP** — note the FTP hostname shown in the panel (looks like
   `siteNNNN.ftp.monsterasp.net`), the username (`siteNNNN`) and set/copy the
   password. The FTP root contains a `wwwroot` folder — that is the IIS site
   root, and the workflow deploys into it (`FTP_SERVER_DIR` defaults to
   `/wwwroot/`).
3. **Databases → MSSQL → create** — the panel shows a ready connection string
   (server like `dbNNNN.databaseasp.net`). Paste it into the
   `APPSETTINGS_PRODUCTION` JSON below; append
   `;TrustServerCertificate=True;Encrypt=True` if it isn't already there.
4. No runtime setup is needed on the host — the pipeline publishes
   self-contained, so the app carries its own .NET 11 runtime. (MonsterASP does
   track new .NET versions quickly; once the panel confirms .NET 11 you can
   switch the workflow to framework-dependent for ~10× smaller uploads.)
5. Free-tier apps idle out: the site cold-starts on the first request after a
   quiet period, and the Telegram link poller resumes at that point. If the
   panel offers Always-On/preload on your plan, enable it.

For other hosts the steps are the same: create the site + MSSQL DB, grab FTP
credentials, and if the FTP root is *not* a folder containing `wwwroot`, set a
repo variable `FTP_SERVER_DIR` (Settings → Variables) with the right path.

## 2. GitHub setup

1. Create the branch: `git checkout -b stg && git push -u origin stg`
2. Repo → Settings → Environments → **New environment: `staging`**
3. Add these environment secrets:

| Secret | Value |
|--------|-------|
| `FTP_SERVER` | e.g. `site1234.ftp.monsterasp.net` (host only, no `ftp://`) |
| `FTP_USERNAME` | FTP user from the panel |
| `FTP_PASSWORD` | FTP password |
| `APPSETTINGS_PRODUCTION` | The full JSON below, filled in |

`APPSETTINGS_PRODUCTION` template — this file is written next to the app at
deploy time and overrides `appsettings.json`:

```json
{
  "ConnectionStrings": {
    "Default": "Server=SQL_HOST;Database=DB_NAME;User Id=DB_USER;Password=DB_PASS;TrustServerCertificate=True;Encrypt=True"
  },
  "Jwt": {
    "SigningKey": "GENERATE-A-RANDOM-64-CHAR-SECRET-NEVER-THE-DEV-ONE"
  },
  "Seed": {
    "AdminEmail": "you@yourdomain.com",
    "AdminPassword": "A-STRONG-UNIQUE-PASSWORD"
  },
  "App": {
    "PublicWebUrl": "https://yoursite.example.com",
    "DefaultPhoneCountryCode": "20"
  },
  "Cors": {
    "AllowedOrigins": [ "https://yoursite.example.com" ]
  },
  "Smtp": {
    "Enabled": false
  },
  "Telegram": {
    "BotToken": ""
  }
}
```

Notes:
- The app **refuses to boot in Production with development secrets**
  (`ProductionGuards`): the JWT key, SQL password and seed admin password must
  all differ from the dev defaults — so don't skip any field above.
- Generate the JWT key with `openssl rand -base64 48`.
- `PublicWebUrl` is used in password-reset links; `Cors:AllowedOrigins` is also
  what the protected-media player's frame-ancestors policy allows.
- Fill `Smtp`/`Telegram` when you enable those channels.

## 3. What the pipeline does

1. `ng build --configuration production` — the SPA calls `/api/v1` same-origin
   (`web/src/environments/environment.production.ts`).
2. `dotnet publish` **self-contained win-x64** — runs even if the host hasn't
   installed the .NET 11 runtime. If the host confirms .NET 11, remove
   `--runtime win-x64 --self-contained true` from the workflow to shrink
   uploads ~10×.
3. Angular output is copied into `publish/wwwroot`.
4. `appsettings.Production.json` is written from the secret.
5. The classic IIS FTP dance: upload `app_offline.htm` (stops the site and
   releases file locks) → deploy everything → delete `app_offline.htm`.

There is **no migration step in CI**: the app runs `Database.Migrate()` at
startup, so the first request after each deploy upgrades the schema. Demo data
is only seeded outside Production.

The first deploy uploads the whole self-contained runtime (~110 MB) and is
slow; the FTP action syncs deltas afterwards, so subsequent deploys transfer
only what changed.

## 4. After the first deploy

- `https://yoursite/health` → `Healthy` proves app + DB.
- The site root serves the login page; register the first tenant from `/login`.
- Check the panel's log/`logs/muthabr-*.log` if anything 500s — Serilog
  writes rolling files next to the app.

## Caveats

- Centers pay a **monthly platform subscription** (30-day trial at approval, 7-day
  grace, then 402s). Record manual payments in **Admin → Centers**, or configure the
  platform's own Paymob account under `PlatformBilling` (overridable via the
  `APPSETTINGS_PRODUCTION` secret) to let teachers renew in-app.
- Uploaded lesson files live in `storage/` next to the app. The `app_offline`
  deploy flow does not delete server-side files, so they survive deploys — but
  they are **not** in your backups unless the host backs up the site folder.
- FTP on port 21 is plaintext; if the host offers FTPS, change `protocol: ftp`
  to `protocol: ftps` in both deploy steps.
- **Office → PDF viewing is not available on shared hosting.** Rendering uploaded
  Word/PowerPoint into a viewable PDF needs LibreOffice installed on the host and
  the ability to spawn processes — neither is possible on MonsterASP/SmartASP
  shared plans. The feature is best-effort and fails safe: those uploads still
  succeed and the viewer falls back to the download/iframe behaviour. Set
  `DocumentConversion__Enabled=false` (App Settings / `APPSETTINGS_PRODUCTION`)
  to skip the doomed conversion attempt and its log noise. To actually enable it,
  deploy the Docker image instead (see §5) — a host where LibreOffice + Arabic
  fonts are installed, run with no network egress / least privilege (it parses
  untrusted documents — SSRF risk). PDFs uploaded directly are unaffected and view
  normally everywhere.

### Large lesson uploads on shared hosting

Lesson files support up to 3 GiB (3,221,225,472 bytes). The frontend posts the raw
file to `POST /api/v1/lessons/{lessonId}/resources/file?fileName=...` with
`Content-Type: application/octet-stream` and a Content-Length. This streams into
private storage without a second multipart temporary copy. The older multipart
`/resources` endpoint remains available for existing clients with its 550 MB
request limit; use `/resources/file` for large files.

The API's published `web.config` raises IIS request filtering to 3 GiB plus 1 MiB
of overhead, and the streaming action applies its own 3 GiB request limit. Deploy
both the frontend and API, including `web.config`, for this change to take effect.
Other upload endpoints retain their smaller limits.

MonsterASP's Free plan provides **5 GB total website storage and 256 MB RAM**
([plan comparison](https://help.monsterasp.net/getting-started/first-steps/free-vs-premium)).
The app, logs and existing files share that quota; a 3 GiB file needs sufficient
remaining space. Interrupted streams are removed from storage. Host-enforced
request limits, connection timeouts and application recycling can still interrupt
a large transfer; this is a single streamed request, not a resumable upload. The
published plan documentation does not guarantee a 3 GB application upload limit.
Check Disk usage in the hosting panel before uploading. If IIS returns 404.13/413
despite the deployed configuration, ask MonsterASP whether a server-level limit
is enforced for your site.

### Lesson videos in Cloudflare R2 (optional)

By default every uploaded file, videos included, lands in `storage/` on the web host.
Set the four `Storage:R2` values and **videos** (`.mp4`, `.webm`) go to a private
Cloudflare R2 bucket instead; PDFs, images and Office documents stay in `storage/`.

What changes:

- **Disk:** videos no longer count against the host's quota.
- **Bandwidth:** students play a video straight from R2. The app's stream endpoint still
  checks the playback token first, then redirects to a bucket URL signed for the grant
  lifetime (`App:LessonGrantHours`, default 24 h). The bucket has no public address, so
  there is no permanent link to share. R2 does not charge for egress.
- **Uploads** still pass through the API on their way to the bucket (nothing is written
  to the host's disk), so the host's request-size and timeout limits described above
  still apply to the upload itself.
- **Existing videos** stay where they are and keep playing from disk; only uploads made
  after the setting is in place go to R2. Clearing the setting later makes R2 videos
  unplayable (404) until it is restored — the files themselves are untouched.

Setup:

1. In the Cloudflare dashboard open **R2 Object Storage** (it asks for a payment method
   the first time, even to use the free allowance) and **create a bucket**. Leave it
   private: do **not** enable the public `r2.dev` URL or attach a custom domain.
2. **Manage R2 API Tokens → Create API token**, permission **Object Read & Write**,
   limited to that bucket. Copy the **Access Key ID** and **Secret Access Key** — the
   secret is shown once.
3. Copy the **Account ID** from the R2 overview page.
4. Add the values to App Settings / `APPSETTINGS_PRODUCTION` (all four, or none — the app
   refuses to start in Production with only some of them) and redeploy:

   ```json
   "Storage": {
     "R2": {
       "AccountId": "…",
       "AccessKeyId": "…",
       "SecretAccessKey": "…",
       "Bucket": "muthabr-lessons"
     }
   }
   ```

   As environment variables: `Storage__R2__AccountId`, `Storage__R2__AccessKeyId`,
   `Storage__R2__SecretAccessKey`, `Storage__R2__Bucket`. A bucket created in a
   jurisdiction (EU, FedRAMP) also needs `Storage__R2__Endpoint`, e.g.
   `https://ACCOUNT_ID.eu.r2.cloudflarestorage.com`.
5. Upload a short video to a lesson and play it. The object appears in the bucket under
   `lessons/`, and the player's network tab shows the stream request answered with a 302
   to `…r2.cloudflarestorage.com`.

No CORS policy is needed on the bucket: uploads come from the server and playback is a
plain `<video>` request. Deleting a video from a lesson deletes its object; if R2 is
unreachable at that moment the lesson is still updated and the leftover object is
logged for manual cleanup.

### Lesson videos in TeraBox (optional, used only without R2)

When `Storage:R2` is not set, the `Terabox` section can send **videos** to the platform's
TeraBox drive instead (folder `RemoteDirectory`, default `/TeacherOS`). If R2 is set as
well, new videos go to R2; videos already in TeraBox keep playing from TeraBox as long as
its settings stay in place.

How it differs from R2:

- **Playback goes through this host.** TeraBox has no signed per-viewer links, so the
  stream endpoint checks the playback token and then relays the bytes from TeraBox
  itself, honouring `Range` requests so students can seek. Every minute watched is
  bandwidth on the web host.
- **Uploads are spooled to disk first.** TeraBox needs every block's hash before the
  upload starts, so a video is written to `storage/.uploads/` and removed once it has been
  sent (or the upload fails). A 3 GB video needs 3 GB free on the host while it uploads.
- **The session cookie expires.** The app signs in with the `ndus` cookie of a browser
  session at `BaseUrl`. When that session ends (signing out of that browser ends it too),
  uploads and playback of TeraBox videos fail until a fresh cookie is set. TeraBox has no
  supported developer API (the app speaks the same web API as TeraBox's own page, which
  TeraBox can change at any time) and its terms do not cover backing a service with a
  personal account: an account that is limited or closed takes its videos with it.

Setup:

1. In a desktop browser, sign in to the TeraBox account at `BaseUrl`
   (default `https://www.1024terabox.com`).
2. Open the developer tools → **Application** (Chrome/Edge) or **Storage** (Firefox) →
   **Cookies** → that site, and copy the value of the `ndus` cookie. Optionally copy
   `browserid` too.
3. Set `Terabox__Ndus` (and `Terabox__BrowserId`) via App Settings /
   `APPSETTINGS_PRODUCTION` or environment variables; never commit them. `JsToken` can
   stay empty: the app reads it from TeraBox's home page and renews it when it expires.
4. Leave `Storage:R2` unset, restart the app, upload a short video to a lesson, play it
   and seek in it.

To keep the cookie valid, close that browser tab instead of signing out. If the logs
show *"TeraBox rejected the session (errno -6)"* or *"home page has no jsToken"*, the
cookie has expired: repeat steps 1–3. *errno 9000* means TeraBox does not serve the
host's region.

## 5. Deploying with Docker (Word/PowerPoint viewing supported)

Shared IIS hosts (MonsterASP/SmartASP) **cannot** run the Office→PDF converter —
viewing uploaded Word/PowerPoint in-app needs headless LibreOffice, which needs a
host you control. The repo's `Dockerfile` builds one self-contained image that
bundles the API, the Angular SPA, **and** LibreOffice with Arabic fonts, so
`.docx/.pptx` render to PDF with correctly shaped, right-to-left Arabic. (Missing
Arabic fonts on the conversion host are exactly what produce the "disconnected /
reversed letters" symptom; `fonts-noto-core` in the image fixes it.)

Any Docker-capable host works: a small VPS (Hetzner/DigitalOcean), or a container
platform (Render, Railway, Fly.io, Azure Container Apps). You still need a reachable
SQL Server — your MonsterASP MSSQL database works, or a managed one.

### Build & run

```bash
docker build -t muthabr .

docker run -d --name muthabr -p 8080:8080 \
  -e ConnectionStrings__Default="Server=SQL_HOST,1433;Database=DB;User Id=U;Password=P;TrustServerCertificate=True;Encrypt=True" \
  -e Jwt__SigningKey="GENERATE-A-RANDOM-64-CHAR-SECRET" \
  -e Seed__AdminEmail="you@yourdomain.com" \
  -e Seed__AdminPassword="A-STRONG-UNIQUE-PASSWORD" \
  -e App__PublicWebUrl="https://yoursite.example.com" \
  -e Cors__AllowedOrigins__0="https://yoursite.example.com" \
  -v muthabr-storage:/app/storage \
  muthabr
```

- Config is supplied as environment variables (ASP.NET Core maps `Section__Key`);
  no `appsettings.Production.json` needed. The same production guards apply — the
  app refuses to boot with the development JWT key / SQL / seed password.
- **Mount a volume at `/app/storage`** (as above). Uploaded lesson files — and the
  rendered PDFs — live there; without a volume they vanish on every redeploy.
- The app applies EF migrations on startup, so the first request migrates the DB.
- `https://yourhost:8080/health` should report `Healthy`. Put TLS (the platform's
  edge, or a reverse proxy) in front of port 8080.

### Office→PDF conversion knobs (optional)

| Env var | Default | Meaning |
| --- | --- | --- |
| `DocumentConversion__Enabled` | `true` | Master switch for Office→PDF. |
| `DocumentConversion__MaxConcurrentConversions` | `2` | Simultaneous LibreOffice processes. Raise only with spare RAM. |
| `DocumentConversion__QueueTimeoutSeconds` | `30` | How long an upload waits for a slot before falling back to storing the original. |
| `DocumentConversion__MaxSourceBytes` | `41943040` | Documents above this (40 MB) skip conversion. |
| `DocumentConversion__TimeoutSeconds` | `120` | Kill a single conversion after this long. |

### Security note

LibreOffice parses untrusted uploaded documents and resolves external references,
so the conversion is an SSRF / untrusted-parser surface. Run the container with **no
outbound network egress** where possible (or an egress allowlist), and behind least
privilege. Uploads are staff-only, but the host is multi-tenant, so this matters.

### Verifying Arabic conversion

The image is built to shape Arabic correctly; to confirm on your host:

```bash
docker run --rm muthabr sh -c 'fc-list :lang=ar family | sort -u'   # lists Noto Arabic faces
```

Then upload an Arabic `.docx`/`.pptx` to a lesson and open it — the pages should
render in-app with joined, right-to-left Arabic. A PDF exported from Word also
works everywhere and needs none of this.

## 6. Office→PDF on shared hosting via an external Gotenberg service (recommended for MonsterASP)

You don't have to move the whole app to get `.pptx`/`.docx` viewing. Keep Muthabr
(and its database and uploaded files) on MonsterASP, and run only a small **stateless**
conversion service elsewhere. The app POSTs the file to it and stores the returned PDF;
the pdf.js viewer shows it. Because the service holds no data, a free host is a perfect
fit — no persistent disk, no database, scale-to-zero is fine.

The service is [Gotenberg](https://gotenberg.dev) — it wraps LibreOffice and shapes
Arabic correctly out of the box (verified: an Arabic `.pptx` converts to joined,
right-to-left Arabic).

### 1. Deploy Gotenberg to a free host

Deploy the public image **`gotenberg/gotenberg:8`** (port `3000`). It's a plain Docker
image, so any container platform works — e.g. Render (New → Web Service → Deploy an
existing image), Koyeb, Fly.io, or Google Cloud Run. No build step, no volume.

Because Gotenberg has no auth by default, don't leave it wide open:
- Prefer a platform where you can enable basic auth / an access rule, **or**
- run Gotenberg with basic auth and give the app the credentials (below).

Note free tiers spin down when idle, so the **first** conversion after a quiet period
may take ~30–60s (cold start); subsequent ones are fast.

### 2. Point MonsterASP at it

Add to the site's config (App Settings, or the `APPSETTINGS_PRODUCTION` secret):

```json
{
  "DocumentConversion": {
    "Enabled": true,
    "ServiceUrl": "https://your-gotenberg.onrender.com",
    "ServiceUsername": "",
    "ServicePassword": ""
  }
}
```

Set `ServiceUsername`/`ServicePassword` only if your Gotenberg requires basic auth. When
`ServiceUrl` is set the app converts over HTTP (no local LibreOffice needed); when it's
blank the app falls back to spawning local LibreOffice (the Docker path in §5). Either way,
conversion is best-effort — if the service is unreachable, the upload still succeeds and the
viewer falls back to the download.

### 3. Test

Upload an Arabic `.pptx`/`.docx` to a lesson and open it — it should render in-app as a PDF
with correct Arabic. `MaxSourceBytes` (40 MB) and `TimeoutSeconds` still apply.

## 7. Office→PDF with no server at all — CloudConvert (works on MonsterASP, no card)

If you can't (or won't) run any container — e.g. free container hosts want a card — use
CloudConvert's hosted API instead. There's nothing to deploy: the app makes an outbound
call to convert each Office file. CloudConvert renders with a full font set, so Arabic is
correct. Trade-off: documents are sent to a third party (and deleted after conversion), and
the free plan is limited (~25 conversions/day — plenty for a tutoring centre).

### 1. Get a free API key

1. Sign up at [cloudconvert.com](https://cloudconvert.com) (free account — no card for the
   free plan; if signup ever asks for one, tell me and we'll switch providers).
2. Dashboard → **Authorizations / API Keys** → **Create API Key** with the scopes
   `task.read` and `task.write`. Copy the key.

### 2. Tell MonsterASP the key

Add to the `APPSETTINGS_PRODUCTION` secret (GitHub → repo → Settings → Secrets → Actions):

```json
"DocumentConversion": {
  "Enabled": true,
  "CloudConvertApiKey": "YOUR_CLOUDCONVERT_API_KEY"
}
```

`CloudConvertApiKey` takes precedence over `ServiceUrl` (Gotenberg) and local LibreOffice, so
this is all you set. Conversion stays best-effort — if CloudConvert is unreachable or the
daily limit is hit, the upload still succeeds and the file falls back to download.

### 3. Redeploy, then re-upload

Trigger **Actions → "Deploy to MonsterASP.NET via FTPS" → Run workflow** to push the new
config. Then **upload a fresh `.pptx`/`.docx`** — conversion runs at upload time, so files
uploaded before this was configured won't have a PDF and will still download.

## 8. The installable app and notifications on phones (web push)

Muthabr installs to a phone's home screen straight from the browser — no app store — and
can then deliver notifications to the lock screen even while it is closed. Installing needs
nothing from you: the production build already ships the manifest, icons and service worker.
It does need **HTTPS** (every host above provides it).

Notifications need one thing: a **VAPID key pair**, which is how the server identifies itself
to the browser vendors' push services (Google, Apple, Mozilla, Microsoft). There is no
account to open and nothing to pay.

### 1. Generate the pair (once per environment)

```bash
node -e "const c=require('crypto').createECDH('prime256v1');c.generateKeys();const b=x=>x.toString('base64url');console.log('WEBPUSH_PUBLIC_KEY  = '+b(c.getPublicKey()));console.log('WEBPUSH_PRIVATE_KEY = '+b(c.getPrivateKey()))"
```

### 2. Give it to the server

**MonsterASP / FTP deploy** — add two secrets to the `staging` environment and re-run the
workflow; the "Inject Web Push keys" step merges them into the config:

| Secret | Value |
|--------|-------|
| `WEBPUSH_PUBLIC_KEY` | the public key printed above |
| `WEBPUSH_PRIVATE_KEY` | the private key printed above |
| `WEBPUSH_SUBJECT` | optional — a `mailto:` address the push services can reach you at. Defaults to `App:PublicWebUrl`. |

(Or put a `"WebPush": { "PublicKey": "…", "PrivateKey": "…" }` block in
`APPSETTINGS_PRODUCTION` yourself.)

**Docker** — `-e WebPush__PublicKey=… -e WebPush__PrivateKey=…`.

Without the keys everything else works and the notification controls simply stay hidden.
With only one of the two, the app refuses to boot in Production (`ProductionGuards`).

> **Keep the pair.** Every device subscribes against the public key. Replace it and no
> existing device can be reached until its owner next opens the app, which then
> re-subscribes by itself. Treat the private key like the JWT signing key.

### 3. What people do

Sign in → **Notifications** (the bell) or **Account** → **Turn on notifications**. The same
card offers **Install app** on Android/desktop Chrome and shows the *Share → Add to Home
Screen* steps on iPhone. The user manuals in `docs/manuals/` have the wording to send to
families.

Know before you promise it to anyone:

- **iPhone/iPad:** notifications work only after the app is added to the Home Screen and
  opened from there (iOS 16.4 or later). In a Safari tab the card says so instead of
  offering the switch.
- **Huawei phones without Google services** do not receive web push. Aggressive battery
  savers (Xiaomi, Oppo, …) can delay it. Telegram and WhatsApp delivery are unaffected, so
  keep those linked as the fallback.
- Notifications are sent for everything that already reaches the in-app bell, and for chat
  messages: a student's or parent's message alerts every teacher/admin of the center, a staff
  reply alerts that student or parent. One alert per thread — the next message replaces it.
- The installed app's icon shows the unread total (bell + chat), like a native messenger, and
  updates with every push even while the app is closed. On iPhone that needs iOS 16.4+ and
  notifications allowed; Android's launchers mostly show a dot or nothing.

### 4. After a deploy

Phones keep the build they cached, so the app opens instantly and keeps working through a
deploy. Each open app checks for a newer build every 30 minutes and when it comes back to
the foreground, then switches to it at the next page change. A phone that was closed picks
it up the first time it is opened and navigated.

### Trying it locally

`ng serve` has no service worker, so neither install nor push can be tested there. Use the
deployed layout instead: `ng build`, `dotnet publish`, copy `web/dist/muthabr-web/browser`
into the publish folder's `wwwroot`, set `WebPush__PublicKey`/`WebPush__PrivateKey`, and run
the published app — `http://localhost` counts as secure for service workers.

## 9. Live lessons

A teacher can broadcast a lesson live: its students are notified, watch inside the lesson
page, and when the teacher ends it the recording joins the lesson's materials and the students
who followed it are marked present. The video never passes through this app or its host, so
shared hosting is fine. There are two ways to carry the video, and a center can use either.

| | YouTube link | Protected stream (Cloudflare Stream) |
|---|---|---|
| Cost | Free | $1 per 1,000 minutes watched + $5/month per 1,000 minutes stored (Cloudflare's prices when this was written — check theirs) |
| Setup | None | The steps below, once for the platform |
| Who can watch | Anyone who gets the YouTube link | Only students the app admits (signed, expiring playback) |
| Recording | The same YouTube link, saved as a lesson link | A protected lesson video: watermark, view limits and watch tracking apply |
| Teacher broadcasts from | YouTube Studio (webcam, phone app or OBS) | OBS or a phone streaming app — **not** a browser tab |

**YouTube** works on every deployment with nothing configured. The teacher starts an unlisted
live stream on their own channel and pastes its link. YouTube decides whether a channel may go
live and be embedded (first-time live access takes about a day to activate, and "Allow
embedding" must be on for the stream); if the player inside the lesson says the video is
unavailable, that is where to look.

### Turning on the protected stream

It runs on **one Cloudflare account that you own**; centers never see Cloudflare. It stays off
for every center until you enable it per center (step 4), because every minute a center's
students watch is billed to you.

1. In Cloudflare, subscribe to **Stream**, then note the **Account ID** and the **customer
   code** — the `CODE` in your playback host `customer-CODE.cloudflarestream.com` (Stream
   dashboard).
2. Create an **API token** with the *Stream: Edit* permission (My Profile → API Tokens).
3. Create a **signing key** — its `id` and `pem` are shown only once, so save both:

   ```bash
   curl -X POST -H "Authorization: Bearer YOUR_API_TOKEN" \
     https://api.cloudflare.com/client/v4/accounts/YOUR_ACCOUNT_ID/stream/keys
   ```

   Then add the five values to the `APPSETTINGS_PRODUCTION` secret (Docker:
   `-e LiveStream__Cloudflare__AccountId=…` and so on) and redeploy:

   ```json
   "LiveStream": {
     "Cloudflare": {
       "AccountId": "YOUR_ACCOUNT_ID",
       "ApiToken": "YOUR_API_TOKEN",
       "CustomerCode": "CODE",
       "SigningKeyId": "the key's id",
       "SigningKeyPem": "the key's pem, exactly as returned"
     }
   }
   ```

   All five or none: with only some of them set, the app refuses to boot in Production
   (`ProductionGuards`). Treat the API token and the signing key like the JWT signing key.
4. Sign in as the platform admin → **Centers** → press **Protected live: off** on a center to
   turn it on. Its teachers now see a *Protected stream* choice next to *YouTube link* when
   they go live.

Before promising it to a center, run one short test broadcast end to end yourself: go live on
a test lesson, stream a minute from OBS, watch it as a student, end it, and check that the
recording appears in the lesson's materials and plays.

### Know before you promise it to anyone

- **No broadcasting from the browser.** Cloudflare does not record browser (WebRTC)
  broadcasts, and the recording is the point, so the teacher uses OBS on a computer or an RTMP
  app on a phone (Larix Broadcaster, Streamlabs…). The app shows the two values to paste —
  server and stream key — and they stay the same for that teacher's later lessons.
- **Recordings cost storage until deleted.** Deleting the recording from the lesson's materials
  deletes it at Cloudflare too. A recording becomes available a minute or so after the
  broadcast stops; the lesson page (and a background job, where the host keeps one running)
  collects it.
- **Attendance is earned.** A student is marked present after following about half of the
  session with the page open — and, as with attendance in the room, being present credits the
  lesson's videos as watched. Opening the stream for a moment does neither.
- **Fees apply.** Joining a live lesson follows the same fee rule as the QR pass at the door: a
  student whose fees have lapsed is refused until they are settled.
- **One live lesson per lesson, and one protected broadcast per teacher, at a time.** A session
  nobody ended is closed automatically after 8 hours.
