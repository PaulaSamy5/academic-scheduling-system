// Regression tests for the optional Primary Doctor in the Assign staff dialog (R-STF-09): nothing picks a primary for the person.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { addDoctorEntry, hasNoPrimary, removeDoctorEntry, togglePrimary, type DoctorEntryLike } from '../src/pages/courseStaff/primaryDoctor.ts'
import { toSavePayload } from '../src/pages/courseStaff/staffComponents.ts'

type E = DoctorEntryLike & { fullName: string; components: ('Lecture' | 'Tutorial' | 'Lab')[] }
const doc = (staffId: number, isPrimary = false): E => ({ staffId, fullName: `Dr ${staffId}`, role: 'Doctor', isPrimary, components: ['Lecture'] })
const ta = (staffId: number): E => ({ staffId, fullName: `TA ${staffId}`, role: 'TeachingAssistant', isPrimary: false, components: ['Tutorial'] })
const primaries = (es: readonly E[]) => es.filter((e) => e.isPrimary).map((e) => e.staffId)

describe('adding Doctors', () => {
  it('the first Doctor is not made primary', () => {
    assert.deepEqual(primaries(addDoctorEntry([], doc(1))), [])
  })

  it('several Doctors can be added with no primary at all', () => {
    const list = [1, 2, 3].reduce<E[]>((acc, id) => addDoctorEntry(acc, doc(id)), [])
    assert.equal(list.length, 3)
    assert.deepEqual(primaries(list), [])
    assert.equal(hasNoPrimary(list), true)
  })

  it('a new Doctor never takes the primary from the one who has it', () => {
    assert.deepEqual(primaries(addDoctorEntry([doc(1, true)], doc(2))), [1])
  })

  it('a Doctor arriving flagged primary is not primary until the star is pressed', () => {
    assert.deepEqual(primaries(addDoctorEntry([], doc(1, true))), [])
  })
})

describe('choosing the primary', () => {
  it('the star makes exactly one Doctor primary and moves it from another', () => {
    assert.deepEqual(primaries(togglePrimary([doc(1), doc(2)], 2)), [2])
    assert.deepEqual(primaries(togglePrimary([doc(1, true), doc(2)], 2)), [2])
  })

  it('pressing the star of the primary clears it, leaving none', () => {
    const list = togglePrimary([doc(1, true), doc(2)], 1)
    assert.deepEqual(primaries(list), [])
    assert.equal(list.length, 2)
  })

  it('never touches a TA', () => {
    const list = togglePrimary([doc(1), ta(9)], 1)
    assert.equal(list.find((e) => e.staffId === 9)!.isPrimary, false)
    assert.deepEqual(list.find((e) => e.staffId === 9), ta(9))
  })
})

describe('removing Doctors', () => {
  it('removing the primary leaves no primary: the next Doctor is not promoted', () => {
    const r = removeDoctorEntry([doc(1, true), doc(2), doc(3)], 1)
    assert.deepEqual(r.entries.map((e) => e.staffId), [2, 3])
    assert.deepEqual(primaries(r.entries), [])
    assert.equal(r.removedPrimary?.staffId, 1)         // "no primary selected" is told apart from "the primary was removed"
    assert.equal(hasNoPrimary(r.entries), true)
  })

  it('removing a Doctor who is not primary keeps the primary and reports nothing removed', () => {
    const r = removeDoctorEntry([doc(1, true), doc(2)], 2)
    assert.deepEqual(primaries(r.entries), [1])
    assert.equal(r.removedPrimary, null)
  })

  it('removing the only Doctor leaves nobody and no primary', () => {
    const r = removeDoctorEntry([doc(1, true), ta(9)], 1)
    assert.deepEqual(r.entries.map((e) => e.staffId), [9])
    assert.equal(hasNoPrimary(r.entries), false)       // no Doctors at all is a different thing from Doctors with none primary
  })
})

describe('what is saved', () => {
  it('Doctors with no primary are sent with no primary: the payload never adds one', () => {
    const body = toSavePayload([doc(1), doc(2), ta(9)], ['Lecture', 'Tutorial'])
    assert.deepEqual(body.staff.map((s) => [s.staffId, s.isPrimaryDoctor]), [[1, false], [2, false], [9, undefined]])
  })

  it('an explicit primary is sent exactly as chosen', () => {
    const body = toSavePayload([doc(1), doc(2, true)], ['Lecture'])
    assert.deepEqual(body.staff.map((s) => [s.staffId, s.isPrimaryDoctor]), [[1, false], [2, true]])
  })
})
