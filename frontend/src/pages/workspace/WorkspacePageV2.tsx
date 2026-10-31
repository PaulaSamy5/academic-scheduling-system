/**
 * Redesigned Timetable workspace.
 *
 * UX model:
 *  1. Top bar: Level selector → Group selector → Import button
 *  2. Left panel: Unscheduled sessions as draggable cards (filtered to the chosen group)
 *  3. Right: timetable grid (6 days × 7 periods)
 *  4. Drag an unscheduled card → drop on a cell → room-picker popup appears → confirm
 *  5. Drag an existing chip → drop on another cell → same room-picker flow
 *  6. Click a chip → session detail side-panel with edit / move / delete
 *
 * All scheduling validation is done by the existing backend ConflictEngine via:
 *   schedulingApi.week()  – colours the cells green/amber/red while dragging
 *   schedulingApi.check() – validates the exact slot + room in the popup
 *   schedulingApi.create() / update() – persists the session
 */

import { useEffect, useMemo, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Ban,
  CalendarDays,
  Check,
  CircleAlert,
  DoorOpen,
  FileUp,
  Globe,
  GraduationCap,
  Info,
  Layers,
  Plus,
  Trash2,
  TriangleAlert,
  UserRound,
  Users,
  X,
} from 'lucide-react'
import { Link } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { keys, schedulingApi, useCourses, useGroups, useOfferings, usePrograms, useSections, useTimetable } from '../../api/hooks'
import { LEVELS, periodsFor, typesOffered } from '../../api/types'
import { AudiencePopover } from '../../components/AudiencePicker'
import { getRoomBadgeLabel, groupRoomsByCategory } from '../../api/roomCategories'
import { REVIEW_ROOM_LABEL, ROOM_TBA_LABEL, isRoomTba, needsRoomReview, pickRoom, pickTba, roomChoiceFrom, roomIdOf, roomReady, roomStatusOf, setReview } from '../../api/roomStatus'
import type {
  Group,
  Offering,
  SchedulingIssue,
  Session,
  SessionType,
  SlotAvailability,
  TeachingDay,
} from '../../api/types'
import { periodRange, roleLabel } from '../../api/types'
import { EmptyState, IssueList, Modal, Spinner, TypeBadge } from '../../components/ui'
import { useToast } from '../../components/toast'
import { useTermSelection } from '../../state/TermContext'
import ImportTimetableDialog from './ImportTimetableDialog'
import SessionDetailModal from './SessionDetailModal'
import CardDetailsPanel from './CardDetailsPanel'
import { AddGroupButton, AddGroupPopover, useAddGroup } from './AddGroupControl'
import TimetableGridV2 from './TimetableGridV2'
import { UnscheduledCard, type UnscheduledItem } from './UnscheduledCard'
import {
  compositionFromSession,
  defaultStaffFor,
  isReady,
  newComposition,
  toDraft,
  type Composition,
} from './draft'
import { intParam, useUrlParams } from '../../state/useUrlParams'
import './timetable.css'

// ─── helpers ────────────────────────────────────────────────────────────────

/** Groups at a given level, excluding archived ones. */
function groupsAtLevel(groups: Group[], level: number): Group[] {
  return groups.filter((g) => g.level === level && !g.isArchived)
}

/**
 * Sessions visible for the chosen group. A session belongs to this group when
 * any of its SessionGroup rows has groupId === chosen group id.
 */
function sessionsForGroup(sessions: Session[], groupId: number): Session[] {
  return sessions.filter((s) => s.groups.some((g) => g.groupId === groupId))
}

/** Whether an offering's audience covers a group: Level, Program, Department and Specialization all narrow it (a null part means "any"). */
function audienceCoversGroup(a: Offering['audiences'][number], group: Group): boolean {
  return (
    (a.level === null || a.level === group.level) &&
    (a.programId === null || a.programId === group.programId) &&
    (a.sectionId === null || a.sectionId === group.sectionId) &&
    (a.specializationId === null || a.specializationId === group.specializationId)
  )
}

const offeringCoversGroup = (o: Offering, group: Group) => o.audiences.some((a) => audienceCoversGroup(a, group))

/** Groups that already attend a scheduled session of this offering and type. */
function groupsWithSession(sessions: Session[], offeringId: number, type: SessionType): Set<number> {
  const ids = new Set<number>()
  for (const s of sessions) {
    if (s.offeringId === offeringId && s.type === type) for (const g of s.groups) ids.add(g.groupId)
  }
  return ids
}

function cardFor(o: Offering, type: SessionType, groups: Group[], _maxPeriodsPerSession: number, key: string): UnscheduledItem {
  const staffIds = defaultStaffFor(o, type)
  return {
    key,
    offeringId: o.id,
    courseCode: o.courseCode,
    courseName: o.courseName,
    type,
    // R-SES-12: lab 100 min, tutorial 50 min, lecture as set on the course. Never clamped here: a length the term can't
    // hold is shown as such and refused when placed, not silently shortened.
    periodCount: periodsFor(type, o.lecturePeriods),
    groups: groups.map((g) => ({ id: g.id, displayName: g.displayName })),
    audience: o.audiences,
    staffNames: o.staff.filter((s) => staffIds.includes(s.id)).map((s) => s.fullName),
    staffIds,
    staffSource: staffIds.length > 0 ? 'offering' : 'none',
    isOnline: false,
  }
}

/** A card with a staff choice made for this session only (never written to the offering). */
function withStaffChoice(item: UnscheduledItem, offering: Offering | undefined, ids: number[] | undefined): UnscheduledItem {
  if (!ids || !offering) return item
  return {
    ...item,
    staffIds: ids,
    staffNames: offering.staff.filter((s) => ids.includes(s.id)).map((s) => s.fullName),
    staffSource: 'session',
  }
}

/**
 * Group timetable cards: the group's own Tutorials and Labs that are not on the timetable yet. Lectures are planned
 * in the Level timetable, where one session can serve several groups; they show here once scheduled.
 * "Scheduled" comes from the real Session records, never from course names or visual state.
 */
function buildGroupItems(offerings: Offering[], sessions: Session[], group: Group, maxPeriodsPerSession: number): UnscheduledItem[] {
  const items: UnscheduledItem[] = []
  for (const o of offerings) {
    if (!offeringCoversGroup(o, group)) continue
    // Only the components the course has (R-CRS-08): a Lecture + Lab course never offers a Tutorial card, and vice versa.
    for (const type of typesOffered(o).filter((t): t is 'Tutorial' | 'Lab' => t !== 'Lecture')) {
      if (groupsWithSession(sessions, o.id, type).has(group.id)) continue
      if (hasGrouplessSession(sessions, o.id, type)) continue   // saved for the whole level: assign groups to that session instead
      items.push(cardFor(o, type, [group], maxPeriodsPerSession, `${o.id}::${type}`))
    }
  }
  return items
}

