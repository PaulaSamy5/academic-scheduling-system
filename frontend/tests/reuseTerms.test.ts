// Regression tests for the term rules behind "Reuse staff assignments from the previous term?" and for what a save into a term reports.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { defaultReuseSource, earlierTerms, personText, summariseSave, termRank, type TermLike, type YearLike } from '../src/pages/courseStaff/reuseTerms.ts'

type K = 'Fall' | 'Spring' | 'Summer'
const term = (id: number, academicYearId: number, type: K, label: string): TermLike => ({ id, academicYearId, type, label })

// 2025/2026: Fall, Spring    2026/2027: Fall, Spring, Summer    2027/2028: Fall, Spring
const y25: YearLike = { id: 1, startYear: 2025, terms: [term(11, 1, 'Fall', 'Fall 2025/2026'), term(12, 1, 'Spring', 'Spring 2025/2026')] }
const y26: YearLike = { id: 2, startYear: 2026, terms: [term(21, 2, 'Fall', 'Fall 2026/2027'), term(22, 2, 'Spring', 'Spring 2026/2027'), term(23, 2, 'Summer', 'Summer 2026/2027')] }
const y27: YearLike = { id: 3, startYear: 2027, terms: [term(31, 3, 'Fall', 'Fall 2027/2028'), term(32, 3, 'Spring', 'Spring 2027/2028')] }
const YEARS = [y27, y25, y26]   // deliberately not in order: the rules must not depend on it
const byId = (id: number) => YEARS.flatMap((y) => y.terms).find((t) => t.id === id)!

describe('which earlier term staff can be reused from', () => {
  it('Fall of next year offers the previous Fall, not the Spring or Summer in between', () => {
    assert.equal(defaultReuseSource(byId(31), YEARS)?.id, 21)
  })

  it('Spring offers the previous Spring', () => {
    assert.equal(defaultReuseSource(byId(32), YEARS)?.id, 22)
    assert.equal(defaultReuseSource(byId(22), YEARS)?.id, 12)
  })

  it('with no earlier term of the same kind the nearest earlier term is offered', () => {
    // Summer 2026/2027 is the first Summer there is: the nearest earlier term is Spring 2026/2027.
    assert.equal(defaultReuseSource(byId(23), YEARS)?.id, 22)
  })

  it('the very first term has nothing to reuse, so nothing is offered', () => {
    assert.equal(defaultReuseSource(byId(11), YEARS), undefined)
    assert.deepEqual(earlierTerms(byId(11), YEARS), [])
  })

  it('never offers the term itself or a later one', () => {
    for (const t of YEARS.flatMap((y) => y.terms)) {
      const own = termRank(YEARS.find((y) => y.id === t.academicYearId)!.startYear, t.type)
      for (const e of earlierTerms(t, YEARS)) {
        const ey = YEARS.find((y) => y.id === e.academicYearId)!
        assert.ok(termRank(ey.startYear, e.type) < own, `${e.label} is not earlier than ${t.label}`)
      }
    }
  })

  it('lists the earlier terms nearest first', () => {
    assert.deepEqual(earlierTerms(byId(31), YEARS).map((t) => t.id), [23, 22, 21, 12, 11])
  })

  it('a term whose year is unknown offers nothing rather than guessing', () => {
    assert.equal(defaultReuseSource(term(99, 42, 'Fall', 'Mystery'), YEARS), undefined)
  })
})

describe('what a save into the selected term tells the person', () => {
  const offering = (over: Partial<Parameters<typeof summariseSave>[2][number]> = {}) => ({ termLabel: 'Fall 2026/2027', added: [], alreadyThere: [], differs: [], skipped: [], ...over })

  it('says the missing people were added to the selected term: there is no second step', () => {
    const s = summariseSave('ECO 307', 'Fall 2026/2027', [offering({ added: ['Idwaa'] })])
    assert.deepEqual(s, { tone: 'info', lines: ['Added to Fall 2026/2027: Idwaa.'] })
  })

  it('says nothing was needed when the offering already has everyone', () => {
    const s = summariseSave('ECO 307', 'Fall 2026/2027', [offering({ alreadyThere: ['Engy', 'Idwaa'] })])
    assert.deepEqual(s.lines, ['Fall 2026/2027 already has this staff.'])
  })

  it('reports a person already on the offering with different components, and says they were left as they are', () => {
    const s = summariseSave('ECO 307', 'Fall 2026/2027', [offering({ added: ['Ola'], differs: [{ name: 'Ezz' }] })])
    assert.deepEqual(s.lines, ['Added to Fall 2026/2027: Ola.', 'Ezz is already on Fall 2026/2027 with different components; left as it is.'])
    assert.equal(s.tone, 'info')
  })

  it('warns when someone could not be added, and says why', () => {
    const s = summariseSave('BUA 305', 'Fall 2026/2027', [offering({ skipped: [{ name: 'Omar Khorshed', reason: 'no component left on this course' }] })])
    assert.equal(s.tone, 'warn')
    assert.deepEqual(s.lines, ['Omar Khorshed was not added to Fall 2026/2027: no component left on this course.'])
  })

  it('says the course is not offered in the selected term yet when it has no offering there', () => {
    const s = summariseSave('ECO 307', 'Fall 2026/2027', [])
    assert.deepEqual(s.lines, ['ECO 307 is not offered in Fall 2026/2027 yet. When it is, the offering starts with this staff.'])
  })
})

describe('the short text for a person in a list', () => {
  it('shows the primary Doctor and what a TA teaches', () => {
    assert.equal(personText({ fullName: 'Sara', role: 'Doctor', isPrimaryDoctor: true, components: ['Lecture'] }), 'Dr Sara ★')
    assert.equal(personText({ fullName: 'Ola', role: 'TeachingAssistant', isPrimaryDoctor: false, components: ['Tutorial', 'Lab'] }), 'TA Ola (Tutorial + Lab)')
  })
})
