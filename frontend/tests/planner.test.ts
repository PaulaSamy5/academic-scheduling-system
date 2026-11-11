import assert from 'node:assert/strict'
import { test } from 'node:test'
import {
  applySummary, boardCells, changedKeys, dayState, daysOfGroup, fits, freeDaysOf, groupsText, isArabic, moveTo, roomsFor, unitInView, viewOptions, worstSeverity,
  type GroupDays, type Placement, type PlannerRoom, type PlannerUnit,
} from '../src/api/planner.ts'
import { dayName, daysList, levelName, STRINGS, typeName } from '../src/pages/planner/i18n.ts'

const unit = (key: string, over: Partial<PlannerUnit> = {}): PlannerUnit => ({
  key, sessionId: null, isNew: true, offeringId: 1, courseId: 1, courseCode: 'COS 101', courseName: 'Intro', type: 'Lecture', periodCount: 2, isOnline: false,
  groups: [{ groupId: 1, name: 'A', displayName: 'A · Business Technology · L1', programId: 1, level: 1, specializationId: null }],
  staff: [{ staffId: 10, offeringStaffId: 100, name: 'Dr Ahmed', role: 'Doctor' }],
  lectureBatchId: null, batchLabel: null, plannedGroupIds: null, current: null, ...over,
})
const at = (key: string, day: Placement['day'], startPeriod: number, roomId: number | null = 1): Placement => ({ key, day, startPeriod, roomId })

const week: GroupDays = {
  groupId: 1, name: 'A · Business Technology · L4', programId: 1, level: 4, weekend: 'Saturday', extraOff: 'Tuesday',
  offDays: ['Saturday', 'Tuesday'], workingDays: ['Sunday', 'Monday', 'Wednesday', 'Thursday'],
}

test('a session shows in the view of its group or teacher, and in every view when nothing is picked', () => {
  const u = unit('a')
  assert.equal(unitInView(u, { kind: 'group', id: 1 }), true)
  assert.equal(unitInView(u, { kind: 'group', id: 2 }), false)
  assert.equal(unitInView(u, { kind: 'teacher', id: 10 }), true)
  assert.equal(unitInView(u, { kind: 'teacher', id: 11 }), false)
  assert.equal(unitInView(u, { kind: 'group', id: null }), true)
})

test('view options list each group (with its program and level) and each teacher once', () => {
  const units = [unit('a'), unit('b', { groups: [{ groupId: 1, name: 'A', displayName: 'A · Business Technology · L1', programId: 1, level: 1, specializationId: null }, { groupId: 2, name: 'B', displayName: 'B · Business · L4', programId: 2, level: 4, specializationId: null }] })]
  const groups = viewOptions('group', units)
  assert.deepEqual(groups.map((g) => [g.id, g.programId, g.level]), [[1, 1, 1], [2, 2, 4]])
  assert.deepEqual(viewOptions('teacher', units).map((t) => t.label), ['Dr Ahmed'])
})

test('a card sits in the cell where it starts, and only the picked view is shown', () => {
  const units = [unit('a'), unit('b', { groups: [{ groupId: 2, name: 'B', displayName: 'B', programId: 1, level: 1, specializationId: null }] })]
  const placements = [at('a', 'Monday', 3), at('b', 'Monday', 3)]
  assert.equal(boardCells(units, placements, { kind: 'group', id: null }).get('Monday|3')?.length, 2)
  assert.equal(boardCells(units, placements, { kind: 'group', id: 2 }).get('Monday|3')?.[0].unit.key, 'b')
})

test('moving a card changes only that card, keeps the room unless one is given, and never changes the original list', () => {
  const placements = [at('a', 'Monday', 3, 5), at('b', 'Tuesday', 1, 6)]
  const moved = moveTo(placements, 'a', 'Thursday', 4)
  assert.deepEqual(moved[0], at('a', 'Thursday', 4, 5))
  assert.deepEqual(moved[1], placements[1])
  assert.equal(moveTo(placements, 'a', 'Thursday', 4, 9)[0].roomId, 9)
  assert.deepEqual(placements[0], at('a', 'Monday', 3, 5))
})

test('a session must end inside the day', () => {
  assert.equal(fits({ periodCount: 2 }, 6), true)
  assert.equal(fits({ periodCount: 2 }, 7), false)
  assert.equal(fits({ periodCount: 1 }, 7), true)
})

test('hand edits are found against the last suggestion by day, period and room', () => {
  const was = [at('a', 'Monday', 3, 5), at('b', 'Tuesday', 1, 6), at('c', 'Sunday', 2, 1)]
  const now = [at('a', 'Monday', 3, 5), at('b', 'Tuesday', 2, 6), at('c', 'Sunday', 2, 4)]
  assert.deepEqual(changedKeys(was, now).sort(), ['b', 'c'])
  assert.deepEqual(changedKeys(was, was), [])
})

test('labs may only be moved to lab rooms and other sessions never to them', () => {
  const rooms: PlannerRoom[] = [{ id: 1, code: 'B01', type: 'Lab' }, { id: 2, code: '101', type: 'Lecture' }]
  assert.deepEqual(roomsFor(unit('l', { type: 'Lab' }), rooms).map((r) => r.id), [1])
  assert.deepEqual(roomsFor(unit('l', { type: 'Tutorial' }), rooms).map((r) => r.id), [2])
  assert.equal(roomsFor(unit('l', { isOnline: true }), rooms).length, 0)
})

