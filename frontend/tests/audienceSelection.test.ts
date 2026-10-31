// Progressive audience selection: Program -> Level -> Department -> optional Specialization -> Group(s), derived from the API's structure.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  EMPTY_SELECTION, addGroup, breadcrumb, chooseDepartment, chooseLevel, chooseProgram, chooseSpecialization, clearFrom, departmentOptions, groupOptions,
  isSelectable, levelOptions, nextStep, pickerSteps, programOptions, resolve, specializationOptions, type AudienceData,
} from '../src/api/audienceSelection.ts'

// Shaped like production: Business Technology has Departments only at Levels 3-4 (Levels 1-2 are stored as plain groups);
// Business has Departments at Levels 3-4, with the Marketing specialization inside "Business Administration" from Level 4.
const sec = (id: number, programId: number, level: number, name: string) => ({ id, academicYearId: 2, name, programId, programName: programId === 1 ? 'Business' : 'Business Technology', level, groupCount: 0 })
const grp = (id: number, name: string, programId: number, level: number, sectionId: number | null = null, specializationId: number | null = null, isArchived = false) => ({
  id, academicYearId: 2, name, programId, programName: null, specializationId, specializationName: null, level, sectionId, sectionName: null, studentCount: null, isArchived, displayName: `${name} · L${level}`, sessionCount: 0,
})
const data: AudienceData = {
  programs: [
    { id: 1, name: 'Business', isActive: true, specializations: [
      { id: 20, programId: 1, sectionId: 53, name: 'HR', isActive: true, parentSpecializationId: null, minimumLevel: 4 },
      { id: 21, programId: 1, sectionId: 53, name: 'Marketing', isActive: true, parentSpecializationId: null, minimumLevel: 4 },
    ] },
    { id: 7, name: 'Business Technology', isActive: true, specializations: [] },
    { id: 9, name: 'Empty Program', isActive: true, specializations: [] },
  ],
  sections: [
    sec(52, 1, 3, 'Business Administration'), sec(53, 1, 4, 'Business Administration'), sec(50, 1, 3, 'Accounting'),
    sec(18, 7, 3, 'MIS'), sec(22, 7, 4, 'MIS'), sec(19, 7, 3, 'MKI'),
  ],
  groups: [
    grp(161, 'A', 7, 1), grp(162, 'B', 7, 1), grp(305, 'A', 7, 2), grp(306, 'B', 7, 2),
    grp(310, 'MIS', 7, 3, 18), grp(314, 'MIS', 7, 4, 22), grp(312, 'MKI', 7, 3, 19),
    grp(318, 'G1', 1, 1), grp(319, 'G2', 1, 1), grp(320, 'A', 1, 2),
    grp(322, 'Business', 1, 3, 52), grp(321, 'Accounting', 1, 3, 50),
    grp(327, 'Marketing', 1, 4, 53, 21), grp(330, 'General', 1, 4, 53), grp(331, 'Old', 1, 4, 53, null, true),
  ],
}

