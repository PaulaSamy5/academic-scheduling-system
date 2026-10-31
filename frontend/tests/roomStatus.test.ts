// R-ROOM-07 / R-ROOM-08: a room can be left TBA (no room record, nothing invented) or be provisional and flagged for review.
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  REVIEW_ROOM_LABEL, draftRoomFields, isRoomTba, needsRoomReview, offeringsNeedingRoomReview, pickRoom, pickTba, roomChoiceFrom, roomIdOf, roomReady, roomStatusOf, roomText, setReview,
} from '../src/api/roomStatus.ts'


describe('Room TBA', () => {
  it('is sent as no room, never as a made-up room', () => {
    const choice = pickTba()
    assert.equal(roomIdOf(choice), null)
    assert.equal(roomStatusOf(choice), 'Tba')
    assert.deepEqual(draftRoomFields(false, roomIdOf(choice), roomStatusOf(choice)), { roomId: null, roomStatus: 'Tba' })
  })

  it('wins over a room that was picked before', () => {
    assert.deepEqual(draftRoomFields(false, 12, 'Tba'), { roomId: null, roomStatus: 'Tba' })
  })

  it('is ready to save without a room, while a normal session still needs a free one', () => {
    assert.equal(roomReady(pickTba(), false, true), true)
    assert.equal(roomReady({ roomId: null, tba: false, review: false }, false, true), false)
    assert.equal(roomReady({ roomId: 5, tba: false, review: false }, false, false), false)
    assert.equal(roomReady({ roomId: 5, tba: false, review: false }, false, true), true)
    assert.equal(roomReady({ roomId: null, tba: false, review: false }, true, true), true)
  })

  it('is cleared by picking a room, and TBA drops the previous room', () => {
    assert.deepEqual(pickRoom(pickTba(), 5), { roomId: 5, tba: false, review: false })
    assert.deepEqual(pickTba(), { roomId: null, tba: true, review: false })
  })

  it('is shown as "Room TBA", and an online session stays "Online"', () => {
    assert.equal(roomText({ isOnline: false, roomCode: null, roomStatus: 'Tba' }), 'Room TBA')
    assert.equal(roomText({ isOnline: false, roomCode: '203', roomStatus: 'Confirmed' }), '203')
    assert.equal(roomText({ isOnline: true, roomCode: null, roomStatus: 'Confirmed' }), 'Online')
    assert.equal(isRoomTba({ isOnline: true, roomCode: null, roomStatus: 'Tba' }), false)
  })

  it('an online session is never TBA or under review', () => {
    assert.deepEqual(draftRoomFields(true, 4, 'NeedsReview'), { roomId: null, roomStatus: 'Confirmed' })
    assert.deepEqual(draftRoomFields(true, null, 'Tba'), { roomId: null, roomStatus: 'Confirmed' })
  })
})

describe('Review room assignment marker', () => {
  const provisional = roomChoiceFrom({ roomId: 105, roomStatus: 'NeedsReview' })

  it('is kept when a saved provisional session is opened', () => {
    assert.deepEqual(provisional, { roomId: 105, tba: false, review: true })
    assert.equal(roomStatusOf(provisional), 'NeedsReview')
    assert.deepEqual(draftRoomFields(false, roomIdOf(provisional), roomStatusOf(provisional)), { roomId: 105, roomStatus: 'NeedsReview' })
  })

  it('stays when the same room is kept, and goes when a different room is chosen on purpose', () => {
    assert.equal(roomStatusOf(pickRoom(provisional, 105)), 'NeedsReview')
    assert.equal(roomStatusOf(pickRoom(provisional, 103)), 'Confirmed')
  })

  it('is cleared by confirming the room, and can be set by hand', () => {
    assert.equal(roomStatusOf(setReview(provisional, false)), 'Confirmed')
    assert.equal(roomStatusOf(setReview({ roomId: 9, tba: false, review: false }, true)), 'NeedsReview')
  })

  it('cannot exist without a room', () => {
    assert.equal(roomStatusOf({ roomId: null, tba: false, review: true }), 'Confirmed')
    assert.equal(roomStatusOf(setReview(pickTba(), true)), 'Tba')
    assert.deepEqual(roomChoiceFrom({ roomId: null, roomStatus: 'NeedsReview' }).review, false)
  })

  it('is visible on the session and on its course', () => {
    assert.equal(REVIEW_ROOM_LABEL, 'Review room assignment')
    const sessions = [
      { offeringId: 1, roomStatus: 'Confirmed' as const },
      { offeringId: 2, roomStatus: 'NeedsReview' as const },
      { offeringId: 2, roomStatus: 'Confirmed' as const },
      { offeringId: 3, roomStatus: 'Tba' as const },
    ]
    assert.equal(needsRoomReview(sessions[1]), true)
    assert.deepEqual([...offeringsNeedingRoomReview(sessions)], [2])
  })

  it('treats a session from an older server (no roomStatus) as confirmed', () => {
    assert.equal(needsRoomReview({}), false)
    assert.deepEqual(roomChoiceFrom({ roomId: 4 }), { roomId: 4, tba: false, review: false })
  })
})
