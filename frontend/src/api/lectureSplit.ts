import { groupShortName } from './cardModel.ts'
import { expandRange, runsOf, type RangeError } from './groupOrder.ts'
import type {
  BatchInput,
  LectureSplitPlan,
  LectureSplitStatus,
  LectureSplitSummary,
  SessionFit,
  SessionLectureBatch,
  SaveLectureSplitRequest,
  RemovalAction,
} from './types'

/**
 * Lecture Splitting, the parts that are not React: how a distribution is edited and checked while typing, how a saved plan becomes
 * To Schedule cards, and how a session says whether it matches its plan. The server is always the authority (it re-validates and
 * recomputes the impact on save); this only keeps the screen honest while the user works, and it never decides a distribution:
 * every group lands in a lecture only because the user put it there.
 */

// ── names ─────────────────────────────────────────────────────────────────────────────────────────────────────

export interface NamedGroup { id: number; name: string }

/**
 * A readable list of groups in the group order: "A–F" for a run, "A, B" for two, "A–C, F" for a custom pick. `groups` is the ordered
 * list the runs are measured on; ids not in it are ignored.
 */
export function groupsLabel(ordered: readonly NamedGroup[], memberIds: Iterable<number>): string {
  const byId = new Map(ordered.map((g) => [g.id, g]))
  const label = (id: number) => groupShortName(byId.get(id)?.name ?? `#${id}`)
  return runsOf(ordered.map((g) => g.id), memberIds)
    .map((r) => (r.count === 1 ? label(r.first) : r.count === 2 ? `${label(r.first)}, ${label(r.last)}` : `${label(r.first)}–${label(r.last)}`))
    .join(', ')
}

export const defaultBatchLabel = (position: number) => `Lecture ${position}`

// ── the distribution being edited ────────────────────────────────────────────────────────────────────────────────

export interface DraftBatch {
  /** Stable key for React and for matching a draft to its issues; not an id. */
  key: string
  /** The saved batch's id, or null for a lecture that does not exist yet. */
  id: number | null
  /** The optional custom name ("" = default "Lecture N"). */
  label: string
  groupIds: number[]
  /** How the user is defining the groups: a From/To range, or picking groups one by one. */
  mode: 'range' | 'custom'
  from: number | null
  to: number | null
}

export function newDraft(key: string): DraftBatch {
  return { key, id: null, label: '', groupIds: [], mode: 'range', from: null, to: null }
}

/** The saved distribution as drafts. A batch that is one consecutive run reopens as a From/To range; any other reopens as a custom pick, as saved. */
export function draftsFromPlan(plan: Pick<LectureSplitPlan, 'batches'>, orderedIds: readonly number[]): DraftBatch[] {
  return plan.batches.map((b) => {
    const runs = runsOf(orderedIds, b.groupIds)
    const oneRun = runs.length === 1 && runs[0].count === b.groupIds.length
    return {
      key: `batch-${b.id}`,
      id: b.id,
      label: b.label ?? '',
      groupIds: [...b.groupIds],
      mode: oneRun ? 'range' : 'custom',
      from: oneRun ? runs[0].first : null,
      to: oneRun ? runs[0].last : null,
    }
  })
}

export const reorderedByGroup = (ids: readonly number[], orderedIds: readonly number[]) => {
  const rank = new Map(orderedIds.map((id, i) => [id, i]))
  return [...ids].sort((a, b) => (rank.get(a) ?? Infinity) - (rank.get(b) ?? Infinity))
}

/** Sets From and/or To. When both are chosen and the range is valid, the batch's groups are exactly that range; otherwise it holds no groups yet. */
export function withRange(d: DraftBatch, orderedIds: readonly number[], from: number | null, to: number | null): DraftBatch {
  if (from === null || to === null) return { ...d, mode: 'range', from, to, groupIds: [] }
  const result = expandRange(orderedIds, from, to)
  return { ...d, mode: 'range', from, to, groupIds: result.error === 'none' ? result.groupIds : [] }
}

/** Why the chosen From/To is not a range (To before From), or null when it is fine or not chosen yet. */
export function rangeProblem(d: DraftBatch, orderedIds: readonly number[]): RangeError | null {
  if (d.mode !== 'range' || d.from === null || d.to === null) return null
  const e = expandRange(orderedIds, d.from, d.to).error
  return e === 'none' ? null : e
}

export function toggleGroup(d: DraftBatch, groupId: number, orderedIds: readonly number[]): DraftBatch {
  const has = d.groupIds.includes(groupId)
  const ids = reorderedByGroup(has ? d.groupIds.filter((g) => g !== groupId) : [...d.groupIds, groupId], orderedIds)
  return { ...d, mode: 'custom', groupIds: ids, from: null, to: null }
}

/**
 * Puts the groups that are in no lecture yet into this one, because the user pressed "add the remaining groups here". Nothing is taken from
 * another lecture. If the result is one consecutive run it stays a From/To range, otherwise it becomes a custom pick.
 */