describe('what each step offers (from the real structure)', () => {
  it('lists only programs that have something to pick', () => {
    assert.deepEqual(programOptions(data).map((p) => p.id), [1, 7])
  })
  it('lists the levels inside the chosen program only', () => {
    assert.deepEqual(levelOptions(data, 7), [1, 2, 3, 4])
    assert.deepEqual(levelOptions(data, 1), [1, 2, 3, 4])
    assert.deepEqual(levelOptions(data, null), [])
  })
  it('shows only the departments of that program at that level', () => {
    assert.deepEqual(departmentOptions(data, 7, 3).map((d) => d.name), ['MIS', 'MKI'])
    assert.deepEqual(departmentOptions(data, 7, 4).map((d) => d.name), ['MIS'])
    assert.deepEqual(departmentOptions(data, 1, 3).map((d) => d.name), ['Accounting', 'Business Administration'])
    assert.deepEqual(departmentOptions(data, 7, 1), [])
  })
  it('shows specializations only for their own department, and only from the level they open at', () => {
    const l4 = data.sections.find((s) => s.id === 53)!, l3 = data.sections.find((s) => s.id === 52)!
    assert.deepEqual(specializationOptions(data, l4).map((s) => s.name), ['HR', 'Marketing'])
    assert.deepEqual(specializationOptions(data, l3), [])                              // opens at Level 4, so not at Level 3
    assert.deepEqual(specializationOptions(data, data.sections.find((s) => s.id === 22)!), [])   // another department
    assert.deepEqual(specializationOptions(data, null), [])
  })
  it('shows only the groups of the selected department, or of the selected specialization', () => {
    const base = chooseDepartment(chooseLevel(chooseProgram(EMPTY_SELECTION, 1), 4), 53)
    assert.deepEqual(groupOptions(data, base).map((g) => g.id), [330, 327])               // 'General' and 'Marketing' (archived 'Old' hidden)
    assert.deepEqual(groupOptions(data, chooseSpecialization(base, 21)).map((g) => g.id), [327])
    assert.deepEqual(groupOptions(data, chooseDepartment(chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 3), 18)).map((g) => g.id), [310])
  })
  it('a level stored without departments goes straight to its groups (nothing is invented)', () => {
    const s = chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 1)
    assert.equal(nextStep(data, s), 'group')
    assert.deepEqual(groupOptions(data, s).map((g) => g.name), ['A', 'B'])
    assert.deepEqual(groupOptions(data, chooseLevel(chooseProgram(EMPTY_SELECTION, 1), 1)).map((g) => g.name), ['G1', 'G2'])
  })
  it('a level that has departments asks for one first and lists no groups until then', () => {
    const s = chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 3)
    assert.equal(nextStep(data, s), 'department')
    assert.deepEqual(groupOptions(data, s), [])
  })
})

describe('the order of the questions', () => {
  it('asks program, then level, then department, then groups', () => {
    let s = EMPTY_SELECTION
    assert.equal(nextStep(data, s), 'program')
    s = chooseProgram(s, 7); assert.equal(nextStep(data, s), 'level')
    s = chooseLevel(s, 4); assert.equal(nextStep(data, s), 'department')
    s = chooseDepartment(s, 22); assert.equal(nextStep(data, s), 'group')
  })
  it('does not ask again what the screen already decides', () => {
    assert.equal(nextStep(data, EMPTY_SELECTION, { lockedProgramId: 7, lockedLevel: 3 }), 'department')
    assert.equal(nextStep(data, EMPTY_SELECTION, { lockedProgramId: 7 }), 'level')
    assert.equal(nextStep(data, EMPTY_SELECTION, { lockedLevel: 2 }), 'program')
    assert.equal(nextStep(data, EMPTY_SELECTION, { lockedProgramId: 7, lockedLevel: 1 }), 'group')
  })
  it('skips a question that has exactly one possible answer', () => {
    const one: AudienceData = { programs: [data.programs[1]], sections: [], groups: [grp(1, 'A', 7, 1)] }
    assert.deepEqual(resolve(EMPTY_SELECTION, {}, one), { programId: 7, level: 1, departmentId: null, specializationId: null })
    assert.equal(nextStep(one, EMPTY_SELECTION), 'group')
  })
  it('a locked step cannot be changed by a stale selection', () => {
    assert.equal(resolve({ ...EMPTY_SELECTION, programId: 1 }, { lockedProgramId: 7 }, data).programId, 7)
  })
})

describe('changing a parent resets what depends on it', () => {
  const full = { programId: 1, level: 4, departmentId: 53, specializationId: 21 }
  it('program resets level, department and specialization', () => assert.deepEqual(chooseProgram(full, 7), { programId: 7, level: null, departmentId: null, specializationId: null }))
  it('level resets department and specialization', () => assert.deepEqual(chooseLevel(full, 3), { programId: 1, level: 3, departmentId: null, specializationId: null }))
  it('department resets specialization', () => assert.deepEqual(chooseDepartment(full, 52), { programId: 1, level: 4, departmentId: 52, specializationId: null }))
  it('specialization is optional and can be cleared without touching the rest', () => assert.deepEqual(chooseSpecialization(full, null), { programId: 1, level: 4, departmentId: 53, specializationId: null }))
  it('going back to a step clears it and everything below', () => {
    assert.deepEqual(clearFrom(full, 'level'), { programId: 1, level: null, departmentId: null, specializationId: null })
    assert.deepEqual(clearFrom(full, 'specialization'), { programId: 1, level: 4, departmentId: 53, specializationId: null })
  })
})

