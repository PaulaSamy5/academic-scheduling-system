import assert from 'node:assert/strict'
import { test } from 'node:test'
import { addGroups, addTaGroups, groupHolder, linkSignature, removeGroup, type LinkedEntry } from '../src/pages/courseStaff/groupLinks.ts'

const ta = (staffId: number, components: LinkedEntry['components'], groupIds?: number[]): LinkedEntry => ({ staffId, fullName: `TA${staffId}`, role: 'TeachingAssistant', components, groupIds })
const doc = (staffId: number, groupIds?: number[]): LinkedEntry => ({ staffId, fullName: `Dr${staffId}`, role: 'Doctor', components: ['Lecture'], groupIds })

test('a TA can have several groups, kept without duplicates', () => {
  const once = addTaGroups([ta(1, ['Lab'])], 1, [10, 11])
  assert.deepEqual(once.entries[0].groupIds, [10, 11])
  assert.deepEqual(once.refused, [])
  assert.deepEqual(addTaGroups(once.entries, 1, [11, 12]).entries[0].groupIds, [10, 11, 12])
  assert.deepEqual(removeGroup(once.entries, 1, 10)[0].groupIds, [11])
})

test('a group already held by another TA of the same component is refused', () => {
  const entries = [ta(1, ['Lab'], [10]), ta(2, ['Lab'])]
  assert.equal(groupHolder(entries, 2, 10)?.staffId, 1)
  const r = addTaGroups(entries, 2, [10, 11])
  assert.deepEqual(r.refused, [10])
  assert.deepEqual(r.entries[1].groupIds, [11])   // the free one is still added
})

test('a Tutorial TA and a Lab TA can share a group', () => {
  const entries = [ta(1, ['Tutorial'], [10]), ta(2, ['Lab'])]
  assert.equal(groupHolder(entries, 2, 10), undefined)
  assert.deepEqual(addTaGroups(entries, 2, [10]).entries[1].groupIds, [10])
})

test('a doctor can hold many groups and the same group is never listed twice', () => {
  let entries: LinkedEntry[] = [doc(5)]
  entries = addGroups(entries, 5, [1, 2, 3])
  entries = addGroups(entries, 5, [3, 4])
  assert.deepEqual(entries[0].groupIds, [1, 2, 3, 4])
  assert.deepEqual(removeGroup(entries, 5, 2)[0].groupIds, [1, 3, 4])
})

test('the signature ignores order but notices a change', () => {
  assert.equal(linkSignature([doc(1, [2, 1])]), linkSignature([doc(1, [1, 2])]))
  assert.notEqual(linkSignature([doc(1, [1])]), linkSignature([doc(1, [1, 2])]))
  assert.equal(linkSignature([doc(1)]), linkSignature([doc(1, [])]))
})

// ── The picker only offers the course's own audience ───────────────────────────────────────────────────────────────────────────
import { EMPTY_SELECTION, groupOptions, nextStep } from '../src/api/audienceSelection.ts'
import { scopeToAudience } from '../src/pages/courseStaff/groupLinks.ts'
import type { Group } from '../src/api/types.ts'

const grp = (id: number, name: string, programId: number, level: number, sectionId: number | null = null): Group => ({
  id, academicYearId: 2, name, programId, programName: `P${programId}`, specializationId: null, specializationName: null, level, sectionId, sectionName: null,
  studentCount: 30, isArchived: false, displayName: `${name} P${programId} L${level}`, sessionCount: 0,
})
const programs = [{ id: 7, name: 'Business', isActive: true, specializations: [] }, { id: 8, name: 'Business Technology', isActive: true, specializations: [] }]
const sections = [{ id: 70, academicYearId: 2, name: 'Marketing', programId: 7, programName: 'Business', level: 3, groupCount: 1 }, { id: 71, academicYearId: 2, name: 'Finance', programId: 7, programName: 'Business', level: 3, groupCount: 1 }]
const world = {
  programs, sections,
  groups: [grp(1, 'A', 8, 1), grp(2, 'B', 8, 1), grp(3, 'A', 7, 1), grp(4, 'M1', 7, 3, 70), grp(5, 'F1', 7, 3, 71), grp(6, 'A', 8, 2)],
}
const aud = (programId: number | null, level: number | null, sectionId: number | null = null) => ({ programId, level, sectionId, specializationId: null })

test('a course for one program and level offers only those groups, and the picker goes straight to them', () => {
  const { data, scoped } = scopeToAudience(world, [aud(8, 1)])
  assert.equal(scoped, true)
  assert.deepEqual(data.groups.map((g) => g.id), [1, 2])
  assert.deepEqual(data.programs.map((p) => p.id), [8])
  assert.equal(nextStep(data, EMPTY_SELECTION), 'group')
  assert.deepEqual(groupOptions(data, EMPTY_SELECTION).map((g) => g.id), [1, 2])
})

test('a common course (any program) at one level reaches every program at that level', () => {
  const { data } = scopeToAudience(world, [aud(null, 1)])
  assert.deepEqual(data.groups.map((g) => g.id), [1, 2, 3])
  assert.equal(nextStep(data, EMPTY_SELECTION), 'program')
})

test('a course for one department offers only that department, so the department question is gone', () => {
  const { data } = scopeToAudience(world, [aud(7, 3, 70)])
  assert.deepEqual(data.groups.map((g) => g.id), [4])
  assert.deepEqual(data.sections.map((s) => s.id), [70])
  // One department is asked about unless the picker is told to choose a lone department itself.
  assert.equal(nextStep(data, EMPTY_SELECTION), 'department')
  assert.equal(nextStep(data, EMPTY_SELECTION, { autoSingleDepartment: true }), 'group')
  assert.deepEqual(groupOptions(data, EMPTY_SELECTION, { autoSingleDepartment: true }).map((g) => g.id), [4])
})

test('several audiences add up, and with no audience nothing is narrowed', () => {
  assert.deepEqual(scopeToAudience(world, [aud(8, 1), aud(8, 2)]).data.groups.map((g) => g.id), [1, 2, 6])
  const open = scopeToAudience(world, [])
  assert.equal(open.scoped, false)
  assert.equal(open.data, world)
})
