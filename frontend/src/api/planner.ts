import type { SchedulingIssue, SessionType, StaffRole, TeachingDay } from './types.ts'
import { DAYS } from './types.ts'

/**
 * The planner chat as the screen sees it. Everything here is pure (no network, no React) so the rules of the screen can be tested on
 * their own. The server owns every rule; this file only describes the data, groups it for display and finds what changed.
 */

// ── what the server sends and takes ──────────────────────────────────────────

export interface PlannerScope { programIds: number[]; levels: number[]; offeringIds: number[]; includeScheduled: boolean; includeUnscheduled: boolean }

export interface Placement { key: string; day: TeachingDay; startPeriod: number; roomId: number | null }

export interface PlannerGroup { groupId: number; name: string; displayName: string; programId: number | null; level: number | null; specializationId: number | null }
export interface PlannerStaff { staffId: number; offeringStaffId: number; name: string; role: StaffRole }
export interface PlannerRoom { id: number; code: string; type: 'Lecture' | 'Lab' }

export interface PlannerUnit {
  key: string
  sessionId: number | null
  isNew: boolean
  offeringId: number
  courseId: number
  courseCode: string
  courseName: string
  type: SessionType
  periodCount: number
  isOnline: boolean
  groups: PlannerGroup[]
  staff: PlannerStaff[]
  lectureBatchId: number | null
  batchLabel: string | null
  plannedGroupIds: number[] | null
  current: Placement | null
}

/** One group's week as the college rules set it: its weekly holiday (Saturday or Thursday), Level 4's extra holiday, and so its study days. */
export interface GroupDays {
  groupId: number
  name: string
  programId: number | null
  level: number | null
  weekend: TeachingDay
  extraOff: TeachingDay | null
  offDays: TeachingDay[]
  workingDays: TeachingDay[]
}

export interface StaffDays { staffId: number; name: string; role: StaffRole; usedDays: TeachingDay[]; freeDays: TeachingDay[]; periods: number }
export interface UnscheduledUnit { key: string; title: string; reasons: string[] }

/** One request of the administrator, kept so every regeneration repeats it. The server fills the fields it needs; the screen only passes it back. */
export interface ChatDirective {
  id: string
  kind: string
  text: string
  staffId?: number | null
  staffName?: string | null
  role?: StaffRole | null
  day?: TeachingDay | null
  level?: number | null
  programId?: number | null
  programName?: string | null
  groupId?: number | null
  groupName?: string | null
  count?: number | null
  type?: SessionType | null
  subject?: string
}

export interface ChatOption { value: string; label: string }
export interface ChatQuestion { kind: string; text: string; options: ChatOption[]; data: Record<string, string> }
export interface ChatChange { key: string; title: string; from: Placement | null; to: Placement }
export interface RequestNote { id: string; text: string }

export interface ChatPlan {
  units: PlannerUnit[]
  rooms: PlannerRoom[]
  placements: Placement[]
  unscheduled: UnscheduledUnit[]
  groupDays: GroupDays[]
  staffDays: StaffDays[]
}

export type ChatOutcome = 'generated' | 'applied' | 'question' | 'rejected' | 'info' | 'undo'

export interface ChatResponse {
  outcome: ChatOutcome
  reply: string
  notes: string[]
  question: ChatQuestion | null
  directives: ChatDirective[]
  requests: RequestNote[]
  plan: ChatPlan | null
  changes: ChatChange[]
}

export interface PlannerValidation {
  isValid: boolean
  conflicts: number
  warnings: number
  units: { key: string; issues: SchedulingIssue[] }[]
  planIssues: string[]
  missingKeys: string[]
  unknownKeys: string[]
}

export interface PlannerApplied { updated: number; created: number; unchanged: number; notPlaced: number }
export interface PlanDraftSummary { id: number; termId: number; name: string; createdBy: string | null; createdAtUtc: string; updatedAtUtc: string }

