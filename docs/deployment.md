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

On the host's panel:
1. Create the site and note the **FTP server / username / password**.
2. Create an **MSSQL database** and copy its connection string.
3. If offered, enable **Always On / preload** — the Telegram poller and
   in-process schedule only run while IIS keeps the app alive. On free tiers
   without it, the app cold-starts on the first request after idle (and the
   Telegram link poller resumes then).

## 2. GitHub setup

1. Create the branch: `git checkout -b stg && git push -u origin stg`
2. Repo → Settings → Environments → **New environment: `staging`**
3. Add these environment secrets:

| Secret | Value |
|--------|-------|
| `FTP_SERVER` | e.g. `site1234.smarterasp.net` (host only, no `ftp://`) |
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
