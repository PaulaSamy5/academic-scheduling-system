# Lecture Splitting

Status: **implemented locally (2026-11-05), awaiting acceptance.** Business rules: [REQUIREMENTS.md §12b](REQUIREMENTS.md) (R-LSP-01..12). This document describes what the code actually does.

An administrator divides one course's lecture audience (for one Program and Level) into **lectures** by hand, schedules each lecture on its own, and can still adjust who actually attends. The system never chooses a distribution.

## 1. Domain model

```
CourseOffering ──< LectureSplitPlan  (unique: offering + program + level)
                      │ version, created_at_utc, updated_at_utc
                      └──< LectureBatch  (unique: plan + position; label ≤ 50)
                              ├──< LectureBatchGroup  (PK batch+group; UNIQUE plan+group)   → StudentGroup
                              └──< Session.LectureBatchId  (nullable, ON DELETE RESTRICT)
```

| Table | Notes |
|---|---|
| `lecture_split_plans` | One plan per **offering × program × level**. `version` (concurrency token) starts at 1 and grows on every save. Deleting the offering deletes its plan. |
| `lecture_batches` | A lecture of the plan. `position` (1..n) is its number; `label` is optional. Alternate key `(plan_id, id)` lets membership rows point at the plan and batch together. |
| `lecture_batch_groups` | The **planned groups** of a lecture, as explicit ids. `UNIQUE(plan_id, group_id)` keeps a group in at most one batch of a plan; the composite foreign key `(plan_id, batch_id)` stops a row naming a different plan than its batch; the group foreign key is `RESTRICT`. |
| `sessions.lecture_batch_id` | Links a session to its lecture. `RESTRICT`: a batch that still has sessions cannot be deleted. `CHECK (lecture_batch_id IS NULL OR type = 'Lecture')`. Nothing else about a session changed. |

The **actual** audience of a session stays in `session_groups`. The plan (`lecture_batch_groups`) is the user's intent. The difference between the two is **drift**, computed on read and never written.

Not enforced by a constraint (application-enforced and tested): the group belongs to the plan's program, level and academic year and is reached by the offering's audience; a session's offering equals its batch's plan's offering.

## 2. Group ordering

`GroupOrdering` (`Domain/LectureSplitting/GroupOrdering.cs`): **Department name → group name → id.** Digit runs compare by numeric value (leading zeros ignored: `Group 02` ties with `Group 2`), other characters case-insensitively, a prefix sorts first, `null` counts as empty, and the id breaks ties so the order is total. Never plain alphabetical.

- Port: `frontend/src/api/groupOrder.ts`. The Timetable's group selector (`programTabs.groupsOf`), the Add-group audience picker and the From/To ranges use it; `GET /api/academic-years/{id}/groups` is ordered by Program, Level, then this order.
- Both implementations are tested against the same file, `backend/tests/CourseScheduling.Domain.Tests/TestVectors/group-order.json` (compare, ordering, range expansion, runs).
- A range is expanded **by position in the eligible list** (`ExpandRange`), never by name or id; a To before a From is an error.

## 3. Eligibility

`AudienceCoverage` (Domain) is the rule the Timetable always applied in the browser, now shared with the server: Level, Program, Department and Specialization each narrow the audience; a null part means "any". `EligibleGroups` additionally requires **not archived**, **the term's academic year**, and **exactly the plan's program and level** — so a course with a common audience (no program) gives Business and Business Technology each their own list, and a batch never mixes programs.

## 4. Lifecycle

**Plan.** *Not created* (course keeps its normal lecture card) → **Complete** (every eligible group in exactly one lecture) → **Needs Attention** when the groups change afterwards (a new eligible group; a member archived, moved or no longer reached by the audience). Needs Attention only reports; nothing is repaired. Removing the plan returns the course to its normal card.

**Cards ("To schedule").** With a plan, the course's single lecture card is replaced by one card per **unscheduled** lecture ("Lecture 1 · groups A–F"), each with its own key (so a staff choice made on one card never leaks to another). A lecture that already has a session offers an **additional weekly slot** card, kept in a collapsed "Additional weekly slots" section. Unassigned groups get no card. Tutorial and Lab cards are unchanged. Every lecture of the course is listed whichever group is selected; when a lecture does not include the selected group the app says where the new session went.

