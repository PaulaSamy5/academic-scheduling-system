// One drag operation: cleanup runs once, and deferred start work never runs after the drag has ended.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { createDragSession } from '../src/api/dragSession.ts'

describe('createDragSession', () => {
  it('is not live until a drag begins, and the first end() reports that one was running', () => {
    const s = createDragSession()
    assert.equal(s.live, false)
    s.begin()
    assert.equal(s.live, true)
    assert.equal(s.end(), true)
    assert.equal(s.live, false)
  })

  it('cleans up once: a second end() (dragend, then unmount) reports nothing to clean', () => {
    const s = createDragSession()
    s.begin()
    assert.equal(s.end(), true)
    assert.equal(s.end(), false)
  })

  it('end() without a drag is a no-op', () => {
    assert.equal(createDragSession().end(), false)
  })

  it('runs deferred start work only while the drag is still going', () => {
    const s = createDragSession()
    const ran: string[] = []
    s.begin()
    s.ifLive(() => ran.push('while live'))
    s.end()
    s.ifLive(() => ran.push('after dragend'))   // a very short drag: dragend came before the deferred start
    assert.deepEqual(ran, ['while live'])
  })

  it('allows an immediate second drag after a cancelled one', () => {
    const s = createDragSession()
    s.begin(); assert.equal(s.end(), true)
    s.begin(); assert.equal(s.live, true)
    const ran: string[] = []
    s.ifLive(() => ran.push('second drag'))
    assert.deepEqual(ran, ['second drag'])
    assert.equal(s.end(), true)
  })
})