describe('no duplicates', () => {
  it('an already-selected group is not selectable again and is not added twice', () => {
    assert.equal(isSelectable(310, [310, 312]), false)
    assert.equal(isSelectable(314, [310, 312]), true)
    assert.deepEqual(addGroup([310], 310), [310])
    assert.deepEqual(addGroup([310], 312), [310, 312])
  })
})

describe('labels', () => {
  it('uses "Department", never "Section", and marks decided steps as locked', () => {
    const crumbs = breadcrumb(data, chooseSpecialization(chooseDepartment(chooseLevel(chooseProgram(EMPTY_SELECTION, 1), 4), 53), 21), { lockedLevel: 4 })
    assert.deepEqual(crumbs.map((c) => [c.step, c.label, c.locked]), [['program', 'Business', false], ['level', 'Level 4', true], ['department', 'Business Administration', false], ['specialization', 'Marketing', false]])
    assert.ok(!JSON.stringify(crumbs).toLowerCase().includes('section'))
  })
})

describe('Levels 1 and 2 go straight to groups', () => {
  // even if the data held a Department at Level 1 or 2, those levels are not divided into Departments
  const odd: AudienceData = { ...data, sections: [...data.sections, sec(99, 7, 2, 'Stray'), sec(98, 7, 1, 'Stray')] }
  it('never asks for a department at Level 1 or 2', () => {
    for (const level of [1, 2]) {
      const s = chooseLevel(chooseProgram(EMPTY_SELECTION, 7), level)
      assert.equal(nextStep(odd, s), 'group')
      assert.deepEqual(departmentOptions(odd, 7, level), [])
      assert.ok(groupOptions(odd, s).length > 0)
    }
  })
  it('still asks from Level 3', () => {
    assert.equal(nextStep(odd, chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 3)), 'department')
    assert.equal(nextStep(odd, chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 4)), 'department')
  })
})

describe('the numbered path', () => {
  const keys = (s: ReturnType<typeof pickerSteps>) => s.map((x) => `${x.key}:${x.state}`)
  it('Level 1-2: Program, Level, Groups (no department, no specialization)', () => {
    assert.deepEqual(keys(pickerSteps(data, chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 1))), ['program:done', 'level:done', 'group:current'])
    assert.deepEqual(keys(pickerSteps(data, chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 2))), ['program:done', 'level:done', 'group:current'])
  })
  it('Level 3-4: Program, Level, Department, then (optional) Specialization, then Groups', () => {
    const l4 = chooseLevel(chooseProgram(EMPTY_SELECTION, 1), 4)
    assert.deepEqual(keys(pickerSteps(data, l4)), ['program:done', 'level:done', 'department:current', 'group:todo'])
    const dept = chooseDepartment(l4, 53)
    const steps = pickerSteps(data, dept)
    assert.deepEqual(keys(steps), ['program:done', 'level:done', 'department:done', 'specialization:todo', 'group:current'])
    assert.equal(steps.find((x) => x.key === 'specialization')!.optional, true)
    assert.equal(steps.find((x) => x.key === 'department')!.value, 'Business Administration')
  })
  it('a department without specializations has no specialization step', () => {
    assert.ok(!pickerSteps(data, chooseDepartment(chooseLevel(chooseProgram(EMPTY_SELECTION, 7), 3), 18)).some((x) => x.key === 'specialization'))
  })
  it('steps the screen decides are locked, and the first open question is current', () => {
    const steps = pickerSteps(data, EMPTY_SELECTION, { lockedProgramId: 7, lockedLevel: 3 })
    assert.deepEqual(keys(steps), ['program:locked', 'level:locked', 'department:current', 'group:todo'])
  })
  it('starts at the program when nothing is known', () => {
    assert.deepEqual(keys(pickerSteps(data, EMPTY_SELECTION)), ['program:current', 'level:todo', 'group:todo'])
  })
})

describe('chosen groups survive moving around the path', () => {
  it('changing a parent clears only the choices below it, never the chosen groups (those live outside the path)', () => {
    const chosen = addGroup(addGroup([], 310), 327)                     // a Business Technology L3 group and a Business L4 group
    const afterProgram = chooseProgram({ programId: 7, level: 3, departmentId: 18, specializationId: null }, 1)
    assert.deepEqual(afterProgram, { programId: 1, level: null, departmentId: null, specializationId: null })
    assert.deepEqual(chosen, [310, 327])
  })
})
