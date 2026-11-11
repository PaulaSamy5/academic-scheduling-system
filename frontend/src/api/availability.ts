import { DAYS, type AvailabilityStatus, type EmploymentType, type TeachingDay } from './types.ts'

/**
 * Staff teaching-day availability as the UI shows it (R-STF-17, amended 2026-11-03).
 * Provisional days are evidence (the days a person appears in the published timetable), never confirmed limits: the
 * timetable only warns outside them. Confirmed days block a new session outside them. Part-time (adjunct) staff with no
 * days are flagged so the gap is noticed; full-time staff with no days are unrestricted.
 */

export const DAY_SHORT: Record<TeachingDay, string> = {
  Saturday: 'Sat', Sunday: 'Sun', Monday: 'Mon', Tuesday: 'Tue', Wednesday: 'Wed', Thursday: 'Thu',
}

export interface AvailabilityFields {
  availabilityStatus: AvailabilityStatus
  availableDays: TeachingDay[]
  employmentType: EmploymentType
}

/** Week order, no repeats, only real teaching days. */
export function sortDays(days: readonly TeachingDay[]): TeachingDay[] {
  return DAYS.filter((d) => days.includes(d))
}

/** "Sun, Wed" or "Sunday and Wednesday". */
export function formatDays(days: readonly TeachingDay[], style: 'short' | 'long' = 'short'): string {
  const list = sortDays(days)
  if (style === 'short') return list.map((d) => DAY_SHORT[d]).join(', ')
  if (list.length <= 1) return list.join('')
  return `${list.slice(0, -1).join(', ')} and ${list[list.length - 1]}`
}

export type AvailabilityTone = 'provisional' | 'confirmed' | 'attention' | 'none'

export interface AvailabilityView {
  status: AvailabilityStatus
  label: 'Provisional' | 'Confirmed' | 'Not set'
  days: TeachingDay[]
  /** "Sun, Wed", or "" when no days are set. */
  short: string
  tone: AvailabilityTone
  /** Part-time staff with no days: the configuration is missing and should be completed. */
  needsSetup: boolean
  /** A full sentence for tooltips and screen readers. */
  description: string
}

export function availabilityView(s: AvailabilityFields): AvailabilityView {
  const days = sortDays(s.availableDays)
  const status: AvailabilityStatus = days.length === 0 ? 'NotSet' : s.availabilityStatus === 'NotSet' ? 'Provisional' : s.availabilityStatus
  if (status === 'Provisional') {
    return {
      status, label: 'Provisional', days, short: formatDays(days), tone: 'provisional', needsSetup: false,
      description: `Provisional: ${formatDays(days, 'long')}. Taken from the published timetable and not confirmed; sessions on other days get a warning, not a block.`,
    }
  }
  if (status === 'Confirmed') {
    return {
      status, label: 'Confirmed', days, short: formatDays(days), tone: 'confirmed', needsSetup: false,
      description: `Confirmed: available only on ${formatDays(days, 'long')}. New sessions on other days are not allowed.`,
    }
  }
  const partTime = s.employmentType === 'PartTime'
  return {
    status, label: 'Not set', days: [], short: '', tone: partTime ? 'attention' : 'none', needsSetup: partTime,
    description: partTime
      ? 'Not set: this part-time (adjunct) person has no available days yet. Sessions are allowed but flagged until the days are set.'
      : 'Not set: full-time staff without days are not restricted.',
  }
}

/** True when days are set and the given day is not one of them. */
export function isOutsideDays(s: AvailabilityFields, day: TeachingDay): boolean {
  const days = sortDays(s.availableDays)
  return days.length > 0 && s.availabilityStatus !== 'NotSet' && !days.includes(day)
}

export function toggleDay(days: readonly TeachingDay[], day: TeachingDay): TeachingDay[] {
  return sortDays(days.includes(day) ? days.filter((d) => d !== day) : [...days, day])
}

/** What the staff dialog sends: no days always means Not set; days always carry Provisional or Confirmed. */
export function availabilityToSave(status: AvailabilityStatus, days: readonly TeachingDay[]): { availabilityStatus: AvailabilityStatus; availableDays: TeachingDay[] } {
  const list = sortDays(days)
  if (list.length === 0) return { availabilityStatus: 'NotSet', availableDays: [] }
  return { availabilityStatus: status === 'NotSet' ? 'Provisional' : status, availableDays: list }
}
