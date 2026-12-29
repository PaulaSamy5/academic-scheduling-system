import { levelLabel, type Group, type Program, type Section } from './types.ts'
import { compareGroups } from './groupOrder.ts'

/**
 * Progressive audience selection: Program → Level → Department → (optional) Specialization → Group(s).
 *
 * Everything is derived from the academic structure the API returns (programs with their specializations, the year's
 * Departments, the year's Groups). Nothing here invents a branch: a Level that the API shows no Departments for simply
 * goes straight to its Groups, because that is how those Groups are stored.
 *
 *  - Level belongs inside Program; a Department belongs inside a Level (and a Program); a Group belongs inside a Department.
 *  - A Specialization is optional and belongs to a Department (by name, like its copies at higher Levels), never to a Level.
 *  - A Group may also sit under a Specialization.
 */

export interface AudienceData {
  programs: Program[]
  sections: Section[]
  groups: Group[]
}

export interface AudienceSelection {
  programId: number | null
  level: number | null
  departmentId: number | null
  specializationId: number | null
}

/** What the surrounding screen already decides, so the picker does not ask again. */
export interface AudienceContext {
  lockedProgramId?: number | null
  lockedLevel?: number | null
  /** When a Level has exactly one Department, choose it without asking (used where the audience is already narrowed to one course's). */
  autoSingleDepartment?: boolean
}

export const EMPTY_SELECTION: AudienceSelection = { programId: null, level: null, departmentId: null, specializationId: null }

export type AudienceStep = 'program' | 'level' | 'department' | 'group'

const live = (groups: Group[]) => groups.filter((g) => !g.isArchived)

/** Programs that actually have something to pick (a Department or a Group), in name order. */
export function programOptions(data: AudienceData): Program[] {
  const used = new Set<number>()
  for (const s of data.sections) used.add(s.programId)
  for (const g of live(data.groups)) if (g.programId !== null) used.add(g.programId)
  return data.programs.filter((p) => p.isActive && used.has(p.id)).sort((a, b) => a.name.localeCompare(b.name))
}

/** Levels present inside a Program (through its Departments or its Groups). */
export function levelOptions(data: AudienceData, programId: number | null): number[] {
  if (programId === null) return []
  const levels = new Set<number>()
  for (const s of data.sections) if (s.programId === programId) levels.add(s.level)
  for (const g of live(data.groups)) if (g.programId === programId && g.level !== null) levels.add(g.level)
  return [...levels].sort((a, b) => a - b)
}

/** Levels 1 and 2 are not divided into Departments: they go straight to their Groups. */
export const LEVELS_WITH_DEPARTMENTS_FROM = 3

/** Only the Departments of this Program at this Level (none at Levels 1-2, whatever the data holds). */
export function departmentOptions(data: AudienceData, programId: number | null, level: number | null): Section[] {
  if (programId === null || level === null || level < LEVELS_WITH_DEPARTMENTS_FROM) return []
  return data.sections.filter((s) => s.programId === programId && s.level === level).sort((a, b) => a.name.localeCompare(b.name))
}

/**
 * The optional Specializations of one Department at its Level: those whose owning Department has the same name in the
 * same Program (mirrors the backend's SpecializationScope) and that are open at this Level.
 */
export function specializationOptions(data: AudienceData, department: Section | null): Program['specializations'] {
  if (!department) return []
  const program = data.programs.find((p) => p.id === department.programId)
  if (!program) return []
  const ownerName = (sectionId: number) => data.sections.find((s) => s.id === sectionId)?.name.trim().toLowerCase()
  return program.specializations
    .filter((sp) => sp.isActive && sp.minimumLevel <= department.level && ownerName(sp.sectionId) === department.name.trim().toLowerCase())
    .sort((a, b) => a.name.localeCompare(b.name))
}

export function resolve(selection: AudienceSelection, context: AudienceContext, data: AudienceData): AudienceSelection {
  let { programId, level, departmentId, specializationId } = selection
  if (context.lockedProgramId != null) programId = context.lockedProgramId
  if (programId === null) {
    const only = programOptions(data)
    if (only.length === 1) programId = only[0].id        // the structure itself decides it
  }
  if (context.lockedLevel != null) level = context.lockedLevel
  if (level === null && programId !== null) {
    const only = levelOptions(data, programId)
    if (only.length === 1) level = only[0]
  }
  if (context.autoSingleDepartment && departmentId === null && programId !== null && level !== null) {
    const only = departmentOptions(data, programId, level)
    if (only.length === 1) departmentId = only[0].id
  }
  return { programId, level, departmentId, specializationId }
}

/** The groups the current selection narrows down to. A Level with Departments needs a Department first. */
export function groupOptions(data: AudienceData, selection: AudienceSelection, context: AudienceContext = {}): Group[] {
  const s = resolve(selection, context, data)
  if (s.programId === null || s.level === null) return []
  const inLevel = live(data.groups).filter((g) => g.programId === s.programId && g.level === s.level)
  const departments = departmentOptions(data, s.programId, s.level)
  if (departments.length === 0) return inLevel.sort(byName)            // Levels 1-2 (or a level the API holds without Departments): straight to the groups
  if (s.departmentId === null) return []
  return inLevel
    .filter((g) => g.sectionId === s.departmentId && (s.specializationId === null || g.specializationId === s.specializationId))
    .sort(byName)
}

const byName = (a: Group, b: Group) => compareGroups(a, b)   // the shared group order

