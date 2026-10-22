// Regression tests for the staff assignment dialog's handling of a TA saved with a component the course does not have.
// Run with:  npm test   (Node's built-in test runner; no extra package)
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  chooseComponent,
  excludedComponents,
  needingDecision,
  partlyExcluded,
  supportedComponents,
  toSavePayload,
  unsupportedComponents,
  type StaffEntryLike,
} from '../src/pages/courseStaff/staffComponents.ts'

type T = 'Lecture' | 'Tutorial' | 'Lab'
const LEC_LAB: T[] = ['Lecture', 'Lab']
const LEC_TUT: T[] = ['Lecture', 'Tutorial']
const ALL: T[] = ['Lecture', 'Tutorial', 'Lab']

const doctor = (id: number, name: string, primary: boolean): StaffEntryLike => ({ staffId: id, fullName: name, role: 'Doctor', isPrimary: primary, components: ['Lecture'] })
const ta = (id: number, name: string, components: T[]): StaffEntryLike => ({ staffId: id, fullName: name, role: 'TeachingAssistant', isPrimary: false, components })
const snapshot = (x: unknown) => JSON.parse(JSON.stringify(x))

describe('the bug: a TA saved with a component the course lacks', () => {
  it('BUA 305: Omar is saved with only Tutorial on a Lecture + Lab course; he needs a decision and is never sent as-is', () => {
    const entries = [doctor(1, 'Rowaida', true), ta(2, 'Omar Khorshed', ['Tutorial'])]
    const ex = excludedComponents(entries, LEC_LAB)
    assert.deepEqual(ex, [{ staffId: 2, fullName: 'Omar Khorshed', excluded: ['Tutorial'], kept: [] }])
    assert.equal(needingDecision(ex).length, 1)
    assert.equal(partlyExcluded(ex).length, 0)
    // The old dialog sent ['Tutorial'] and the server said "This course has no tutorials / sections".
    assert.throws(() => toSavePayload(entries, LEC_LAB), /Omar Khorshed has no component this course offers/)
  })

  it('BUA 305: once Lab is chosen, the saved list holds Lab only and the Doctor and primary are untouched', () => {
    const entries = [doctor(1, 'Rowaida', true), ta(2, 'Omar Khorshed', ['Tutorial'])]
    const decided = entries.map((e) => (e.staffId === 2 ? chooseComponent(e, 'Lab', LEC_LAB) : e))
    assert.deepEqual(toSavePayload(decided, LEC_LAB), {
      staff: [
        { staffId: 1, isPrimaryDoctor: true, components: ['Lecture'] },
        { staffId: 2, isPrimaryDoctor: undefined, components: ['Lab'] },
      ],
    })
    assert.equal(excludedComponents(decided, LEC_LAB).length, 0)
  })

  it('IST 103: TAs stored with Tutorial + Lab on a Lecture + Lab course keep Lab and the Tutorial is left out with a warning', () => {
    const entries = [doctor(1, 'Reham', true), ta(2, 'Ezz', ['Tutorial', 'Lab']), ta(3, 'Ola', ['Lab']), ta(4, 'Mohamed Wagih', ['Tutorial', 'Lab'])]
    const ex = excludedComponents(entries, LEC_LAB)
    assert.deepEqual(ex.map((x) => [x.fullName, x.excluded, x.kept]), [['Ezz', ['Tutorial'], ['Lab']], ['Mohamed Wagih', ['Tutorial'], ['Lab']]])
    assert.equal(needingDecision(ex).length, 0)
    assert.deepEqual(partlyExcluded(ex).map((x) => x.fullName), ['Ezz', 'Mohamed Wagih'])
    const body = toSavePayload(entries, LEC_LAB)
    assert.deepEqual(body.staff.map((s) => [s.staffId, s.components]), [[1, ['Lecture']], [2, ['Lab']], [3, ['Lab']], [4, ['Lab']]])
    assert.equal(body.staff[0].isPrimaryDoctor, true)
  })

  it('COS 101: several TAs, a mix of stored components; only the unusable component is removed from each', () => {
    const entries = [
      doctor(1, 'Maged', true),
      ta(2, 'Hend', ['Tutorial', 'Lab']),
      ta(3, 'Mohamed Hassan', ['Tutorial', 'Lab']),
      ta(4, 'Paula', ['Tutorial', 'Lab']),
      ta(5, 'Yousef Samy', ['Lab']),
    ]
    const body = toSavePayload(entries, LEC_LAB)
    assert.deepEqual(body.staff.filter((s) => s.staffId > 1).map((s) => s.components), [['Lab'], ['Lab'], ['Lab'], ['Lab']])
    assert.deepEqual(excludedComponents(entries, LEC_LAB).map((x) => x.fullName), ['Hend', 'Mohamed Hassan', 'Paula'])
  })

  it('MTH 103: a Lecture + Tutorial course; a stored Lab is the unusable one', () => {
    const entries = [doctor(1, 'Wael', true), ta(2, 'Omar Khorshed', ['Tutorial', 'Lab']), ta(3, 'Mariam Tamer', ['Tutorial']), ta(4, 'Nouran Amr', ['Tutorial', 'Lab'])]
    const ex = excludedComponents(entries, LEC_TUT)
    assert.deepEqual(ex.map((x) => [x.fullName, x.excluded, x.kept]), [['Omar Khorshed', ['Lab'], ['Tutorial']], ['Nouran Amr', ['Lab'], ['Tutorial']]])
    assert.deepEqual(toSavePayload(entries, LEC_TUT).staff.map((s) => s.components), [['Lecture'], ['Tutorial'], ['Tutorial'], ['Tutorial']])
  })

  it('STA 204: Ezz is saved with only Lab on a Lecture + Tutorial course; Omar Hammam is fine and is not touched', () => {
    const entries = [doctor(1, 'Azza', true), ta(2, 'Ezz', ['Lab']), ta(3, 'Omar Hammam', ['Tutorial'])]
    const ex = excludedComponents(entries, LEC_TUT)
    assert.deepEqual(needingDecision(ex).map((x) => x.fullName), ['Ezz'])
    assert.throws(() => toSavePayload(entries, LEC_TUT), /Ezz has no component/)
    const decided = entries.map((e) => (e.staffId === 2 ? chooseComponent(e, 'Tutorial', LEC_TUT) : e))
    const body = toSavePayload(decided, LEC_TUT)
    assert.deepEqual(body.staff.map((s) => s.components), [['Lecture'], ['Tutorial'], ['Tutorial']])
  })
})