export function takeRemaining(d: DraftBatch, unassigned: readonly number[], orderedIds: readonly number[]): DraftBatch {
  const ids = reorderedByGroup([...new Set([...d.groupIds, ...unassigned])], orderedIds)
  const runs = runsOf(orderedIds, ids)
  if (runs.length === 1 && runs[0].count === ids.length) return { ...d, mode: 'range', groupIds: ids, from: runs[0].first, to: runs[0].last }
  return { ...d, mode: 'custom', groupIds: ids, from: null, to: null }
}

/** Switch to picking groups one by one, keeping what is already chosen. */
export const asCustom = (d: DraftBatch): DraftBatch => ({ ...d, mode: 'custom', from: null, to: null })

/** Back to From/To: only when the chosen groups are one consecutive run (or nothing yet), so nothing the user picked is lost. */
export function canUseRange(d: DraftBatch, orderedIds: readonly number[]): boolean {
  return d.groupIds.length === 0 || runsOf(orderedIds, d.groupIds).length === 1
}

export function asRange(d: DraftBatch, orderedIds: readonly number[]): DraftBatch {
  if (d.groupIds.length === 0) return { ...d, mode: 'range', from: null, to: null }
  const run = runsOf(orderedIds, d.groupIds)[0]
  return { ...d, mode: 'range', from: run.first, to: run.last }
}

/** The lectures that group ids appear in, for marking a group "in Lecture 2" in another lecture's pickers. */
export function ownerIndex(drafts: readonly DraftBatch[]): Map<number, number[]> {
  const owners = new Map<number, number[]>()
  drafts.forEach((d, i) => d.groupIds.forEach((g) => owners.set(g, [...(owners.get(g) ?? []), i])))
  return owners
}

export interface Coverage {
  total: number
  assigned: number
  /** Eligible groups in no lecture yet, in the group order. */
  unassigned: number[]
  /** Groups that are in more than one lecture, with the lecture positions (1-based). */
  duplicates: Map<number, number[]>
  /** Lectures (0-based) that hold no groups. */
  emptyBatches: number[]
  /** Group ids in a lecture that are not eligible. */
  notEligible: number[]
}

export function coverage(orderedEligibleIds: readonly number[], drafts: readonly DraftBatch[]): Coverage {
  const owners = ownerIndex(drafts)
  const eligible = new Set(orderedEligibleIds)
  const duplicates = new Map<number, number[]>()
  for (const [group, lectures] of owners) if (lectures.length > 1) duplicates.set(group, lectures.map((i) => i + 1))
  return {
    total: orderedEligibleIds.length,
    assigned: orderedEligibleIds.filter((id) => owners.has(id)).length,
    unassigned: orderedEligibleIds.filter((id) => !owners.has(id)),
    duplicates,
    emptyBatches: drafts.map((d, i) => (d.groupIds.length === 0 ? i : -1)).filter((i) => i >= 0),
    notEligible: [...owners.keys()].filter((id) => !eligible.has(id)),
  }
}

/** The save button is available only for a complete, clean distribution: every group in exactly one lecture, no empty lecture, no bad range. */
export function canSave(cov: Coverage, drafts: readonly DraftBatch[], orderedIds: readonly number[]): boolean {
  return (
    drafts.length > 0 &&
    cov.unassigned.length === 0 &&
    cov.duplicates.size === 0 &&
    cov.emptyBatches.length === 0 &&
    cov.notEligible.length === 0 &&
    drafts.every((d) => rangeProblem(d, orderedIds) === null && d.label.trim().length <= 50)
  )
}

export function toBatchInputs(drafts: readonly DraftBatch[], orderedIds: readonly number[]): BatchInput[] {
  return drafts.map((d) => ({ id: d.id, label: d.label.trim() || null, groupIds: reorderedByGroup(d.groupIds, orderedIds) }))
}

/**
 * True when there is unsaved work. Against a saved plan: a changed group, name, count or order. With no plan yet: only once the user
 * has entered something (a name, a From/To, or groups); the two empty lectures a new split starts with are not work to lose.
 */
export function isDirty(drafts: readonly DraftBatch[], plan: Pick<LectureSplitPlan, 'batches'> | null): boolean {
  if (!plan || plan.batches.length === 0) {
    return drafts.some((d) => d.groupIds.length > 0 || d.label.trim() !== '' || d.from !== null || d.to !== null)
  }

  const saved = plan.batches
  if (saved.length !== drafts.length) return true
  return drafts.some((d, i) => {
    const b = saved[i]
    if (d.id !== b.id) return true
    if ((d.label.trim() || null) !== (b.label?.trim() || null)) return true
    const a = [...d.groupIds].sort((x, y) => x - y)
    const c = [...b.groupIds].sort((x, y) => x - y)
    return a.length !== c.length || a.some((v, k) => v !== c[k])
  })
}

// ── impact review ────────────────────────────────────────────────────────────────────────────────────────────

export interface ReviewChoices {
  /** One decision per session of a removed lecture. */
  resolutions: Record<number, RemovalAction | undefined>
  /** Imported/unlinked sessions the user chose to link: session id -> the lecture (index in the submitted list). */
  links: Record<number, number | undefined>
  acknowledged: boolean
}

