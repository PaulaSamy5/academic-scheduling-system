/**
 * The one group order (decision 2026-11-04): Department name, then group name, where digits compare by their numeric value
 * ("Group 2" before "Group 10") and other characters compare case-insensitively; ties fall back to the id. This is a port of the
 * backend's `GroupOrdering` (Domain/LectureSplitting/GroupOrdering.cs), and both are tested against the same vectors
 * (backend/tests/CourseScheduling.Domain.Tests/TestVectors/group-order.json). The Timetable's group selector, the Groups API and
 * the Lecture Splitting From/To ranges all use it, so a range can never mean different groups on different screens.
 * Plain alphabetical comparison is never used.
 */

export interface OrderableGroup {
  id: number
  name: string
  sectionName: string | null
}

const isDigit = (c: string) => c >= '0' && c <= '9'

const upper = (c: string) => {
  const u = c.toUpperCase()
  return u.length === 1 ? u : c   // a character whose uppercase is several characters (ß) compares as itself, like the backend's single-char upper-casing
}

/** Natural comparison: digit runs by numeric value (leading zeros ignored), other characters case-insensitively, a prefix first. Null counts as empty. */
export function compareNatural(left: string | null | undefined, right: string | null | undefined): number {
  const a = (left ?? '').trim()
  const b = (right ?? '').trim()
  let i = 0
  let j = 0
  while (i < a.length && j < b.length) {
    if (isDigit(a[i]) && isDigit(b[j])) {
      const startA = i
      while (i < a.length && isDigit(a[i])) i++
      const startB = j
      while (j < b.length && isDigit(b[j])) j++
      const numA = a.slice(startA, i).replace(/^0+/, '')
      const numB = b.slice(startB, j).replace(/^0+/, '')
      if (numA.length !== numB.length) return numA.length < numB.length ? -1 : 1
      if (numA !== numB) return numA < numB ? -1 : 1
      continue
    }

    const ca = upper(a[i])
    const cb = upper(b[j])
    if (ca !== cb) return ca < cb ? -1 : 1
    i++
    j++
  }

  const rest = (a.length - i) - (b.length - j)
  return rest < 0 ? -1 : rest > 0 ? 1 : 0
}

export function compareGroups(a: OrderableGroup, b: OrderableGroup): number {
  return compareNatural(a.sectionName, b.sectionName) || compareNatural(a.name, b.name) || a.id - b.id
}

/** A new array in the group order. */
export function orderGroups<T extends OrderableGroup>(groups: readonly T[]): T[] {
  return [...groups].sort(compareGroups)
}

export type RangeError = 'none' | 'fromNotInList' | 'toNotInList' | 'toBeforeFrom'

/** The groups from `fromId` to `toId` inclusive, by position in the order (never by name). A To before the From is an error, never swapped. */
export function expandRange(orderedIds: readonly number[], fromId: number, toId: number): { groupIds: number[]; error: RangeError } {
  const from = orderedIds.indexOf(fromId)
  const to = orderedIds.indexOf(toId)
  if (from < 0) return { groupIds: [], error: 'fromNotInList' }
  if (to < 0) return { groupIds: [], error: 'toNotInList' }
  if (to < from) return { groupIds: [], error: 'toBeforeFrom' }
  return { groupIds: orderedIds.slice(from, to + 1), error: 'none' }
}

export interface GroupRun {
  first: number
  last: number
  count: number
}

/** The consecutive stretches of `memberIds` in the order. One run reopens as a From/To range; several mean a custom pick. Members not in the order are ignored. */
export function runsOf(orderedIds: readonly number[], memberIds: Iterable<number>): GroupRun[] {
  const members = new Set(memberIds)
  const runs: GroupRun[] = []
  let current: GroupRun | null = null
  for (const id of orderedIds) {
    if (members.has(id)) {
      if (current) { current.last = id; current.count++ } else current = { first: id, last: id, count: 1 }
    } else if (current) {
      runs.push(current)
      current = null
    }
  }

  if (current) runs.push(current)
  return runs
}
