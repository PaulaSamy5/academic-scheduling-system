import { levelLabel, type Audience, type Offering } from './types.ts'

/**
 * Mirror of the backend's `AudienceOverlap` rule (CourseScheduling.Domain). Keep the two in step.
 * Specialization never separates two audiences, so it is not part of the scope.
 */
export interface AudienceScope {
  programId: number | null
  level: number | null
  sectionId: number | null
}

export function overlaps(a: AudienceScope, b: AudienceScope): boolean {
  if (a.level !== null && b.level !== null && a.level !== b.level) return false
  if (a.programId === null || b.programId === null) return true
  if (a.programId !== b.programId) return false
  return !(a.sectionId !== null && b.sectionId !== null && a.sectionId !== b.sectionId)
}

const scopeOf = (a: Audience): AudienceScope => ({ programId: a.programId, level: a.level, sectionId: a.sectionId })

/** Human description of an existing audience, used in "already assigned to …" explanations. */
export function describeAudience(a: Audience): string {
  const level = a.level === null ? 'every level' : levelLabel(a.level)
  if (a.programId === null) return `Common for ${level}`
  const program = a.programName ?? 'its program'
  return a.sectionName ? `${program}, Department ${a.sectionName}, ${level}` : `${program}, ${level}`
}

/** The audience of `audiences` that stops a new audience at `candidate` being added, if any. */
export function findOverlap(audiences: Audience[], candidate: AudienceScope): Audience | undefined {
  return audiences.find((a) => overlaps(scopeOf(a), candidate))
}

export type CourseAvailability =
  | { state: 'available' }
  | { state: 'added' }
  | { state: 'blocked'; reason: string }

/**
 * Whether `courseId` can be offered to `candidate` this term. 'added' when the very same audience already exists
 * (same Program/Level/Department/Specialization); 'blocked' when a different audience overlaps it.
 */
export function courseAvailability(
  offerings: Offering[],
  courseId: number,
  candidate: AudienceScope & { specializationId: number | null },
): CourseAvailability {
  const audiences = offerings.find((o) => o.courseId === courseId)?.audiences ?? []
  const same = audiences.some(
    (a) => a.programId === candidate.programId && a.level === candidate.level
      && a.sectionId === candidate.sectionId && a.specializationId === candidate.specializationId,
  )
  if (same) return { state: 'added' }
  const clash = findOverlap(audiences, candidate)
  return clash ? { state: 'blocked', reason: `Already assigned to ${describeAudience(clash)}` } : { state: 'available' }
}