/** Whether the review is complete: every session of a removed lecture has its decision, and a change that needs confirmation has been confirmed. */
export function reviewComplete(sessionsNeedingDecision: readonly number[], requiresAcknowledgement: boolean, choices: ReviewChoices): boolean {
  return sessionsNeedingDecision.every((id) => choices.resolutions[id] !== undefined) && (!requiresAcknowledgement || choices.acknowledged)
}

export function buildSaveRequest(
  expectedVersion: number,
  impactHash: string | null,
  drafts: readonly DraftBatch[],
  orderedIds: readonly number[],
  choices: ReviewChoices,
): SaveLectureSplitRequest {
  return {
    expectedVersion,
    acknowledgedImpactHash: impactHash,
    batches: toBatchInputs(drafts, orderedIds),
    resolutions: Object.entries(choices.resolutions).filter(([, a]) => a !== undefined).map(([id, action]) => ({ sessionId: Number(id), action: action! })),
    linkSessions: Object.entries(choices.links).filter(([, i]) => i !== undefined).map(([id, batchIndex]) => ({ sessionId: Number(id), batchIndex: batchIndex! })),
  }
}

export const FIT_TEXT: Record<SessionFit, { short: string; long: string }> = {
  ExactMatch: { short: 'Matches a lecture', long: 'Its groups are exactly this lecture’s groups.' },
  SubsetOfOneBatch: { short: 'Part of a lecture', long: 'It covers only some of this lecture’s groups. If linked it shows “Differs from Plan” and keeps its own groups.' },
  CrossesBatches: { short: 'Spans several lectures', long: 'Its groups come from more than one lecture, so it cannot be linked. It stays as it is.' },
  Groupless: { short: 'No groups', long: 'It is a whole-level session with no groups, so it cannot be linked. It stays as it is.' },
  HasGroupsOutsidePlan: { short: 'Has other groups', long: 'It includes groups that no lecture of this plan contains, so it cannot be linked. It stays as it is.' },
}

// ── To Schedule cards ────────────────────────────────────────────────────────────────────────────────────────

export interface BatchCardSpec {
  /** Unique, stable per batch (and per primary / extra-slot card), so a staff choice made on one card never leaks to another. */
  key: string
  offeringId: number
  batchId: number
  position: number
  total: number
  label: string
  /** The groups a session of this card starts with: the planned groups that are still eligible. */
  groupIds: number[]
  plannedGroupIds: number[]
  /** A card for an additional weekly session of a batch that already has one. */
  isExtraSlot: boolean
  planStatus: LectureSplitStatus
}

export const findPlan = (plans: readonly LectureSplitSummary[], offeringId: number, programId: number | null, level: number): LectureSplitSummary | undefined =>
  programId === null ? undefined : plans.find((p) => p.offeringId === offeringId && p.programId === programId && p.level === level)

/**
 * The cards of one plan: an ordinary card for each lecture that has no session yet, and, for a lecture that already has one, a separate
 * "additional weekly slot" card (a lecture may meet more than once a week). Nothing else: the course's old whole-audience lecture card
 * is replaced, and groups that are in no lecture get no card until the user puts them in one.
 */
export function batchCardSpecs(plan: LectureSplitSummary, scheduledBatchIds: ReadonlySet<number>): BatchCardSpec[] {
  const out: BatchCardSpec[] = []
  const ineligible = new Set(plan.ineligibleGroupIds)
  for (const b of [...plan.batches].sort((x, y) => x.position - y.position)) {
    const scheduled = scheduledBatchIds.has(b.id)
    out.push({
      key: `${plan.offeringId}::Lecture::batch::${b.id}${scheduled ? '::extra' : ''}`,
      offeringId: plan.offeringId,
      batchId: b.id,
      position: b.position,
      total: plan.batches.length,
      label: b.displayLabel,
      groupIds: b.groupIds.filter((g) => !ineligible.has(g)),
      plannedGroupIds: b.groupIds,
      isExtraSlot: scheduled,
      planStatus: plan.status,
    })
  }
  return out
}

export const scheduledBatchIdsOf = (sessions: readonly { lectureBatch?: SessionLectureBatch | null }[]): Set<number> =>
  new Set(sessions.flatMap((s) => (s.lectureBatch ? [s.lectureBatch.batchId] : [])))

// ── session status ───────────────────────────────────────────────────────────────────────────────────────────

export type PlanMatch = 'matches' | 'differs'

export const planMatch = (b: SessionLectureBatch): PlanMatch => (b.differsFromPlan ? 'differs' : 'matches')
export const planMatchLabel = (b: SessionLectureBatch) => (b.differsFromPlan ? 'Differs from Plan' : 'Matches Plan')

/** "+G, −F" as readable text: who attends without being planned, and who is planned but does not attend. */
export function driftText(added: readonly number[], removed: readonly number[], nameOf: (id: number) => string): string {
  const parts: string[] = []
  if (added.length) parts.push(`also attending: ${added.map(nameOf).join(', ')}`)
  if (removed.length) parts.push(`planned but not attending: ${removed.map(nameOf).join(', ')}`)
  return parts.join(' · ')
}