/** An offering is part of the Level timetable when one of its audiences reaches this Level (and Program, if filtered). */
function offeringAtLevel(o: Offering, level: number, program: number | null): boolean {
  return o.audiences.some((a) => (a.level === null || a.level === level) && (program === null || a.programId === null || a.programId === program))
}

/** True when a session of this offering and type was saved without groups (a whole-level session awaiting groups). */
function hasGrouplessSession(sessions: Session[], offeringId: number, type: SessionType): boolean {
  return sessions.some((s) => s.offeringId === offeringId && s.type === type && s.groups.length === 0)
}

/**
 * Level timetable cards. They come from each offering's audiences, so they exist before any group does.
 *  - A level that is not divided into groups (no group covers the course): Lecture, Tutorial and Lab cards for the
 *    whole level audience, one cohort. Place them now; assign groups later if the level is divided.
 *  - Groups exist:
 *      • If not all groups have a lecture yet: card is pre-filled with only the pending groups.
 *      • If every group already has a lecture: card is still shown (pre-filled with ALL covered groups) so additional
 *        time slots can be scheduled for different cohorts (e.g. Group A on Monday, Group B on Tuesday).
 *        The user deselects groups that are already covered before placing. (R-SES-12 allows multiple sessions per
 *        offering/type as long as room, staff and group-overlap rules are satisfied.)
 *    Tutorials and labs are then planned per group, in the Group timetable.
 * A session saved without groups is the one to assign groups to later, so no second card is offered for it.
 */
function buildLevelItems(
  offerings: Offering[], sessions: Session[], groups: Group[], level: number, program: number | null, maxPeriodsPerSession: number,
): UnscheduledItem[] {
  const items: UnscheduledItem[] = []
  for (const o of offerings) {
    if (!offeringAtLevel(o, level, program)) continue
    const covered = groups.filter((g) => offeringCoversGroup(o, g))
    if (covered.length === 0) {
      for (const type of typesOffered(o)) {
        if (sessions.some((x) => x.offeringId === o.id && x.type === type)) continue
        items.push(cardFor(o, type, [], maxPeriodsPerSession, `${o.id}::${type}::level`))
      }
      continue
    }
    // Skip when a groupless session already exists (groups are assigned there, not via a new card).
    if (hasGrouplessSession(sessions, o.id, 'Lecture')) continue
    const attending = groupsWithSession(sessions, o.id, 'Lecture')
    const pending = covered.filter((g) => !attending.has(g.id))
    if (pending.length > 0) {
      // Standard case: some groups still need their first lecture slot.
      items.push(cardFor(o, 'Lecture', pending, maxPeriodsPerSession, `${o.id}::Lecture::level`))
    } else {
      // All groups have at least one lecture — keep the card so the scheduler can add a second
      // time slot for a different cohort subset (multi-section / multi-time-slot pattern).
      // Pre-fill ALL covered groups so the scheduler can deselect the ones already covered for this slot.
      const extraCard = cardFor(o, 'Lecture', covered, maxPeriodsPerSession, `${o.id}::Lecture::extra`)
      items.push({ ...extraCard, isExtraSlot: true })
    }
  }
  return items
}

/** How many lectures a group is covered by but has no lecture session for yet (planned in the Level timetable). */
function countPendingLectures(offerings: Offering[], sessions: Session[], group: Group): number {
  return offerings.filter((o) => offeringCoversGroup(o, group) && !groupsWithSession(sessions, o.id, 'Lecture').has(group.id)).length
}

// ─── Main page ───────────────────────────────────────────────────────────────

