# University Course Scheduling System — Confirmed Requirements

Status: **Requirements approved.** Domain model approved: see [DOMAIN-MODEL-PROPOSAL.md](DOMAIN-MODEL-PROPOSAL.md). **v1 implemented** (see [README](../README.md)).

Rules in this file are **confirmed by the product owner**. Anything not written here is **not decided**. Do not infer it.

Last updated: 2026-09-28

---

## 1. Scope and Academic Structure

| ID | Rule |
|---|---|
| R-ACAD-01 | The system covers the **entire Faculty**, not just one Program. |
| R-ACAD-02 | **Program** is a required domain concept. |
| R-ACAD-03 | The current broad academic areas include **Business** and **Business Technology**. |
| R-ACAD-04 | Programs and specializations are **managed inside the application** and are **never hard-coded**. |
| R-ACAD-05 | Each **specialization belongs to exactly one** broader Program. |
| R-ACAD-06 | Specializations **normally** start at **Level 3**. This is the usual academic pattern, **not** a technical restriction. |
| R-ACAD-07 | A Program may have Level 3/4 Groups **with no specialization** where that applies. |
| R-ACAD-08 | The academic levels are **fixed**: **Level 1, 2, 3 and 4**. There is **no** admin feature for adding more levels. |
| R-ACAD-09 | A Course may be **shared by several Programs**. A Course does **not** belong to exactly one Program. The offering/study-plan relationship shows **which Programs/Levels use a Course**. A shared Course is **never duplicated** because several Programs use it. |

## 2. Data Entry

| ID | Rule |
|---|---|
| R-DATA-01 | There are **no approved reference files**. Files from Downloads or anywhere else are **never** used unless the product owner explicitly provides or approves them. |
| R-DATA-02 | All required academic data is **entered manually through the application**. |

## 3. Academic Years and Terms

| ID | Rule |
|---|---|
| R-TERM-01 | The terms are **Fall**, **Spring** and **Summer**. |
| R-TERM-02 | **Summer belongs to the same Academic Year as Spring.** For example, 2026/2027 contains Fall, Spring and Summer. |
| R-TERM-03 | The system should **eventually** support **copying a previous semester** as a starting point. The feature is **not implemented yet**, but the model must support it. |
| R-TERM-04 | A copy creates a **new semester context**. The original semester stays **unchanged**. |
| R-TERM-05 | A copy may include Course Offerings, Groups/academic context, Course-level staff assignments, Sessions, and previous day/period/room placements as starting points. |
| R-TERM-06 | **Every copied placement is re-checked** against the new semester's conflict rules. A copied timetable is a **starting point/draft** and is never assumed to be valid. |

## 4. Courses

| ID | Rule |
|---|---|
| R-CRS-01 | Courses are **permanent catalogue entries** that stay across semesters and are **not recreated** each semester. |
| R-CRS-02 | Each semester decides **whether a Course is offered**. |
| R-CRS-03 | Every Course has a **unique Course Code** (e.g. `COS 203`, `MIS 201`, `ACC 101`). |
| R-CRS-04 | The Course Code format is **configurable and validated**. |
| R-CRS-05 | An **authorized user** can **change** a Course Code. The Course's **internal identity stays the same**. |
| R-CRS-06 | Course names are stored in **English only**. There are no Arabic course-name fields. |
| R-CRS-07 | A Session belongs to **exactly ONE Course**. There is **no multi-course Session** concept. Several course names at the same room and time in external data are **never** merged into one Session. |
| R-CRS-08 | **Teaching components (added 2026-10-16).** Each Course has **teaching components**: **Lecture** (always) plus, optionally, **Tutorial / Section** and/or **Lab**, giving four valid sets: Lecture; Lecture + Tutorial; Lecture + Lab; Lecture + Tutorial + Lab. The Course is the **single source of truth** (`Course.Components`, stored as a bit mask 1/2/4 with a check constraint allowing only 1, 3, 5, 7; the API sends them as a list of session types on the course and on each offering). Offerings have no components of their own and follow the Course. **Effects:** (1) the Timetable's *To schedule* cards are generated **only** for the components the course has; (2) the backend **rejects a NEW session** of a type the course does not have (`ComponentNotOffered`, a hard conflict like the other placement rules); (3) a saved session of a type the course has since dropped is **kept exactly as it is**, never deleted, moved or rewritten, and only gets an Info note; (4) switching a component off while sessions of that type exist is **refused with a list of those sessions (409) unless the change is acknowledged**; `GET /api/courses/{id}/components-impact` previews it. Durations are unchanged (R-SES-12). **Defaults:** a course created without a choice (form or bulk import with no value) is **Lecture only**; courses that existed before this rule were migrated to **all three**, which is what the system always produced, so no timetable changed. A course created from an imported PDF timetable gets the components its classes show. **Bulk import:** optional `Teaching Components` column (e.g. `Lecture + Lab`); a blank cell or a file without the column gives Lecture only; an unknown word, or a set without Lecture, is a row error. |

## 5. Time Grid

| ID | Rule |
|---|---|
| R-TIME-01 | The days are **Saturday, Sunday, Monday, Tuesday, Wednesday and Thursday**. |
| R-TIME-02 | Every day has exactly **7 periods**. |
| R-TIME-03 | Each period is exactly **50 minutes**. |
| R-TIME-04 | A Session uses **whole, back-to-back periods within one day**. |
| R-TIME-05 | Duration is entered as a **number of periods**. |
| R-TIME-06 | **Fall/Spring:** a Session can be at most **3 periods**. This is a **HARD** limit. |
| R-TIME-07 | **Summer:** a Session can be at most **7 periods**. |
| R-TIME-08 | Clock times are **not defined yet**. Do not invent them. The period structure is the source of truth. |

