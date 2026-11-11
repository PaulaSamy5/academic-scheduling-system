import type { Offering, Participation, RoomAssignment, Session, SessionDraft, SessionGroupInput, SessionType, TeachingDay } from '../../api/types'
import { canTeach, periodsFor } from '../../api/types'
import { draftRoomFields } from '../../api/roomStatus'

/** What the scheduler is composing in the left panel before dropping it on the timetable. */
export interface Composition {
  /** Set when an existing session is being edited instead of a new one being created. */
  sessionId?: number
  offeringId: number
  type: SessionType
  periodCount: number
  isOnline: boolean
  groups: SessionGroupInput[]
  splitLabel: string
  offeringStaffIds: number[]
  /** Lecture Splitting: the lecture (batch) a NEW session is created for. Left out on edits, so a saved session keeps its link. */
  lectureBatchId?: number | null
  /** The existing session's time/room (edit mode), so "keep current time" is possible. */
  current?: { day: TeachingDay; startPeriod: number; roomId: number | null; roomStatus: RoomAssignment }
}

/**
 * The Offering is the normal source of a session's staff. When the session's groups are known and someone on the offering is
 * responsible for them (R-STF-19: a TA's group, a Doctor's groups) those people ARE the staff: no guessing and no picking. Otherwise a
 * Lecture starts with the Primary Doctor (R-STF-13), or the only doctor if there is just one; a Tutorial or Lab starts with the
 * offering's only TA. With several to choose from there is no default and the scheduler picks (it is never guessed).
 */
export function defaultStaffFor(offering: Offering, type: SessionType, groupIds: readonly number[] = []): number[] {
  // R-STF-18: a TA entered for Labs is not the default for a Tutorial, and the other way round. (An offering that did not send
  // components, or an entry with none, counts as teaching everything its role can, which is how it always behaved.)
  const eligible = offering.staff.filter((s) => s.isActive && canTeach(s.role, type) && (!s.components?.length || s.components.includes(type)))
  const linked = groupIds.length ? eligible.filter((s) => s.groupIds?.some((id) => groupIds.includes(id))) : []
  if (linked.length) return linked.map((s) => s.id)
  if (type === 'Lecture') {
    const primary = eligible.find((s) => s.isPrimaryDoctor)
    if (primary) return [primary.id]
  }
  return eligible.length === 1 ? [eligible[0].id] : []
}

export function newComposition(offering: Offering): Composition {
  return {
    offeringId: offering.id,
    type: 'Lecture',
    periodCount: periodsFor('Lecture', offering.lecturePeriods),
    isOnline: false,
    groups: [],
    splitLabel: '',
    offeringStaffIds: defaultStaffFor(offering, 'Lecture'),
  }
}

export function compositionFromSession(session: Session): Composition {
  return {
    sessionId: session.id,
    offeringId: session.offeringId,
    type: session.type,
    periodCount: session.periodCount,
    isOnline: session.isOnline,
    groups: session.groups.map((g) => ({ groupId: g.groupId, participation: g.participation, partStudentCount: g.partStudentCount })),
    splitLabel: session.splitLabel ?? '',
    offeringStaffIds: session.staff.map((s) => s.offeringStaffId),
    current: { day: session.day, startPeriod: session.startPeriod, roomId: session.roomId, roomStatus: session.roomStatus ?? 'Confirmed' },
  }
}

/** Keeps only staff whose role can teach the chosen type (R-STF-07), re-adding the Primary Doctor for lectures. */
export function withType(c: Composition, offering: Offering, type: SessionType): Composition {
  const kept = c.offeringStaffIds.filter((id) => {
    const s = offering.staff.find((x) => x.id === id)
    return s && canTeach(s.role, type)
  })
  // R-SES-12: the length follows the type (lab 2, tutorial 1, lecture as set on the course).
  return { ...c, type, periodCount: periodsFor(type, offering.lecturePeriods), offeringStaffIds: kept.length ? kept : defaultStaffFor(offering, type, c.groups.map((g) => g.groupId)) }
}

export function toDraft(
  c: Composition,
  slot?: { day: TeachingDay; startPeriod: number },
  roomId: number | null = null,
  offeringStaffIds: number[] = c.offeringStaffIds,
  roomStatus: RoomAssignment = 'Confirmed',
): SessionDraft {
  return {
    offeringId: c.offeringId,
    type: c.type,
    isOnline: c.isOnline,
    day: slot?.day ?? null,
    startPeriod: slot?.startPeriod ?? null,
    periodCount: c.periodCount,
    ...draftRoomFields(c.isOnline, roomId, roomStatus),
    lectureBatchId: c.lectureBatchId ?? null,
    splitLabel: c.groups.some((g) => g.participation === 'Part') ? c.splitLabel.trim() || null : null,
    groups: c.groups.map((g) => ({
      groupId: g.groupId,
      participation: g.participation,
      partStudentCount: g.participation === 'Part' ? g.partStudentCount : null,
    })),
    offeringStaffIds,
  }
}

/** R-SES-11 (amended): any session can be placed before it has groups (a level not divided into groups is one cohort). */
export const isReady = (c: Composition | null): c is Composition => !!c && c.periodCount >= 1

export const participationLabel = (p: Participation) => (p === 'Whole' ? 'Whole group' : 'Part (split)')

/** Which sessions the timetable shows. */
export type Lens =
  | { kind: 'all' }
  | { kind: 'composing' }
  | { kind: 'group'; id: number }
  | { kind: 'staff'; id: number }
  | { kind: 'room'; id: number }

export function sessionMatchesLens(s: Session, lens: Lens, composingGroupIds: number[]): boolean {
  switch (lens.kind) {
    case 'all':
      return true
    case 'composing':
      return s.groups.some((g) => composingGroupIds.includes(g.groupId))
    case 'group':
      return s.groups.some((g) => g.groupId === lens.id)
    case 'staff':
      return s.staff.some((x) => x.staffId === lens.id)
    case 'room':
      return s.roomId === lens.id
  }
}
