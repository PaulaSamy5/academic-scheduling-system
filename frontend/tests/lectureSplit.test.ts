import { test } from 'node:test'
import assert from 'node:assert/strict'
import {
  asCustom, asRange, batchCardSpecs, buildSaveRequest, canSave, canUseRange, coverage, draftsFromPlan, driftText, findPlan, groupsLabel, isDirty,
  newDraft, takeRemaining, planMatch, planMatchLabel, rangeProblem, reviewComplete, scheduledBatchIdsOf, toBatchInputs, toggleGroup, withRange,
  type DraftBatch,
} from '../src/api/lectureSplit.ts'
import type { LectureSplitSummary } from '../src/api/types.ts'

// BT Level 1: groups A..P as ids 101..116 in the group order.
const groups = Array.from({ length: 16 }, (_, i) => ({ id: 101 + i, name: `Group ${String.fromCharCode(65 + i)}` }))
const order = groups.map((g) => g.id)
const ids = (from: number, to: number) => order.slice(from, to + 1)   // 0-based, inclusive: ids(0, 5) = A–F

const eco = (): DraftBatch[] => [
  withRange(newDraft('a'), order, order[0], order[5]),
  withRange(newDraft('b'), order, order[6], order[10]),
  withRange(newDraft('c'), order, order[11], order[15]),
]

// ── labels ─────────────────────────────────────────────────────────────────────────────────────────────

test('group labels show runs, pairs and custom picks in the group order', () => {
  assert.equal(groupsLabel(groups, ids(0, 5)), 'A–F')
  assert.equal(groupsLabel(groups, ids(6, 7)), 'G, H')
  assert.equal(groupsLabel(groups, [order[3]]), 'D')
  assert.equal(groupsLabel(groups, [...ids(0, 2), order[5], ...ids(9, 10)]), 'A–C, F, J, K')
  assert.equal(groupsLabel(groups, []), '')
})

// ── editing a distribution ─────────────────────────────────────────────────────────────────────────────

test('the example distribution: three lectures, 6 + 5 + 5 groups, every group once', () => {
  const drafts = eco()
  assert.deepEqual(drafts.map((d) => d.groupIds.length), [6, 5, 5])
  const cov = coverage(order, drafts)
  assert.equal(cov.assigned, 16)
  assert.deepEqual(cov.unassigned, [])
  assert.equal(cov.duplicates.size, 0)
  assert.equal(canSave(cov, drafts, order), true)
})

test('a lecture with only From chosen holds no groups: nothing is decided for the user', () => {
  const d = withRange(newDraft('a'), order, order[2], null)
  assert.deepEqual(d.groupIds, [])
  assert.equal(d.from, order[2])
  assert.equal(coverage(order, [d]).unassigned.length, 16)
})

test('To before From is an error and selects nothing; it is never swapped', () => {
  const d = withRange(newDraft('a'), order, order[8], order[3])
  assert.equal(rangeProblem(d, order), 'toBeforeFrom')
  assert.deepEqual(d.groupIds, [])
  assert.equal(canSave(coverage(order, [d]), [d], order), false)
})

test('a range that overlaps another lecture is shown as duplicates and blocks saving; nothing is moved automatically', () => {
  const drafts = eco()
  drafts[1] = withRange(drafts[1], order, order[5], order[10])      // F–K: F is also in Lecture 1
  const cov = coverage(order, drafts)
  assert.deepEqual([...cov.duplicates.entries()], [[order[5], [1, 2]]])
  assert.deepEqual(drafts[0].groupIds, ids(0, 5))                    // Lecture 1 untouched
  assert.equal(canSave(cov, drafts, order), false)
})

test('unassigned groups are listed in the group order, and empty lectures are reported', () => {
  const drafts = [withRange(newDraft('a'), order, order[0], order[4]), newDraft('b')]
  const cov = coverage(order, drafts)
  assert.deepEqual(cov.unassigned, ids(5, 15))
  assert.deepEqual(cov.emptyBatches, [1])
  assert.equal(canSave(cov, drafts, order), false)
})

