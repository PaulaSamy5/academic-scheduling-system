// Timetable program tabs: which tabs exist, what each opens on, and that groups never cross programs.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { groupsOf, programTabs, resolveSelection } from '../src/api/programTabs.ts'
import type { AudienceData } from '../src/api/audienceSelection.ts'

const sec = (id: number, programId: number, level: number, name: string) => ({ id, academicYearId: 2, name, programId, programName: programId === 1 ? 'Business' : 'Business Technology', level, groupCount: 0 })
const grp = (id: number, name: string, programId: number, level: number, sectionId: number | null = null, sectionName: string | null = null, isArchived = false) => ({
  id, academicYearId: 2, name, programId, programName: null, specializationId: null, specializationName: null, level, sectionId, sectionName, studentCount: null, isArchived, displayName: `${name} · L${level}`, sessionCount: 0,
})
const data: AudienceData = {
  programs: [
    { id: 7, name: 'Business Technology', isActive: true, specializations: [] },
    { id: 1, name: 'Business', isActive: true, specializations: [] },
    { id: 9, name: 'Empty Program', isActive: true, specializations: [] },
  ],
  sections: [sec(52, 1, 3, 'Business Administration'), sec(50, 1, 3, 'Accounting'), sec(18, 7, 3, 'MIS')],
  groups: [
    grp(162, 'B', 7, 1), grp(161, 'A', 7, 1), grp(305, 'A', 7, 2),
    grp(319, 'G2', 1, 1), grp(318, 'G1', 1, 1), grp(320, 'A', 1, 2),
    grp(322, 'Business', 1, 3, 52, 'Business Administration'), grp(321, 'Accounting', 1, 3, 50, 'Accounting'), grp(323, 'Old', 1, 3, 50, 'Accounting', true),
    grp(310, 'MIS', 7, 3, 18, 'MIS'),
  ],
}
const LEVELS = [1, 2, 3, 4]

describe('program tabs', () => {
  it('lists the active programs, Business first, with BT as the short label', () => {
    const tabs = programTabs({ ...data, programs: data.programs.filter((p) => p.id !== 9) })
    assert.deepEqual(tabs.map((t) => [t.id, t.label, t.name]), [[1, 'Business', 'Business'], [7, 'BT', 'Business Technology']])
  })
  it('keeps the tab of an active program that has no groups yet, and drops an inactive one', () => {
    const tabs = programTabs({ programs: [...data.programs, { id: 11, name: 'Retired', isActive: false, specializations: [] }], sections: [], groups: [] })
    assert.deepEqual(tabs.map((t) => t.id), [1, 7, 9])
  })
})

describe('groups of a program and level', () => {
  it('never mixes programs', () => {
    assert.deepEqual(groupsOf(data.groups, 1, 1).map((g) => g.id), [318, 319])
    assert.deepEqual(groupsOf(data.groups, 7, 1).map((g) => g.id), [161, 162])
    for (const level of LEVELS) {
      assert.ok(groupsOf(data.groups, 1, level).every((g) => g.programId === 1))
      assert.ok(groupsOf(data.groups, 7, level).every((g) => g.programId === 7))
    }
  })
  it('skips archived groups and keeps a department together at Level 3-4', () => {
    assert.deepEqual(groupsOf(data.groups, 1, 3).map((g) => g.id), [321, 322])   // Accounting before Business Administration, archived "Old" gone
  })
  it('is empty without a program or level, or when the level has no groups', () => {
    assert.deepEqual(groupsOf(data.groups, null, 1), [])
    assert.deepEqual(groupsOf(data.groups, 1, null), [])
    assert.deepEqual(groupsOf(data.groups, 7, 4), [])
  })
})

describe('what a tab opens on', () => {
  it('Business and BT each default to Level 1 and the first group of Level 1', () => {
    assert.deepEqual(resolveSelection(data.groups, 1, LEVELS, undefined), { level: 1, groupId: 318 })
    assert.deepEqual(resolveSelection(data.groups, 7, LEVELS, undefined), { level: 1, groupId: 161 })
  })
  it('restores what the tab remembered', () => {
    assert.deepEqual(resolveSelection(data.groups, 1, LEVELS, { level: 3, groupId: 322 }), { level: 3, groupId: 322 })
  })
  it('never keeps another program\'s group: a remembered group not in this program/level falls back to its first group', () => {
    assert.deepEqual(resolveSelection(data.groups, 7, LEVELS, { level: 1, groupId: 318 }), { level: 1, groupId: 161 })
    assert.deepEqual(resolveSelection(data.groups, 1, LEVELS, { level: 2, groupId: 161 }), { level: 2, groupId: 320 })
  })
  it('an unknown remembered level falls back to Level 1; a level with no groups has no group', () => {
    assert.deepEqual(resolveSelection(data.groups, 1, LEVELS, { level: 9, groupId: 322 }), { level: 1, groupId: 318 })
    assert.deepEqual(resolveSelection(data.groups, 7, LEVELS, { level: 4, groupId: null }), { level: 4, groupId: null })
  })
})
