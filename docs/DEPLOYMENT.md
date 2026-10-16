# Deploying the Course Scheduling System

**Chosen setup (no cost, no payment card expected): Render + Neon.** One Render *Web Service* runs the whole application from the repository's `Dockerfile` (API and built web app in one container). The database is a separate **Neon PostgreSQL** project. Nothing is shared with any other project or account.

> A Railway variant was prepared first (`railway.json`, `.railwayignore`) but needs a paid Railway plan, so it is not used. Those two files are harmless leftovers: Render ignores them. See *Legacy files* at the end.

## What is deployed

| Piece | How |
|---|---|
| Web app + API | One Docker image (`Dockerfile`): Node builds the React app into the API's `wwwroot`, .NET publishes the API, one ASP.NET Core process serves both on the port in `PORT`. Same origin, so no CORS and no API URL to configure. |
| Database | Neon PostgreSQL (version **17**; the schema needs 15+ for `NULLS NOT DISTINCT`). Reached over TLS using the **direct** connection string (not the `-pooler` one). Data persists in Neon. |
| Sign-in | Cookie sessions (HttpOnly, SameSite=Lax, Secure over HTTPS). Passwords are stored only as salted PBKDF2 hashes. No public registration; an admin creates accounts. |
| Session keys | The keys that encrypt sign-in cookies are stored **in the database** (`data_protection_keys`), so signing in survives restarts, Render's sleep, and redeploys. |
| HTTPS | Render terminates TLS on `*.onrender.com`; the app trusts the proxy's forwarded headers (`ASPNETCORE_FORWARDEDHEADERS_ENABLED=true`) and sends HSTS. |
| Migrations | Applied by the app at start-up when `Database__MigrateOnStartup=true` (see below). |

## Health checks

- `GET /healthz` is **liveness**. It never touches the database, so the platform can poll it all day without waking or occupying a sleeping Neon database. Use it as Render's *Health Check Path*.
- `GET /healthz/db` is **readiness** for the database. Only a signed-in admin can call it (so nobody else can wake the database by calling it), and a failure returns a bare 5xx with no details; the cause is only written to the server log.
- Keep any external "keep awake" pinger on `/healthz` (or `/`), never on `/healthz/db` or an API route, or Neon never sleeps and its free compute hours run out.

## Environment variable names (Render service)

| Name | Value | Notes |
|---|---|---|
| `DATABASE_URL` | Neon's **direct** connection string (`postgresql://user:password@host/db?sslmode=require`) | Secret. The app understands `sslmode` and `channel_binding` in the URL. |
| `Database__MigrateOnStartup` | `true` | Applies pending migrations on start. |
| `Auth__BootstrapAdminEmail` | the first admin's e-mail | Used **only** while there are no accounts at all. |
| `Auth__BootstrapAdminPassword` | a strong password (10+ characters) | Secret. After first sign-in change it in the app and delete the variable. |
| `Auth__BootstrapAdminName` | optional, default `Administrator` | |
| `Auth__SessionDays` | optional, default `14` | Idle days before a session expires. |
| `Auth__LoginAttemptsPerFiveMinutes` | optional, default `10` | Throttle for sign-in attempts per address. |
| `Scheduling__CourseCodePattern` | optional | Overrides the course-code rule. |
| `PORT` | set by Render | The app listens on it. |
| `ASPNETCORE_ENVIRONMENT`, `ASPNETCORE_FORWARDEDHEADERS_ENABLED` | set in the `Dockerfile` | `Production`, `true`. |

Locally the same settings live in *user-secrets* (`ConnectionStrings:Default`, `Auth:BootstrapAdminEmail`, `Auth:BootstrapAdminPassword`). No secret belongs in the repository.

## Render configuration

- Service type: **Web Service**; language/runtime: **Docker**; Dockerfile path `./Dockerfile`; root directory empty.
- Build and start commands: **none** (the `Dockerfile` builds and starts the app; leave *Docker Command* empty).
- Instance type: **Free**. Region: the one nearest your Neon region.
- Health Check Path: `/healthz`.
- Source: a **private** Git repository (Render builds from Git). Auto-deploy from the main branch.
- Environment variables: the names above.

## How the database schema is created and updated

The EF Core migrations in `backend/src/CourseScheduling.Infrastructure/Migrations` are the only schema source. With `Database__MigrateOnStartup=true` the app runs `MigrateAsync()` at every start: it creates the schema in an empty database, or applies only the migrations that are missing in an existing one. The existing data is loaded **before the first start** by restoring a verified dump (schema, data and the migration history), so the first start finds nothing missing except the newest migrations; those only *add* tables (`app_users`, `data_protection_keys`). No migration drops or rewrites existing data.

