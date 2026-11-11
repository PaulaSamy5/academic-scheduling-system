import type { AudienceData } from '../../api/audienceSelection.ts'
import type { Group, SessionType, StaffRole } from '../../api/types.ts'

/**
 * Which Groups each of a course's teachers is responsible for (R-STF-19). A Group has one TA for each of Tutorial and Lab; a TA and a
 * Doctor can each have any number of Groups. These are the same rules the server enforces, kept here so the dialog can say what is
 * wrong before anything is sent.
 */
export interface LinkedEntry {
  staffId: number
  fullName: string
  role: StaffRole
  components: SessionType[]
  groupIds?: number[]
}

const overlaps = (a: readonly SessionType[], b: readonly SessionType[]) => a.some((c) => b.includes(c))

/** The other TA who already has this Group for a component this TA also teaches, if any. */
export function groupHolder<E extends LinkedEntry>(entries: readonly E[], staffId: number, groupId: number): E | undefined {
  const me = entries.find((e) => e.staffId === staffId)
  if (!me) return undefined
  return entries.find((e) => e.staffId !== staffId && e.role === 'TeachingAssistant' && overlaps(e.components, me.components) && e.groupIds?.includes(groupId))
}

/** Adds Groups to a person (the ones they already have are kept, nothing is listed twice). */
export function addGroups<E extends LinkedEntry>(entries: readonly E[], staffId: number, groupIds: readonly number[]): E[] {
  return entries.map((e) => (e.staffId === staffId ? { ...e, groupIds: [...new Set([...(e.groupIds ?? []), ...groupIds])] } : e))
}

/**
 * Adds Groups to a TA. A Group that another TA of the same component already has is left out and returned in `refused`, so one click
 * on "Add all" still adds every Group that is free.
 */
export function addTaGroups<E extends LinkedEntry>(entries: readonly E[], staffId: number, groupIds: readonly number[]): { entries: E[]; refused: number[] } {
  const refused = groupIds.filter((id) => groupHolder(entries, staffId, id))
  return { entries: addGroups(entries, staffId, groupIds.filter((id) => !refused.includes(id))), refused }
}

export function removeGroup<E extends LinkedEntry>(entries: readonly E[], staffId: number, groupId: number): E[] {
  return entries.map((e) => (e.staffId === staffId ? { ...e, groupIds: (e.groupIds ?? []).filter((id) => id !== groupId) } : e))
}

/** The Groups of a list of ids, in the order given, skipping ids that no longer exist (an archived or deleted group). */
export function groupsOf(ids: readonly number[] | undefined, all: readonly Group[]): Group[] {
  return (ids ?? []).map((id) => all.find((g) => g.id === id)).filter((g): g is Group => !!g)
}

/** A stable signature of every person's links, to tell whether anything changed. */
export const linkSignature = (entries: readonly LinkedEntry[]): string =>
  JSON.stringify(entries.map((e) => [e.staffId, [...(e.groupIds ?? [])].sort((a, b) => a - b)]).sort())

/** The parts of a course audience that decide which groups it reaches. A null part means "any". */
export interface AudienceLike {
  programId: number | null
  level: number | null
  sectionId: number | null
  specializationId: number | null
}

const coversGroup = (a: AudienceLike, g: Group) =>
  (a.level === null || a.level === g.level) &&
  (a.programId === null || a.programId === g.programId) &&
  (a.sectionId === null || a.sectionId === g.sectionId) &&
  (a.specializationId === null || a.specializationId === g.specializationId)

/**
 * Narrows what the Group picker offers to the course's own audience (Program, Level, Department, Specialization), because a course is
 * only ever for those groups: nobody should have to pick "Business Technology, Level 1" for a course that is only offered there. The
 * picker then skips every question the audience already answers. With no audience known (the course is not offered yet) nothing is
 * narrowed, and `scoped` says so, so the screen can tell the person.
 */
export function scopeToAudience(data: AudienceData, audiences: readonly AudienceLike[]): { data: AudienceData; scoped: boolean } {
  if (audiences.length === 0) return { data, scoped: false }
  const groups = data.groups.filter((g) => audiences.some((a) => coversGroup(a, g)))
  const sectionIds = new Set(groups.map((g) => g.sectionId))
  const sections = data.sections.filter((x) => sectionIds.has(x.id))
  const programIds = new Set(groups.map((g) => g.programId))
  const programs = data.programs.filter((x) => programIds.has(x.id))
  return { data: { programs, sections, groups }, scoped: true }
}
