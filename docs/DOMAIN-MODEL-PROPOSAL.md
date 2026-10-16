# Domain Model (approved basis for implementation)

Status: **APPROVED and IMPLEMENTED (v1, 2026-09-28)**, superseding the earlier proposal that used a continuing Group with GroupYear and GroupOrigin.
Source of truth for the business rules: [REQUIREMENTS.md](REQUIREMENTS.md). Rule IDs such as `R-GRP-05` refer to that file.

---

## 1. Overview

| Layer | Meaning | Entities |
|---|---|---|
| **Permanent / master data** | Independent of any year or term. Deactivated, never deleted. | Program, Specialization, Course, Room, StaffMember, AcademicYear |
| **Academic-year-specific** | Belongs to one academic year | **Group** |
| **Term-specific (the timetable)** | Belongs to one term | Term, CourseOffering, OfferingAudience, OfferingStaff, Session, SessionGroup, SessionStaff |

**Fixed value lists.** These are not entities and not admin-managed:

| List | Values |
|---|---|
| Day | Saturday…Thursday (R-TIME-01) |
| Period | 1…7 (R-TIME-02) |
| Level | 1…4 (R-ACAD-08) |
| TermType | Fall, Spring, Summer (R-TERM-01) |
| SessionType | Lecture, Tutorial, Lab (R-SES-06) |
| RoomType | Lecture, Lab (R-ROOM-02) |
| StaffRole | Doctor, TA (R-STF-01) |
| Participation | Whole, Part |

**Configuration.** The Course Code format is a validation pattern set in app configuration (R-CRS-04).

**What changed from the earlier proposal (R-GRP-05..13):**
- The permanent `Group` and the `GroupYear` record are merged into one **year-specific `Group`**.
- `GroupOrigin` is **removed** from the core model. Origin history is informational only (R-GRP-10) and can be added later as an optional note/link without affecting scheduling.

---

## 2. Relationship diagram

```
 PERMANENT / MASTER                 YEAR-SPECIFIC                     TERM-SPECIFIC (timetable)
 ──────────────────                 ─────────────                     ─────────────────────────
 Program 1──* Specialization
   ▲ 0..1        ▲ 0..1
   └──────┬──────┘
          │
 AcademicYear 1──────* Group  (Name, Level 0..1, StudentCount 0..1, IsArchived)
      │                 │ 1
      │                 *
      │            SessionGroup (Whole | Part, PartStudentCount 0..1) *──1 Session
      │
      └─1──* Term (Fall|Spring|Summer; unique per year)
               │ 1
 Course 1──────* CourseOffering (unique per Course+Term)
                  │ 1 ──* OfferingAudience ──> Program, Specialization 0..1, Level 0..1
                  │ 1 ──* OfferingStaff *──1 StaffMember
                  │        (RoleAtAssignment, IsPrimaryDoctor)
                  │ 1          │ 1
                  *            *
               Session ──1──* SessionStaff (→ OfferingStaff)
                  │
                  └── *──0..1 Room   (none ⇔ IsOnline)
```

---

## 3. Entities

### Permanent / master data

| Entity | Key | Important fields | Relationships | Notes |
|---|---|---|---|---|
| **Program** | ProgramId | Name (unique), IsActive | 1→* Specialization | Managed in the app, never hard-coded (R-ACAD-04) |
| **Specialization** | SpecializationId | ProgramId, Name (unique within its Program), IsActive | *→1 Program | "From Level 3" is not enforced (R-ACAD-06) |
| **Course** | CourseId | Code (unique, normalised, validated against the configured pattern, changeable), Name (English), IsActive | 1→* CourseOffering | No direct Program link (R-ACAD-09) |
| **Room** | RoomId | Code (unique, text), Type (Lecture/Lab), IsActive | 1→* Session | Seeded with the 29 confirmed rooms. 206/212/213 are excluded (R-ROOM-05). |
| **StaffMember** | StaffId | Email (required, unique, case-insensitive, changeable), FullName (English), CurrentRole, IsActive | 1→* OfferingStaff | Never deleted (R-STF-15) |
| **AcademicYear** | AcademicYearId | StartYear (unique). Label "2026/2027" is derived. | 1→* Term, 1→* Group | — |