export type Role = 'user' | 'agent'
export interface Message {
  id: number
  role: Role
  text: string
  notes?: string[]
  changes?: ChatChange[]
  question?: ChatQuestion | null
  outcome?: ChatOutcome
}

/** A moment of the conversation that "undo" goes back to. */
export interface Snapshot { plan: ChatPlan | null; working: Placement[]; directives: ChatDirective[]; requests: RequestNote[] }

/** The whole saved state of a draft. */
export interface DraftPayload {
  scope: PlannerScope
  plan: ChatPlan
  working: Placement[]
  directives: ChatDirective[]
  requests: RequestNote[]
  history: Snapshot[]
  messages: Message[]
}

export interface PlanDraft extends PlanDraftSummary { payload: DraftPayload }

export const emptyScope = (): PlannerScope => ({ programIds: [], levels: [], offeringIds: [], includeScheduled: true, includeUnscheduled: true })

// ── the board ────────────────────────────────────────────────────────────────

export type ViewKind = 'group' | 'teacher'
export interface BoardView { kind: ViewKind; id: number | null }

export const placementMap = (placements: readonly Placement[]): Map<string, Placement> => new Map(placements.map((p) => [p.key, p]))

export function unitInView(unit: PlannerUnit, view: BoardView): boolean {
  if (view.id === null) return true
  return view.kind === 'group' ? unit.groups.some((g) => g.groupId === view.id) : unit.staff.some((s) => s.staffId === view.id)
}

export interface ViewOption { id: number; label: string; programId?: number | null; level?: number | null }

/** The groups (with their program and level) or the teachers of a plan, each once, in a stable order. */
export function viewOptions(kind: ViewKind, units: readonly PlannerUnit[]): ViewOption[] {
  const byId = new Map<number, ViewOption>()
  if (kind === 'group') for (const u of units) for (const g of u.groups) byId.set(g.groupId, { id: g.groupId, label: g.displayName, programId: g.programId, level: g.level })
  else for (const u of units) for (const s of u.staff) byId.set(s.staffId, { id: s.staffId, label: s.name })
  return [...byId.values()].sort((a, b) => a.label.localeCompare(b.label, undefined, { numeric: true }))
}

export interface BoardCell { unit: PlannerUnit; placement: Placement }

/** The cards a board shows, keyed by "Day|start period": a card sits in the cell where it starts and spans its length. */
export function boardCells(units: readonly PlannerUnit[], placements: readonly Placement[], view: BoardView): Map<string, BoardCell[]> {
  const byKey = placementMap(placements)
  const cells = new Map<string, BoardCell[]>()
  for (const unit of units) {
    const placement = byKey.get(unit.key)
    if (!placement || !unitInView(unit, view)) continue
    const id = `${placement.day}|${placement.startPeriod}`
    cells.set(id, [...(cells.get(id) ?? []), { unit, placement }])
  }

  return cells
}

/** The same unit moved to another day and start period (the room stays; the server decides whether it still fits). */
export function moveTo(placements: readonly Placement[], key: string, day: TeachingDay, startPeriod: number, roomId?: number | null): Placement[] {
  return placements.map((p) => (p.key === key ? { ...p, day, startPeriod, roomId: roomId === undefined ? p.roomId : roomId } : p))
}

export const fits = (unit: Pick<PlannerUnit, 'periodCount'>, startPeriod: number, periods = 7): boolean => startPeriod >= 1 && startPeriod + unit.periodCount - 1 <= periods

/** Keys whose day, start period or room differ from a reference arrangement. */
export function changedKeys(reference: readonly Placement[], working: readonly Placement[]): string[] {
  const before = placementMap(reference)
  return working.filter((p) => {
    const was = before.get(p.key)
    return !was || was.day !== p.day || was.startPeriod !== p.startPeriod || was.roomId !== p.roomId
  }).map((p) => p.key)
}

/** Rooms a session may be moved to: labs in lab rooms, everything else in lecture rooms (the college's room rule). */
export const roomsFor = (unit: PlannerUnit, rooms: readonly PlannerRoom[]): PlannerRoom[] =>
  unit.isOnline ? [] : rooms.filter((r) => (unit.type === 'Lab') === (r.type === 'Lab'))

