import { DAYS, PERIODS, type Session, type SessionType, type TeachingDay } from './types.ts'

/**
 * What an exported timetable (PDF or Word) contains and how it is laid out (R-EXP-01). One pure place decides both, so the two files
 * always show the same grid: Day x Period, sessions as blocks as wide as their periods, and sessions that overlap in time (different
 * groups or lectures at once, as in a level view) stacked in extra rows of the same day.
 */

export const PERIOD_TIMES: Record<number, string> = {
  1: '9:00 – 9:50',
  2: '9:50 – 10:40',
  3: '10:40 – 11:30',
  4: '11:30 – 12:30',
  5: '12:30 – 1:20',
  6: '1:20 – 2:10',
  7: '2:10 – 3:00',
}

export const TYPE_SHORT: Record<SessionType, string> = { Lecture: 'Lecture', Tutorial: 'Section', Lab: 'Lab' }

/** One block in the grid: where it starts (period number), how many periods it spans, and the text lines inside it. */
export interface ExportCell {
  session: Session
  start: number
  span: number
  type: SessionType
  lines: string[]
}

/** A day, with every row it needs (one row when nothing overlaps). Each row holds non-overlapping cells ordered by start. */
export interface ExportDay {
  day: TeachingDay
  rows: ExportCell[][]
}

/** The text inside a block: course, room, staff and (for a view that mixes groups) the groups. Missing things are said, never left blank. */
export function cellLines(s: Session, showGroups: boolean): string[] {
  const lines = [`${s.courseCode} · ${TYPE_SHORT[s.type]}`, s.courseName]
  lines.push(s.isOnline ? 'Online' : s.roomCode ?? 'Room TBA')
  lines.push(s.staff.length > 0 ? s.staff.map((x) => x.fullName).join(', ') : 'Staff TBA')
  if (showGroups && s.groups.length > 0) lines.push(s.groups.map((g) => g.displayName).join(', '))
  return lines
}

/** Day x Period layout of the given sessions: every day is listed (empty ones too), sessions are clipped to the periods that exist. */
export function layoutTimetable(sessions: readonly Session[], showGroups: boolean): ExportDay[] {
  const first = PERIODS[0]
  const last = PERIODS[PERIODS.length - 1]
  return DAYS.map((day) => {
    const cells: ExportCell[] = sessions
      .filter((s) => s.day === day)
      .map((s) => {
        const start = Math.min(Math.max(s.startPeriod, first), last)
        const span = Math.max(1, Math.min(s.periodCount, last - start + 1))
        return { session: s, start, span, type: s.type, lines: cellLines(s, showGroups) }
      })
      .sort((a, b) => a.start - b.start || b.span - a.span || a.session.courseCode.localeCompare(b.session.courseCode))

    const rows: ExportCell[][] = []
    for (const cell of cells) {
      const row = rows.find((r) => { const prev = r[r.length - 1]; return prev.start + prev.span <= cell.start })
      if (row) row.push(cell)
      else rows.push([cell])
    }
    return { day, rows: rows.length > 0 ? rows : [[]] }
  })
}

/** A row as a left-to-right list of columns: the gaps between blocks become empty entries, so a table can be filled straight from it. */
export type RowSlot = { kind: 'empty'; span: number } | { kind: 'cell'; cell: ExportCell }

export function rowSlots(row: readonly ExportCell[]): RowSlot[] {
  const slots: RowSlot[] = []
  let next = PERIODS[0]
  const end = PERIODS[PERIODS.length - 1] + 1
  for (const cell of row) {
    if (cell.start > next) slots.push({ kind: 'empty', span: cell.start - next })
    slots.push({ kind: 'cell', cell })
    next = cell.start + cell.span
  }
  if (next < end) slots.push({ kind: 'empty', span: end - next })
  return slots
}

/** A safe file name for the download: no characters Windows or macOS refuse, no leading or trailing dots and spaces. */
export function exportFileName(title: string, extension: 'pdf' | 'docx'): string {
  const base = title.replace(/[\\/:*?"<>|\u0000-\u001f]+/g, ' ').replace(/\s+/g, ' ').trim().replace(/^[. ]+|[. ]+$/g, '')
  return `${base || 'Timetable'}.${extension}`
}

/** What the header says: the title of the view and, under it, the term and when it was made. */
export function exportHeading(parts: { termLabel: string; viewLabel: string }): { title: string; subtitle: string } {
  return { title: `Timetable · ${parts.viewLabel}`, subtitle: parts.termLabel }
}