### Academic-year-specific

| Entity | Key | Important fields | Relationships | Notes |
|---|---|---|---|---|
| **Group** | GroupId | AcademicYearId (required), Name, ProgramId?, SpecializationId? (must belong to ProgramId), Level? (1–4), StudentCount? (>0), IsArchived | *→1 AcademicYear, *→0..1 Program, *→0..1 Specialization, 1→* SessionGroup | Drives the hierarchy **Year → Program → Specialization → Level → Groups**. A Group with no Program or Level appears under **"Unassigned"** (R-GRP-08). Two Groups with identical year, Program, Specialization, Level and Name are refused so users can always tell Groups apart. |

### Term-specific

| Entity | Key | Important fields | Relationships | Notes |
|---|---|---|---|---|
| **Term** | TermId, unique (AcademicYearId, Type) | AcademicYearId, Type | *→1 AcademicYear, 1→* CourseOffering | **One timetable per Term.** The maximum session length comes from Type (Fall/Spring 3, Summer 7). |
| **CourseOffering** | OfferingId, unique (TermId, CourseId) | TermId, CourseId | 1→* OfferingAudience, OfferingStaff, Session | The source of the **Cards** (R-SES-02) |
| **OfferingAudience** | Id, unique (OfferingId, ProgramId, SpecializationId, Level) | OfferingId, ProgramId, SpecializationId?, Level? | *→1 Offering, Program, Specialization | Which Programs/Levels take the course this term. Used for organising and filtering only, not for conflict checks. |
| **OfferingStaff** | Id, unique (OfferingId, StaffId) | OfferingId, StaffId, RoleAtAssignment, IsPrimaryDoctor | *→1 Offering, *→1 StaffMember, 1→* SessionStaff | At most one Primary Doctor per offering, and exactly one while it has any Doctor. RoleAtAssignment keeps the role history (R-STF-06). |
| **Session** | SessionId | OfferingId, TermId (copied from the offering for fast overlap queries), Type, IsOnline, Day, StartPeriod, PeriodCount, RoomId?, SplitLabel? | *→1 Offering, *→0..1 Room, 1→* SessionGroup, 1→* SessionStaff | Always placed: created by dropping a Card (R-SES-02). Checks: StartPeriod + PeriodCount − 1 ≤ 7; IsOnline ⇔ RoomId is empty. |
| **SessionGroup** | (SessionId, GroupId) | Participation (Whole/Part), PartStudentCount? | *→1 Session, *→1 Group | At least one per Session (R-SES-11). The Group must belong to the Term's academic year (R-GRP-13). |
| **SessionStaff** | (SessionId, OfferingStaffId) | — | *→1 Session, *→1 OfferingStaff | Referencing OfferingStaff guarantees that Session staff are Offering staff (R-STF-10). No rows means TBA. |

### Group and split structure

A split is **not** a separate entity. It is a Session where a Group attends as **Part**:

| Case | SessionGroup rows |
|---|---|
| Group A, Lecture | (A, Whole) |
| Combined English for A, B, E | (A, Whole), (B, Whole), (E, Whole) |
| DB Lab "G1" from A (30) | (A, Part, 30), with SplitLabel = "G1" |
| "G1" = 25 from A + 15 from B | (A, Part, 25), (B, Part, 15), with SplitLabel = "G1" |

SplitLabel is for display only and is **never** used for identity or for conflict checks (R-SPL-04).

---

## 4. Conflict data requirements

Everything is scoped to one Term. For a proposed placement of Session S on day D, periods [a, b]:

1. **Overlap set** O = the other Sessions in the same Term on day D whose periods overlap [a, b]. This is loaded with their rooms, SessionGroups and the StaffIds reached through OfferingStaff.
2. **Group student counts** for the Groups in S.
3. **Staff rows** of S, with their role at assignment and active flag, and whether each assignment is new.

