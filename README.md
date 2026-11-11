# University Course Scheduling System

A timetable tool for the Faculty's schedulers. Staff build each term's weekly timetable by dragging course cards onto a Day × Period grid. The system rejects every hard conflict (room, staff, group, split capacity, session length, role) and shows warnings, all with deterministic rules. There is no AI.

- Business rules: [docs/REQUIREMENTS.md](docs/REQUIREMENTS.md). Rule IDs such as `R-GC-04` are referenced throughout the code.
- Domain model: [docs/DOMAIN-MODEL-PROPOSAL.md](docs/DOMAIN-MODEL-PROPOSAL.md)
- Lecture Splitting (manual lecture batches per course): [docs/LECTURE-SPLITTING.md](docs/LECTURE-SPLITTING.md)

## Stack

| Layer | Technology |
|---|---|
| API | ASP.NET Core 10 Web API (`backend/src/CourseScheduling.Api`) |
| Domain + rule engine | Plain C# with no dependencies (`backend/src/CourseScheduling.Domain`) |
| Data | EF Core 10 + PostgreSQL via Npgsql (`backend/src/CourseScheduling.Infrastructure`) |
| UI | React 19 + TypeScript + Vite, TanStack Query (`frontend/`) |

## Running it locally

Prerequisites: .NET 10 SDK, Node 22+, PostgreSQL 15+ (uses `NULLS NOT DISTINCT`).

```powershell
# 1. Tell the API how to reach PostgreSQL (stored outside the repo, in user-secrets)
cd backend/src/CourseScheduling.Api
dotnet user-secrets set "ConnectionStrings:Default" "Host=localhost;Port=5432;Database=course_scheduling;Username=postgres;Password=YOUR_PASSWORD"

# 2. Start the API. In Development it creates/updates the database automatically
#    (Database:MigrateOnStartup) and seeds the 29 confirmed rooms.
dotnet run --launch-profile http          # http://localhost:5129

# 3. In another terminal, start the UI (proxies /api to the API)
cd frontend
npm install
npm run dev                                # http://localhost:5173
```

To apply migrations by hand instead: `cd backend && dotnet tool restore && dotnet ef database update -p src/CourseScheduling.Infrastructure -s src/CourseScheduling.Api`.

### Tests

```powershell
cd backend
dotnet test          # conflict-engine and course-code rules (44 tests)
```

### Signing in

Every page and API needs a signed-in user. For local development set the first admin once (user-secrets, outside the repo); it is created when the accounts table is empty:

```powershell
dotnet user-secrets set "Auth:BootstrapAdminEmail" "you@example.com"
dotnet user-secrets set "Auth:BootstrapAdminPassword" "a-long-password"
```

Deployment, environment variables, backups and updates: [docs/DEPLOYMENT.md](docs/DEPLOYMENT.md).

### Single-site build

`npm run build` in `frontend/` writes the UI into the API's `wwwroot`, so one ASP.NET Core process serves both the API and the app.

## First-time setup in the app

1. **Academic structure:** create the academic year (e.g. 2026/2027) and its terms, add Programs/Specializations, then add Groups under Program → Specialization → Level. Groups with no program or level go under **Unassigned**.
2. **Staff:** add Doctors and Teaching Assistants (English name, university email).
3. **Courses & teaching:** add courses to the catalogue, choose which are offered this term, who takes them, and who teaches them (★ = Primary Doctor).
4. **Timetable:** choose a course card, pick the session type, length and groups (whole group or a split), then drag it onto a green cell. Pick a free room, confirm staff, and place it.

## How the code is organised

```
backend/
  src/CourseScheduling.Domain/
    Entities/                 domain entities (DOMAIN-MODEL §3)
    Scheduling/ConflictEngine.cs   ← every hard conflict and warning (REQUIREMENTS §12), pure and unit-tested
    SchedulingRules.cs        fixed rules: 7 periods, Sat–Thu, term max length, Doctor→Lecture / TA→Tutorial+Lab
  src/CourseScheduling.Infrastructure/
    Configurations/           EF mapping, check constraints, unique indexes, room seed
    Migrations/
  src/CourseScheduling.Api/
    Features/Scheduling/      placement, move, check, week availability. Writes run under a per-term
                              PostgreSQL advisory lock, so concurrent schedulers can't create clashes.
    Features/*/               academic years/terms, programs, groups, courses, offerings, staff, rooms
  tests/CourseScheduling.Domain.Tests/
frontend/src/
  pages/workspace/            the scheduling workspace (cards, composer, grid, placement dialog, drawer)
  pages/StructurePage.tsx     Year → Program → Specialization → Level → Groups
```

### Main API endpoints

| Endpoint | Purpose |
|---|---|
| `GET /api/terms/{id}/timetable` | All sessions of a term, each with its current issues |
| `POST /api/terms/{id}/sessions/week` | Available / Warning / Conflict for every start period (colours the grid while dragging) |
| `POST /api/terms/{id}/sessions/check` | Dry-run of one placement: issues, free rooms, selectable staff |
| `POST /api/terms/{id}/sessions`, `PUT /api/sessions/{id}`, `DELETE /api/sessions/{id}` | Place, move/edit, remove |

A rejected placement returns `409` with the list of issues in `details`.
