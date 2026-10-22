// Regression tests for when a dialog may close by itself: Escape never discards unsaved work without asking, and never during a save.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { countsAsEdit, escapeAction } from '../src/components/modalDismiss.ts'

describe('Escape in a dialog', () => {
  it('closes a dialog with nothing to lose', () => {
    assert.equal(escapeAction({ busy: false, dirty: false, confirming: false }), 'close')
  })

  it('asks before closing a dialog with unsaved changes', () => {
    assert.equal(escapeAction({ busy: false, dirty: true, confirming: false }), 'confirm')
  })

  it('on the question itself means keep editing: it never discards', () => {
    assert.equal(escapeAction({ busy: false, dirty: true, confirming: true }), 'keep')
  })

  it('does nothing while a save is running, whatever else is true', () => {
    for (const dirty of [true, false]) for (const confirming of [true, false]) {
      assert.equal(escapeAction({ busy: true, dirty, confirming }), 'ignore')
    }
  })
})

describe('what counts as editing a form', () => {
  it('typing in a field, a text area or a select does', () => {
    assert.equal(countsAsEdit({ tagName: 'INPUT', type: 'text' }), true)
    assert.equal(countsAsEdit({ tagName: 'INPUT', type: 'checkbox' }), true)
    assert.equal(countsAsEdit({ tagName: 'TEXTAREA' }), true)
    assert.equal(countsAsEdit({ tagName: 'SELECT' }), true)
  })

  it('using a search box or a combobox to find something does not', () => {
    assert.equal(countsAsEdit({ tagName: 'INPUT', type: 'search' }), false)
    assert.equal(countsAsEdit({ tagName: 'INPUT', type: 'text', role: 'combobox' }), false)
    assert.equal(countsAsEdit({ tagName: 'INPUT', type: 'text', role: 'searchbox' }), false)
  })

  it('other elements do not', () => {
    assert.equal(countsAsEdit({ tagName: 'BUTTON' }), false)
    assert.equal(countsAsEdit({ tagName: 'DIV' }), false)
  })
})
