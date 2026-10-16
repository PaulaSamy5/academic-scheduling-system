import type { Section, Specialization } from './types'

/**
 * Mirror of the backend's SpecializationScope. A Department exists as one row per Level (linked copies sharing
 * Academic Year, Program and name). A Specialization is stored against the copy it was created in (`sectionId`) and
 * is usable in every copy of that Department at or above its minimum level.
 */
export function sameDepartment(a: Section, b: Section): boolean {
  return a.academicYearId === b.academicYearId && a.programId === b.programId && a.name.toLowerCase() === b.name.toLowerCase()
}

/** The specializations a Department copy offers: its own Department's, started by this copy's Level. */
export function specializationsForDepartment(
  all: Specialization[],
  sections: Section[],
  target: Section | undefined,
): Specialization[] {
  if (!target) return []
  return all.filter((s) => {
    const owner = sections.find((x) => x.id === s.sectionId)
    return !!owner && sameDepartment(owner, target) && target.level >= s.minimumLevel
  })
}
