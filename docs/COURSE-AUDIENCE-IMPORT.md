# Course & Audience import (Excel)

The official template is **`Course_Audience_Import_Template.xlsx`** (project root; the same file ships with the API and is
served by **Courses & teaching → Import from Excel → Download template**, or `GET /api/audience-import/template`).
It tells the system which courses exist (**Course Catalog**) and who takes each one in a term (**Audience Mapping**).
Future uploads use the same format.

## Workflow

1. **Courses & teaching → Import from Excel.** Pick the term the audiences are for (default: the selected term) and the workbook.
2. **Preview.** The workbook is read and a report is shown. **Nothing is written.**
3. **Resolve.** Rows that don't match the academic structure can be pointed at a real option, or skipped. Every pick re-checks the
   whole workbook (overlaps depend on what the other rows add).
4. **Confirm.** Only now is anything written, in **one transaction**. Valid rows are imported; the rest are reported and skipped.

The same file is sent for the preview and again for the commit (nothing is held on the server). API:
`POST /api/terms/{termId}/audience-import/preview` and `/commit` (multipart: `file`, optional `resolutions` JSON).

### Repeating an import
Courses are matched by code and audiences by exact (Program, Level, Department, Specialization). Importing the same workbook again
reports everything as *already there* and changes nothing. Existing courses, offerings, groups, staff and sessions are never altered.

## Sheets

| Sheet | Read? | Purpose |
|---|---|---|
| Read Me | no | Notes for people. |
| **Course Catalog** | **yes** | One row per course. |
| **Audience Mapping** | **yes** | One row per course + audience. |
| Teaching Pattern | **no** | See below. |
| Dropdown Values | no | Lists behind the template's drop-downs. |

Header names are matched ignoring case and extra spaces; extra columns are ignored. A missing required sheet or column stops the import with a message.

### Course Catalog

| Column | Required | Rules |
|---|---|---|
| Course Code | yes | Normalised like the app (`STA302` → `STA 302`) and checked against the configured code format. Duplicate codes in the sheet: first row wins. |
| Course Name | for **new** courses | Used only for courses that don't exist yet. An existing course **keeps its catalogue name** (a different name in the file is reported, not applied). A new course with no name is an error (not created). |
| Found In Program(s) | no | Informational. |
| Review Notes | no | If a **new** course has a note, it is **held back** and not created (and nothing is assigned to it) unless you tick *Import* in the report. For existing courses a note is only shown. |

### Audience Mapping

| Column | Required | Rules |
|---|---|---|
| Course Code | yes | Must exist in the system or in the Course Catalog sheet, and be active. |
| Program | unless Common | Must match an **active** program by name. |
| Level | yes | 1–4 (`3` or `Level 3`). |
| Audience Type | yes | `Common / General`, `Program-wide`, `Department`, `Specialization` (see below). |
| Department | when the type needs it | Matched by name against the departments of that Program and Level **in the term's academic year**. |
| Specialization | for type Specialization | Matched against specializations of that department that have started by that Level. |
| Active | no | `No`/`false`/`0` skips the row. Blank means yes. |
| Source / Review Notes | no | Ignored. |

**Audience Type**

| Type | Result |
|---|---|
| Common / General, **Program blank** | *Common*: every program at that Level. |
| Common / General, **Program given** | **Program-wide** for that program (Common is only used when the sheet says all programs). |
| Program-wide | That program at that Level. Department/Specialization must be blank. |
| Department | That department. Specialization must be blank. |
| Specialization | A specialization **inside its department**. If Department is blank, the specialization name must exist in exactly one department of that Program and Level; that department is used. |

## Matching and validation

* **Nothing academic is created.** Departments and specializations are matched against what exists; a row that can't be matched is reported
  as *needs your choice* with the real options (program-wide, each department, each department → specialization). A **suggestion** (★) is
  offered only for a unique exact or prefix name match (for example a "Specialization" value that is really a department name) and is
  **never applied unless you choose it** (*Accept all suggestions* is a button in the report).
* A specialization must belong to the chosen department and respect its **minimum starting level**.
* **Overlap rule (strict, same as the rest of the app):** one course can't reach the same students twice. At the same Level, Common overlaps
  every program; a program-wide audience overlaps its departments; different programs are separate; only two *different* departments of one
  program are separate. Specialization never separates audiences. Overlaps are checked against the course's existing audiences this term
  and against earlier rows of the file; the later row is reported as a *conflict* and skipped.
* Errors (skipped, never guessed): unknown program, invalid/missing level, unknown audience type, Program-wide with a department filled in,
  Department type with a specialization filled in, course in neither the sheet nor the system, inactive course.

## Teaching Pattern sheet: not imported

Columns: Course Code, Course Name, Program, Level, Specialization, **Teaching Type** (Lecture / Tutorial / Lab), **Parallel Sections / Groups**,
**Meetings per Week**, **Meetings per Semester**, Status / Notes. In the template every count is empty (Meetings per Semester holds the
placeholder text *"Review / enter from official teaching plan"*), the Read Me says the counts "are not reliably inferable", and whether a
number means groups per week or total semester meetings is undecided. The system has **no place to store** teaching types, parallel sections
or meeting counts, and per the requirements sessions are created by drag-and-drop, never generated from patterns. The sheet is therefore
ignored and **no timetable sessions are created**. If this is ever implemented, the column meanings must be confirmed first.

## Known limits

* The report lists every row; very large workbooks make a long page.
* Re-importing never removes or edits anything; use Courses & teaching to correct audiences.
* The template's "Specialization" column often holds department names (Accounting, Finance, BA, MIS…); those rows need the *suggestion* accepted.