test('a group that is not eligible is reported', () => {
  const drafts = [{ ...newDraft('a'), groupIds: [...order, 999], mode: 'custom' as const }]
  assert.deepEqual(coverage(order, drafts).notEligible, [999])
})

test('picking groups one by one switches to custom, keeps the group order and can be undone', () => {
  let d = withRange(newDraft('a'), order, order[0], order[2])         // A–C
  d = toggleGroup(d, order[5], order)                                 // + F
  assert.equal(d.mode, 'custom')
  assert.deepEqual(d.groupIds, [order[0], order[1], order[2], order[5]])
  d = toggleGroup(d, order[1], order)                                 // − B
  assert.deepEqual(d.groupIds, [order[0], order[2], order[5]])
  assert.equal(canUseRange(d, order), false)                          // three runs: a range would lose groups

  d = toggleGroup(toggleGroup(d, order[5], order), order[0], order)   // A, C left? no: remove F and A -> C only
  assert.deepEqual(d.groupIds, [order[2]])
  assert.equal(canUseRange(d, order), true)
  const back = asRange(d, order)
  assert.equal(back.mode, 'range')
  assert.equal(back.from, order[2])
  assert.equal(back.to, order[2])
})

test('selection order does not matter: groups are always kept and sent in the group order', () => {
  let d = asCustom(newDraft('a'))
  for (const i of [9, 2, 7, 0]) d = toggleGroup(d, order[i], order)
  assert.deepEqual(d.groupIds, [order[0], order[2], order[7], order[9]])
  assert.deepEqual(toBatchInputs([d], order)[0].groupIds, [order[0], order[2], order[7], order[9]])
})

test('requests carry ids, trimmed labels (blank = default) and the groups', () => {
  const drafts = eco()
  drafts[0] = { ...drafts[0], id: 31, label: '  Morning  ' }
  const inputs = toBatchInputs(drafts, order)
  assert.deepEqual(inputs.map((i) => [i.id, i.label]), [[31, 'Morning'], [null, null], [null, null]])
})

test('a label over 50 characters blocks saving', () => {
  const drafts = eco()
  drafts[0] = { ...drafts[0], label: 'x'.repeat(51) }
  assert.equal(canSave(coverage(order, drafts), drafts, order), false)
})

test('add the remaining groups: the leftovers go into this lecture only, as a range when they are consecutive', () => {
  const first = withRange(newDraft('a'), order, order[0], order[7])             // A–H
  const second = takeRemaining(newDraft('b'), coverage(order, [first, newDraft('b')]).unassigned, order)
  assert.deepEqual(second.groupIds, ids(8, 15))
  assert.equal(second.mode, 'range')
  assert.deepEqual([second.from, second.to], [order[8], order[15]])
  assert.deepEqual(first.groupIds, ids(0, 7))                                   // nothing was taken from the first lecture
  assert.equal(canSave(coverage(order, [first, second]), [first, second], order), true)
})

test('add the remaining groups: leftovers that are not consecutive make a custom pick, and what was already chosen is kept', () => {
  const a = withRange(newDraft('a'), order, order[2], order[4])                  // C–E
  const b = withRange(newDraft('b'), order, order[8], order[10])                 // I–K
  const left = coverage(order, [a, b]).unassigned                                // A–B, F–H, L–P
  const c = takeRemaining({ ...newDraft('c'), groupIds: [order[5]], mode: 'custom' as const }, left, order)
  assert.equal(c.mode, 'custom')
  assert.deepEqual(c.groupIds, [...ids(0, 1), ...ids(5, 7), ...ids(11, 15)])   // F was already there and is not duplicated
  assert.equal(coverage(order, [a, b, c]).duplicates.size, 0)
})

// ── reopening a saved plan ─────────────────────────────────────────────────────────────────────────────

const savedPlan = {
  batches: [
    { id: 31, position: 1, label: null, displayLabel: 'Lecture 1', groupIds: ids(0, 5) },
    { id: 32, position: 2, label: 'Evening', displayLabel: 'Evening', groupIds: [order[6], order[8], order[10]] },
    { id: 33, position: 3, label: null, displayLabel: 'Lecture 3', groupIds: [order[7], order[9], ...ids(11, 15)] },
  ],
}

