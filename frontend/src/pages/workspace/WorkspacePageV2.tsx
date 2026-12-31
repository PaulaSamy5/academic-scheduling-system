/**
 * Redesigned Timetable workspace.
 *
 * UX model:
 *  1. Program tabs (Business / BT), then a filter bar: Level selector → Group selector (+ Add group); Clear timetable at the right
 *  2. Left panel: Unscheduled sessions as draggable cards (the chosen group's lectures, tutorials and labs)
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

import { useEffect, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  Ban,
  CalendarDays,
  Check,
  ChevronsUp,
  CircleAlert,
  DoorOpen,
  FileDown,
  FileSpreadsheet,
  FileText,
  GraduationCap,
  Globe,
  Info,
  Layers,
  Plus,
  Scissors,
  Search,
  Trash2,
  TriangleAlert,
  UserRound,
  Users,
  X,
} from 'lucide-react'
import { Link } from 'react-router-dom'
import { ApiError } from '../../api/client'
import { keys, schedulingApi, useCourses, useGroups, useLectureSplits, useOfferings, usePrograms, useSections, useTimetable } from '../../api/hooks'
import { LEVELS, NEWCOMERS_LEVEL, levelLabel, periodsFor, typesOffered } from '../../api/types'
import { groupsOf, programTabs, resolveSelection, type TabSelection } from '../../api/programTabs'
import FilterSelect, { type FilterOption } from '../../components/FilterSelect'
import { groupChipLabel, groupShortName } from '../../api/cardModel'
import { batchCardSpecs, findPlan, groupsLabel, scheduledBatchIdsOf, type BatchCardSpec } from '../../api/lectureSplit'
import { orderGroups } from '../../api/groupOrder'
import { getRoomBadgeLabel, groupRoomsByCategory } from '../../api/roomCategories'
import { REVIEW_ROOM_LABEL, ROOM_TBA_LABEL, isRoomTba, needsRoomReview, pickRoom, pickTba, roomChoiceFrom, roomIdOf, roomReady, roomStatusOf, setReview } from '../../api/roomStatus'
import type {
  Group,
  LectureSplitSummary,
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
import { exportTimetable, type ExportFormat } from '../../api/exportTimetableFile'
import { TYPE_FILTER_LABEL, countByType, filterCards, type TypeFilter } from '../../api/cardFilter'
import { useTermSelection } from '../../state/TermContext'
import SessionDetailModal from './SessionDetailModal'
import CardDetailsPanel from './CardDetailsPanel'
import { AddGroupButton, AddGroupPopover, useAddGroup } from './AddGroupControl'
import ExcelTimetableImportDialog from './ExcelTimetableImportDialog'
import AvailabilityBadge from '../../components/AvailabilityBadge'
import TimetableGridV2 from './TimetableGridV2'
import { UnscheduledCard, type UnscheduledItem } from './UnscheduledCard'
import LectureSplitDialog from './lecture-split/LectureSplitDialog'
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
  const staffIds = defaultStaffFor(o, type, groups.map((g) => g.id))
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

/** A card for one lecture (batch) of a saved split plan: its own key, its planned groups, and its lecture badge. */
function batchCardFor(o: Offering, spec: BatchCardSpec, groups: Group[], maxPeriodsPerSession: number): UnscheduledItem {
  const base = cardFor(o, 'Lecture', groups.filter((g) => spec.groupIds.includes(g.id)), maxPeriodsPerSession, spec.key)
  return {
    ...base,
    isExtraSlot: spec.isExtraSlot,
    batch: { batchId: spec.batchId, position: spec.position, total: spec.total, label: spec.label, plannedGroupIds: spec.plannedGroupIds, planStatus: spec.planStatus },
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
  plans: LectureSplitSummary[] = [],
): UnscheduledItem[] {
  const items: UnscheduledItem[] = []
  const scheduledBatches = scheduledBatchIdsOf(sessions)
  for (const o of offerings) {
    if (!offeringAtLevel(o, level, program)) continue
    // Lecture Splitting: a course with a saved plan for this program and level shows one card per lecture instead of the single lecture card.
    const plan = findPlan(plans, o.id, program, level)
    if (plan) {
      for (const spec of batchCardSpecs(plan, scheduledBatches)) items.push(batchCardFor(o, spec, groups, maxPeriodsPerSession))
      continue
    }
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

// ─── Main page ───────────────────────────────────────────────────────────────

const EXCEL_IMPORT_ENABLED = false

export default function WorkspacePageV2() {
  const { term, year } = useTermSelection()
  const termId = term?.id
  const client = useQueryClient()
  const toast = useToast()

  const { data: allGroups = [], isSuccess: groupsLoaded } = useGroups(year?.id, termId)
  const { data: programs = [], isSuccess: programsLoaded } = usePrograms()
  const { data: sections = [], isSuccess: sectionsLoaded } = useSections(year?.id, termId)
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
  const { data: lectureSplits = [] } = useLectureSplits(termId)
  const [splitOpen, setSplitOpen] = useState<{ offeringId: number | null } | null>(null)
  const [excelImportOpen, setExcelImportOpen] = useState(false)

  // ── Program / Level / Group selection ────────────────────────────────────
  // Program tabs come first: the tab picks the program, then Level, then (Level 3-4: Department →) Group, all inside it.
  // Levels 1–4 are always available (R-ACAD-08). Newcomers is optional and Spring-only: it appears before Level 1 only in
  // Spring when this year already has Newcomers groups or offerings.
  const hasNewcomers = term?.type === 'Spring' && (
    allGroups.some((g) => !g.isArchived && g.level === NEWCOMERS_LEVEL)
    || sections.some((s) => s.level === NEWCOMERS_LEVEL)
    || offerings.some((o) => o.audiences.some((a) => a.level === NEWCOMERS_LEVEL))
  )
  const availableLevels = useMemo(() => (hasNewcomers ? [NEWCOMERS_LEVEL, ...LEVELS] : LEVELS), [hasNewcomers])
  // The selected program, level and group live in the URL (?program=…&level=…&group=…), so a refresh or a shared link restores them.
  const { params, update } = useUrlParams()
  const urlLevel = intParam(params, 'level')
  const selectedGroupId = intParam(params, 'group')

  const tabs = useMemo(() => programTabs({ programs, sections, groups: allGroups }), [programs, sections, allGroups])
  const tabsReady = programsLoaded && sectionsLoaded && groupsLoaded
  const urlProgram = intParam(params, 'program')
  // Never a program that has no tab (an old link, a deleted program): the first tab (Business) stands in for it.
  const activeProgram = tabs.find((t) => t.id === urlProgram)?.id ?? tabs[0]?.id ?? null
  const activeTab = tabs.find((t) => t.id === activeProgram) ?? null
  const selectedLevel = urlLevel !== null && availableLevels.includes(urlLevel) ? urlLevel : (availableLevels.includes(LEVELS[0]) ? LEVELS[0] : availableLevels[0])

  // Each tab keeps its own Level and Group for this page session, so coming back to a tab finds it as it was left.
  const tabMemory = useRef(new Map<number, TabSelection>())

  // Groups of the selected program and level only: a group of the other program is never offered or kept selected.
  const levelGroups = useMemo(() => groupsOf(allGroups, activeProgram, selectedLevel), [allGroups, activeProgram, selectedLevel])
  const selectedGroup = levelGroups.find((g) => g.id === selectedGroupId) ?? null
  // One timetable, shaped by the selection: a group's own (its lectures, tutorials and labs), or, for a level that has no
  // groups yet, the whole level as one cohort. There is no view to switch.
  const view: 'level' | 'group' = selectedGroup ? 'group' : 'level'

  // Settle the URL once data is in: a program that has a tab, a valid level, and a group that belongs to program + level
  // (the first one of that level when none is chosen, none at all when the level has no groups).
  useEffect(() => {
    if (!tabsReady || activeProgram === null) return
    const wanted = {
      program: activeProgram,
      level: selectedLevel,
      group: levelGroups.some((g) => g.id === selectedGroupId) ? selectedGroupId : levelGroups[0]?.id ?? null,
    }
    if (urlProgram !== wanted.program || urlLevel !== wanted.level || selectedGroupId !== wanted.group) update(wanted, { replace: true })
  }, [tabsReady, activeProgram, selectedLevel, levelGroups, selectedGroupId, urlProgram, urlLevel]) // eslint-disable-line react-hooks/exhaustive-deps

  // Remember this tab's choice (only once it is consistent, so a half-switched URL never lands in the wrong tab's memory).
  useEffect(() => {
    if (activeProgram === null || !tabsReady) return
    if (selectedGroupId === null || selectedGroup) tabMemory.current.set(activeProgram, { level: selectedLevel, groupId: selectedGroupId })
  }, [activeProgram, tabsReady, selectedLevel, selectedGroupId, selectedGroup])

  /** Switch tab in ONE URL change (program + its level + its group), so nothing of the previous program survives. */
  function switchProgram(programId: number) {
    if (programId === activeProgram) return
    const next = resolveSelection(allGroups, programId, availableLevels, tabMemory.current.get(programId))
    update({ program: programId, level: next.level, group: next.groupId })
  }

  function changeLevel(level: number) {
    // Changing the Level resets the group to the first one of that level (the settle effect picks it).
    update({ level, group: null })
  }

  const scopedGroups = levelGroups
  /** Changes with the program, level or group shown, so the sidebar and grid fade in once when the selection changes (not on every data refresh). */
  const selectionKey = `${activeProgram}:${selectedLevel}:${selectedGroup?.id ?? 'none'}`

  // The active tab's marker slides to the new tab instead of jumping (measured from the tab itself, so any label width works).
  const tabsNav = useRef<HTMLElement>(null)
  const [tabMark, setTabMark] = useState<{ x: number; w: number } | null>(null)
  useLayoutEffect(() => {
    const place = () => {
      const el = tabsNav.current?.querySelector<HTMLElement>('.tt-tab.on')
      setTabMark((m) => (el && (!m || m.x !== el.offsetLeft || m.w !== el.offsetWidth) ? { x: el.offsetLeft, w: el.offsetWidth } : m))
    }
    place()
    window.addEventListener('resize', place)
    return () => window.removeEventListener('resize', place)
  }, [activeProgram, tabs])

  // ── Reset on term change ─────────────────────────────────────────────────
  // Composition/placement/modal state that can't survive a term switch.
  useEffect(() => {
    setComposition(null)
    setPlacementSlot(null)
    setDetailSession(null)
    setMovingSession(null)
  }, [termId])

  // ── Drag & drop state ────────────────────────────────────────────────────
  const [draggingItem, setDraggingItem] = useState<UnscheduledItem | null>(null)
  const [movingSession, setMovingSession] = useState<Session | null>(null)
  /**
   * Set when a period accepted the drop (the browser sends `drop` before `dragend`). A drag that ends without one was
   * released outside the grid, over a period that cannot take it, or cancelled with Escape: nothing is placed and nothing
   * is sent, and every trace of the drag is cleared.
   */
  const dropAccepted = useRef(false)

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
    termId,
    level: selectedLevel,
    groups: allGroups,
    sections,
    programs,
    levelProgramIds: activeProgram !== null ? [activeProgram] : [],
    programHint: activeProgram,
    currentGroup: view === 'group' ? selectedGroup : null,
    ready: groupsLoaded && sectionsLoaded && programsLoaded && !!year,
    onCreated: (group, { levelWasUndivided }) => {
      // The group lists are already refreshed, so the new group exists here. It becomes the selected one (a level that had
      // none now schedules by group). Existing sessions are untouched: assign the group to them from the session's Assign groups.
      update({ group: group.id })
      toast.success(`Added ${group.displayName}${levelWasUndivided ? `. ${levelLabel(selectedLevel)} now schedules by group.` : '.'}`)
    },
    onFailed: (text) => toast.error(`Group not added: ${text}`),
  })
  /** Staff chosen for one card only; cleared once it is scheduled. The offering's defaults are never rewritten by this. */
  const [cardStaff, setCardStaff] = useState<Record<string, number[]>>({})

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
    // A session saved for the whole level (no groups yet) stays visible in a group its course covers, so groups can be assigned to it.
    const covering = new Set(offerings.filter((o) => selectedGroup !== null && offeringCoversGroup(o, selectedGroup)).map((o) => o.id))
    return selectedGroup !== null ? sessions.filter((x) => (x.groups.length === 0 ? covering.has(x.offeringId) : x.groups.some((g) => g.groupId === selectedGroup.id))) : []
  }, [sessions, view, scopedGroups, selectedGroup, offerings, selectedLevel, activeProgram])

  // ── Unscheduled cards ────────────────────────────────────────────────────
  // Re-derived whenever sessions change so the panel updates immediately after
  // a session is placed, moved, or removed — no manual state needed.
  const unscheduledItems = useMemo(() => {
    if (!term) return []
    let built: UnscheduledItem[] = []
    if (view === 'level') {
      built = buildLevelItems(offerings, sessions, scopedGroups, selectedLevel, activeProgram, term.maxPeriodsPerSession, lectureSplits)
    } else if (selectedGroup) {
      // The group's lectures come first. They are shared (one session serves every group that attends), so each card is
      // pre-filled with all the groups still waiting for it and can be narrowed in its details, exactly as in the level plan.
      const lectures = buildLevelItems(offerings, sessions, levelGroups, selectedLevel, activeProgram, term.maxPeriodsPerSession, lectureSplits)
        // A lecture of a split plan belongs to the groups of its batch: another batch's lecture is not this group's card.
        .filter((i) => { const o = offerings.find((x) => x.id === i.offeringId); return !!o && offeringCoversGroup(o, selectedGroup) && (!i.batch || i.groups.some((g) => g.id === selectedGroup.id)) })
      built = [...lectures, ...buildGroupItems(offerings, sessions, selectedGroup, term.maxPeriodsPerSession)]
    }
    return built.map((i) => withStaffChoice(i, offerings.find((o) => o.id === i.offeringId), cardStaff[i.key]))
  }, [offerings, sessions, term, view, scopedGroups, levelGroups, selectedGroup, selectedLevel, activeProgram, cardStaff, lectureSplits])
  // Why a group's list can be empty: no course reaches it through an audience (setup missing), or everything is scheduled.
  const coursesForGroup = view === 'group' && selectedGroup ? offerings.filter((o) => offeringCoversGroup(o, selectedGroup)).length : 0

  // ── Event handlers ────────────────────────────────────────────────────────

  function handleUcardDragStart(item: UnscheduledItem) {
    dropAccepted.current = false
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
      lectureBatchId: item.batch?.batchId ?? null,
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
      lectureBatchId: item.batch?.batchId ?? null,
    })
    setOpenCardKey(null)
  }

  /**
   * The drag of a card ended. After an accepted drop the placement dialog is on its way, so the composition stays (the dialog
   * needs it). Otherwise the drag is cancelled: composition, coloured periods, preview and dragging state all go, nothing was
   * saved and no request was made, so the next drag starts from a clean page.
   */
  function handleUcardDragEnd() {
    if (dropAccepted.current) setDraggingItem(null)
    else handlePlacementCancel()
    dropAccepted.current = false
  }

  function handleChipDragStart(session: Session) {
    dropAccepted.current = false
    setMovingSession(session)
  }

  /** Same for a session being moved: an accepted drop leaves the move to its dialog; anything else drops it, and the session stays where it was. */
  function handleChipDragEnd() {
    if (dropAccepted.current) setMovingSession(null)
    else handlePlacementCancel()
    dropAccepted.current = false
  }

  function handleCellDrop(
    day: TeachingDay,
    startPeriod: number,
    source: 'ucard' | 'chip',
    sessionId?: number,
  ) {
    dropAccepted.current = true   // only a period that allows the drop ever reaches here (see TimetableGridV2.onDragOver)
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

  function handlePlacementDone(placedGroupIds: number[] = []) {
    // Lecture Splitting: a lecture of the course may not include the group whose timetable is open, so say where the new session went.
    if (selectedGroup && composition?.lectureBatchId && placedGroupIds.length > 0 && !placedGroupIds.includes(selectedGroup.id)) {
      const names = placedGroupIds.map((id) => groupShortName(allGroups.find((g) => g.id === id)?.name ?? `#${id}`)).join(', ')
      toast.success(`Lecture scheduled for ${names}. It is not on ${selectedGroup.displayName}'s timetable; choose one of those groups in the Group filter to see it.`)
    }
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
  const dialogOpen = !!(placementSlot || detailSession || openCardKey || clearConfirm || addGroup.open || splitOpen)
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

  // ── Export (R-EXP-01): the timetable on screen, as a PDF or Word file ─────
  const [exporting, setExporting] = useState<ExportFormat | null>(null)

  // ── Header out of the way: hides the tabs, header and status strip so the grid gets the whole height. Remembered per browser. ──
  const [compact, setCompact] = useState(() => { try { return localStorage.getItem('tt.compactHeader') === '1' } catch { return false } })
  const [chromeMoving, setChromeMoving] = useState(false)
  const toggleCompact = () => {
    const next = !compact
    try { localStorage.setItem('tt.compactHeader', next ? '1' : '0') } catch { /* not remembered */ }
    setChromeMoving(true)
    window.setTimeout(() => setChromeMoving(false), 360)
    setCompact(next)
  }
  // What is on screen, in words: used by the export title and by the one-line summary shown while the header is hidden.
  const scopeLabel = [activeTab?.name, selectedLevel !== undefined ? levelLabel(selectedLevel) : null, selectedGroup ? `Group ${selectedGroup.name}` : null].filter(Boolean).join(' · ')

  // ── Narrowing the "To schedule" list: by kind of session and by a search. Only what is shown changes. ──
  const [cardType, setCardType] = useState<TypeFilter>('all')
  const [cardQuery, setCardQuery] = useState('')
  const regularItems = unscheduledItems.filter((i) => !(i.batch && i.isExtraSlot))
  const extraItems = unscheduledItems.filter((i) => i.batch && i.isExtraSlot)
  const typeCounts = countByType(regularItems)
  const filtering = cardType !== 'all' || cardQuery.trim() !== ''
  const shownItems = filterCards(regularItems, { type: cardType, query: cardQuery })
  const shownExtras = filterCards(extraItems, { type: cardType, query: cardQuery })
  async function doExport(format: ExportFormat) {
    if (!term || exporting) return
    setExporting(format)
    try {
      const name = await exportTimetable({ format, termLabel: term.label, viewLabel: scopeLabel, sessions: visibleSessions, showGroups: view === 'level' })
      toast.success(`Saved ${name}`)
    } catch (e) {
      toast.error(e instanceof Error ? `Could not export the timetable: ${e.message}` : 'Could not export the timetable.')
    } finally {
      setExporting(null)
    }
  }

  // Level and Group dropdown options. Groups come from the selected program and level only; a Level 3-4 group is listed
  // under its Department (and shows its Specialization), Level 1-2 groups have none.
  const levelOptions: FilterOption<number>[] = availableLevels.map((l) => ({ value: l, label: levelLabel(l) }))
  const groupOptions: FilterOption<number>[] = levelGroups.map((g) => ({
    value: g.id,
    label: groupChipLabel(g.displayName),
    hint: g.specializationName && g.specializationName !== g.name ? g.specializationName : undefined,
    section: g.sectionName ?? undefined,
  }))

  // Lecture Splitting: the plans of this program and level that no longer fit their groups, and the courses that can be split here.
  const plansHere = lectureSplits.filter((p) => p.programId === activeProgram && p.level === selectedLevel)
  const attentionPlans = plansHere.filter((p) => p.status === 'NeedsAttention')
  const splitCourses = offerings
    .filter((o) => activeProgram !== null && offeringAtLevel(o, selectedLevel, activeProgram))
    .map((o) => ({ offeringId: o.id, courseCode: o.courseCode, courseName: o.courseName }))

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
    <div className={`tt-page ${compact ? 'is-compact' : ''}`}>
      {/* The header blocks live in one container so hiding them can slide instead of jump. */}
      <div className={`tt-chrome ${compact ? 'is-closed' : ''} ${chromeMoving ? 'is-moving' : ''}`}>
        <div className="tt-chrome-inner">
      {/* ── Program tabs (like sheets in a workbook) ──────────────────────── */}
      <nav className="tt-tabs" role="tablist" aria-label="Program" ref={tabsNav}>
        {tabs.map((t) => (
          <button
            key={t.id}
            role="tab"
            id={`tt-tab-${t.id}`}
            aria-selected={t.id === activeProgram}
            tabIndex={t.id === activeProgram ? 0 : -1}
            className={`tt-tab ${t.id === activeProgram ? 'on' : ''}`}
            title={t.name}
            onClick={() => switchProgram(t.id)}
            onKeyDown={(e) => {
              const i = tabs.findIndex((x) => x.id === t.id)
              const to = e.key === 'ArrowRight' ? tabs[(i + 1) % tabs.length] : e.key === 'ArrowLeft' ? tabs[(i - 1 + tabs.length) % tabs.length] : null
              if (!to) return
              e.preventDefault()
              switchProgram(to.id)
              requestAnimationFrame(() => document.getElementById(`tt-tab-${to.id}`)?.focus())
            }}
          >
            <GraduationCap size={14} aria-hidden="true" />
            <span className="tt-tab-label">{t.label}</span>
            {t.label !== t.name && <span className="tt-tab-full">{t.name}</span>}
          </button>
        ))}
        {tabMark && <span className="tt-tab-ind" aria-hidden="true" style={{ transform: `translateX(${tabMark.x}px)`, width: tabMark.w }} />}
      </nav>

      {/* ── Top bar ──────────────────────────────────────────────────────── */}
      <header className="tt-topbar">
        {/* Row 1 — where you are, and the term-wide action */}
        <div className="tt-topbar-row">
          <div className="tt-title">
            <span className="tt-title-icon" aria-hidden="true"><CalendarDays size={17} /></span>
            <h1 className="tt-title-text">Timetable</h1>
            <span className="tt-term-pill" title="Academic term">{term.label}</span>
          </div>

          <div className="tt-topbar-spacer" />

          <div className="tt-topbar-actions" aria-label="Timetable actions">
            <button
              type="button"
              id="tt-import-excel"
              className="tt-action"
              aria-label={EXCEL_IMPORT_ENABLED ? 'Import timetable from Excel' : 'Import timetable from Excel (Coming soon)'}
              disabled={!EXCEL_IMPORT_ENABLED}
              onClick={() => { if (EXCEL_IMPORT_ENABLED) setExcelImportOpen(true) }}
              title={EXCEL_IMPORT_ENABLED ? 'Import a 2-sheet Excel (.xlsx) timetable into this term' : 'Coming soon — Excel timetable import is temporarily disabled'}
            >
              <FileSpreadsheet size={14} /> <span>Import Excel</span>
              {!EXCEL_IMPORT_ENABLED && <em className="tt-soon-pill">Coming soon</em>}
            </button>
            <button
              type="button"
              id="tt-export-pdf"
              className="tt-action"
              aria-label="Export timetable as PDF"
              disabled={visibleSessions.length === 0 || exporting !== null}
              onClick={() => void doExport('pdf')}
              title={visibleSessions.length === 0 ? 'Nothing to export yet' : 'Download the timetable on screen as a PDF'}
            >
              <FileDown size={14} /> <span>{exporting === 'pdf' ? 'Exporting…' : 'PDF'}</span>
            </button>
            <button
              type="button"
              id="tt-export-word"
              className="tt-action"
              aria-label="Export timetable as Word"
              disabled={visibleSessions.length === 0 || exporting !== null}
              onClick={() => void doExport('docx')}
              title={visibleSessions.length === 0 ? 'Nothing to export yet' : 'Download the timetable on screen as a Word document'}
            >
              <FileText size={14} /> <span>{exporting === 'docx' ? 'Exporting…' : 'Word'}</span>
            </button>
            <button
              id="tt-clear-btn"
              className="tt-action tt-action-danger"
              aria-label="Clear timetable"
              disabled={sessions.length === 0}
              onClick={() => setClearConfirm(true)}
              title={sessions.length === 0 ? 'No sessions to clear' : 'Remove all sessions of this term, in every program'}
            >
              <Trash2 size={14} /> <span>Clear timetable</span>
            </button>
          </div>
        </div>

        {/* Row 2 — what is shown: one filter bar (Level | Group) and Add group beside it */}
        <div className="tt-topbar-row tt-topbar-sub">
          <div className="tt-filterbar" role="group" aria-label="Timetable filters">
            <FilterSelect
              id="tt-level-select"
              label="Level"
              showLabel={false}
              icon={<Layers size={15} />}
              value={selectedLevel}
              options={levelOptions}
              onChange={changeLevel}
            />
            <span className="tt-filter-divider" aria-hidden="true" />
            {levelGroups.length > 0 ? (
              <FilterSelect
                id="tt-group-select"
                label="Group"
                icon={<Users size={15} />}
                value={selectedGroup?.id ?? null}
                options={groupOptions}
                onChange={(id) => update({ group: id })}
              />
            ) : (
              <span className="tt-filter-note">{tabsReady ? `No groups in ${activeTab?.name ?? 'this program'} at ${levelLabel(selectedLevel)}` : 'Loading…'}</span>
            )}
          </div>

          <button
            type="button"
            id="tt-split-btn"
            className="tt-addgroup tt-split-btn"
            disabled={activeProgram === null || !term}
            onClick={() => setSplitOpen({ offeringId: null })}
            title={`Divide a course's lecture audience into separate lectures for ${activeTab?.name ?? 'this program'}, ${levelLabel(selectedLevel)}, and schedule each one on its own`}
          >
            <Scissors size={14} aria-hidden="true" /> Lecture Splitting
            {attentionPlans.length > 0 && <span className="tt-split-badge" title={`${attentionPlans.length} lecture split${attentionPlans.length === 1 ? '' : 's'} need attention`}>{attentionPlans.length}</span>}
          </button>

          <span className="tt-addgroup-wrap">
            <AddGroupButton
              ctl={addGroup}
              label={`Add the next group to ${levelLabel(selectedLevel)} of ${year?.label ?? 'this year'}, without leaving the timetable`}
            />
            <AddGroupPopover ctl={addGroup} year={year?.label ?? ''} level={selectedLevel} />
          </span>
        </div>
      </header>

      {noGroups && !noGroupsDismissed && (
        <div className="tt-banner" role="status">
          <Info size={14} />
          <span>
            <strong>No groups in {year?.label} yet.</strong> Each level is scheduled as one cohort for now: lectures, tutorials and labs all work. Add groups under{' '}
            <Link to="/structure" style={{ color: 'var(--accent)' }}>Academic structure</Link>.
          </span>
          <button className="btn btn-sm" disabled={addGroup.disabled || addGroup.pending} onClick={addGroup.run}><Plus size={13} /> Add group</button>
          <button className="icon-btn" aria-label="Dismiss" title="Dismiss" onClick={dismissNoGroups}><X size={14} /></button>
        </div>
      )}

      {/* ── Status bar ───────────────────────────────────────────────────── */}
      <div className="tt-statusbar">
        <span className="tt-statusbar-stat">
          <strong>{total}</strong> session{total !== 1 ? 's' : ''}
          {view === 'group' && selectedGroup && <span className="faint"> · {selectedGroup.displayName}</span>}
          {view === 'level' && (
            <span className="faint"> · whole Level {selectedLevel}{activeTab ? ` · ${activeTab.name}` : ''}</span>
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

        </div>
      </div>

      {/* ── Body ─────────────────────────────────────────────────────────── */}
      <div className="tt-body">
        {/* ── Left: unscheduled panel ───────────────────────────────────── */}
        <aside className="tt-sidebar">
          <div className="tt-sidebar-head">
            <div className="tt-sidebar-head-row">
              <span className="tt-sidebar-title">
                To schedule
                {regularItems.length > 0 && (
                  <span className="tt-sidebar-count">{filtering ? `${shownItems.length} of ${regularItems.length}` : regularItems.length}</span>
                )}
              </span>
            </div>
            <p className="faint" style={{ fontSize: 11 }}>
              Drag a card onto the timetable to schedule it.
            </p>
            {unscheduledItems.length > 0 && (
              <div className="tt-cardfilter">
                <div className="tt-cardfilter-types" role="group" aria-label="Show">
                  {(['all', 'Lecture', 'Tutorial', 'Lab'] as const).map((t) => (
                    <button
                      key={t} type="button" className={`tt-cardfilter-type ${cardType === t ? 'is-on' : ''}`} aria-pressed={cardType === t}
                      onClick={() => setCardType(t)}
                    >
                      {TYPE_FILTER_LABEL[t]} <span className="tt-cardfilter-n">{typeCounts[t]}</span>
                    </button>
                  ))}
                </div>
                <label className="tt-cardfilter-search">
                  <Search size={13} aria-hidden="true" />
                  <input
                    type="search" value={cardQuery} placeholder="Search course, teacher or group…" aria-label="Search the cards to schedule"
                    onChange={(e) => setCardQuery(e.target.value)}
                    onKeyDown={(e) => { if (e.key === 'Escape' && cardQuery) { e.stopPropagation(); setCardQuery('') } }}
                  />
                  {cardQuery && <button type="button" className="tt-cardfilter-clear" aria-label="Clear the search" onClick={() => setCardQuery('')}><X size={12} /></button>}
                </label>
              </div>
            )}
          </div>

          <div className="tt-sidebar-body tt-fade" key={selectionKey}>
            {attentionPlans.length > 0 && (
              <div className="tt-split-notices" role="status">
                {attentionPlans.map((p) => {
                  const o = offerings.find((x) => x.id === p.offeringId)
                  const nameOf = (id: number) => groupShortName(allGroups.find((g) => g.id === id)?.name ?? `#${id}`)
                  return (
                    <div key={p.planId} className="tt-split-notice">
                      <TriangleAlert size={14} aria-hidden="true" />
                      <div>
                        <strong>{o?.courseCode ?? 'A course'}: lecture split needs attention.</strong>{' '}
                        {p.unassignedGroupIds.length > 0 && <>Not in any lecture: {p.unassignedGroupIds.map(nameOf).join(', ')}. </>}
                        {p.ineligibleGroupIds.length > 0 && <>No longer eligible: {p.ineligibleGroupIds.map(nameOf).join(', ')}. </>}
                        <br />
                        <button className="btn btn-sm" onClick={() => setSplitOpen({ offeringId: p.offeringId })}><Scissors size={12} /> Edit the distribution</button>
                      </div>
                    </div>
                  )
                })}
              </div>
            )}
            {unscheduledItems.length === 0 && (
              <div className="tt-sidebar-empty">
                <CalendarDays size={28} />
                <span>
                  {view === 'level'
                    ? 'Every lecture at this level is scheduled, or no course is offered at this level yet.'
                    : coursesForGroup === 0
                    ? 'No course is offered to this group yet. Tutorials and labs come from each course’s audience.'
                    : 'Everything for this group is scheduled.'}
                </span>
                {(view === 'level' || coursesForGroup === 0) && (
                  <Link to="/courses" className="small" style={{ color: 'var(--accent)' }}>
                    {view === 'group' ? 'Set the audience in Courses & teaching →' : 'Set up courses & teaching →'}
                  </Link>
                )}
              </div>
            )}
            {filtering && unscheduledItems.length > 0 && shownItems.length === 0 && shownExtras.length === 0 && (
              <div className="tt-sidebar-empty">
                <Search size={26} />
                <span>Nothing matches{cardQuery.trim() ? ` “${cardQuery.trim()}”` : ''}{cardType !== 'all' ? ` in ${TYPE_FILTER_LABEL[cardType]}s` : ''}.</span>
                <button type="button" className="btn btn-sm" onClick={() => { setCardType('all'); setCardQuery('') }}>Show everything</button>
              </div>
            )}
            {shownItems.map((item) => (
              <UnscheduledCard
                key={item.key}
                item={item}
                isDragging={draggingItem?.key === item.key}
                hideGroups={view === 'group' && item.type !== 'Lecture'}
                onDragStart={handleUcardDragStart}
                onDragEnd={handleUcardDragEnd}
                onClick={(item) => setOpenCardKey(item.key)}   // look and edit only: placing is the separate "Schedule" button
              />
            ))}
            {/* A lecture that is already scheduled can meet again in the week: its additional-slot cards wait here, out of the way. */}
            {shownExtras.length > 0 && (
              <details className="tt-extras">
                <summary>Additional weekly slots ({shownExtras.length})</summary>
                <div className="tt-extras-list">
                  {shownExtras.map((item) => (
                    <UnscheduledCard
                      key={item.key}
                      item={item}
                      isDragging={draggingItem?.key === item.key}
                      hideGroups={false}
                      onDragStart={handleUcardDragStart}
                      onDragEnd={handleUcardDragEnd}
                      onClick={(item) => setOpenCardKey(item.key)}
                    />
                  ))}
                </div>
              </details>
            )}
          </div>
        </aside>

        {/* ── Right: timetable area ──────────────────────────────────────── */}
        <main className="tt-main">
          {/* Status strip: always present at a fixed height so the grid never moves when a drag starts (a bar that
              appeared on dragstart used to push every cell ~70px down from under the pointer). */}
          <div className={`tt-hint-bar ${showHint && !placementSlot ? 'active' : 'idle'}`}>
            <button
              type="button" id="tt-compact-btn" className={`tt-compact-btn ${compact ? 'is-closed' : ''}`} aria-pressed={compact} onClick={toggleCompact}
              aria-label={compact ? 'Show the header' : 'Hide the header to give the timetable more room'}
              title={compact ? 'Show the tabs, filters and actions again' : 'Hide the tabs, filters and actions: more room for the timetable'}
            >
              <ChevronsUp size={15} aria-hidden="true" />
            </button>
            {compact && (
              <span className="tt-compact-summary" title={scopeLabel}>
                <strong>{scopeLabel || 'Timetable'}</strong> · {total} session{total !== 1 ? 's' : ''}
                {flagged > 0 && <> · <em>{flagged} need attention</em></>}
              </span>
            )}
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
                : compact ? '' : 'Drag a card to a period to schedule it, or drag a session to move it.'}
            </span>
            {/* Availability legend: always shown, on the same row as the hint */}
            <div className="tt-legend tt-legend-inline">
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
            {showHint && !placementSlot && (
              <button className="icon-btn" onClick={handlePlacementCancel} title="Cancel">
                <X size={14} />
              </button>
            )}
          </div>

          {/* Timetable grid */}
          <div className="tt-grid-wrap">
            <div className="tt-fade" key={selectionKey}>
            {timetable.isLoading ? (
              <Spinner label="Loading timetable…" />
            ) : (
              <TimetableGridV2
                sessions={visibleSessions}
                slots={slots}
                preview={activeComposition ? { label: `${offerings.find((o) => o.id === activeComposition.offeringId)?.courseCode ?? ''} · ${activeComposition.type}` } : null}
                periodCount={activeComposition?.periodCount ?? 1}
                draggingSessionId={movingSession?.id ?? null}
                selectedSessionId={detailSession?.id ?? null}
                onCellDrop={handleCellDrop}
                onChipDragStart={handleChipDragStart}
                onChipDragEnd={handleChipDragEnd}
                onChipClick={handleChipClick}
                onCellRejected={(text) => toast.error(text)}
              />
            )}
            </div>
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
          plans={lectureSplits}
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

      {splitOpen && activeProgram !== null && (
        <LectureSplitDialog
          termId={term.id}
          termLabel={term.label}
          programId={activeProgram}
          programName={activeTab?.name ?? 'This program'}
          level={selectedLevel}
          courses={splitCourses}
          plans={lectureSplits}
          initialOfferingId={splitOpen.offeringId}
          onClose={() => setSplitOpen(null)}
        />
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
            <p style={{ fontSize: 13, lineHeight: 1.5 }}>
              It clears the timetable of <strong>every program{tabs.length > 1 ? ` (${tabs.map((t) => t.label).join(' and ')})` : ''}</strong>,
              not only the {activeTab?.label ?? 'selected'} tab you are looking at.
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

      {EXCEL_IMPORT_ENABLED && excelImportOpen && (
        <ExcelTimetableImportDialog term={term} onClose={() => setExcelImportOpen(false)} />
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
  plans,
  onClose,
  onDone,
}: {
  termId: number
  composition: Composition
  slot: { day: TeachingDay; startPeriod: number }
  groups: Group[]
  offerings: Offering[]
  plans: LectureSplitSummary[]
  onClose: () => void
  onDone: (placedGroupIds: number[]) => void
}) {
  const client = useQueryClient()
  const [room, setRoom] = useState(() => roomChoiceFrom(composition.current))
  const roomId = roomIdOf(room)
  const [staffIds, setStaffIds] = useState<number[]>(composition.offeringStaffIds)
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<unknown>(null)
  const [rejected, setRejected] = useState<SchedulingIssue[]>([])

  // Lecture Splitting: a NEW session of a lecture starts with that lecture's planned groups; the scheduler may adjust who actually
  // attends here (the plan stays as it is, and the difference is shown). The server re-checks every group.
  const lecturePlan = composition.lectureBatchId && !composition.sessionId ? plans.find((p) => p.batches.some((b) => b.id === composition.lectureBatchId)) : undefined
  const lectureBatch = lecturePlan?.batches.find((b) => b.id === composition.lectureBatchId)
  const [actualGroupIds, setActualGroupIds] = useState<number[]>(() => composition.groups.map((g) => g.groupId))
  const lectureOffering = offerings.find((o) => o.id === composition.offeringId)
  const lectureChoices = useMemo(
    () => (lecturePlan && lectureOffering
      ? orderGroups(groups.filter((g) => !g.isArchived && g.programId === lecturePlan.programId && g.level === lecturePlan.level && offeringCoversGroup(lectureOffering, g)))
      : []),
    [lecturePlan, lectureOffering, groups],
  )
  const plannedSet = new Set(lectureBatch?.groupIds ?? [])
  const addedGroups = actualGroupIds.filter((id) => !plannedSet.has(id))
  const missingGroups = (lectureBatch?.groupIds ?? []).filter((id) => !actualGroupIds.includes(id))
  const effectiveComposition: Composition = lectureBatch
    ? { ...composition, groups: actualGroupIds.map((groupId) => ({ groupId, participation: 'Whole' as const, partStudentCount: null })) }
    : composition

  const draft = toDraft(effectiveComposition, slot, roomId, staffIds, roomStatusOf(room))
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
    !check.isFetching &&
    (!lectureBatch || actualGroupIds.length > 0)

  const groupNames = effectiveComposition.groups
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
      onDone(draft.groups.map((g) => g.groupId))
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

      {/* Lecture Splitting: who actually attends this lecture (starts with the planned groups) */}
      {lectureBatch && lecturePlan && (
        <section className="stack-sm">
          <h3 className="row"><Users size={15} /> Groups attending · {lectureBatch.displayLabel}</h3>
          <span className="faint">
            Planned for this lecture: <strong>{groupsLabel(lectureChoices.map((g) => ({ id: g.id, name: g.name })), lectureBatch.groupIds)}</strong>.
            {' '}Adjust only if this session should be attended by different groups; the plan itself stays as it is.
          </span>
          <div className="pp-groups" role="group" aria-label="Groups attending this lecture">
            {lectureChoices.map((g) => {
              const on = actualGroupIds.includes(g.id)
              return (
                <button
                  key={g.id}
                  type="button"
                  className={`pp-group ${on ? 'on' : ''} ${plannedSet.has(g.id) ? 'planned' : ''}`}
                  aria-pressed={on}
                  title={`${g.displayName}${plannedSet.has(g.id) ? ' (planned for this lecture)' : ' (planned for another lecture)'}`}
                  onClick={() => setActualGroupIds((ids) => (ids.includes(g.id) ? ids.filter((x) => x !== g.id) : [...ids, g.id]))}
                >
                  {on && <Check size={11} aria-hidden="true" />}{groupShortName(g.name)}
                </button>
              )
            })}
          </div>
          {addedGroups.length === 0 && missingGroups.length === 0 ? (
            <div className="notice notice-info"><Check size={15} /><span>Matches Plan: these are exactly the planned groups.</span></div>
          ) : (
            <div className="notice notice-warn">
              <TriangleAlert size={15} />
              <span>
                <strong>Differs from Plan.</strong>
                {addedGroups.length > 0 && <> Also attending: {addedGroups.map((id) => groupShortName(groups.find((g) => g.id === id)?.name ?? `#${id}`)).join(', ')}.</>}
                {missingGroups.length > 0 && <> Planned but not attending: {missingGroups.map((id) => groupShortName(groups.find((g) => g.id === id)?.name ?? `#${id}`)).join(', ')}.</>}
                {' '}The session is still linked to {lectureBatch.displayLabel}.
              </span>
            </div>
          )}
          {actualGroupIds.length === 0 && <div className="notice notice-bad"><CircleAlert size={15} /><span>A lecture of a split needs at least one group.</span></div>}
        </section>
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
                  <AvailabilityBadge staff={s} compact />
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


