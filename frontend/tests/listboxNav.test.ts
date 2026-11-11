// Keyboard movement and type-ahead of the Timetable's Level / Group dropdowns.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { moveActive, typeAhead } from '../src/api/listboxNav.ts'

describe('moveActive', () => {
  it('moves one option at a time and stops at the ends', () => {
    assert.equal(moveActive('ArrowDown', 0, 4), 1)
    assert.equal(moveActive('ArrowDown', 3, 4), 3)
    assert.equal(moveActive('ArrowUp', 2, 4), 1)
    assert.equal(moveActive('ArrowUp', 0, 4), 0)
  })
  it('starts at the first option going down and at the last going up when nothing is active', () => {
    assert.equal(moveActive('ArrowDown', -1, 4), 0)
    assert.equal(moveActive('ArrowUp', -1, 4), 3)
  })
  it('Home and End jump to the ends; other keys and empty lists do nothing', () => {
    assert.equal(moveActive('Home', 2, 4), 0)
    assert.equal(moveActive('End', 1, 4), 3)
    assert.equal(moveActive('x', 1, 4), null)
    assert.equal(moveActive('ArrowDown', -1, 0), null)
  })
})

describe('typeAhead', () => {
  const labels = ['Group A', 'Group B', 'Accounting', 'Business Administration', 'BA']
  it('finds the first label starting with what was typed', () => {
    assert.equal(typeAhead(labels, 'gr', -1), 0)
    assert.equal(typeAhead(labels, 'busi', 3), 3)
  })
  it('a single letter moves on to the next label starting with it, wrapping round', () => {
    assert.equal(typeAhead(labels, 'b', 1), 3)
    assert.equal(typeAhead(labels, 'b', 3), 4)
    assert.equal(typeAhead(labels, 'b', 4), 3)
  })
  it('is -1 when nothing matches or nothing was typed', () => {
    assert.equal(typeAhead(labels, 'z', 0), -1)
    assert.equal(typeAhead(labels, '  ', 0), -1)
  })
})