export function issuesByKey(validation: PlannerValidation | null): Map<string, SchedulingIssue[]> {
  return new Map((validation?.units ?? []).map((u) => [u.key, u.issues]))
}

export const worstSeverity = (issues: readonly SchedulingIssue[] | undefined): 'Conflict' | 'Warning' | null =>
  !issues || issues.length === 0 ? null : issues.some((i) => i.severity === 'Conflict') ? 'Conflict' : issues.some((i) => i.severity === 'Warning') ? 'Warning' : null

/** What a group's week looks like on screen: how a day should be shown on its board (a holiday, the extra holiday, or a working day). */
export type DayState = 'working' | 'weekend' | 'extra'

export function dayState(info: GroupDays | undefined, day: TeachingDay): DayState {
  if (!info) return 'working'
  if (info.extraOff === day) return 'extra'
  return info.offDays.includes(day) ? 'weekend' : 'working'
}

/** The days a teacher has no session at all in a set of placements (a day with any lecture, section or lab is not free). */
export function freeDaysOf(units: readonly PlannerUnit[], placements: readonly Placement[], staffId: number): TeachingDay[] {
  const byKey = placementMap(placements)
  const used = new Set(units.filter((u) => u.staff.some((s) => s.staffId === staffId)).map((u) => byKey.get(u.key)?.day).filter((d): d is TeachingDay => !!d))
  return DAYS.filter((d) => !used.has(d))
}

/** The days a group has any session on, in week order. Every kind of session counts. */
export function daysOfGroup(units: readonly PlannerUnit[], placements: readonly Placement[], groupId: number): TeachingDay[] {
  const byKey = placementMap(placements)
  const used = new Set(units.filter((u) => u.groups.some((g) => g.groupId === groupId)).map((u) => byKey.get(u.key)?.day).filter((d): d is TeachingDay => !!d))
  return DAYS.filter((d) => used.has(d))
}

export const unitLabel = (u: PlannerUnit): string => `${u.courseCode} ${u.type}${u.batchLabel ? ` · ${u.batchLabel}` : ''}`

/** A group's short name for a card: "A · Business Technology · L1" -> "A". */
export const groupShort = (displayName: string): string => displayName.split(' · ')[0].trim() || displayName

/** "A, B, C · Business Technology · L1": the program and level are said once when every group shares them. */
export function groupsText(unit: Pick<PlannerUnit, 'groups'>, wholeLevel: string): string {
  if (unit.groups.length === 0) return wholeLevel
  const tails = new Set(unit.groups.map((g) => g.displayName.split(' · ').slice(1).join(' · ')))
  const names = unit.groups.map((g) => groupShort(g.displayName)).join(', ')
  return tails.size === 1 && [...tails][0] ? `${names} · ${[...tails][0]}` : unit.groups.map((g) => g.displayName).join(', ')
}

/** The sessions the apply dialog lists: new ones, and moved ones with where they were. Nothing else changes. */
export function applySummary(units: readonly PlannerUnit[], working: readonly Placement[]): { created: PlannerUnit[]; moved: { unit: PlannerUnit; from: Placement; to: Placement }[] } {
  const byKey = placementMap(working)
  const created: PlannerUnit[] = []
  const moved: { unit: PlannerUnit; from: Placement; to: Placement }[] = []
  for (const u of units) {
    const to = byKey.get(u.key)
    if (!to) continue
    if (u.isNew) created.push(u)
    else if (u.current && (u.current.day !== to.day || u.current.startPeriod !== to.startPeriod || u.current.roomId !== to.roomId)) moved.push({ unit: u, from: u.current, to })
  }

  return { created, moved }
}

/** Does this text read as Arabic (so the input and the bubble pick the right direction)? */
export const isArabic = (s: string): boolean => /[؀-ۿ]/.test(s)