## 6. Rooms

| ID | Rule |
|---|---|
| R-ROOM-01 | Initial room master data (do not invent other rooms):<br>**Lecture:** B01, G01, 101, 201, 301, 103, 104, 105, 203, 204, 205, 209, 210, 211, 303, 304, 305, 309, 310, 311<br>**Lab:** G03, G09, G12, B09, B10, B11, B04, B05, B03 |
| R-ROOM-02 | Room type must be kept: **Lecture** or **Lab**. |
| R-ROOM-03 | Capacity, building, equipment and other properties are **not defined yet**. Do not assume them. |
| R-ROOM-04 | No rule links a Session Type to a Room Type until the product owner defines one. |
| R-ROOM-05 | There are **no online rooms**. Rooms **206, 212 and 213 are not included** unless explicitly added back later. |
| R-ROOM-06 | When a Session is placed on a day and periods, the system **shows only the physical rooms that are free** at that exact time, and the scheduler **picks from that list**. The scheduler never has to check occupied rooms by hand. |
| R-ROOM-07 | A Session may be saved with its **room left TBA** (decision 2026-10-28). TBA means **no room**: the Session has no room record and **no placeholder room is ever created**. A TBA Session is skipped by room-overlap checks (nothing to clash with), shows a clear "room TBA" indicator, and can be given a room later. A room cannot be chosen while TBA is set. |
| R-ROOM-08 | A Session may carry a **provisional room** that still needs checking (decision 2026-10-28). It is a **real room**, checked for clashes like any other, plus a visible **"Review room assignment"** marker on the Session and on its course until the room is confirmed or changed. A provisional room is never treated as confirmed. |

## 7. Groups

| ID | Rule |
|---|---|
| R-GRP-01 | A **Group** is a real student cohort and an **independent domain entity**. It is not a label that belongs to one course. |
| R-GRP-02 | The same Group takes several courses. |
| R-GRP-03 | Group display names are **not unique** (e.g. "MIS → Group A" and "BA → Group A" are different Groups, and "Group A" appears again in every academic year). |
| R-GRP-04 | Each Group has an **internal unique identifier**. The display name is never its identity. |
| R-GRP-05 | **Each Academic Year is independent for Groups.** A Group belongs to exactly **one Academic Year**. For example, 2026/2027 Business L1 Group A and 2027/2028 Business L2 Group A are **separate Group records**. Cross-year Group identity is **not** a core requirement. |
| R-GRP-06 | A Group's **Program, Specialization, Level and optional Student Count** belong to that year's Group record. |
| R-GRP-07 | **Program and Level are optional** when creating a Group. Group creation is never blocked because they are unknown. |
| R-GRP-08 | When the information exists, the UI organises Groups under **Academic Year → Program → Specialization → Level → Groups**. Groups with missing information are managed from a clear **"Unassigned"** area. |
| R-GRP-09 | A specialization split in a later year means **creating new Groups in that academic year** (e.g. 2028/2029 Business → Spec A → Group A and Business → Spec B → Group A). Nothing is automatic. |
| R-GRP-10 | Any historical origin/reference between Groups is **informational only**. It is never a core identity or a scheduling dependency. A previous year's Group **never affects** scheduling in a new year. |
| R-GRP-11 | Groups can be **archived** (hidden from new scheduling) while their past schedules are kept. **Amended 2026-10-17:** a Group that is on the timetable can also be **deleted on purpose** from its delete dialog: the dialog first shows how many sessions are affected (per term), and needs a tick on "I understand". Sessions that only this Group is in are **deleted from the timetable** (their cards return to "To schedule"); sessions shared with other Groups stay and just lose this Group. It all happens in one locked transaction; without the explicit option the app still refuses and points to Archive. **Amended 2026-11-04:** a Group that is listed in a lecture split (R-LSP-09) is taken out of it by the same explicit delete; it is refused when it is the only Group of a lecture that already has sessions. |
| R-GRP-12 | **Student count is OPTIONAL.** It is not normally provided, it is never required, and it **never prevents scheduling**. It can be added later without redesign. |
| R-GRP-13 | A Session can only include Groups from the **same Academic Year** as its Term. |

## 8. Sessions and Scheduling Workflow