## First deployment (outline)

1. Create the Neon project (PostgreSQL 17) from your own account; copy the **direct** connection string.
2. Back up the local database, make the production dump (`pg_dump -Fc --no-owner --no-privileges --exclude-table-data=app_users`), restore it into Neon with a script that reads the connection string from an environment variable (it never goes into chat or a file), then compare row counts table by table with the local database.
3. Put the code in a **private** Git repository (the `.gitignore` already excludes `scratch/`, dumps, `.env*`, keys), create the Render service as above, set the variables, deploy.
4. Open the Render URL, sign in as the bootstrap admin, create everyone else under **Users**, change the admin password, remove `Auth__BootstrapAdminPassword`.

## Accounts and invitations

There is no sign-up page and no e-mail invitation. An admin opens **Users → Add user**, enters name and e-mail, keeps (or edits) the generated temporary password, chooses *Scheduler* or *Admin*, and hands the e-mail and password to the person. They can change it themselves (account box → **Password**). An admin can **Edit** (name, access, disable/enable) or **Reset password** for anyone. A disabled person is signed out immediately. Accounts are never deleted, only disabled. Everyone signed in can manage all scheduling data; admins can additionally manage accounts.

## Costs and limits (verify on the providers' pricing pages; they change)

- **Render Free web service:** sleeps after 15 minutes without traffic and takes about a minute to wake; 750 free instance hours per month per workspace; 512 MB RAM, 0.1 CPU; ephemeral disk (the app stores no files on disk).
- **Neon Free:** 0.5–1 GB storage per project; compute suspends after 5 minutes idle and wakes in about a second; about 100 compute-hours per project per month (compute is suspended, data is kept, if they run out); short history window for restores.
- Neither is a backup service. See below.

## Backups

- Take a dump regularly (weekly, and before any update that changes the database): `pg_dump -Fc "<direct connection string>" -f schedule_YYYYMMDD.dump`. Keep dumps out of the repository (the `.gitignore` blocks `*.dump`) and somewhere private.
- Neon's free plan keeps only a short restore window; do not rely on it alone.
- Restore into an empty database with `pg_restore --no-owner --no-privileges -d <url> schedule_YYYYMMDD.dump`.

## Updating the application later

1. Develop and test locally (`dotnet test`, `npx tsc --noEmit`, `npm run build`).
2. If the database model changed: make a backup, add the migration (`dotnet ef migrations add ...`), and read its `Up`/`Down` before committing. It is applied automatically on the next start.
3. Push to the main branch; Render builds and deploys. The old version keeps serving until the new one passes `/healthz`.
4. Open the site, sign in, check the page you changed. To roll back, redeploy the previous deploy from Render's dashboard (code only; restore a dump if a migration must be undone).

## Security notes

- Every API endpoint requires a signed-in user unless marked otherwise (`login`, `/healthz`). The web app's own files are public because they contain no data and the sign-in page needs them.
- Sign-in is throttled per address, passwords are never returned or logged, and a wrong e-mail and a wrong password give the same message.
- A session ends immediately when the account is disabled or its password is reset or changed. A copy of a cookie that was stolen earlier stays valid until it expires unless the password is changed.
- The session-encryption keys are stored unencrypted in the database. Anyone who could read the database could already read the password hashes, so Neon access (a strong password, TLS, nobody else holding the connection string) is what protects them.
- Neon's database is reachable by hostname over TLS (free plans have no private network). Only the Render service should hold the connection string.

## Secret hygiene

- `.gitignore` excludes `scratch/`, `*.dump`, `*.backup`, `*.bak`, `*.sql`, `.env`, `.env.*` (except `.env.example`), `secrets.json`, `*.pfx`, `*.pem`, `*.key`, `appsettings.Production.json`, `appsettings.Local.json` and `*.log`. `.dockerignore` and `.railwayignore` keep the same things out of images and uploads.
- `scratch/Cleanup.cs` and `scratch/CleanupTestCourses.cs` contain the local database password in plain text. They are excluded from Git and from builds, but the password is still on disk: change the local password and delete or rewrite those two files when convenient.

## Legacy files (safe to leave)

- `railway.json` and `.railwayignore`: Railway-only; Render does not read them. They can stay or be deleted later; nothing depends on them.
- `.dockerignore`, `Dockerfile`: used by Render.