export default function WorkspacePageV2() {
  const { term, year } = useTermSelection()
  const termId = term?.id
  const client = useQueryClient()
  const toast = useToast()

  const { data: allGroups = [], isSuccess: groupsLoaded } = useGroups(year?.id)
  const { data: programs = [], isSuccess: programsLoaded } = usePrograms()
  const { data: sections = [], isSuccess: sectionsLoaded } = useSections(year?.id)
  // The timetable is organised per group, and the Level list comes from the year's groups: a year with none has nothing to show.
  const noGroups = groupsLoaded && allGroups.filter((g) => !g.isArchived).length === 0
  const dismissKey = `tt.nogroups.dismissed.${year?.id ?? ''}`
  const [, refreshDismissed] = useState(0)
  const noGroupsDismissed = (() => { try { return localStorage.getItem(dismissKey) === '1' } catch { return false } })()
  const dismissNoGroups = () => { try { localStorage.setItem(dismissKey, '1') } catch { /* not remembered */ } refreshDismissed((n) => n + 1) }
  const { data: offerings = [] } = useOfferings(termId)
  const { data: courses = [] } = useCourses()
  const timetable = useTimetable(termId)
  const sessions = timetable.data?.sessions ?? []

  // ── Level / Group selection ──────────────────────────────────────────────
  // Levels 1–4 are fixed (R-ACAD-08), so the Level timetable is available even before any group exists.
  const availableLevels = LEVELS
  // The selected level and group live in the URL (?level=…&group=…), so a refresh or a shared link restores them.
  const { params, update } = useUrlParams()
  const selectedLevel = intParam(params, 'level')
  const selectedGroupId = intParam(params, 'group')
  // Two views of the same sessions: the Level timetable (shared lectures, each shown once) and one group's timetable.
  const view: 'level' | 'group' = params.get('view') === 'group' ? 'group' : 'level'
  const programFilter = intParam(params, 'program')

  // Fall back to the first level / group once data has loaded and the URL names none (or one that no longer exists).
  useEffect(() => {
    if (selectedLevel === null || !availableLevels.includes(selectedLevel)) {
      update({ level: availableLevels[0] }, { replace: true })
    }
  }, [selectedLevel])

  const levelGroups = useMemo(
    () => (selectedLevel !== null ? groupsAtLevel(allGroups, selectedLevel) : []),
    [allGroups, selectedLevel],
  )

  useEffect(() => {
    if (levelGroups.length > 0 && !levelGroups.some((g) => g.id === selectedGroupId)) {
      update({ group: levelGroups[0]?.id ?? null }, { replace: true })
    }
  }, [levelGroups, selectedGroupId])

  const selectedGroup = allGroups.find((g) => g.id === selectedGroupId) ?? null

  // Level view scope: every group at the level, or just one program's (optional filter).
  const levelPrograms = useMemo(() => {
    const seen = new Map<number, string>()
    for (const g of levelGroups) if (g.programId !== null && !seen.has(g.programId)) seen.set(g.programId, g.programName ?? `Program ${g.programId}`)
    for (const o of offerings) {
      for (const a of o.audiences) {
        if (a.programId !== null && (a.level === null || a.level === selectedLevel) && !seen.has(a.programId)) seen.set(a.programId, a.programName ?? `Program ${a.programId}`)
      }
    }
    return [...seen].map(([id, name]) => ({ id, name }))
  }, [levelGroups, offerings, selectedLevel])
  const activeProgram = programFilter !== null && levelPrograms.some((p) => p.id === programFilter) ? programFilter : null
  const scopedGroups = useMemo(
    () => (activeProgram === null ? levelGroups : levelGroups.filter((g) => g.programId === activeProgram)),
    [levelGroups, activeProgram],
  )

  // ── Reset on term change ─────────────────────────────────────────────────
  // Composition/placement/modal state that can't survive a term switch.
  useEffect(() => {
    setComposition(null)
    setPlacementSlot(null)
    setDetailSession(null)
    setMovingSession(null)
    setImporting(false)
  }, [termId])

  // ── Drag & drop state ────────────────────────────────────────────────────
  const [draggingItem, setDraggingItem] = useState<UnscheduledItem | null>(null)
  const [movingSession, setMovingSession] = useState<Session | null>(null)

  /** Composition being built — either from an unscheduled card or from an existing session being moved. */
  const [composition, setComposition] = useState<Composition | null>(null)

  /** After a drop: the chosen slot awaiting room selection. */
  const [placementSlot, setPlacementSlot] = useState<{ day: TeachingDay; startPeriod: number } | null>(null)

  /** Session detail side-panel. */
  const [detailSession, setDetailSession] = useState<Session | null>(null)
  /** The card whose details are open (by key, so it reflects the latest data after saving). */
  const [openCardKey, setOpenCardKey] = useState<string | null>(null)
  // One-click Add group: it knows the year, level and (when the page has one) program/department already.
  const addGroup = useAddGroup({
    year: year ? { id: year.id, label: year.label } : null,
    level: selectedLevel,
    groups: allGroups,
    sections,
    programs,
    levelProgramIds: levelPrograms.map((p) => p.id),
    programHint: activeProgram,
    currentGroup: view === 'group' ? selectedGroup : null,
    ready: groupsLoaded && sectionsLoaded && programsLoaded && !!year,
    onCreated: (group, { levelWasUndivided }) => {
      // The group lists are already refreshed, so the new group exists here. A level that had none moves to group-based
      // scheduling (group view, new group selected); otherwise it is selected when you are in the group view. Existing
      // sessions are untouched: assign the group to them from the session's Assign groups.
      if (levelWasUndivided) update({ view: 'group', level: selectedLevel, group: group.id })
      else if (view === 'group') update({ group: group.id })
      toast.success(`Added ${group.displayName}${levelWasUndivided ? `. Level ${selectedLevel} now schedules by group.` : '.'}`)
    },
    onFailed: (text) => toast.error(`Group not added: ${text}`),
  })
  /** Staff chosen for one card only; cleared once it is scheduled. The offering's defaults are never rewritten by this. */
  const [cardStaff, setCardStaff] = useState<Record<string, number[]>>({})

  const [importing, setImporting] = useState(false)
  const [clearConfirm, setClearConfirm] = useState(false)
  const [clearing, setClearing] = useState(false)

  // Keep detailSession in sync with latest data (e.g. after a timetable refresh).
  useEffect(() => {
    if (detailSession) {
      const fresh = sessions.find((s) => s.id === detailSession.id)
      if (fresh) setDetailSession(fresh)
      else setDetailSession(null)
    }
  }, [sessions]) // eslint-disable-line react-hooks/exhaustive-deps

  // ── Week availability query ──────────────────────────────────────────────
  const activeComposition = movingSession ? compositionFromSession(movingSession) : composition
  const weekDraft = activeComposition && isReady(activeComposition) ? toDraft(activeComposition) : null
  const weekSessionId = movingSession?.id ?? activeComposition?.sessionId

  const week = useQuery({
    queryKey: ['week', termId, weekSessionId ?? null, weekDraft],
    queryFn: () => schedulingApi.week(termId!, weekDraft!, weekSessionId),
    enabled: !!termId && !!weekDraft,
    placeholderData: (previous) => previous,
  })

  const slots = useMemo<Map<string, SlotAvailability> | null>(() => {
    if (!activeComposition || !week.data) return null
    return new Map(week.data.map((s) => [`${s.day}-${s.startPeriod}`, s]))
  }, [activeComposition, week.data])

  // ── Filtered sessions for chosen group ───────────────────────────────────
  // Level view: the lectures any in-scope group attends. A session is one record however many groups attend it, so a
  // shared lecture appears exactly once. Group view: everything that group attends (shared lectures included).
  const visibleSessions = useMemo(() => {
    if (view === 'level') {
      const ids = new Set(scopedGroups.map((g) => g.id))
      const atLevel = new Set(offerings.filter((o) => selectedLevel !== null && offeringAtLevel(o, selectedLevel, activeProgram)).map((o) => o.id))
      return sessions.filter((x) =>
        x.groups.length === 0 ? atLevel.has(x.offeringId) : x.type === 'Lecture' && x.groups.some((g) => ids.has(g.groupId)))
    }
    return selectedGroupId !== null ? sessionsForGroup(sessions, selectedGroupId) : sessions
  }, [sessions, view, scopedGroups, selectedGroupId, offerings, selectedLevel, activeProgram])

  // ── Unscheduled cards ────────────────────────────────────────────────────
  // Re-derived whenever sessions change so the panel updates immediately after
  // a session is placed, moved, or removed — no manual state needed.
  const unscheduledItems = useMemo(() => {
    if (!term) return []
    const built = view === 'level'
      ? (selectedLevel === null ? [] : buildLevelItems(offerings, sessions, scopedGroups, selectedLevel, activeProgram, term.maxPeriodsPerSession))
      : selectedGroup ? buildGroupItems(offerings, sessions, selectedGroup, term.maxPeriodsPerSession) : []
    return built.map((i) => withStaffChoice(i, offerings.find((o) => o.id === i.offeringId), cardStaff[i.key]))
  }, [offerings, sessions, term, view, scopedGroups, selectedGroup, selectedLevel, activeProgram, cardStaff])
  const pendingLectures = view === 'group' && selectedGroup ? countPendingLectures(offerings, sessions, selectedGroup) : 0
  // Why a group's list can be empty: no course reaches it through an audience (setup missing), or everything is scheduled.
  const coursesForGroup = view === 'group' && selectedGroup ? offerings.filter((o) => offeringCoversGroup(o, selectedGroup)).length : 0

  // ── Event handlers ────────────────────────────────────────────────────────

  function handleUcardDragStart(item: UnscheduledItem) {
    setDraggingItem(item)
    // Build a minimal composition so the grid can show availability colours
    const offering = offerings.find((o) => o.id === item.offeringId)
    if (!offering) return
    const base = newComposition(offering)
    const comp: Composition = {
      ...base,
      type: item.type,
      periodCount: item.periodCount,
      groups: item.groups.map((g) => ({ groupId: g.id, participation: 'Whole' as const, partStudentCount: null })),
      offeringStaffIds: item.staffIds,
    }
    setComposition(comp)
  }

  /** The explicit "Schedule" step: start placing a card (same as dragging it) after its details were checked. */
  function scheduleCard(item: UnscheduledItem) {
    const offering = offerings.find((o) => o.id === item.offeringId)
    if (!offering) return
    const base = newComposition(offering)
    setComposition({
      ...base,
      type: item.type,
      periodCount: item.periodCount,
      groups: item.groups.map((g) => ({ groupId: g.id, participation: 'Whole' as const, partStudentCount: null })),
      offeringStaffIds: item.staffIds,
    })
    setOpenCardKey(null)
  }

  function handleUcardDragEnd() {
    setDraggingItem(null)
    // Keep composition so slot colours remain until a drop or cancel
  }

  function handleChipDragStart(session: Session) {
    setMovingSession(session)
  }

  function handleChipDragEnd() {
    setMovingSession(null)
  }

  function handleCellDrop(
    day: TeachingDay,
    startPeriod: number,
    source: 'ucard' | 'chip',
    sessionId?: number,
  ) {
    if (source === 'chip' && sessionId !== undefined) {
      // Moving an existing session
      const s = sessions.find((x) => x.id === sessionId)
      if (!s) return
      if (stayInPlace(s, day, startPeriod)) return
      setMovingSession(null)
      setComposition(compositionFromSession(s))
      setPlacementSlot({ day, startPeriod })
    } else if (source === 'ucard' && composition) {
      // Clicking a green cell while a session is being moved ("Move to another slot") arrives here too.
      const moving = composition.sessionId !== undefined ? sessions.find((x) => x.id === composition.sessionId) : undefined
      if (moving && stayInPlace(moving, day, startPeriod)) return
      setDraggingItem(null)
      setPlacementSlot({ day, startPeriod })
    }
  }

  /**
   * Moving a session to the slot it is already in changes nothing: no dialog, no save (so its room, staff and groups are
   * not rewritten), the move simply ends. Returns true when that was the case.
   */
  function stayInPlace(session: Session, day: TeachingDay, startPeriod: number): boolean {
    if (session.day !== day || session.startPeriod !== startPeriod) return false
    endMoveInPlace(session)
    return true
  }

  /** Ends a move without changing anything: every temporary state is cleared and no request is sent. */
  function endMoveInPlace(session: Session) {
    handlePlacementCancel()
    toast.success(`${session.courseCode} stays in ${session.day}, ${periodRange(session.startPeriod, session.periodCount)}. Nothing was changed.`)
  }

  function handleChipClick(session: Session) {
    // While a session is being moved, its chip is the slot it already occupies, so clicking it is choosing the original
    // slot: the move simply ends. Clicking any other session ends the move too before its details open, so that closing
    // those details can never leave the page in move mode.
    const movingId = movingSession?.id ?? composition?.sessionId
    if (movingId !== undefined) {
      if (movingId === session.id) { endMoveInPlace(session); return }
      handlePlacementCancel()
    }
    setDetailSession(session)
  }


  function handleDetailClose() {
    setDetailSession(null)
  }

  function handlePlacementDone() {
    setPlacementSlot(null)
    setComposition(null)
    setMovingSession(null)
    setDraggingItem(null)
  }

  /**
   * Cancels whatever placement or move is in progress, whichever way it was started (drag, click on a green cell, or
   * "Move to another slot") and whichever control cancelled it (the modal's X, its Cancel button, Escape, the hint bar's X).
   * Everything temporary goes: the pending destination, the move's session, the composition that colours the grid.
   * Nothing is saved, so the session stays exactly where it was. (The composition used to be kept whenever a session was
   * being moved, which left the page in move mode and let the next click on a green cell reopen the modal.)
   */
  function handlePlacementCancel() {
    setPlacementSlot(null)
    setComposition(null)
    setMovingSession(null)
    setDraggingItem(null)
  }

  // Escape also leaves move/placement mode when no dialog is open (inside a dialog, its own Escape handler closes it and
  // ends up in the same handler above).
  const placementPending = !!(movingSession || composition || draggingItem)
  const dialogOpen = !!(placementSlot || detailSession || openCardKey || importing || clearConfirm || addGroup.open)
  useEffect(() => {
    if (!placementPending || dialogOpen) return
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape') handlePlacementCancel() }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }) // eslint-disable-line react-hooks/exhaustive-deps

  async function handleClearTimetable() {
    if (!termId) return
    setClearing(true)
    try {
      await schedulingApi.clearTimetable(termId)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: ['week', termId] }),
      ])
      setDetailSession(null)
      setComposition(null)
      setPlacementSlot(null)
      setMovingSession(null)
      setDraggingItem(null)
    } finally {
      setClearing(false)
      setClearConfirm(false)
    }
  }

  // ── Stats ─────────────────────────────────────────────────────────────────
  const flagged = visibleSessions.filter((s) => s.issues.length > 0).length
  const tba = visibleSessions.filter((s) => s.isStaffPending).length
  const roomsToReview = visibleSessions.filter(needsRoomReview).length
  const roomTba = visibleSessions.filter(isRoomTba).length
  const total = visibleSessions.length

  // ── No term state ─────────────────────────────────────────────────────────
  if (!term || !year) {
    return (
      <div className="tt-page">
        <div className="tt-no-term">
          <div className="card card-pad">
            <EmptyState icon={<CalendarDays />} title="No term to schedule yet">
              Create an academic year and its terms under{' '}
              <Link to="/structure">Academic structure</Link>, then choose the term in the sidebar.
            </EmptyState>
          </div>
        </div>
      </div>
    )
  }

  const showHint = !!(activeComposition && isReady(activeComposition))
  const isMoving = !!movingSession
  const isDraggingUcard = !!draggingItem

  return (
    <div className="tt-page">
      {/* ── Top bar ──────────────────────────────────────────────────────── */}
      <header className="tt-topbar">
        {/* Row 1 — where you are and how you are looking at it */}
        <div className="tt-topbar-row">
          <div className="tt-title">
            <span className="tt-title-icon" aria-hidden="true"><CalendarDays size={17} /></span>
            <h1 className="tt-title-text">Timetable</h1>
            <span className="tt-term-pill" title="Academic term">{term.label}</span>
          </div>

          <div className="tt-viewswitch" role="radiogroup" aria-label="Timetable view">
            <button
              role="radio" aria-label="Level timetable" aria-checked={view === 'level'} className={view === 'level' ? 'on' : ''}
              onClick={() => update({ view: null })}
              title="Shared lectures for a whole level, each shown once"
            >
              <Layers size={14} /> <span className="tt-vl-full">Level timetable</span><span className="tt-vl-short" aria-hidden="true">Level</span>
            </button>
            <button
              role="radio" aria-label="Group timetable" aria-checked={view === 'group'} className={view === 'group' ? 'on' : ''}
              onClick={() => update({ view: 'group' })}
              title="One group: its tutorials and labs, plus the shared lectures it attends"
            >
              <Users size={14} /> <span className="tt-vl-full">Group timetable</span><span className="tt-vl-short" aria-hidden="true">Group</span>
            </button>
          </div>

          <span
            className="tt-help"
            tabIndex={0}
            role="img"
            aria-label="About this view"
            title={view === 'level'
              ? 'Level timetable: a level without groups is one cohort, so lectures, tutorials and labs are placed for the whole level audience. Once groups exist, lectures stay here (one session however many groups attend it) and tutorials and labs move to each group. Groups can always be assigned later.'
              : "Group timetable: this group's own tutorials and labs, plus the shared lectures it attends. Editing a shared lecture changes it for every group attending it."}
          >
            <Info size={15} />
          </span>
        </div>

        {/* Row 2 — what is shown (left) and the less frequent actions (right) */}
        <div className="tt-topbar-row tt-topbar-sub">
          <div className="tt-topbar-selectors">
            <div className="tt-field">
              <label htmlFor="tt-level-select"><Layers size={13} /> Level</label>
              <select
                id="tt-level-select"
                className="tt-select"
                value={selectedLevel ?? ''}
                onChange={(e) => {
                  update({ level: Number(e.target.value), group: null })
                }}
              >
                {availableLevels.map((l) => (
                  <option key={l} value={l}>
                    Level {l}
                  </option>
                ))}
              </select>
            </div>

            {/* Level view: optional program filter */}
            {view === 'level' && levelPrograms.length > 1 && (
              <div className="tt-field">
                <label htmlFor="tt-program-select"><GraduationCap size={13} /> Program</label>
                <select
                  id="tt-program-select"
                  className="tt-select"
                  value={activeProgram ?? ''}
                  onChange={(e) => update({ program: e.target.value ? Number(e.target.value) : null })}
                >
                  <option value="">All programs</option>
                  {levelPrograms.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
                </select>
              </div>
            )}

            {/* Group selector — group view only. The level is already chosen above, so only the questions that remain are asked:
                program (when several share the level), department, optional specialization, then the group. */}
            {view === 'group' && levelGroups.length > 1 && (
              <AudiencePopover
                data={{ programs, sections, groups: allGroups }}
                context={{ lockedLevel: selectedLevel }}
                current={selectedGroup}
                onPick={(g) => update({ group: g.id })}
              />
            )}
            {view === 'group' && levelGroups.length === 1 && selectedGroup && (
              <span className="badge badge-accent">{selectedGroup.displayName}</span>
            )}

            {selectedLevel !== null && (
              <span className="tt-addgroup-wrap">
                <AddGroupButton
                  ctl={addGroup}
                  label={`Add the next group to Level ${selectedLevel} of ${year?.label ?? 'this year'}, without leaving the timetable`}
                />
                <AddGroupPopover ctl={addGroup} year={year?.label ?? ''} level={selectedLevel} />
              </span>
            )}
          </div>

          <div className="tt-topbar-spacer" />

          <div className="tt-topbar-actions" aria-label="Timetable actions">
            <button
              id="tt-import-btn"
              className="tt-action"
              aria-label="Import existing timetable"
              onClick={() => setImporting(true)}
              title="Import an existing timetable from a PDF"
            >
              <FileUp size={14} /> <span>Import existing timetable</span>
            </button>
            <button
              id="tt-clear-btn"
              className="tt-action tt-action-danger"
              aria-label="Clear timetable"
              disabled={sessions.length === 0}
              onClick={() => setClearConfirm(true)}
              title={sessions.length === 0 ? 'No sessions to clear' : 'Remove all sessions from this timetable'}
            >
              <Trash2 size={14} /> <span>Clear timetable</span>
            </button>
          </div>
        </div>
      </header>

      {noGroups && !noGroupsDismissed && (
        <div className="tt-banner" role="status">
          <Info size={14} />
          <span>
            {view === 'level'
              ? <><strong>No groups in {year?.label} yet.</strong> Each level is scheduled as one cohort for now: lectures, tutorials and labs all work. Add groups under </>
              : <><strong>No groups in {year?.label} yet.</strong> This view needs groups; schedule each level as one cohort in the <button className="linklike" onClick={() => update({ view: null })}>Level timetable</button> and add groups under </>}
            <Link to="/structure" style={{ color: 'var(--accent)' }}>Academic structure</Link>.
          </span>
          {selectedLevel !== null && (
            <button className="btn btn-sm" disabled={addGroup.disabled || addGroup.pending} onClick={addGroup.run}><Plus size={13} /> Add group</button>
          )}
          <button className="icon-btn" aria-label="Dismiss" title="Dismiss" onClick={dismissNoGroups}><X size={14} /></button>
        </div>
      )}

      {/* ── Status bar ───────────────────────────────────────────────────── */}
      <div className="tt-statusbar">
        <span className="tt-statusbar-stat">
          <strong>{total}</strong> session{total !== 1 ? 's' : ''}
          {view === 'group' && selectedGroup && <span className="faint"> · {selectedGroup.displayName}</span>}
          {view === 'level' && selectedLevel !== null && (
            <span className="faint"> · lectures at Level {selectedLevel}{activeProgram !== null ? ` · ${levelPrograms.find((p) => p.id === activeProgram)?.name}` : ''}</span>
          )}
        </span>
        {flagged > 0 && (
          <span className="tt-statusbar-stat">
            <span className="tt-statusbar-dot warn" />
            <strong style={{ color: 'var(--warn)' }}>{flagged}</strong> need attention
          </span>
        )}
        {tba > 0 && (
          <span className="tt-statusbar-stat">
            <span className="tt-statusbar-dot" />
            <strong>{tba}</strong> staff TBA
          </span>
        )}
        {roomTba > 0 && (
          <span className="tt-statusbar-stat">
            <span className="tt-statusbar-dot" />
            <strong>{roomTba}</strong> room TBA
          </span>
        )}
        {roomsToReview > 0 && (
          <span className="tt-statusbar-stat" title="Sessions whose room is provisional and has not been confirmed yet">
            <span className="tt-statusbar-dot warn" />
            <strong style={{ color: 'var(--warn)' }}>{roomsToReview}</strong> {REVIEW_ROOM_LABEL.toLowerCase()}
          </span>
        )}
        {timetable.isLoading && <span className="faint">Loading…</span>}
      </div>

      {/* ── Body ─────────────────────────────────────────────────────────── */}
      <div className="tt-body">
        {/* ── Left: unscheduled panel ───────────────────────────────────── */}
        <aside className="tt-sidebar">
          <div className="tt-sidebar-head">
            <div className="tt-sidebar-head-row">
              <span className="tt-sidebar-title">
                {view === 'level' ? 'To schedule' : 'Tutorials & labs to schedule'}
                {unscheduledItems.length > 0 && (
                  <span className="tt-sidebar-count">{unscheduledItems.length}</span>
                )}
              </span>
            </div>
            <p className="faint" style={{ fontSize: 11 }}>
              Drag a card onto the timetable to schedule it.
            </p>
          </div>

          <div className="tt-sidebar-body">
            {view === 'group' && !selectedGroup && (
              <div className="tt-sidebar-empty">
                <Users size={28} />
                <span>{noGroups ? `No groups in ${year?.label} yet. Schedule each level as one cohort in the Level timetable.` : 'Select a level and group to see unscheduled sessions.'}</span>
              </div>
            )}
            {(view === 'level' || selectedGroup) && unscheduledItems.length === 0 && (
              <div className="tt-sidebar-empty">
                <CalendarDays size={28} />
                <span>
                  {view === 'level'
                    ? 'Every lecture at this level is scheduled, or no course is offered at this level yet.'
                    : coursesForGroup === 0
                    ? 'No course is offered to this group yet. Tutorials and labs come from each course’s audience.'
                    : 'All tutorials and labs for this group are scheduled.'}
                </span>
                {(view === 'level' || coursesForGroup === 0) && (
                  <Link to="/courses" className="small" style={{ color: 'var(--accent)' }}>
                    {view === 'group' ? 'Set the audience in Courses & teaching →' : 'Set up courses & teaching →'}
                  </Link>
                )}
              </div>
            )}
            {pendingLectures > 0 && (
              <div className="tt-lecture-hint">
                <Layers size={14} />
                <span>
                  {pendingLectures} lecture{pendingLectures !== 1 ? 's' : ''} for this group {pendingLectures !== 1 ? 'are' : 'is'} not scheduled yet. Lectures are
                  planned in the Level timetable.
                </span>
                <button className="btn btn-sm" onClick={() => update({ view: null })}>Open Level timetable</button>
              </div>
            )}
            {unscheduledItems.map((item) => (
              <UnscheduledCard
                key={item.key}
                item={item}
                isDragging={draggingItem?.key === item.key}
                hideGroups={view === 'group'}
                onDragStart={handleUcardDragStart}
                onDragEnd={handleUcardDragEnd}
                onClick={(item) => setOpenCardKey(item.key)}   // look and edit only: placing is the separate "Schedule" button
              />
            ))}
          </div>
        </aside>

        {/* ── Right: timetable area ──────────────────────────────────────── */}
        <main className="tt-main">
          {/* Status strip: always present at a fixed height so the grid never moves when a drag starts (a bar that
              appeared on dragstart used to push every cell ~70px down from under the pointer). */}
          <div className={`tt-hint-bar ${showHint && !placementSlot ? 'active' : 'idle'}`}>
            <CalendarDays size={15} />
            <span>
              {showHint && !placementSlot
                ? <>
                    {isMoving
                      ? `Moving ${movingSession!.courseCode} ${movingSession!.type} — drop it on a green period.`
                      : isDraggingUcard
                      ? `Scheduling ${draggingItem!.courseCode} ${draggingItem!.type} — drop on a green period.`
                      : `Green periods are free for this session. Drag or click a green cell.`}
                    {week.isFetching && ' Checking…'}
                  </>
                : 'Drag a card onto a period to schedule it, or drag a session to move it.'}
            </span>
            {showHint && !placementSlot && (
              <button className="icon-btn" style={{ marginLeft: 'auto' }} onClick={handlePlacementCancel} title="Cancel">
                <X size={14} />
              </button>
            )}
          </div>

          {/* Availability legend: always shown (fixed height, see above) */}
          {(
            <div className="tt-legend">
              <span className="tt-legend-item">
                <span className="tt-legend-swatch" style={{ background: 'var(--ok-soft)', color: 'var(--ok)' }} />
                Free
              </span>
              <span className="tt-legend-item">
                <span className="tt-legend-swatch" style={{ background: 'var(--warn-soft)', color: 'var(--warn)' }} />
                Free with warning
              </span>
              <span className="tt-legend-item">
                <span
                  className="tt-legend-swatch"
                  style={{
                    background:
                      'repeating-linear-gradient(135deg,var(--bad-soft),var(--bad-soft) 3px,transparent 3px,transparent 6px)',
                    color: 'var(--bad)',
                  }}
                />
                Conflict
              </span>
            </div>
          )}

          {/* Timetable grid */}
          <div className="tt-grid-wrap">
            {timetable.isLoading ? (
              <Spinner label="Loading timetable…" />
            ) : (
              <TimetableGridV2
                sessions={visibleSessions}
                slots={slots}
                preview={activeComposition ? { label: `${offerings.find((o) => o.id === activeComposition.offeringId)?.courseCode ?? ''} · ${activeComposition.type}` } : null}
                periodCount={activeComposition?.periodCount ?? 1}
                draggingSessionId={movingSession?.id ?? null}
                onCellDrop={handleCellDrop}
                onChipDragStart={handleChipDragStart}
                onChipDragEnd={handleChipDragEnd}
                onChipClick={handleChipClick}
                onCellRejected={(text) => toast.error(text)}
              />
            )}
          </div>
        </main>
      </div>

      {/* ── Placement dialog (room picker + confirm) ───────────────────── */}
      {placementSlot && composition && (
        <PlacementPopup
          termId={term.id}
          composition={composition}
          slot={placementSlot}
          groups={allGroups}
          offerings={offerings}
          onClose={handlePlacementCancel}
          onDone={handlePlacementDone}
        />
      )}

      {/* ── Session detail modal (centered) ───────────────────────────── */}
      {(() => {
        const openItem = openCardKey ? unscheduledItems.find((i) => i.key === openCardKey) : undefined
        const openOffering = openItem ? offerings.find((o) => o.id === openItem.offeringId) : undefined
        if (!openItem || !openOffering) return null
        return (
          <CardDetailsPanel
            item={openItem}
            offering={openOffering}
            term={term}
            course={courses.find((c) => c.id === openOffering.courseId)}
            sessionsOfCourse={sessions.filter((s) => s.offeringId === openOffering.id)}
            staffOverride={cardStaff[openItem.key]}
            onStaffChange={(ids) => setCardStaff((m) => {
              const next = { ...m }
              if (ids === null) delete next[openItem.key]
              else next[openItem.key] = ids
              return next
            })}
            onSchedule={() => scheduleCard(openItem)}
            onClose={() => setOpenCardKey(null)}
          />
        )
      })()}

      {detailSession && (
        <SessionDetailModal
          session={detailSession}
          termId={term.id}
          onClose={handleDetailClose}
          onDeleted={handleDetailClose}
          lockedLevel={selectedLevel}
          lockedProgramId={activeProgram}
          onMove={() => {
            setMovingSession(detailSession)
            setComposition(compositionFromSession(detailSession))
            setDetailSession(null)
          }}
        />
      )}

      {/* ── Import dialog ─────────────────────────────────────────────── */}
      {importing && (
        <ImportTimetableDialog termId={term.id} termLabel={term.label} onClose={() => setImporting(false)} />
      )}

      {/* ── Clear timetable confirmation ───────────────────────────────── */}
      {clearConfirm && (
        <Modal title="Clear timetable?" onClose={() => !clearing && setClearConfirm(false)}>
          <div className="stack-sm" style={{ padding: '0 0 8px' }}>
            <p style={{ fontSize: 14, lineHeight: 1.5 }}>
              This will permanently remove{' '}
              <strong>{sessions.length} session{sessions.length !== 1 ? 's' : ''}</strong> from{' '}
              <strong>{term.label}</strong>.
            </p>
            <p style={{ fontSize: 13, color: 'var(--text-faint)' }}>
              Offerings, groups, staff assignments, and rooms are not affected — only the scheduled sessions are deleted.
              You can re-schedule or re-import afterwards.
            </p>
            <div className="notice notice-bad" style={{ marginTop: 4 }}>
              <CircleAlert size={14} />
              <span>This action cannot be undone.</span>
            </div>
          </div>
          <div className="modal-footer">
            <button className="btn" disabled={clearing} onClick={() => setClearConfirm(false)}>
              Cancel
            </button>
            <button className="btn btn-danger" disabled={clearing} onClick={handleClearTimetable}>
              <Trash2 size={14} /> {clearing ? 'Clearing…' : `Clear all ${sessions.length} sessions`}
            </button>
          </div>
        </Modal>
      )}
    </div>
  )
}