| ID | Rule |
|---|---|
| R-SES-01 | Sessions are **not** generated automatically from a required weekly pattern. |
| R-SES-02 | The Scheduler **creates Sessions in the visual scheduling workspace**. Courses/teaching items appear as **draggable Cards**, and dragging a Card into the timetable creates and schedules a Session. |
| R-SES-03 | The system **tracks what has already been scheduled** through the timetable. |
| R-SES-04 | A **Session** is **one meeting** in the weekly timetable and is scheduled **once** (one day, one block of periods). |
| R-SES-05 | A Course may have **several Sessions per week**. |
| R-SES-06 | The Session Types are **Lecture**, **Tutorial** and **Lab** only. "Lab/Private lesson" is **not** a type. |
| R-SES-07 | A Session belongs to **exactly one Course** (see R-CRS-07). |
| R-SES-08 | One Session may be attended by **several Groups**. |
| R-SES-09 | **Online** is a **property of the Session**. An Online Session has **no room**. **Group and staff conflicts still apply** to Online Sessions. |
| R-SES-12 | **Session durations (added 2026-10-15).** A **Lab** is always **100 minutes (2 periods)**; a **Tutorial / Section** is always **50 minutes (1 period)**; a **Lecture**'s length is set **per Course** (`Course.LecturePeriods`: 1 = 50 min, 2 = 100 min, 3 = 150 min …, default 2). Periods = minutes ÷ 50. Enforced by the backend for every new session or changed length; a saved session that predates the rule is **reported, never rewritten** (`GET /api/terms/{id}/duration-report`). The term cap (R-TIME-06/07) still applies on top. |
| R-SES-11 | A Session should have **at least one Group** so Group conflict validation can run. **Amended 2026-10-15:** *any* Session (Lecture, Tutorial or Lab) **may** be placed with **no Group**, so a Level that is not divided into Groups can be scheduled as **one cohort** (the course's whole audience). Such sessions carry a notice, are checked against each other for overlapping audiences (R-GC-02), and are checked against individual Groups only once Groups are assigned. Room, Doctor/TA and all other conflict rules always apply. No Group records are ever created automatically. |
| R-SES-10 | The system **may** offer **deterministic, rule-based** suggestions based on existing timetable constraints and free slots, rooms and staff. |

## 9. No AI

| ID | Rule |
|---|---|
| R-NOAI-01 | There is **no AI/LLM-based scheduling**: no AI services, machine learning, LLM calls or AI-generated scheduling decisions. Any suggestion feature must be **deterministic and rule-based**. |

## 10. Temporary Splits

| ID | Rule |
|---|---|
| R-SPL-01 | A Group can be **temporarily split** for one specific Session (e.g. Group A = 60 → lab G1 = 30, G2 = 30). |
| R-SPL-02 | Splits (G1, G2, …) are **not permanent Groups**. Do not create Group entities for them automatically. |
| R-SPL-03 | Each split is a **different subset** of its parent Group's students. |
| R-SPL-04 | A split's membership **belongs to its specific Session**. Labels like "G1" do **not** mean the same students across Sessions. |
| R-SPL-05 | A split **may** have its own student count. |
| R-SPL-06 | Each split can be scheduled **independently**, with its own day, periods, room and staff. |
| R-SPL-07 | A combined (multi-group) Session **may** be split. If a split comes from **several parent Groups**, the link to each parent is kept. |
| R-SPL-08 | A split drawn from several parent Groups can store a **student count for each parent Group** (e.g. G1 = 40, with 25 from A and 15 from B). The parent-capacity check uses these per-parent counts. |

## 11. Staff

| ID | Rule |
|---|---|
| R-STF-01 | The staff types are **Doctor** and **Teaching Assistant (TA)**. No other types. |
| R-STF-02 | Placeholders in external data (e.g. "Dr. English") are **data-quality issues**, not a staff type. |
| R-STF-03 | Each staff member has a stable **internal Staff ID**. Names are never identifiers. |
| R-STF-04 | **Email** is the university-provided **external identifier** when known. It is **optional** (2026-10-02 amendment — some real staff have no university email on file) and **may change** later, while the internal Staff ID stays the same. When an email is provided it must still be a valid, unique address; duplicate-email checks only apply to staff that actually have one. No fake/placeholder email is ever generated for staff without one. |
| R-STF-05 | Staff names are stored in **English only**. |
| R-STF-06 | **Role history is kept** (e.g. TA → Doctor). Old timetables show the role that applied at the time. |
| R-STF-07 | **Teaching permissions:** a **Doctor** teaches **Lectures only**, and a **TA** teaches **Tutorials and Labs only**. |
| R-STF-08 | Staff are assigned **per Course Offering (semester)**, **not** permanently on the catalogue Course. A Course can have different staff in different semesters. |
| R-STF-09 | A Course Offering may have **several Doctors**. Naming a **Primary Doctor** is **optional**: there is **at most one**, and having none is a valid state. The system never picks one for the person (not even the first Doctor), and removing the primary leaves none. |
| R-STF-10 | Staff chosen for a Session come from the **staff assigned to that Course Offering**. Staff **cannot** be assigned to a Session unless they are assigned to the Offering. |
| R-STF-11 | A Session may have **several staff** where the teaching genuinely needs it (especially when several Groups are taught together). There is **no maximum**. |
| R-STF-12 | A Session may start with **no staff (TBA)**. It must clearly show that staff assignment is pending. |
| R-STF-13 | When a **Lecture** Session is created, the system **suggests/assigns the Offering's Primary Doctor**. The Scheduler can pick another Doctor, but only from the **Doctors assigned to that Offering**. |
| R-STF-14 | Inactive staff are **NEVER assignable** to new Sessions, with **no admin override**. |
| R-STF-15 | Staff can be **deleted** (2026-10-02 amendment) only when they have **zero Course Offering history** (R-STF-08) — never assigned to any offering, in any term, past or present. A staff member with any such history can't be deleted; **deactivate** them instead, and their records stay intact in past timetables. |
| R-STF-16 | If a staff member becomes inactive while assigned to existing Sessions, **keep the assignments** and show a clear **WARNING**. Do **not** remove the staff member automatically or turn the Session into TBA. |
| R-STF-17 | **Teaching-day availability (amended 2026-11-03; replaces "no availability module").** Any staff member may have **available teaching days** (Saturday–Thursday, stored as one record per day) with a status: **Not set**, **Provisional** or **Confirmed**. **Provisional** days are evidence, such as the days the person appears in the published timetable; they do **not** prove the person is unavailable on other days, so a Session outside them is only **warned about** (R-CF-12). **Confirmed** days are agreed with the person; a new or moved Session, or a newly assigned person, outside them is **rejected** (R-CF-11), while an existing Session already outside them is kept and warned about (R-CF-13). **Part-time (adjunct / منتدب)** staff with no days get a warning (R-CF-14) and are never given invented days; **full-time** staff with no days are unrestricted. The rule is the same for Lectures, Tutorials and Labs and for every way of scheduling (manual placement, drag-and-drop, moving, editing staff). Existing Sessions are **never moved, changed or deleted** by an availability change. Initial data: the 13 part-time Doctors get the days they appear in the Fall 2026/27 PDFs as **Provisional**; the two part-time TAs stay **Not set** until configured. |
| R-STF-18 | **Yearly staff per Course and per component (added 2026-10-16; amends R-STF-08).** Besides the per-offering staff of R-STF-08, a catalogue Course can have **teaching staff per academic year** (`course_year_staff`): one or **several Doctors with exactly one primary** (they cover the Lecture) and **TAs per component**: a TA covers **Tutorial / Section, Lab, or both**, and only components the Course has (R-CRS-08). One year never overwrites another. **They are defaults, not the authority:** each term's offering staff stays the authority for sessions (R-STF-10). A **new offering** starts with its course's staff for that academic year; an **existing offering is never changed by itself**: an explicit *Apply* step adds the people it is missing and **never removes or changes anyone** already there (a person who differs is only reported). Inactive staff are never added (R-STF-14). **Offering staff carries the components** too (`offering_staff.components`: Doctor = Lecture, TA = Tutorial and/or Lab; existing rows were migrated to Doctor = Lecture, TA = Tutorial + Lab, so nothing changed). The timetable's **To schedule cards pre-fill a person only if they cover that component** (and, as before, only when exactly one person qualifies); a component is a default, not a restriction, so any TA of the offering can still be chosen. **Recognising existing staff (amendment, 2026-10-16):** a year's staff is *what is saved*, or, for a course with nothing saved, *what its existing offerings and sessions amount to*, read fresh from the database. Doctors come from the offering staff; the **primary** is the one an offering marks, or the sole Doctor; with several Doctors and none (or conflicting ones) marked, **it is left for a person to choose**. A TA's components come, in order, from a **recorded non-default choice**, from the **Tutorial / Lab sessions the TA is scheduled for**, or from the course having **only one** non-lecture component; the stored Tutorial + Lab value alone proves nothing (it is what every TA was given when components were introduced), so a TA nothing places is **never guessed**: the person is listed for review with the reason. Recognised staff pre-fill the catalogue's Teaching staff column (marked *From offerings*, with a *Review* mark where something is unsettled) and the Assign dialog, which asks about each unsettled person and will not save a Doctor list with no primary chosen. **Save settled courses** stores only fully settled courses and lists every course left out with the reason; it never overwrites saved staff and never changes offerings. **Copy staff** compares the two years' *actual* staff course by course: **new** (target has none), **already matching**, **differ** (who is missing / who differs in components or primary / who is only in the target) or **needs review** (source records unsettled: never copied). The person chooses a mode: **fill only what is missing** (default; everyone already assigned in the target is kept exactly as they are, a missing Doctor is made primary only if the target has no Doctor), **skip courses that already have staff**, or **overwrite** (only for differing courses the person ticks, after an explicit acknowledgement). The preview shows what each course will have afterwards and the copy writes exactly that; selected courses only; inactive people and TAs left with nothing to teach are not copied (reported); it only sets yearly defaults (offerings that exist are untouched) and the catalogue refreshes at once. Staff with a yearly assignment cannot be deleted (it counts as course history, R-STF-15). |
| R-STF-19 | **Groups per teacher (added 2026-11-09; extends R-STF-18).** In the yearly staff of a course (the *Assign staff* dialog) each teacher can be linked to the **Groups** they are responsible for. A **TA can have any number of Groups** (one TA often runs the Section or Lab of several Groups; changed 2026-11-09 after the published timetables showed it), and a Group has **at most one TA for each of Tutorial and Lab** (a Tutorial TA and a Lab TA may share a Group; two TAs of the same component may not). A **Doctor can have any number of Groups** (several Doctors may share one), and a whole Department or Specialization can be added in one step. Groups belong to one academic year, so links are saved per year and are **never copied to another year**. **Effect:** when a Session of the matching type is scheduled for those Groups, the linked people ARE its staff, with no pick and no suggestion: Doctors for a Lecture, the TA of that component for a Tutorial or Lab; a Session with several Groups gets each Group's person. A Group's linked Doctor **wins over the Primary Doctor** (R-STF-13) for that Group's Lectures; a Group nobody is linked to behaves as before. Changing the staff of a Session by hand stays possible (it is an option, not the normal path) and is **not** a conflict. The links also reach the offering (`offering_staff_groups`) by the same add-only steps as the staff themselves (R-STF-18): a new offering, *Save* with a term selected, or *Apply*; a person who already has links on the offering keeps them, and a link that would break the TA rule is left out. When links reach an offering, its Sessions that still have **no staff (TBA)** are filled with the people responsible for their Groups; a Session that already has staff is **never changed**, and every fill goes through the full conflict check, so a Session where adding the person would be a hard conflict stays TBA and is reported with the reason. Leaving the Groups out of a save keeps what a person has; sending an empty list clears them. |

## 12. Conflict Rules

An overlap means sharing at least one period on the same day in the same term.

### 12.1 Hard conflicts (placement or assignment is REJECTED)

| ID | Rule |
|---|---|
| R-CF-01 | **Room overlap:** the same physical room is used by two overlapping Sessions. |
| R-CF-02 | **Staff overlap:** the same staff member (Doctor or TA) is in two overlapping Sessions. **Every** assigned staff member is checked. This applies to Online Sessions too. |
| R-CF-03 | **Staff added to an already-placed TBA Session** while already scheduled at that time is rejected. |
| R-CF-04 | **Inactive staff** cannot receive **new** assignments. |
| R-CF-05 | **Invalid staff type for the Session Type** (R-STF-07). |
| R-CF-06 | **Staff not assigned to the Course Offering** cannot be assigned to its Sessions (R-STF-10). |
| R-CF-07 | **Session length above the term maximum** (3 periods in Fall/Spring, 7 in Summer). |
| R-CF-11 | **Outside confirmed availability (R-STF-17):** a new Session, a Session moved to another day, or a person newly assigned to a Session, on a day outside that person's **Confirmed** days. Message: "{Name} is available only on {days}. This session cannot be scheduled on {day}." |
| R-GC-01 | **Group overlap:** the same full Group is in two overlapping Sessions. This applies to Online Sessions too. |
| R-GC-02 | **Full Group vs split:** a full Group overlaps any split of that Group (in either order). |
| R-GC-04 | **Split capacity (FINAL):** when the parent Group's Student Count is known, overlapping splits of that Group must not add up to more students than that count (e.g. 30 + 30 = 60 is allowed; 30 + 30 + 30 = 90 > 60 is rejected). |
| R-SES-11 | **No Group selected:** allowed for any Session type (amended 2026-10-15). It is treated as one cohort for the course audience and carries a notice until Groups are assigned. |
| R-GC-05 | **Multi-group Sessions:** every participating Group is checked. If **any** one conflicts, the placement is rejected. |

### 12.2 Allowed

| ID | Rule |
|---|---|
| R-GC-03 | **Different splits of the same parent Group** may overlap (same course or different courses), subject to R-GC-04. |
| R-GC-06 | Sessions with completely **different Groups** have no Group conflict. Room and staff rules still apply. |
| R-CF-08 | **TBA Sessions** are skipped for staff checks because no staff are assigned. |
| R-CF-10 | A Session whose **room is TBA** (R-ROOM-07) is skipped for room checks because no room is assigned. |

### 12.3 Warnings (placement allowed)

| ID | Warning |
|---|---|
| R-GC-07 | A student count needed for R-GC-04 is **unknown**. The placement is **allowed** with a clear warning that capacity could not be verified. |
| R-CF-09 | An **inactive** staff member is still assigned to existing Sessions (R-STF-16). |
| R-CF-12 | A Session is on a day outside the person's **Provisional** days (R-STF-17). The warning says the days are provisional, taken from the published timetable and not confirmed, and asks for confirmation. Never a block. |
| R-CF-13 | An **existing** Session (same day, same person) is outside the person's **Confirmed** days, for example because the days were confirmed after it was saved. It is kept as it is and flagged. |
| R-CF-14 | A **part-time** staff member on the Session has **no available days set** (R-STF-17). The Session is allowed and flagged until the days are configured. |
| — | A Session has **pending staff assignment (TBA)**. This is shown as an indicator (R-STF-12). |
| — | A Session has a **TBA room** (R-ROOM-07) or a **provisional room to review** (R-ROOM-08). Both are shown as indicators; neither blocks saving. |

### 12.4 Conflict engine principles

- The engine distinguishes:
  1. a full Group
  2. a temporary split
  3. several Groups attending one Session
  4. several splits
  5. a split drawn from several parent Groups
- The engine never detects conflicts by comparing names or split labels.
- The engine is **deterministic and rule-based** (R-NOAI-01).

## 12b. Lecture Splitting (added 2026-11-04)

Full technical description: [LECTURE-SPLITTING.md](LECTURE-SPLITTING.md). The administrator divides one course's lecture audience into lectures **by hand**, and each lecture is scheduled independently. Labs and Tutorials are never touched.

| ID | Rule |
|---|---|
| R-LSP-01 | **A plan is manual and per context.** A *lecture split plan* exists for one **course offering × Program × Level**. The system never decides a distribution (no automatic split, no AI, no shared distribution for a Level). Business and Business Technology have **independent plans** even for a shared course, and a batch **never mixes Programs**. Courses without a plan keep the existing lecture card and scheduling exactly as before. |
| R-LSP-02 | **Eligible groups** of a plan are the live (not archived) Groups of the **term's academic year** (R-GRP-13) that sit in exactly the plan's Program and Level **and** are reached by one of the offering's audiences (R-ACAD-09; the same Level/Program/Department/Specialization rule the Timetable always used, now also checked by the server). Department and Specialization are shown wherever groups are chosen; a batch **may** mix Departments or Specializations when every group is eligible. |
| R-LSP-03 | **Every eligible Group is in exactly one lecture** ("batch") when a plan is saved: none missing, none twice, **no empty lecture**. Membership is stored as explicit group ids (never as a range). *From / To* in the screen is only a helper over the group order; a lecture that is not one consecutive run is picked group by group. A To before a From is an error, never swapped. The database keeps one group in at most one batch per plan. |
| R-LSP-04 | **One group order everywhere:** Department name, then group name with digits compared by value ("Group 2" before "Group 10", case-insensitive), then id. The Timetable's selector, the Groups API and the From/To ranges all use it (`GroupOrdering` in the Domain, ported to `frontend/src/api/groupOrder.ts`, both tested against the same vectors). There is no stored sort order. |
| R-LSP-05 | **Naming:** lectures are "Lecture 1", "Lecture 2", ... by position, with an optional custom label (at most 50 characters). Positions are renumbered when a lecture is removed. |
| R-LSP-06 | **Sessions and the plan are separate.** A new lecture session created from a batch card is **linked** to its batch and starts with the batch's planned groups; the groups that actually attend stay in `session_groups` and may differ (the difference is **drift**, shown as *Matches Plan* / *Differs from Plan*, never overwritten). The server re-checks everything: only a **Lecture**, of the batch's **own course**, with **at least one group**, and any group newly added must be a live Group of the plan's Program and Level that the course audience reaches. All conflict, availability (R-STF-17) and duration rules apply unchanged. **A link is never changed by editing a session** (an edit that names no lecture keeps it); it changes only through the explicit link / unlink operation. Changing who attends an existing linked session asks for explicit confirmation. |
| R-LSP-07 | **A lecture may meet more than once a week:** every weekly session of it is linked to the same batch (an "additional weekly slot" card appears for a lecture that is already scheduled). No second batch definition is created. |
| R-LSP-08 | **Editing a plan never changes sessions by itself.** Saving first **previews** the effect on every linked session: *not affected*, *will match the plan*, *will differ from the plan*, or *its lecture is being removed*. A session that would differ, or lose its lecture, needs explicit confirmation; **each session of a removed lecture needs exactly one decision**: keep it (unlinked, otherwise untouched) or delete it. The server recomputes the impact on save and refuses a stale confirmation (**impact hash**) or a stale **plan version**; nothing is ever deleted, moved, unlinked or regrouped silently. The original plan stays distinguishable from the actual groups at all times. |
| R-LSP-09 | **Existing (e.g. imported) sessions are never linked automatically.** When a plan is saved they are classified: *exact match* or *part of one lecture* can be linked **only if the user ticks them** (a partial match then shows *Differs from Plan* and keeps its own groups); a session that **spans several lectures**, has **no groups**, or holds **groups outside the plan** can never be linked and stays as it is, marked *not linked to a lecture*. A group that is in a plan can be deleted only through the explicit delete flow (R-GRP-11), which takes it out of the plan; it is refused when it is the only group of a lecture that already has sessions. |
| R-LSP-10 | **Needs Attention:** when the groups change after a plan was saved (a new eligible group, or a member that was archived or is no longer eligible) the plan is marked **Needs Attention** with the groups named. Nothing is repaired, assigned or removed for the user; unassigned groups get no card until the user puts them in a lecture. |
| R-LSP-11 | **Lab and Tutorial audiences, conflict rules, room rules and staff availability (Not set / Provisional / Confirmed) are unchanged.** Splitting only decides which groups a Lecture session starts with. |
| R-LSP-12 | **Audit history is deferred.** A plan keeps `created_at_utc`, `updated_at_utc` and a `version` (for concurrency) only. |

## 12c. Timetable Export (added 2026-11-09)

| ID | Rule |
|---|---|
| R-EXP-01 | **Export the timetable on screen as PDF or Word.** Two buttons on the Timetable page export exactly what is shown (the chosen program, level and group, or the whole level when no group is chosen) as a **landscape A4** file: a Day x Period grid in the same order and periods as the screen, each Session a block as wide as its periods showing course code and type, course name, room (Online / Room TBA when there is none), staff (Staff TBA when there is none) and, in a level view, its groups. Sessions that overlap in time are stacked in extra rows of the same day. A PDF day that does not fit moves to the next page, which repeats the period header. Labels are **English**. The file is built in the browser from the sessions already loaded; nothing is stored. |
| R-EXP-02 | **University and faculty identity.** An **admin** sets, once, the university name, the faculty name and two logos (PNG or JPEG, up to 2 MB, checked by their actual bytes; SVG and other formats are refused) on the *Export identity* page. They are kept in the database and printed in the header of every export (university logo left, faculty logo right, names in the middle) with no upload at export time. Everyone signed in can read them; only an admin can change them. A missing logo or name is simply left out and never stops an export. |

## 12d. Timetable assistant, the chat-based AI planner (added 2026-11-10, redesigned 2026-11-11)

Described in [AI-PLANNER.md](AI-PLANNER.md). The first version (configuration forms, three candidates) was replaced by a chat on the owner's request; its rules below that still apply are kept.

| ID | Rule |
|---|---|
| R-PLN-01 | **Draft only.** The assistant proposes a timetable for a scope (term, programs, levels). Generating, chatting, editing on the board, validating and saving a draft never change the official timetable. The only write is *Apply*. |
| R-PLN-02 | **Apply is explicit and re-validated.** It shows exactly which sessions will be created or moved, needs a confirmation, rebuilds the plan from the database on the server, runs the full conflict engine and the college day rules over the whole arrangement, and refuses it, with nothing changed, if any rule is broken or a session is not part of the plan. It changes only the day, start period and room of existing sessions and creates new ones; nothing is deleted. |
| R-PLN-03 | **Hard rules are the conflict engine's.** Every placement is accepted only if the existing conflict engine allows it (overlaps, eligibility, confirmed availability, durations, audiences, lecture-batch rules). Provisional availability only warns (and is preferred). |
| R-PLN-04 | **The assistant chooses only day, start period and room.** It never changes groups (a lecture batch's planned versus actual groups stay distinct), teachers, session type or length. A new session gets its teachers the way a new card does (R-STF-19 links, else the primary doctor, else the only eligible person, else TBA). |
| R-PLN-05 | **Free day.** A day with no lecture, tutorial/section or lab at all, counted over everything a person (or a group) has in the term. Only the system's teaching days (Saturday–Thursday) exist. |
| R-PLN-07 | **Labs only in lab rooms** (and nothing else in them), applied as a filter by the assistant. The conflict engine does not enforce it for manual edits (R-ROOM-04 stands). |
| R-PLN-08 | **Feasibility is reported, never hidden.** Before generating, blockers (no possible time, no room of the type, overloaded teacher/group/rooms) stop the run with the reason; a request that cannot be done is refused with the reason and the draft is left as it was. |
| R-PLN-10 | **Reproducible.** The same data, requests and seed give the same draft. |
| R-PLN-11 | **Lecture Splitting.** Each lecture of a split plan with no session yet is its own session with its own planned groups, scheduled independently; sessions keep their batch link. |
| R-PLN-12 | **Drafts are stored apart** (`plan_drafts`) as JSON (scope, the draft as generated, the working copy, the requests, the undo history, the chat). |
| R-PLN-13 | **College day rules (always on).** (1) Every group studies **five** days a week: **Saturday or Thursday** is its weekly holiday and it never has regular sessions on both; the assistant chooses per program and level, by the staff availability (the day more teachers cannot come is the holiday; confirmed counts fully, provisional half; a tie alternates by level), and a group with enough sessions attends every working day. (2) **Level 4** has **one more completely free weekday** (default Sunday–Wednesday by the same reasoning, Tuesday on a tie), the same for all its groups of a program; every kind of session counts. (3) A day off is a hard rule for the search; a manual edit that breaks it is a conflict and blocks Apply. (4) Business and Business Technology decide independently, and a request that names a program changes only that program. |
| R-PLN-14 | **The chat is the interface.** The administrator asks for changes in **Egyptian Arabic or English**; no settings screens. Understood by plain rules (no outside service). A request can set: a teacher's day off, a level's extra day off, a group's holiday (Saturday or Thursday), Thursday/Saturday off for as many groups as possible, all TAs or doctors free on a day, fewer gaps, no late sessions, a teacher on fewer days, a level's labs/sections/lectures on different days, a group's better distribution, the TAs of one course on the same days. A later request about the same subject replaces the earlier one; requests can be removed or undone. |
| R-PLN-15 | **Never guess, never ignore.** An unclear request gets **one short question** (answerable by a tap or by typing); a message that is not understood gets an answer with examples; a request that cannot be met is refused with the reason and an alternative when one works. A change repairs the draft with as few moves as possible, re-checks every rule, lists what moved and says what it could not achieve. |
| R-PLN-16 | **Language.** Arabic (RTL, Egyptian wording) and English (LTR) with a switch, remembered per browser; names of people, courses and groups, codes, numbers and times are never translated and stay readable. |

## 13. Usability (first-class product requirement)

| ID | Rule |
|---|---|
| R-UX-01 | Managing the academic structure (Academic Years, Programs, Specializations, Levels, Groups, Courses, Course offerings) must be **extremely clear and easy to navigate**. |
| R-UX-02 | Users never need to understand the internal database structure. This is a scheduling application for university staff, **not a database administration tool**. |
| R-UX-03 | The hierarchy is **visually obvious at a glance**: Academic Year → Program → Specialization → Level → Groups. |
| R-UX-04 | No unnecessary technical or domain-model terms are shown to the scheduler. |
| R-UX-05 | Clarity and discoverability of this workflow are **first-class requirements**. No UI is implemented yet. |

## 14. Explicitly Deferred

- Clock times for periods (R-TIME-08)
- Room properties and restrictions (R-ROOM-03, R-ROOM-04)
- Workflows for copying Groups into a new academic year
- The semester copy feature (R-TERM-03). The model must support it.
- Staff workload limits

## 15. Superseded Decisions

Kept here for traceability. **Do not implement.**

| Former rule | Replaced by | Change |
|---|---|---|
| Online rooms 206, 212, 213 and an "Online" room type | R-ROOM-05, R-SES-09 | There are no online rooms. Online is a Session property, and 206/212/213 are excluded. |
| Staff names in Arabic and English | R-STF-05 | English only. |
| Staff availability records, with recorded unavailability as a hard conflict | R-STF-17 (amended 2026-11-03) | Availability now exists, with Provisional (warning only) and Confirmed (blocks new placements) days. |
| Inactive staff are "not normally" assignable | R-STF-14 | Never assignable, with no override. |
| Session length "normal maximum 3", Summer "may be longer" | R-TIME-06, R-TIME-07 | 3 is a hard limit in Fall/Spring. The Summer maximum is 7. |
| "Rule for combining several Courses in one Session is open" | R-CRS-07 | There is no multi-course Session. |
| Group = one continuing cohort across years, with a per-year academic context (GroupYear), origin recorded as part of identity, and a count per academic context | R-GRP-05..13 | Groups are **academic-year-specific** records. Any origin link is informational only. |

## 16. Open Questions

**All business questions that block the domain model have been answered.** Remaining modelling ambiguities are listed in [DOMAIN-MODEL-PROPOSAL.md §6](DOMAIN-MODEL-PROPOSAL.md).

These later-phase questions do **not** block the domain model:

| ID | Question |
|---|---|
| OQ-LATER-01 | Excel import: entities, template, validation, duplicates, updates, all-or-nothing, error report |
| OQ-LATER-02 | User roles and permissions (including who counts as an "authorized user" for Course Code changes, R-CRS-05) |
| OQ-LATER-03 | Timetable views (by room / staff / group / program / course), printing, Excel/PDF export |
| OQ-LATER-04 | UI language(s) |
| OQ-LATER-05 | Several schedulers editing at once, draft/publish states, audit history |
| OQ-LATER-06 | Hosting and backups |
| OQ-LATER-07 | Which rule-based suggestions to offer (R-SES-10) |

---

## Decision Log

| Date | Decision |
|---|---|
| 2026-09-28 | Time grid: 7 × 50-minute periods; initial rooms. |
| 2026-09-28 | Group identity, lifetime, splits and group conflict rules. |
| 2026-09-28 | Session = one weekly meeting; per-parent split counts; missing count → warning; staff identity and conflict rules. |
| 2026-09-28 | Whole Faculty; Programs; Fall/Spring/Summer with copy; course catalogue; Sat–Thu; Lecture/Tutorial/Lab; Doctor → Lecture, TA → Tutorial/Lab; room conflicts hard; only free rooms shown. |
| 2026-09-28 | Data entered manually; Programs/specializations managed in-app; Levels 1–4; academic-structure UX is a first-class requirement. |
| 2026-09-28 | **Final business decisions:** each specialization belongs to one Program, and Level 3 is the normal pattern, not enforced; Levels fixed. Group = continuing cohort with a per-year academic context; Program/Level optional with an "Unassigned" area; split origin recorded. Course Code format configurable and code changeable while identity stays stable. Sessions created by drag-and-drop, with no generated patterns and **no AI**. One Course per Session. Online is a Session property with no room; group/staff conflicts still apply; 206/212/213 excluded. Fall/Spring max 3 (hard), Summer max 7. Staff assigned per Offering, several Doctors with one Primary, Session staff drawn from Offering staff, Lecture defaults to the Primary Doctor. Email required and changeable. Inactive staff never assignable; existing assignments kept with a warning. Summer belongs to Spring's academic year. Semester copy is a new context and re-checks conflicts. Hard conflict list consolidated (§12). |
| 2026-09-28 | **Groups are academic-year-specific** (R-GRP-05..13), replacing the continuing-cohort model. Split capacity confirmed as a final hard rule. A Session needs at least one Group before placement (R-SES-11). Resolved requirements are no longer reopened. Implementation authorised. |
| 2026-10-16 | **Teaching components per Course (R-CRS-08):** Lecture is always required, Tutorial / Section and Lab are optional; cards and new sessions follow the course; switching a component off keeps existing sessions and needs acknowledgement; new courses default to Lecture only, existing courses migrated to all three. |
| 2026-10-16 | **Yearly course staff (R-STF-18):** Doctors (one primary) and TAs per Tutorial / Section and Lab, kept per academic year as defaults for that year's offerings; offering staff stays the authority; applying to existing offerings is explicit and add-only; copying between years previews, warns before replacing, and never touches existing offerings. |
| 2026-10-16 | **Existing staff recognised, Copy staff reworked (R-STF-18):** staff already on a year's offerings/sessions are matched to courses (Doctor / Tutorial TA / Lab TA) and pre-fill the catalogue; anything the records do not settle (primary among several Doctors, a TA no session places) is shown for review, never guessed; Copy staff compares both years' real staff and offers fill-missing (default) / skip / overwrite-with-acknowledgement, with the preview equal to what is saved. |
| 2026-10-16 | **Sign-in added (partly resolves OQ-LATER-02):** e-mail + password accounts, created only by an admin (no self-registration); every signed-in user can manage the schedule, admins also manage accounts; all API endpoints require sign-in; disabled accounts are signed out at once. Per-person roles remain future work. Deployment: see `docs/DEPLOYMENT.md` (OQ-LATER-06). |
| 2026-10-17 | **Delete a Group that is on the timetable (amends R-GRP-11):** allowed only through an explicit "remove from timetable" step with a visible impact list and an acknowledgement; its own-only sessions are deleted, shared sessions lose the Group. |
| 2026-10-22 | **Primary Doctor is optional (R-STF-09):** several Doctors with no primary is valid, and nothing picks one for the person (adding the first Doctor, removing the primary, saving yearly staff, recognising existing records, reusing or copying staff, adding to an offering all leave it empty unless a primary is explicitly chosen). At most one is still enforced. Pressing the star of the primary clears it. |
| 2026-10-28 | **TBA room and provisional-room marker (R-ROOM-07, R-ROOM-08, R-CF-10):** the room of a Session may be left TBA (no room record, no placeholder), and a provisional room carries a "Review room assignment" marker until it is confirmed or changed. Staff TBA already existed (R-STF-12). Lecture halls are the rooms whose code ends in 01; other lecture rooms are regular classrooms; labs stay separate (display only, no rule change). |
| 2026-11-03 | **Staff availability (amends R-STF-17; adds R-CF-11..14):** teaching days per staff member with status Not set / Provisional / Confirmed. Provisional days (the 13 part-time Doctors, from the Fall 2026/27 PDFs) only warn; Confirmed days reject new or moved Sessions outside them; existing Sessions only ever get a warning and are never changed; part-time staff with no days are flagged; full-time staff with no days are unrestricted. |
| 2026-11-04 | **Lecture Splitting (R-LSP-01..12):** manual lecture batches per course offering, Program and Level; one shared group order (Department, natural name, id); a batch may mix Departments/Specializations but never Programs; each lecture is scheduled on its own, with additional weekly slots linked to the same batch; scheduling-time group changes allowed with the plan preserved and drift shown; editing previews and confirms the effect on scheduled sessions (impact hash, plan version, a decision per session of a removed lecture); imported sessions are never linked automatically; Needs Attention when groups change; audit history deferred. |
| 2026-11-09 | **Groups per teacher (R-STF-19) and timetable export (R-EXP-01, R-EXP-02):** yearly staff can be linked to Groups (TA or Doctor: any number, or a whole Department), those people become the staff of matching Sessions automatically and fill Sessions still TBA when the links reach an offering (never changing existing staff, always re-checked); the timetable on screen exports as PDF / Word with the admin-set university and faculty names and logos. Judgement calls made while building, to confirm: several Doctors may share a Group (all of them become that Group's Lecture staff); a Group's TA is unique per component, not overall; links are not copied between years. **Same day, rule change (user decision):** a TA may have several Groups in one course (the BT timetable PDF has e.g. ECO 101 T.A Gamal in all 15 Level 1 groups); only "one TA per Group per component" stays. |
| 2026-11-11 | **Timetable assistant redesigned as a chat (R-PLN-01..16):** the configuration screens were removed; the administrator picks the term, generates, and asks for changes in Egyptian Arabic or English. Decisions made while building, to confirm: the college rules are fixed in the engine (five days; Saturday or Thursday off by staff availability, ties alternate by level; Level 4 one more day, default Tuesday on a tie); a group with enough sessions attends all its working days (soft, high weight); a manual edit onto a holiday is a conflict that blocks Apply; the chat is understood by plain rules, not a language model (no new dependency, deterministic, testable); "Dr X day off" is hard for the search while "free Saturday for the TAs" and similar are preferences that say what could not be met; Arabic names are matched to the stored Latin names by sound; a request that cannot be done is refused with the reason and a working alternative is offered; undo restores the earlier draft exactly. |