test('reopening: a consecutive batch comes back as a range, a custom selection comes back exactly as saved', () => {
  const drafts = draftsFromPlan(savedPlan, order)
  assert.deepEqual(drafts.map((d) => d.mode), ['range', 'custom', 'custom'])
  assert.deepEqual([drafts[0].from, drafts[0].to], [order[0], order[5]])
  assert.deepEqual(drafts[1].groupIds, [order[6], order[8], order[10]])
  assert.equal(drafts[1].label, 'Evening')
  assert.deepEqual(drafts.map((d) => d.id), [31, 32, 33])
  assert.equal(isDirty(drafts, savedPlan), false)
})

test('dirty detection: a changed group, name or count; not a reordering of the same groups', () => {
  const drafts = draftsFromPlan(savedPlan, order)
  assert.equal(isDirty([...drafts.slice(0, 2)], savedPlan), true)
  assert.equal(isDirty(drafts.map((d, i) => (i === 0 ? { ...d, label: 'x' } : d)), savedPlan), true)
  assert.equal(isDirty(drafts.map((d, i) => (i === 0 ? { ...d, groupIds: [...d.groupIds].reverse() } : d)), savedPlan), false)
  assert.equal(isDirty(drafts.map((d, i) => (i === 0 ? toggleGroup(d, order[0], order) : d)), savedPlan), true)
  assert.equal(isDirty([], null), false)
})

test('a new split starts with two empty lectures: that is not unsaved work, entering something is', () => {
  const pristine = [newDraft('a'), newDraft('b')]
  assert.equal(isDirty(pristine, null), false)
  assert.equal(isDirty(pristine, { batches: [] }), false)
  assert.equal(isDirty([{ ...pristine[0], label: 'Morning' }, pristine[1]], null), true)
  assert.equal(isDirty([withRange(pristine[0], order, order[0], null), pristine[1]], null), true)
  assert.equal(isDirty([withRange(pristine[0], order, order[0], order[3]), pristine[1]], null), true)
  assert.equal(isDirty([...pristine, newDraft('c')], null), false)   // only the count changed: nothing entered
})

// ── impact review ──────────────────────────────────────────────────────────────────────────────────────

test('the review is complete only with a decision for every session of a removed lecture and the confirmation when one is needed', () => {
  const none = { resolutions: {}, links: {}, acknowledged: false }
  assert.equal(reviewComplete([], false, none), true)
  assert.equal(reviewComplete([], true, none), false)
  assert.equal(reviewComplete([5, 6], false, { ...none, resolutions: { 5: 'Detach' } }), false)
  assert.equal(reviewComplete([5, 6], true, { resolutions: { 5: 'Detach', 6: 'Delete' }, links: {}, acknowledged: false }), false)
  assert.equal(reviewComplete([5, 6], true, { resolutions: { 5: 'Detach', 6: 'Delete' }, links: {}, acknowledged: true }), true)
})

test('the save request carries the version, the hash, the lectures, each decision and each chosen link', () => {
  const request = buildSaveRequest(3, 'abc', eco(), order, { resolutions: { 5: 'Detach', 6: 'Delete' }, links: { 9: 1, 10: undefined }, acknowledged: true })
  assert.equal(request.expectedVersion, 3)
  assert.equal(request.acknowledgedImpactHash, 'abc')
  assert.equal(request.batches.length, 3)
  assert.deepEqual(request.resolutions, [{ sessionId: 5, action: 'Detach' }, { sessionId: 6, action: 'Delete' }])
  assert.deepEqual(request.linkSessions, [{ sessionId: 9, batchIndex: 1 }])
})

// ── To Schedule cards ─────────────────────────────────────────────────────────────────────────────────

const plan = (over: Partial<LectureSplitSummary> = {}): LectureSplitSummary => ({
  planId: 7, offeringId: 50, programId: 2, level: 1, version: 1, status: 'Complete', unassignedGroupIds: [], ineligibleGroupIds: [],
  batches: [
    { id: 31, position: 1, label: null, displayLabel: 'Lecture 1', groupIds: ids(0, 5) },
    { id: 32, position: 2, label: null, displayLabel: 'Lecture 2', groupIds: ids(6, 10) },
    { id: 33, position: 3, label: 'Evening', displayLabel: 'Evening', groupIds: ids(11, 15) },
  ],
  ...over,
})

