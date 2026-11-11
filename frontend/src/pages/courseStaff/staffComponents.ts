import type { SessionType, StaffRole } from '../../api/types'

/**
 * What a Teaching Assistant is saved with can include a component the course no longer has (a course's components can be changed
 * after people were assigned). The server rightly refuses to save such a component ("This course has no tutorials / sections"), and
 * the dialog does not show it, so the person could not fix it. These helpers keep that visible and make saving safe: a component the
 * course does not offer is never sent, the dialog says which ones will be left out, and a TA left with nothing to teach is never
 * saved on a guess (the server would otherwise give an empty choice every component the course has).
 */

/** The parts of a dialog entry these rules need. The dialog's own entries carry more (name, e-mail, active flag). */
export interface StaffEntryLike {
  staffId: number
  fullName: string
  role: StaffRole
  isPrimary: boolean
  components: SessionType[]
  /** The Groups the person is responsible for (R-STF-19). Left out of the saved body when the entry does not carry them. */
  groupIds?: number[]
}

export interface SavedStaffInput {
  staffId: number
  isPrimaryDoctor?: boolean
  components: SessionType[]
  groupIds?: number[]
}

const ORDER: SessionType[] = ['Lecture', 'Tutorial', 'Lab']
const inOrder = (cs: Iterable<SessionType>): SessionType[] => {
  const have = new Set(cs)
  return ORDER.filter((c) => have.has(c))
}

/** The Tutorial / Section and Lab a TA can be given on this course. A TA never teaches the Lecture. */
const taComponentsOf = (offered: readonly SessionType[]): SessionType[] => offered.filter((c) => c !== 'Lecture')

/** The components of a TA that the course offers, in the fixed order Lecture, Tutorial, Lab. */
export function supportedComponents(components: readonly SessionType[], offered: readonly SessionType[]): SessionType[] {
  const allowed = new Set(taComponentsOf(offered))
  return inOrder(components.filter((c) => allowed.has(c)))
}

/** The components of a TA that are not usable on this course (not offered by it, or Lecture, which a TA never teaches). */
export function unsupportedComponents(components: readonly SessionType[], offered: readonly SessionType[]): SessionType[] {
  const allowed = new Set(taComponentsOf(offered))
  return inOrder(components.filter((c) => !allowed.has(c)))
}

export interface ExcludedComponents {
  staffId: number
  fullName: string
  /** What will be left out when saving. */
  excluded: SessionType[]
  /** What the person keeps. Empty means nothing is left: the person must be given a component, or removed, before saving. */
  kept: SessionType[]
}

/** Every TA entry that carries a component the course does not offer. Doctors are never affected: they always teach the Lecture. */
export function excludedComponents(entries: readonly StaffEntryLike[], offered: readonly SessionType[]): ExcludedComponents[] {
  return entries
    .filter((e) => e.role === 'TeachingAssistant')
    .map((e) => ({ staffId: e.staffId, fullName: e.fullName, excluded: unsupportedComponents(e.components, offered), kept: supportedComponents(e.components, offered) }))
    .filter((x) => x.excluded.length > 0)
}

/** The TAs that would be left with no component at all: each needs a decision before the list can be saved. */
export const needingDecision = (excluded: readonly ExcludedComponents[]): ExcludedComponents[] => excluded.filter((x) => x.kept.length === 0)

/** The TAs that keep at least one component: the unusable one is simply left out when saving, after a visible warning. */
export const partlyExcluded = (excluded: readonly ExcludedComponents[]): ExcludedComponents[] => excluded.filter((x) => x.kept.length > 0)

/**
 * The body to save: Doctors exactly as listed (with their primary choice), and each TA with only the components the course offers.
 * A TA left with none is never sent (it would silently become "every component the course has"), so this refuses instead.
 */
export function toSavePayload(entries: readonly StaffEntryLike[], offered: readonly SessionType[]): { staff: SavedStaffInput[] } {
  return {
    staff: entries.map((e) => {
      if (e.role === 'Doctor') {
        return { staffId: e.staffId, isPrimaryDoctor: e.isPrimary, components: e.components, ...(e.groupIds ? { groupIds: e.groupIds } : {}) }
      }

      const kept = supportedComponents(e.components, offered)
      if (kept.length === 0) {
        throw new Error(`${e.fullName} has no component this course offers. Choose what they teach, or remove them, before saving.`)
      }

      return { staffId: e.staffId, isPrimaryDoctor: undefined, components: kept, ...(e.groupIds ? { groupIds: e.groupIds } : {}) }
    }),
  }
}

/** A TA who has only unusable components is given exactly the chosen one (nothing is added to what cannot be kept). */
export function chooseComponent<E extends StaffEntryLike>(entry: E, type: SessionType, offered: readonly SessionType[]): E {
  const kept = supportedComponents(entry.components, offered)
  return { ...entry, components: kept.includes(type) ? kept : inOrder([...kept, type]) }
}