test("a group's days are shown as working days, the weekly holiday or the extra holiday", () => {
  assert.equal(dayState(week, 'Saturday'), 'weekend')
  assert.equal(dayState(week, 'Tuesday'), 'extra')
  assert.equal(dayState(week, 'Monday'), 'working')
  assert.equal(dayState(undefined, 'Saturday'), 'working')
})

test('every kind of session counts when a day is called free', () => {
  const units = [unit('lec'), unit('lab', { type: 'Lab' }), unit('tut', { type: 'Tutorial' })]
  // only a lab on Monday: Monday is NOT a free day for the teacher or the group
  const onlyLab = [at('lec', 'Sunday', 1), at('lab', 'Monday', 3), at('tut', 'Sunday', 5)]
  assert.deepEqual(freeDaysOf(units, onlyLab, 10), ['Saturday', 'Tuesday', 'Wednesday', 'Thursday'])
  assert.deepEqual(daysOfGroup(units, onlyLab, 1), ['Sunday', 'Monday'])
  assert.equal(freeDaysOf(units, [], 99).length, 6)
})

test('the groups of a session are named once with their program and level', () => {
  assert.equal(groupsText(unit('a'), 'Whole level'), 'A · Business Technology · L1')
  const many = unit('b', { groups: ['A', 'B', 'C'].map((n, i) => ({ groupId: i, name: n, displayName: `${n} · Business · L4`, programId: 2, level: 4, specializationId: null })) })
  assert.equal(groupsText(many, 'Whole level'), 'A, B, C · Business · L4')
  assert.equal(groupsText(unit('c', { groups: [] }), 'Whole level'), 'Whole level')
})

test('the apply summary lists new sessions and moved ones, and nothing else', () => {
  const units = [unit('new1'), unit('same', { isNew: false, sessionId: 5, current: at('same', 'Monday', 1) }), unit('moved', { isNew: false, sessionId: 6, current: at('moved', 'Monday', 1) })]
  const working = [at('new1', 'Sunday', 1), at('same', 'Monday', 1), at('moved', 'Tuesday', 2)]
  const { created, moved } = applySummary(units, working)
  assert.deepEqual(created.map((u) => u.key), ['new1'])
  assert.deepEqual(moved.map((m) => [m.unit.key, m.from.day, m.to.day]), [['moved', 'Monday', 'Tuesday']])
})

test('the severity of a card is the worst of its issues', () => {
  assert.equal(worstSeverity(undefined), null)
  assert.equal(worstSeverity([{ severity: 'Warning', code: 'x', ruleId: 'r', message: 'm', relatedSessionIds: [] }]), 'Warning')
  assert.equal(worstSeverity([{ severity: 'Warning', code: 'x', ruleId: 'r', message: 'm', relatedSessionIds: [] }, { severity: 'Conflict', code: 'y', ruleId: 'r', message: 'm', relatedSessionIds: [] }]), 'Conflict')
})

test('Arabic text is told apart from English so each bubble gets its own direction', () => {
  assert.equal(isArabic('خلي دكتور أحمد أجازته الاتنين'), true)
  assert.equal(isArabic('Level 4 off on Tuesday'), false)
  assert.equal(isArabic('COS 101 معمل'), true)
})

test('days, levels and session types are named in Arabic and in English', () => {
  assert.equal(dayName('ar', 'Saturday'), 'السبت')
  assert.equal(dayName('en', 'Saturday'), 'Saturday')
  assert.equal(daysList('ar', ['Sunday', 'Monday']), 'الأحد، الاثنين')
  assert.equal(levelName('ar', 4), 'سنة رابعة')
  assert.equal(levelName('en', 4), 'Level 4')
  assert.equal(typeName('ar', 'Lab'), 'معمل')
  assert.equal(typeName('ar', 'Tutorial'), 'سكشن')
  assert.equal(typeName('en', 'Lecture'), 'Lecture')
})

test('both languages have every word, and nothing is left empty', () => {
  const ar = STRINGS.ar as unknown as Record<string, unknown>
  const en = STRINGS.en as unknown as Record<string, unknown>
  assert.deepEqual(Object.keys(ar).sort(), Object.keys(en).sort())
  for (const [key, value] of Object.entries(ar)) {
    assert.equal(typeof value, typeof en[key], `${key} has the same kind in both languages`)
    if (typeof value === 'string') assert.ok(value.length > 0 && (en[key] as string).length > 0, `${key} is not empty`)
    if (Array.isArray(value)) assert.equal(value.length, (en[key] as unknown[]).length, `${key} has the same number of lines`)
    if (typeof value === 'function') {
      for (const n of [0, 1, 2, 3, 12]) {
        assert.ok(String((value as (n: number) => string)(n)).length > 0)
        assert.ok(String((en[key] as (n: number) => string)(n)).length > 0)
      }
    }
  }
})

test('the welcome message says the college rules in Egyptian Arabic', () => {
  const text = STRINGS.ar.welcomeBody.join(' ')
  assert.match(text, /خمسة أيام دراسة/)
  assert.match(text, /السبت أو الخميس إجازة/)
  assert.match(text, /سنة رابعة ليها يوم إجازة إضافي/)
  assert.equal(STRINGS.ar.generate, 'جهّز الجدول المبدئي')
  assert.equal(STRINGS.en.generate, 'Generate Initial Timetable')
})
