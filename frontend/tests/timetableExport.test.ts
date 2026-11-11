import assert from 'node:assert/strict'
import { test } from 'node:test'
import type { Session } from '../src/api/types.ts'
import { cellLines, exportFileName, layoutTimetable, rowSlots } from '../src/api/timetableExport.ts'

const session = (over: Partial<Session> & { id: number }): Session => ({
  offeringId: 1, courseId: 1, courseCode: 'BA101', courseName: 'Intro', type: 'Lecture', isOnline: false, day: 'Sunday', startPeriod: 1, periodCount: 2,
  roomId: 1, roomCode: 'A01', roomStatus: 'Confirmed', splitLabel: null, groups: [], staff: [], isStaffPending: true, issues: [], ...over,
})

test('every day is listed, empty days have one empty row', () => {
  const days = layoutTimetable([], false)
  assert.equal(days.length, 6)
  assert.ok(days.every((d) => d.rows.length === 1 && d.rows[0].length === 0))
})

test('a session spans its periods and is clipped to the last period', () => {
  const days = layoutTimetable([session({ id: 1, startPeriod: 6, periodCount: 4 })], false)
  const cell = days.find((d) => d.day === 'Sunday')!.rows[0][0]
  assert.equal(cell.start, 6)
  assert.equal(cell.span, 2)
})

test('sessions that overlap in time go to separate rows, the others share one', () => {
  const days = layoutTimetable([
    session({ id: 1, courseCode: 'A', startPeriod: 1, periodCount: 2 }),
    session({ id: 2, courseCode: 'B', startPeriod: 2, periodCount: 1 }),
    session({ id: 3, courseCode: 'C', startPeriod: 3, periodCount: 1 }),
  ], false)
  const rows = days.find((d) => d.day === 'Sunday')!.rows
  assert.equal(rows.length, 2)
  assert.deepEqual(rows[0].map((c) => c.session.courseCode), ['A', 'C'])
  assert.deepEqual(rows[1].map((c) => c.session.courseCode), ['B'])
})

test('row slots cover all seven periods exactly, gaps included', () => {
  const [row] = layoutTimetable([session({ id: 1, startPeriod: 2, periodCount: 2 }), session({ id: 2, courseCode: 'B', startPeriod: 6, periodCount: 1 })], false)
    .find((d) => d.day === 'Sunday')!.rows
  const slots = rowSlots(row)
  const covered = slots.reduce((n, s) => n + (s.kind === 'empty' ? s.span : s.cell.span), 0)
  assert.equal(covered, 7)
  assert.deepEqual(slots.map((s) => s.kind), ['empty', 'cell', 'empty', 'cell', 'empty'])
})

test('missing room and staff are said, never blank; groups only when asked', () => {
  const s = session({ id: 1, roomId: null, roomCode: null, groups: [{ groupId: 1, name: 'G1', displayName: 'Business L3 G1', programId: 1, specializationId: null, level: 3, participation: 'Whole', partStudentCount: null }] })
  assert.deepEqual(cellLines(s, false), ['BA101 · Lecture', 'Intro', 'Room TBA', 'Staff TBA'])
  assert.equal(cellLines(s, true).at(-1), 'Business L3 G1')
  assert.equal(cellLines(session({ id: 2, isOnline: true, roomCode: null }), false)[2], 'Online')
})

test('file names are safe and never empty', () => {
  assert.equal(exportFileName('Timetable · Business: L3/G1?', 'pdf'), 'Timetable · Business L3 G1.pdf')
  assert.equal(exportFileName('  ...  ', 'docx'), 'Timetable.docx')
})