**Sessions.** A new session from a batch card is created with `lectureBatchId` and starts with the lecture's planned groups (still-eligible ones). At placement time the scheduler may add or remove groups; the dialog shows *Matches Plan* / *Differs from Plan*. An edit that names no lecture keeps the link. Changing the groups of an existing linked session asks for an explicit tick, and the session stays linked.

**Editing a plan** (§6) and **existing sessions** (§7) follow the safeguards below.

## 5. API

All endpoints need sign-in. Errors use ProblemDetails; a refused lecture-split request carries `details = { code, issues[], currentImpactHash?, currentVersion? }`. Scope is always `programId` and `level` as query parameters.

| Method | Route | Purpose |
|---|---|---|
| GET | `/api/terms/{termId}/lecture-splits` | Summary of every plan of the term (status, unassigned / ineligible group ids, batches) — drives cards and the Needs Attention notice. |
| GET | `/api/terms/{termId}/offerings/{offeringId}/lecture-split?programId=&level=` | The plan with its **eligible groups in order** (plus planned members that are no longer eligible, flagged), batches with linked sessions and drift, and **unlinked sessions with their classification**. Works before any plan exists (`status: NotCreated`, `version: 0`). |
| POST | `…/lecture-split/preview?programId=&level=` | Body `{ batches: [{ id?, label?, groupIds[] }] }`. Validates and returns the impact; **saves nothing**. |
| PUT | `…/lecture-split?programId=&level=` | Create or replace the plan. Body `{ expectedVersion, acknowledgedImpactHash?, batches[], resolutions?[{sessionId, action: Detach\|Delete}], linkSessions?[{sessionId, batchIndex}] }`. `expectedVersion` is 0 when creating. |
| POST | `…/lecture-split/remove-preview?programId=&level=` | Impact of removing the whole plan. |
| POST | `…/lecture-split/remove?programId=&level=` | Remove the plan. Body `{ expectedVersion, acknowledgedImpactHash?, resolutions? }` (POST so the body survives proxies). |
| PUT | `/api/sessions/{id}/lecture-batch` | Body `{ lectureBatchId: number \| null }`: the only way to link / unlink an existing session. Linking needs every group of the session to be one of the lecture's planned groups; neither direction changes the session's groups. |

Changes to existing contracts (all additive): `SessionDraft.lectureBatchId?` (set on create; `null` on update means *unchanged*); `SessionDto.lectureBatch?` (`{ batchId, planId, position, label, displayLabel, plannedGroupIds, differsFromPlan, addedGroupIds, removedGroupIds }`); `GroupTimetableImpactDto.lectureSplits`.

**Preview response** — `{ isValid, issues[], currentVersion, batches[] (Unchanged/Changed/Removed/Added with groups added/removed), sessions[] (each linked session: Unaffected / NowMatchesPlan / NowDiffersFromPlan / BatchRemoved, with drift before/after), unlinkedSessions[] (classification), sessionsNeedingDecision[], requiresAcknowledgement, impactHash }`.

**Problem codes:** `SplitInvalid` (400, with issue codes below), `SplitVersionStale` (409), `SplitImpactStale` (409, carries the fresh hash), `SplitImpactNotAcknowledged` (409), `SplitRemovalUnresolved` / `SplitResolutionNotNeeded` / `SplitLinkNotAllowed` (400). Session placement problems are ordinary conflicts (`LectureBatchUnknown`, `LectureBatchChange`, `LectureBatchWrongCourse`, `LectureBatchNotLecture`, `LectureBatchNeedsGroups`, `LectureBatchGroupOutOfScope`), shown by the placement check like every other rule.

## 6. Validation

Domain `LectureSplitRules.Validate` (run by the server on preview and save, and mirrored live in the dialog):

| Issue code | Rule |
|---|---|
| `SplitNoBatches` | at least one lecture |
| `SplitTooManyBatches` | no more lectures than eligible groups |
| `SplitEmptyBatch` | no lecture without groups |
| `SplitGroupDuplicated` | a group in two lectures, or twice in one (names both lectures) |
| `SplitGroupNotEligible` | a group outside the audience / program / level / year, or archived |
| `SplitGroupUnassigned` | every eligible group must be in a lecture (each missing group named) |
| `SplitLabelTooLong` | label ≤ 50 characters |
| `SplitBatchDuplicated`, `SplitBatchUnknown` | a batch id listed twice, or not part of this plan |

Plus the database invariants of §1.

## 7. Protecting scheduled sessions

