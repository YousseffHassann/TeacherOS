# Deploying TeacherOS to shared Windows hosting (FTP)

The staging pipeline (`.github/workflows/deploy-stg.yml`) builds the API and the
Angular frontend into **one IIS site** — the SPA is served from the API's
`wwwroot`, so there is no CORS and only one host to pay for (or not pay for).
Every push to the `stg` branch deploys automatically.

## 1. Pick a host

Any Windows/IIS host with FTP and SQL Server works. Realistic free options:

| Host | Free? | Notes |
|------|-------|-------|
| **MonsterASP.NET** (recommended) | Free tier, no card | .NET 10 supported, MSSQL database included, FTP + control panel. Best truly-free option. |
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
   self-contained, so the app carries its own .NET 10 runtime. (MonsterASP does
   track new .NET versions quickly; once the panel confirms .NET 10 you can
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
   installed the .NET 10 runtime. If the host confirms .NET 10, remove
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
- Check the panel's log/`logs/teacheros-*.log` if anything 500s — Serilog
  writes rolling files next to the app.

## Caveats

- The dev **license serial** in `appsettings.json` expires 2026-10-05; issue a
  production serial before then (License section can also be overridden via the
  `APPSETTINGS_PRODUCTION` secret).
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
  host on a VPS/container where LibreOffice can be installed **and** run with no
  network egress / least privilege (it parses untrusted documents — SSRF risk).
  PDFs uploaded directly are unaffected and view normally everywhere.