describe('what must stay exactly as it is', () => {
  it('a course with every component keeps every TA component, in the same order of people', () => {
    const entries = [doctor(1, 'Maged', true), ta(2, 'Hend', ['Tutorial', 'Lab']), ta(3, 'Paula', ['Lab'])]
    assert.equal(excludedComponents(entries, ALL).length, 0)
    assert.deepEqual(toSavePayload(entries, ALL).staff.map((s) => s.components), [['Lecture'], ['Tutorial', 'Lab'], ['Lab']])
  })

  it('Doctors are never affected, and only the stated primary stays primary', () => {
    const entries = [doctor(1, 'A', false), doctor(2, 'B', true), doctor(3, 'C', false), ta(4, 'T', ['Lab'])]
    const body = toSavePayload(entries, LEC_LAB)
    assert.deepEqual(body.staff.slice(0, 3).map((s) => [s.staffId, s.isPrimaryDoctor, s.components]), [[1, false, ['Lecture']], [2, true, ['Lecture']], [3, false, ['Lecture']]])
    assert.equal(excludedComponents(entries, LEC_LAB).length, 0)
  })

  it('the list that was passed in is never changed by these helpers (nothing is written until Save)', () => {
    const entries = [doctor(1, 'Rowaida', true), ta(2, 'Omar Khorshed', ['Tutorial', 'Lab']), ta(3, 'Ezz', ['Tutorial'])]
    const before = snapshot(entries)
    excludedComponents(entries, LEC_LAB)
    try { toSavePayload(entries, LEC_LAB) } catch { /* Ezz needs a decision */ }
    chooseComponent(entries[2], 'Lab', LEC_LAB)
    assert.deepEqual(entries, before)
  })

  it('every TA and every course are the same list of people in the saved body: nobody is added or dropped', () => {
    const entries = [doctor(1, 'D', true), ta(2, 'X', ['Tutorial', 'Lab']), ta(3, 'Y', ['Lab']), ta(4, 'Z', ['Tutorial', 'Lab'])]
    assert.deepEqual(toSavePayload(entries, LEC_LAB).staff.map((s) => s.staffId), [1, 2, 3, 4])
  })
})

describe('the helpers', () => {
  it('a TA never teaches the Lecture: it is unusable even though every course has one', () => {
    assert.deepEqual(unsupportedComponents(['Lecture', 'Lab'], ALL), ['Lecture'])
    assert.deepEqual(supportedComponents(['Lecture', 'Lab'], ALL), ['Lab'])
  })

  it('results are in the fixed order Lecture, Tutorial, Lab', () => {
    assert.deepEqual(supportedComponents(['Lab', 'Tutorial'], ALL), ['Tutorial', 'Lab'])
    assert.deepEqual(unsupportedComponents(['Lab', 'Tutorial'], ['Lecture']), ['Tutorial', 'Lab'])
  })

  it('choosing a component for a partly usable TA adds it to what is kept', () => {
    const both = ta(2, 'X', ['Lab', 'Tutorial'])
    assert.deepEqual(chooseComponent(both, 'Lab', LEC_LAB).components, ['Lab'])
    assert.deepEqual(chooseComponent(ta(2, 'X', ['Lab']), 'Tutorial', ALL).components, ['Tutorial', 'Lab'])
  })

  it('a Lecture-only course: every TA component is unusable and the TA must be removed', () => {
    const entries = [doctor(1, 'D', true), ta(2, 'X', ['Tutorial'])]
    assert.equal(needingDecision(excludedComponents(entries, ['Lecture'])).length, 1)
    assert.throws(() => toSavePayload(entries, ['Lecture']))
  })
})