Saving a plan **never** changes a session's groups, day, periods, room or staff. The only things it may do to a session, each on the user's explicit say-so, are: link it (ticked), unlink it ("keep the session"), or delete it ("delete the session") when its lecture is removed.

1. **Preview.** The dialog calls `preview` and lists, per linked session: not affected / will match the plan / will differ from the plan / its lecture is being removed.
2. **Confirmation.** Required when a session would **differ from its plan** or **lose its lecture**. Not required when an edit makes a session match again, or for unscheduled lectures.
3. **Decisions.** Exactly one per session of a removed lecture (`Detach` = keep, unlinked; `Delete`). A missing or surplus decision is refused.
4. **Server re-check.** On save, under the term lock, the server checks `expectedVersion` (concurrency), recomputes the impact and compares **`impactHash`** with the one the preview returned; a mismatch is `SplitImpactStale` and the dialog shows the fresh impact and clears the confirmation. A change that needs confirming but arrives without a hash is refused.
5. **One transaction**, in three steps (the database enforces "one batch per group" and "one position per batch" at every statement): resolutions; members and batches that go away (kept lectures' positions parked); new members, new lectures, final positions; then explicit links.

**Existing / imported sessions** are classified against the proposed plan: *exact match* and *part of one lecture* may be linked (partial → shows *Differs from Plan*, keeps its own groups); *spans several lectures*, *no groups*, and *has groups outside the plan* cannot be linked. A session whose groups all belong to another program is not part of this program's plan at all. Nothing is linked unless the user ticks it.

**Group deletion** (R-GRP-11): a group that is in a plan needs the explicit delete option; it is removed from its lecture, a lecture left empty (with no sessions) is removed and the rest renumbered, an empty plan is removed, and each changed plan's version moves on. It is refused when the group is the only one of a lecture that already has sessions.

## 8. Migration and compatibility

Migration `20261104215954_AddLectureSplitting` is **additive**: one nullable column (`sessions.lecture_batch_id`), three new tables, indexes and constraints, and a `Down` that drops them. No existing row is rewritten, no data is backfilled, and no plan exists until someone saves one. Until then every course behaves exactly as before. It was applied to the **local** development database only.

Compatibility: `SessionDraft` and `SessionDto` gained optional members only; older clients that send no `lectureBatchId` behave as before (an edit keeps an existing link). The imports (`TimetableImportService`, audience import) write unlinked sessions. `ClearTimetable` removes sessions only; plans stay and their lectures become unscheduled again.

## 9. Tests

| Where | What |
|---|---|
| `backend/tests/CourseScheduling.Domain.Tests` | `LectureSplittingTests` (ordering, coverage/eligibility, validation, ranges, runs, health, impact, classification, hash, resolutions) and `GroupOrderingVectorTests` (shared vectors). |
| `backend/tests/CourseScheduling.Api.Tests` | 60 tests through the **real HTTP API** (real controllers, sign-in, EF model and migrations) against a throwaway local database `course_scheduling_apitests` that the run creates and drops (guards refuse any non-local host or database). Plans, validation, scheduling and linking, adjusted audiences, edit/preview/confirm, stale hash and version, concurrent saves, removal decisions, adopting imported sessions, Needs Attention, Business vs BT, group deletion, and the database constraints themselves. |
| `frontend/tests` | `groupOrder.test.ts` (shared vectors), `lectureSplit.test.ts` (editing, coverage, labels, cards, review). |
| `frontend/e2e/lecture-splitting` | A Playwright scenario suite driving the real UI against a review database: the 15 scenarios, light and dark, tablet and phone. See its README. |

## 10. Known limitations

- Audit history (who changed a plan, and when) is deferred (R-LSP-12); only `updated_at_utc` and `version` exist.
- The semester copy feature (R-TERM-03) does not exist yet; plans are per offering and therefore per term, and group ids differ across academic years, so copying a plan will need its own mapping step.
- "Additional weekly slot" cards are always offered for a scheduled lecture; there is no per-lecture limit on weekly sessions.
- Deleting a group that is the only group of a lecture with sessions is refused until the split is edited (deliberately conservative).
- A group of the timetable's selected group view does not show a lecture it is not part of; after placing such a lecture the app says which groups it was scheduled for.
- The Lecture Splitting dialog starts a new split with two empty lectures (up to 12 lectures, never more than the number of eligible groups).