test('a saved plan gives one independent card per unscheduled lecture, each with its own key and groups', () => {
  const specs = batchCardSpecs(plan(), new Set())
  assert.equal(specs.length, 3)
  assert.deepEqual(specs.map((s) => s.label), ['Lecture 1', 'Lecture 2', 'Evening'])
  assert.deepEqual(specs.map((s) => s.groupIds.length), [6, 5, 5])
  assert.equal(new Set(specs.map((s) => s.key)).size, 3)
  assert.ok(specs.every((s) => !s.isExtraSlot && s.total === 3))
})

test('a scheduled lecture offers an additional weekly slot card, not a duplicate of the first card', () => {
  const specs = batchCardSpecs(plan(), new Set([32]))
  const forTwo = specs.filter((s) => s.batchId === 32)
  assert.equal(forTwo.length, 1)
  assert.equal(forTwo[0].isExtraSlot, true)
  assert.match(forTwo[0].key, /::extra$/)
  assert.equal(specs.filter((s) => !s.isExtraSlot).length, 2)
  assert.equal(new Set(specs.map((s) => s.key)).size, 3)
})

test('cards start with the planned groups that are still eligible; the plan itself is untouched', () => {
  const p = plan({ status: 'NeedsAttention', ineligibleGroupIds: [order[3]] })
  const first = batchCardSpecs(p, new Set())[0]
  assert.deepEqual(first.groupIds, ids(0, 5).filter((g) => g !== order[3]))
  assert.deepEqual(first.plannedGroupIds, ids(0, 5))
  assert.equal(first.planStatus, 'NeedsAttention')
})

test('unassigned groups get no card of their own', () => {
  const p = plan({ status: 'NeedsAttention', unassignedGroupIds: [999] })
  assert.ok(batchCardSpecs(p, new Set()).every((s) => !s.groupIds.includes(999)))
})

test('plans are found per course, program and level, so Business and BT never share one', () => {
  const plans = [plan(), plan({ planId: 8, programId: 1 })]
  assert.equal(findPlan(plans, 50, 2, 1)?.planId, 7)
  assert.equal(findPlan(plans, 50, 1, 1)?.planId, 8)
  assert.equal(findPlan(plans, 50, 3, 1), undefined)
  assert.equal(findPlan(plans, 50, 2, 2), undefined)
  assert.equal(findPlan(plans, 51, 2, 1), undefined)
  assert.equal(findPlan(plans, 50, null, 1), undefined)
})

test('scheduled lectures are read from the sessions that carry a batch', () => {
  const lb = (batchId: number) => ({ batchId, planId: 7, position: 1, label: null, displayLabel: 'Lecture 1', plannedGroupIds: [], differsFromPlan: false, addedGroupIds: [], removedGroupIds: [] })
  const set = scheduledBatchIdsOf([{ lectureBatch: lb(31) }, { lectureBatch: null }, {}, { lectureBatch: lb(31) }, { lectureBatch: lb(33) }])
  assert.deepEqual([...set].sort(), [31, 33])
})

// ── session status ────────────────────────────────────────────────────────────────────────────────────

test('a session says Matches Plan or Differs from Plan and what differs', () => {
  const base = { batchId: 1, planId: 1, position: 2, label: null, displayLabel: 'Lecture 2', plannedGroupIds: [1, 2, 3], differsFromPlan: false, addedGroupIds: [], removedGroupIds: [] }
  assert.equal(planMatch(base), 'matches')
  assert.equal(planMatchLabel(base), 'Matches Plan')
  const differs = { ...base, differsFromPlan: true, addedGroupIds: [9], removedGroupIds: [3] }
  assert.equal(planMatch(differs), 'differs')
  assert.equal(planMatchLabel(differs), 'Differs from Plan')
  assert.equal(driftText(differs.addedGroupIds, differs.removedGroupIds, (id) => `G${id}`), 'also attending: G9 · planned but not attending: G3')
  assert.equal(driftText([], [], (id) => `G${id}`), '')
})
