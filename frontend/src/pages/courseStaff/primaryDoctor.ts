import type { StaffRole } from '../../api/types'

/**
 * The Primary Doctor is optional (R-STF-09): a course can have several Doctors and none of them primary. Nothing here ever picks a
 * primary for the person. Adding a Doctor does not make them primary, and removing the primary leaves the course with none; only
 * the star does, and pressing the star of the current primary clears it. At most one Doctor is primary.
 */

/** The parts of a dialog entry these rules need. */
export interface DoctorEntryLike {
  staffId: number
  role: StaffRole
  isPrimary: boolean
}

/** A new Doctor is never primary, even the first one. */
export function addDoctorEntry<E extends DoctorEntryLike>(entries: readonly E[], doctor: E): E[] {
  return [...entries, { ...doctor, isPrimary: false }]
}

/**
 * Removes a Doctor. When they were the primary the result has no primary (the next Doctor is not promoted), and `removedPrimary` is
 * who it was, so the dialog can say so instead of showing an unexplained empty star.
 */
export function removeDoctorEntry<E extends DoctorEntryLike>(entries: readonly E[], staffId: number): { entries: E[]; removedPrimary: E | null } {
  const removed = entries.find((e) => e.staffId === staffId)
  return {
    entries: entries.filter((e) => e.staffId !== staffId),
    removedPrimary: removed && removed.role === 'Doctor' && removed.isPrimary ? removed : null,
  }
}

/** Pressing a Doctor's star: makes them the only primary, or clears it when they already are. TAs are never touched. */
export function togglePrimary<E extends DoctorEntryLike>(entries: readonly E[], staffId: number): E[] {
  return entries.map((e) => (e.role === 'Doctor' ? { ...e, isPrimary: e.staffId === staffId ? !e.isPrimary : false } : e))
}

/** True when the course has Doctors and none is primary: a valid state that is shown, never blocked or fixed. */
export const hasNoPrimary = (entries: readonly DoctorEntryLike[]): boolean =>
  entries.some((e) => e.role === 'Doctor') && !entries.some((e) => e.role === 'Doctor' && e.isPrimary)
