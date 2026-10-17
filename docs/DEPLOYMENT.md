# Deploying the Course Scheduling System

**Live setup (no cost, no payment card): Blitz.cloud + Neon.** One Blitz.cloud app builds this repository's `Dockerfile` from a **private** GitHub repository and runs the whole application (API and built web app in one container). The database is a separate **Neon PostgreSQL** project. Nothing is shared with any other project or account.

Address: `https://scheduling.paulasamy.blitz.cloud` (HTTPS only).

> Render was tried first and asks for a card (a $1 verification hold) even for its Free instance, so it is not used. A Railway variant (`railway.json`, `.railwayignore`) needs a paid plan and is not used either. Those files are harmless leftovers.

## What is deployed

| Piece | How |
|---|---|
| Web app + API | One Docker image built by Blitz from `Dockerfile` (Node builds the React app into the API's `wwwroot`, .NET publishes the API). Blitz sets `PORT=8080`; the app listens on it. Same origin, so no CORS and no API URL to configure. |
| Database | Neon PostgreSQL (project `academic-scheduling`, region London, **PostgreSQL 18**, free plan) over TLS using the **direct** connection string (not the `-pooler` one). The schema needs PostgreSQL 15+. |
| Sign-in | Cookie sessions (HttpOnly, SameSite=Lax, Secure). Passwords are stored only as salted PBKDF2 hashes. No public registration; an admin creates accounts. |
| Session keys | The keys that encrypt sign-in cookies are stored in the database (`data_protection_keys`), so sessions survive restarts, sleep and redeploys (verified on the live site with a restart). |
| HTTPS | Blitz issues the certificate and redirects HTTP to HTTPS. The app also sends HSTS. |
| Migrations | Applied by the app at start-up (`Database__MigrateOnStartup=true`). |
| Updates | Every push to `main` of the private repository builds and deploys by itself. |

## Health checks

- `GET /healthz` is **liveness**. It never touches the database. (Blitz has no health-check setting; it only requires a new version to start within ten minutes.)
- `GET /healthz/db` is **database readiness**, for a signed-in admin only; a failure returns a bare 5xx with no details.
- Do not point any monitor at `/healthz/db` or an API route: it would wake Neon and use its free compute hours. Blitz's own monitor checks awake apps once a minute and does not wake a sleeping one.

## Environment variables (set in the Blitz app's *Environment* tab; encrypted, applied on restart)

| Name | Value | Notes |
|---|---|---|
| `DATABASE_URL` | Neon **direct** connection string | Secret. The app understands `sslmode` and `channel_binding`. |
| `Database__MigrateOnStartup` | `true` | |
| `Auth__BootstrapAdminEmail` | the first admin's e-mail | Used **only** while there are no accounts. |
| `Auth__BootstrapAdminPassword` | first admin's password | Secret. **Delete this variable after the first sign-in** (and restart). |
| `Auth__LoginAttemptsPerFiveMinutes` | `20` | Sign-in attempts per address per 5 minutes (default 10). Blitz does not document whether it forwards the client address; if it does not, all users share one limit, so keep it moderate. |
| `Auth__BootstrapAdminName`, `Auth__SessionDays`, `Scheduling__CourseCodePattern` | optional | |
| `PORT` | set by Blitz (8080) | |
| `ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | set in the `Dockerfile` | |

Locally the same settings live in *user-secrets*. No secret belongs in the repository.

## Accounts and invitations

There is no sign-up page and no e-mail invitation. An admin opens **Users → Add user**, enters name and e-mail, keeps (or edits) the generated temporary password, chooses *Scheduler* or *Admin*, and hands the e-mail and password to the person. They can change it themselves (account box → **Password**). An admin can **Edit** (name, access, disable/enable) or **Reset password** for anyone. A disabled person is signed out immediately. Accounts are never deleted, only disabled.

## Database loading (done once)

The existing data was loaded **before the first start** by restoring a verified dump into the empty Neon database in a single transaction, then comparing row counts table by table with the source (74 courses, 160 sessions, 115 offerings, 161 offering staff, 29 rooms, 60 staff, ...; `app_users` intentionally empty). The first start only added the newest migrations (tables, no data changes). The backups are kept outside the repository (`C:\Users\paula\Documents\AcademicScheduling-Backups`).

## Free-tier limits and behaviour (verify on the providers' pages; they change)

- **Blitz.cloud free plan:** no card, no end date, up to 5 apps, 512 MB reserved memory shared by all apps (a small app reserves 128 MB and may burst), 300 build minutes per month (one build at a time; a push builds at most every 15 minutes), outgoing traffic speed-limited (no quota). The app **sleeps after 30 minutes without a browser visitor** and wakes on the next visit (about 10 seconds); scripts and uptime monitors neither wake nor keep it awake. Apps ask search engines not to list them. A "Made with blitz.cloud" link appears on pages. The provider may end the free plan with notice (14 days during the start phase until 31 March 2027, six weeks afterwards) and promises no availability; you stay responsible for personal data. Terms: governed by German law, EU data centres.
- **Neon free plan:** compute suspends after 5 minutes idle and wakes in about a second; limited compute hours per month (compute is suspended, data kept, if they run out); short restore history.
- Neither is a backup service.

## Backups

- Take a dump regularly (weekly, and before any update that changes the database) with a PostgreSQL client at least as new as the server (18): `pg_dump -Fc --no-owner --no-privileges "<direct connection string>" -f schedule_YYYYMMDD.dump`. Keep dumps out of the repository (`*.dump` is git-ignored) and somewhere private.
- Restore into an **empty** database only, in one transaction: `pg_restore --no-owner --no-privileges --exit-on-error --single-transaction -d <url> file.dump`; compare row counts before starting the app.

## Updating the application

1. Develop and test locally (`dotnet test`, `npx tsc --noEmit`, `npm run build`).
2. If the database model changed: take a backup first, add the migration (`dotnet ef migrations add ...`), read its `Up`/`Down`, commit. It is applied automatically on the next start.
3. Push to `main`. Blitz builds and deploys; the old version is restored if the new one does not start within ten minutes. Any of the last ten versions can be put back from the app's *Activity* tab.
4. Open the site, sign in, check the page you changed.

## Security notes

- Every API endpoint requires a signed-in user unless marked otherwise (`login`, `/healthz`). The web app's own files are public because they contain no data and the sign-in page needs them.
- Sign-in is throttled per address; a wrong e-mail and a wrong password give the same message; a disabled account or a reset/changed password ends its sessions at once.
- The session-encryption keys are stored unencrypted in the database; protect Neon access (strong password, nobody else holds the connection string). Neon's free plan has no private network, so the database is reachable by hostname over TLS.
- `.gitignore`, `.dockerignore` and `.railwayignore` exclude `scratch/`, dumps, `.env*`, keys, certificates and production settings. `scratch/Cleanup*.cs` contain the local database password in plain text: change that password and delete those files when convenient.

## Not verified / watch

- Whether Blitz forwards the client address (`X-Forwarded-For`): affects only the shape of the sign-in throttle.
- Long-term availability and terms of the free plan (see above), and the "Made with blitz.cloud" link.
- Memory: the app runs in the free plan's small size; watch the app's *Problems* and *Logs* tabs for out-of-memory restarts.
- The log line about `libgssapi_krb5.so.2` at start-up is harmless (an optional Kerberos library the PostgreSQL driver looks for).