// ─── Placement Popup ─────────────────────────────────────────────────────────
/**
 * Shows after a drop: picks a room, shows staff options and conflict list, then saves.
 * Reuses the existing schedulingApi.check() endpoint — no frontend scheduling logic.
 */
function PlacementPopup({
  termId,
  composition,
  slot,
  groups,
  offerings,
  onClose,
  onDone,
}: {
  termId: number
  composition: Composition
  slot: { day: TeachingDay; startPeriod: number }
  groups: Group[]
  offerings: Offering[]
  onClose: () => void
  onDone: () => void
}) {
  const client = useQueryClient()
  const [room, setRoom] = useState(() => roomChoiceFrom(composition.current))
  const roomId = roomIdOf(room)
  const [staffIds, setStaffIds] = useState<number[]>(composition.offeringStaffIds)
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<unknown>(null)
  const [rejected, setRejected] = useState<SchedulingIssue[]>([])

  const draft = toDraft(composition, slot, roomId, staffIds, roomStatusOf(room))
  const check = useQuery({
    queryKey: ['check', termId, composition.sessionId ?? null, draft],
    queryFn: () => schedulingApi.check(termId, draft, composition.sessionId),
    placeholderData: (previous) => previous,
  })

  const offering = offerings.find((o) => o.id === composition.offeringId)
  const rooms = check.data?.availableRooms ?? []
  const chosenRoomFree = roomId === null || rooms.some((r) => r.id === roomId)
  const staffOptions = (check.data?.staffOptions ?? []).filter((s) => s.canTeachType)
  const canPlace =
    !!check.data &&
    check.data.isAllowed &&
    roomReady(room, composition.isOnline, chosenRoomFree) &&
    !check.isFetching

  const groupNames = composition.groups
    .map((g) => {
      const name = groups.find((x) => x.id === g.groupId)?.displayName ?? `Group #${g.groupId}`
      return g.participation === 'Part' ? `${name} (part)` : name
    })
    .join(', ')

  async function place() {
    setSaving(true)
    setSaveError(null)
    setRejected([])
    try {
      if (composition.sessionId) await schedulingApi.update(composition.sessionId, draft)
      else await schedulingApi.create(termId, draft)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: keys.staff }),
        client.invalidateQueries({ queryKey: ['week', termId] }),
        client.invalidateQueries({ queryKey: ['check', termId] }),
      ])
      onDone()
    } catch (error) {
      if (error instanceof ApiError && error.issues.length) setRejected(error.issues)
      else setSaveError(error)
      await check.refetch()
    } finally {
      setSaving(false)
    }
  }

  const isEdit = !!composition.sessionId

  return (
    <Modal
      wide
      title={
        <span className="row">
          {offering?.courseCode ?? '…'} <TypeBadge type={composition.type} />
          <span className="faint" style={{ fontWeight: 400 }}>
            {slot.day} · {periodRange(slot.startPeriod, composition.periodCount)}
          </span>
        </span>
      }
      subtitle={
        <>
          {offering?.courseName} · {groupNames}
        </>
      }
      onClose={onClose}
      footer={
        <>
          <button className="btn" onClick={onClose}>
            Cancel
          </button>
          <button className="btn btn-primary" disabled={!canPlace || saving} onClick={place}>
            <Check size={15} /> {saving ? 'Saving…' : isEdit ? 'Save changes' : 'Place session'}
          </button>
        </>
      }
    >
      {/* Rejection errors */}
      {(!!saveError || rejected.length > 0) && (
        <div className="stack-sm">
          {!!saveError && (
            <div className="notice notice-bad">
              <CircleAlert size={15} />
              <span>{saveError instanceof Error ? saveError.message : 'Something went wrong.'}</span>
            </div>
          )}
          {rejected.map((iss, i) => (
            <div key={i} className={`notice ${iss.severity === 'Conflict' ? 'notice-bad' : 'notice-warn'}`}>
              {iss.severity === 'Conflict' ? <CircleAlert size={15} /> : <TriangleAlert size={15} />}
              <span>{iss.message}</span>
            </div>
          ))}
        </div>
      )}

      {/* Room selection */}
      <section className="stack-sm">
        <h3 className="row">
          <DoorOpen size={15} /> Room
        </h3>
        {composition.isOnline ? (
          <div className="notice notice-info">
            <Globe size={15} />
            <span>Online session — no room needed.</span>
          </div>
        ) : (
          <>
            <div className="row-wrap">
              <button
                type="button"
                className={`chip-toggle ${room.tba ? 'on' : ''}`}
                aria-pressed={room.tba}
                onClick={() => setRoom(room.tba ? { roomId: null, tba: false, review: false } : pickTba())}
              >
                {ROOM_TBA_LABEL}
                <span className="faint">decide later</span>
              </button>
            </div>
            {room.tba ? (
              <div className="notice notice-info">
                <DoorOpen size={15} />
                <span>Room TBA — this session is saved without a room, and no room is reserved. Choose one later from the session.</span>
              </div>
            ) : !check.data ? (
              <Spinner label="Finding free rooms…" />
            ) : rooms.length === 0 ? (
              <div className="notice notice-bad">
                <Ban size={15} />
                <span>Every room is occupied at this time. Choose another slot, mark the room TBA, or mark as online.</span>
              </div>
            ) : (
              <>
                <span className="faint">
                  {rooms.length} room{rooms.length !== 1 ? 's' : ''} free for{' '}
                  {periodRange(slot.startPeriod, composition.periodCount)}. Occupied rooms are hidden.
                </span>
                {groupRoomsByCategory(rooms).map(({ key, label, rooms: list }) => {
                  return (
                    <div key={key} className="stack-sm" role="group" aria-label={`${label}, ${list.length} available`}>
                      <span className="faint" style={{ fontWeight: 700, fontSize: 11, textTransform: 'uppercase', letterSpacing: '0.05em' }}>
                        {label} <span className="room-count">{list.length}</span>
                      </span>
                      <div className="room-grid">
                        {list.map((r) => (
                          <button
                            key={r.id}
                            className={`room-btn ${roomId === r.id ? 'on' : ''}`}
                            onClick={() => setRoom(pickRoom(room, r.id))}
                          >
                            {r.code}
                            <small>{getRoomBadgeLabel(r)}</small>
                          </button>
                        ))}
                      </div>
                    </div>
                  )
                })}
              </>
            )}
            {roomId !== null && !room.tba && (
              <label className="row" style={{ gap: 8, fontSize: 12 }}>
                <input type="checkbox" checked={room.review} onChange={(e) => setRoom(setReview(room, e.target.checked))} />
                <span>Mark this room as provisional — shows “{REVIEW_ROOM_LABEL}” until it is confirmed</span>
              </label>
            )}
            {room.review && roomId !== null && (
              <div className="notice notice-warn">
                <TriangleAlert size={15} />
                <span>{REVIEW_ROOM_LABEL}: this room is not confirmed yet.</span>
              </div>
            )}
          </>
        )}
      </section>

      {/* Staff selection */}
      <section className="stack-sm">
        <h3 className="row">
          <UserRound size={15} /> Teaching staff
        </h3>
        {staffOptions.length === 0 ? (
          <span className="faint">
            No {composition.type === 'Lecture' ? 'doctor' : 'teaching assistant'} assigned to this course yet
            — saved as TBA.
          </span>
        ) : (
          <div className="row-wrap">
            {staffOptions.map((s) => {
              const on = staffIds.includes(s.offeringStaffId)
              const blocked = !on && (s.isBusy || !s.isActive)
              return (
                <button
                  key={s.offeringStaffId}
                  className={`chip-toggle ${on ? 'on' : ''}`}
                  disabled={blocked}
                  title={
                    s.isBusy
                      ? 'Already teaching at this time'
                      : !s.isActive
                      ? 'Inactive'
                      : undefined
                  }
                  onClick={() =>
                    setStaffIds(
                      on
                        ? staffIds.filter((x) => x !== s.offeringStaffId)
                        : [...staffIds, s.offeringStaffId],
                    )
                  }
                >
                  {s.fullName}
                  <span className="faint">
                    {s.isBusy ? 'busy' : !s.isActive ? 'inactive' : roleLabel(s.role)}
                  </span>
                </button>
              )
            })}
          </div>
        )}
        <div className="row-wrap">
          <button type="button" className={`chip-toggle ${staffIds.length === 0 ? 'on' : ''}`} aria-pressed={staffIds.length === 0} onClick={() => setStaffIds([])}>
            Staff TBA
            <span className="faint">decide later</span>
          </button>
        </div>
        <span className="faint">Staff TBA saves the session with no teaching staff; assign them later from the session.</span>
      </section>

      {/* Conflict / warning check */}
      <section className="stack-sm">
        <h3>Validation</h3>
        {check.data ? (
          <IssueList
            issues={check.data.issues.filter((i) => !(i.code === 'RoomRequired' && roomId === null))}
            emptyText="No conflicts. Ready to place."
          />
        ) : (
          <Spinner label="Checking…" />
        )}
        {!composition.isOnline && !room.tba && roomId === null && check.data?.isAllowed && rooms.length > 0 && (
          <div className="notice notice-info">
            <DoorOpen size={15} />
            <span>Select a room to continue.</span>
          </div>
        )}
      </section>
    </Modal>
  )
}