The pure, deterministic rule engine then checks:

| Check | Rules |
|---|---|
| Session length and bounds | R-CF-07, R-TIME-04 |
| At least one Group | R-SES-11 |
| Online sessions have no room; in-person sessions must have one | R-SES-09 |
| Room overlap | R-CF-01 |
| Staff role vs. Session type | R-CF-05 |
| Inactive staff on a new assignment | R-CF-04; existing inactive assignments only give a warning (R-CF-09) |
| Staff overlap | R-CF-02 |
| Whole vs. anything | R-GC-01, R-GC-02 |
| Part vs. Whole | R-GC-02 |
| Split capacity, per period | Part vs. Part: add up the part counts per period and compare with the Group's StudentCount (R-GC-04). An unknown count gives a warning (R-GC-07). |

**Available rooms** = active Rooms minus the rooms used in O.
**Available staff** = active OfferingStaff with a matching role, minus the staff busy in O.

**Concurrency safety.** Every write to a Term's timetable runs in a transaction that holds a PostgreSQL advisory lock for that Term. Two schedulers can therefore never both pass validation and save clashing sessions.

---

## 5. Defaults adopted for the implementation

These were proposed earlier and are adopted without reopening any business question. Each can be changed later.

| # | Default |
|---|---|
| A1 | One timetable per Term. The future copy feature will create a new Term. |
| A2 | Semester copy is not implemented yet. When it is, copied placements will be re-checked (R-TERM-06). |
| A3 | An in-person Session must have a room when it is placed. |
| A6 | Old timetables show the **current** Course code/name and Program names. |
| A7 | One CourseOffering per Course per Term. |
| A8 | A Session may mix Whole and Part participation of different Groups. |
| A9 | An Offering may have no Doctor yet (and so no Primary Doctor). |
| A10 | Role history is kept as a role snapshot on OfferingStaff. |
| A11 | Rooms, Courses, Programs, Specializations and Staff are deactivated, not deleted. Inactive items are hidden from new scheduling. |
| A12 | Inactive staff cannot be added to an Offering. Staff cannot be removed from an Offering while they are assigned to its Sessions. |
| A14 | A Session requires at least one Group (now rule R-SES-11). |
| A15 | Study-plan information is recorded per term as OfferingAudience. There is no permanent study-plan template. |
| — | A Group or Offering can be deleted only while nothing references it. Otherwise it is archived or kept. |

## 6. Not in this model yet

- Users, roles and permissions
- Audit history and draft/publish
- Excel import and export
- Period clock times
- Room properties
- Staff availability and workload limits
- The semester copy feature
- Copying Groups into a new year

## 7. Implementation status (v1)

| Area | Where | Verified by |
|---|---|---|
| Entities, EF mapping, check constraints, unique indexes, seed of the 29 rooms | `backend/src/CourseScheduling.Domain/Entities`, `…Infrastructure/Configurations`, migration `InitialCreate` | Migration applied to PostgreSQL 17 |
| Every hard conflict and warning in REQUIREMENTS §12 | `…Domain/Scheduling/ConflictEngine.cs` | 44 unit tests (`dotnet test`) |
| Placement, moves, edits, free rooms, staff options, week availability; per-term advisory lock | `…Api/Features/Scheduling` | End-to-end run against a real database: every rule plus 8 concurrent bookings of the same room/time (exactly 1 succeeded) |
| Academic structure, courses/offerings, staff, rooms | `…Api/Features/*`, `frontend/src/pages` | End-to-end API run |
| Scheduling workspace (cards → groups → drag → free rooms → staff → check → place) | `frontend/src/pages/workspace` | Driven in headless Edge |

**UI behaviours chosen during implementation.** These are not business rules and can be changed freely:
- The composer stays open after a new session is placed, so the next split or session of the same course is quick to add.
- While groups are selected, the grid shows only those groups' week (the "Show" menu switches back to "Everything").
- A session can be placed by dragging the composed card **or** by clicking a green cell, and moved by dragging its chip.

