// What a schedule card shows: audience lines, compact group chips with "+N more", the instructor / TBA state and the room state.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { audienceLines, groupChipLabel, groupChips, groupShortName, roomDisplay, staffDisplay } from '../src/api/cardModel.ts'

const g = (id: number, name: string, program = 'Business Technology', level = 1) => ({ id, displayName: `${name} · ${program} · L${level}` })

describe('group chips', () => {
  it('shortens a group to its own name inside a card', () => {
    assert.equal(groupChipLabel('A · Business Technology · L1'), 'A')
    assert.equal(groupChipLabel('MIS · Business Technology / MIS · L3'), 'MIS')
    assert.equal(groupChipLabel('Plain'), 'Plain')
  })
  it('shows every group when there are few', () => {
    const c = groupChips([g(1, 'A'), g(2, 'B'), g(3, 'C')])
    assert.deepEqual(c.shown.map((x) => x.label), ['A', 'B', 'C'])
    assert.equal(c.hidden, 0)
  })
  it('summarises the rest as "+N more" and expands on request', () => {
    const many = ['A', 'B', 'C', 'D', 'E', 'F', 'G'].map((n, i) => g(i + 1, n))
    const c = groupChips(many)
    assert.deepEqual(c.shown.map((x) => x.label), ['A', 'B', 'C'])
    assert.equal(c.hidden, 4)
    assert.equal(c.total, 7)
    const open = groupChips(many, { expanded: true })
    assert.equal(open.shown.length, 7)
    assert.equal(open.hidden, 0)
  })
  it('keeps the full name when two groups would look the same', () => {
    const c = groupChips([g(1, 'A', 'Business Technology'), g(2, 'A', 'Business', 2)])
    assert.deepEqual(c.shown.map((x) => x.label), ['A · Business Technology · L1', 'A · Business · L2'])
  })
  it('keeps the full name as the tooltip, and handles no groups', () => {
    assert.equal(groupChips([g(1, 'A')]).shown[0].title, 'A · Business Technology · L1')
    assert.deepEqual(groupChips([]), { shown: [], hidden: 0, total: 0 })
  })
})

describe('audience lines', () => {
  const a = (programName: string | null, level: number | null, sectionName: string | null = null, specializationName: string | null = null) => ({ programName, level, sectionName, specializationName })
  it('reads program, level and department as short lines', () => {
    assert.deepEqual(audienceLines([a('Business Technology', 1)]).lines, ['Business Technology · Level 1'])
    assert.deepEqual(audienceLines([a('Business', 3, 'Accounting')]).lines, ['Business · Level 3 · Accounting'])
    assert.deepEqual(audienceLines([a(null, 1)]).lines, ['All programs · Level 1'])
  })
  it('lists each distinct audience once and counts the rest', () => {
    const r = audienceLines([a('Business', 3, 'Accounting'), a('Business', 3, 'Accounting'), a('Business', 3, 'Finance'), a('Business', 3, 'Economics')])
    assert.deepEqual(r.lines, ['Business · Level 3 · Accounting', 'Business · Level 3 · Finance'])
    assert.equal(r.hidden, 1)
  })
  it('never says "Section"', () => {
    assert.ok(!JSON.stringify(audienceLines([a('Business', 4, 'Marketing', 'Digital')])).toLowerCase().includes('section'))
  })
})

describe('instructor', () => {
  it('shows the name, noting a choice made for this session only', () => {
    assert.deepEqual(staffDisplay(['Dr Sara'], 'offering'), { text: 'Dr Sara', tba: false, note: null })
    assert.deepEqual(staffDisplay(['Dr Sara', 'Dr Omar'], 'session'), { text: 'Dr Sara, Dr Omar', tba: false, note: 'this session only' })
  })
  it('has a distinct TBA state', () => {
    assert.deepEqual(staffDisplay([], 'none'), { text: 'Instructor TBA', tba: true, note: null })
  })
})

describe('room', () => {
  it('has no room yet on a card waiting to be placed', () => {
    assert.equal(roomDisplay({ placed: false, isOnline: false }).state, 'later')
  })
  it('shows the code, Room TBA, the review state, or Online', () => {
    assert.deepEqual(roomDisplay({ placed: true, isOnline: false, roomCode: '203', roomStatus: 'Confirmed' }), { text: 'Room 203', state: 'confirmed', note: null })
    assert.deepEqual(roomDisplay({ placed: true, isOnline: false, roomCode: null, roomStatus: 'Tba' }), { text: 'Room TBA', state: 'tba', note: null })
    assert.deepEqual(roomDisplay({ placed: true, isOnline: false, roomCode: '105', roomStatus: 'NeedsReview' }), { text: 'Room 105', state: 'review', note: 'Review room assignment' })
    assert.equal(roomDisplay({ placed: true, isOnline: true, roomCode: null }).state, 'online')
  })
  it('treats a session from an older server (no room status) as confirmed', () => {
    assert.equal(roomDisplay({ placed: true, isOnline: false, roomCode: '101' }).state, 'confirmed')
  })
})

describe('short group names for tight spaces', () => {
  it('drops the word "Group" and keeps real names', () => {
    assert.equal(groupShortName('Group A'), 'A')
    assert.equal(groupShortName('group  K'), 'K')
    assert.equal(groupShortName('G1'), 'G1')
    assert.equal(groupShortName('Marketing'), 'Marketing')
    assert.equal(groupShortName('Group'), 'Group')
  })
})