/** Which question comes next. */
export function nextStep(data: AudienceData, selection: AudienceSelection, context: AudienceContext = {}): AudienceStep {
  const s = resolve(selection, context, data)
  if (s.programId === null) return 'program'
  if (s.level === null) return 'level'
  if (departmentOptions(data, s.programId, s.level).length > 0 && s.departmentId === null) return 'department'
  return 'group'
}

// ── changing a choice resets everything below it ─────────────────────────────────────────────────────────────────────
export const chooseProgram = (_: AudienceSelection, programId: number | null): AudienceSelection => ({ programId, level: null, departmentId: null, specializationId: null })
export const chooseLevel = (s: AudienceSelection, level: number | null): AudienceSelection => ({ ...s, level, departmentId: null, specializationId: null })
export const chooseDepartment = (s: AudienceSelection, departmentId: number | null): AudienceSelection => ({ ...s, departmentId, specializationId: null })
export const chooseSpecialization = (s: AudienceSelection, specializationId: number | null): AudienceSelection => ({ ...s, specializationId })

/** Step back to (and clear) a step the user already answered. A step the context decides cannot be cleared. */
export function clearFrom(s: AudienceSelection, step: 'program' | 'level' | 'department' | 'specialization'): AudienceSelection {
  switch (step) {
    case 'program': return chooseProgram(s, null)
    case 'level': return chooseLevel(s, null)
    case 'department': return chooseDepartment(s, null)
    case 'specialization': return chooseSpecialization(s, null)
  }
}

/** A group can be added once: anything already chosen is shown but cannot be picked again. */
export const isSelectable = (groupId: number, selectedIds: readonly number[]): boolean => !selectedIds.includes(groupId)

export function addGroup(selectedIds: readonly number[], groupId: number): number[] {
  return isSelectable(groupId, selectedIds) ? [...selectedIds, groupId] : [...selectedIds]
}

/** Human labels for the breadcrumb ("Department", never "Section"). */
export function breadcrumb(data: AudienceData, selection: AudienceSelection, context: AudienceContext = {}): { step: 'program' | 'level' | 'department' | 'specialization'; label: string; locked: boolean }[] {
  const s = resolve(selection, context, data)
  const out: { step: 'program' | 'level' | 'department' | 'specialization'; label: string; locked: boolean }[] = []
  if (s.programId !== null) out.push({ step: 'program', label: data.programs.find((p) => p.id === s.programId)?.name ?? `Program ${s.programId}`, locked: context.lockedProgramId != null || programOptions(data).length === 1 })
  if (s.level !== null) out.push({ step: 'level', label: levelLabel(s.level), locked: context.lockedLevel != null || (s.programId !== null && levelOptions(data, s.programId).length === 1) })
  if (s.departmentId !== null) out.push({ step: 'department', label: data.sections.find((d) => d.id === s.departmentId)?.name ?? `Department ${s.departmentId}`, locked: false })
  if (s.specializationId !== null) {
    const name = data.programs.flatMap((p) => p.specializations).find((x) => x.id === s.specializationId)?.name
    out.push({ step: 'specialization', label: name ?? `Specialization ${s.specializationId}`, locked: false })
  }
  return out
}

export type PickerStepKey = 'program' | 'level' | 'department' | 'specialization' | 'group'
export type PickerStepState = 'locked' | 'done' | 'current' | 'todo'
export interface PickerStep { key: PickerStepKey; label: string; state: PickerStepState; value: string | null; optional: boolean }

/**
 * The numbered path shown above the choices. Only the questions that apply are listed: the Department step exists from
 * Level 3 (when the API has Departments there), the Specialization step only when the chosen Department has some (and is
 * optional), and Levels 1-2 go Program, Level, Groups. A step the screen already answers is "locked".
 */
export function pickerSteps(data: AudienceData, selection: AudienceSelection, context: AudienceContext = {}): PickerStep[] {
  const s = resolve(selection, context, data)
  const crumbs = breadcrumb(data, selection, context)
  const crumb = (k: string) => crumbs.find((c) => c.step === k)
  const current = nextStep(data, selection, context)
  const mk = (key: PickerStepKey, label: string, optional = false): PickerStep => {
    const c = key === 'group' ? undefined : crumb(key)
    const state: PickerStepState = c ? (c.locked ? 'locked' : 'done') : current === key ? 'current' : 'todo'
    return { key, label, state, value: c?.label ?? null, optional }
  }
  const steps: PickerStep[] = []
  if (programOptions(data).length > 1 || context.lockedProgramId != null) steps.push(mk('program', 'Program'))
  if (s.programId === null || levelOptions(data, s.programId).length > 1 || context.lockedLevel != null) steps.push(mk('level', 'Level'))
  const hasDepartments = s.programId !== null && s.level !== null && departmentOptions(data, s.programId, s.level).length > 0
  if (hasDepartments) {
    // A single Department that is chosen for the person is not a question, so it is not a step either.
    if (!(context.autoSingleDepartment && departmentOptions(data, s.programId!, s.level!).length === 1)) steps.push(mk('department', 'Department'))
    const dept = s.departmentId !== null ? data.sections.find((d) => d.id === s.departmentId) ?? null : null
    if (specializationOptions(data, dept).length > 0) steps.push(mk('specialization', 'Specialization', true))
  }
  steps.push({ key: 'group', label: 'Groups', state: current === 'group' ? 'current' : 'todo', value: null, optional: false })
  return steps
}
