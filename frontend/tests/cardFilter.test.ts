import assert from 'node:assert/strict'
import { test } from 'node:test'
import { countByType, filterCards, matchesQuery, type FilterableCard } from '../src/api/cardFilter.ts'

const card = (over: Partial<FilterableCard>): FilterableCard => ({ type: 'Lecture', courseCode: 'COS 101', courseName: 'Introduction to computer science', staffNames: ['Maged'], groups: [{ displayName: 'Business Technology L1 A' }], ...over })

const cards = [
  card({}),
  card({ type: 'Lab', courseCode: 'COS 101' }),
  card({ type: 'Tutorial', courseCode: 'MTH 103', courseName: 'Mathematics', staffNames: ['Wael'], groups: [{ displayName: 'Business L2 B' }] }),
  card({ courseCode: 'ECO 101', courseName: 'Introduction to Microeconomics', staffNames: ['Saad Samir'], groups: [] }),
  card({ courseCode: 'HM 003', courseName: 'English Language 1', staffNames: [], groups: [{ displayName: 'Business L2 C' }], batch: { label: 'Lecture 2' } }),
]

test('no filter shows everything, in the same order', () => {
  assert.deepEqual(filterCards(cards, { type: 'all', query: '' }), cards)
})

test('the type buttons narrow to lectures, sections or labs', () => {
  assert.equal(filterCards(cards, { type: 'Lab', query: '' }).length, 1)
  assert.equal(filterCards(cards, { type: 'Tutorial', query: '' })[0].courseCode, 'MTH 103')
  assert.equal(filterCards(cards, { type: 'Lecture', query: '' }).length, 3)
})

test('search finds the course by code (spacing and case ignored), name, teacher, group and lecture label', () => {
  const codes = (q: string) => filterCards(cards, { type: 'all', query: q }).map((c) => c.courseCode)
  assert.deepEqual(codes('cos101'), ['COS 101', 'COS 101'])
  assert.deepEqual(codes('MICRO'), ['ECO 101'])
  assert.deepEqual(codes('wael'), ['MTH 103'])
  assert.deepEqual(codes('technology l1 a'), ['COS 101', 'COS 101'])
  assert.deepEqual(codes('lecture 2'), ['HM 003'])
})

test('every word must match, in any order, and the type can be one of the words', () => {
  assert.deepEqual(filterCards(cards, { type: 'all', query: 'maged lab' }).map((c) => c.type), ['Lab'])
  assert.deepEqual(filterCards(cards, { type: 'all', query: 'section math' }).map((c) => c.courseCode), ['MTH 103'])
  assert.deepEqual(filterCards(cards, { type: 'all', query: 'cos nothing' }), [])
})

test('type and search work together', () => {
  assert.deepEqual(filterCards(cards, { type: 'Lecture', query: 'cos' }).map((c) => c.type), ['Lecture'])
})

test('counts describe the whole list, not the filtered one', () => {
  assert.deepEqual(countByType(cards), { all: 5, Lecture: 3, Tutorial: 1, Lab: 1 })
  assert.equal(matchesQuery(cards[0], '   '), true)
})
