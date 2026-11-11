import { test } from 'node:test'
import assert from 'node:assert/strict'
import { readFileSync } from 'node:fs'
import { compareGroups, compareNatural, expandRange, orderGroups, runsOf } from '../src/api/groupOrder.ts'

// The SAME vectors the C# domain tests read: one definition of the group order, two implementations.
const vectors = JSON.parse(readFileSync(new URL('../../backend/tests/CourseScheduling.Domain.Tests/TestVectors/group-order.json', import.meta.url), 'utf8')) as {
  compare: [string | null, string | null, number][]
  order: { name: string; groups: { id: number; name: string; sectionName: string | null }[]; expected: number[] }[]
  ranges: { ordered: number[]; from: number; to: number; expected: number[]; error: string }[]
  runs: { ordered: number[]; members: number[]; expected: [number, number, number][] }[]
}

test('natural comparison matches every shared vector', () => {
  for (const [a, b, expected] of vectors.compare) {
    assert.equal(compareNatural(a, b), expected, `${JSON.stringify(a)} vs ${JSON.stringify(b)}`)
  }
})

test('ordering matches every shared vector', () => {
  for (const v of vectors.order) {
    assert.deepEqual(orderGroups(v.groups).map((g) => g.id), v.expected, v.name)
  }
})

test('ranges match every shared vector, by position and never by name', () => {
  for (const v of vectors.ranges) {
    const result = expandRange(v.ordered, v.from, v.to)
    assert.equal(result.error, v.error, JSON.stringify(v))
    assert.deepEqual(result.groupIds, v.expected, JSON.stringify(v))
  }
})

test('runs match every shared vector', () => {
  for (const v of vectors.runs) {
    assert.deepEqual(runsOf(v.ordered, v.members).map((r) => [r.first, r.last, r.count]), v.expected, JSON.stringify(v))
  }
})

test('Group 2 comes before Group 10, never alphabetical', () => {
  const groups = [10, 2, 1, 11, 3].map((n) => ({ id: n, name: `Group ${n}`, sectionName: null }))
  assert.deepEqual(orderGroups(groups).map((g) => g.name), ['Group 1', 'Group 2', 'Group 3', 'Group 10', 'Group 11'])
})

test('the order is total and stable: equal names fall back to the id, whatever order they arrive in', () => {
  const a = { id: 9, name: 'a', sectionName: null }
  const b = { id: 3, name: 'A', sectionName: null }
  assert.deepEqual(orderGroups([a, b]).map((g) => g.id), [3, 9])
  assert.deepEqual(orderGroups([b, a]).map((g) => g.id), [3, 9])
  assert.equal(compareGroups(a, a), 0)
})

test('a range runs over the order the selector shows, even when ids and names are not in step', () => {
  const groups = orderGroups([{ id: 30, name: 'Group 10', sectionName: null }, { id: 20, name: 'Group 3', sectionName: null }, { id: 10, name: 'Group 2', sectionName: null }])
  const ids = groups.map((g) => g.id)
  assert.deepEqual(ids, [10, 20, 30])
  assert.deepEqual(expandRange(ids, 10, 30).groupIds, [10, 20, 30])
})
