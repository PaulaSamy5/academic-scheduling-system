import type { RoomAssignment } from './types'

/**
 * A session's room can be left TBA (R-ROOM-07) or be a provisional room that still needs checking (R-ROOM-08).
 * TBA means "no room": it is sent as roomId null with roomStatus 'Tba' and never as a made-up room.
 */
export const REVIEW_ROOM_LABEL = 'Review room assignment'
export const ROOM_TBA_LABEL = 'Room TBA'

/** The room part of a dialog: what the scheduler has picked so far. */
export interface RoomChoice {
  roomId: number | null
  /** The room is deliberately left to be decided later. */
  tba: boolean
  /** The room is provisional and should keep showing the review marker. Only meaningful with a room. */
  review: boolean
}

export function roomChoiceFrom(session: { roomId: number | null; roomStatus?: RoomAssignment | null } | undefined): RoomChoice {
  const status = session?.roomStatus ?? 'Confirmed'
  return { roomId: session?.roomId ?? null, tba: status === 'Tba', review: status === 'NeedsReview' && session?.roomId != null }
}

/**
 * The room fields of a draft. R-ROOM-07: a TBA room is sent as no room, with nothing standing in for it; R-SES-09: an online
 * session has no room and is never TBA or under review.
 */
export function draftRoomFields(isOnline: boolean, roomId: number | null, roomStatus: RoomAssignment): { roomId: number | null; roomStatus: RoomAssignment } {
  if (isOnline) return { roomId: null, roomStatus: 'Confirmed' }
  return { roomId: roomStatus === 'Tba' ? null : roomId, roomStatus }
}

/** What to save. TBA wins over a stale room, and a marker without a room cannot exist. */
export function roomStatusOf(choice: RoomChoice): RoomAssignment {
  if (choice.tba) return 'Tba'
  return choice.roomId !== null && choice.review ? 'NeedsReview' : 'Confirmed'
}

/** The room id to send: none while TBA. */
export const roomIdOf = (choice: RoomChoice): number | null => (choice.tba ? null : choice.roomId)

/** Picking a different room is a deliberate choice, so it clears the review marker and TBA. Picking the same room again unpicks it. */
export function pickRoom(choice: RoomChoice, roomId: number, toggle = false): RoomChoice {
  if (toggle && !choice.tba && choice.roomId === roomId) return { roomId: null, tba: false, review: false }
  return { roomId, tba: false, review: choice.roomId === roomId && !choice.tba ? choice.review : false }
}

/** "Room TBA": no room is kept, nothing is invented. */
export const pickTba = (): RoomChoice => ({ roomId: null, tba: true, review: false })

/** Switch the review marker on or off for the room that is currently chosen. */
export const setReview = (choice: RoomChoice, review: boolean): RoomChoice =>
  choice.roomId !== null && !choice.tba ? { ...choice, review } : choice

/** Whether the room part is ready to save: online needs none, TBA needs none, otherwise a free room must be chosen. */
export function roomReady(choice: RoomChoice, isOnline: boolean, chosenRoomFree: boolean): boolean {
  return isOnline || choice.tba || (choice.roomId !== null && chosenRoomFree)
}

interface RoomFacts {
  isOnline: boolean
  roomCode: string | null
  roomStatus?: RoomAssignment | null
}

export const needsRoomReview = (s: { roomStatus?: RoomAssignment | null }): boolean => s.roomStatus === 'NeedsReview'
export const isRoomTba = (s: RoomFacts): boolean => !s.isOnline && s.roomStatus === 'Tba'

/** The room as shown on a card: Online, TBA, or the code. The review marker is a separate badge. */
export function roomText(s: RoomFacts): string {
  if (s.isOnline) return 'Online'
  if (isRoomTba(s)) return ROOM_TBA_LABEL
  return s.roomCode ?? '—'
}

/** The offerings with at least one provisional room, so the course can show the marker too. */
export function offeringsNeedingRoomReview(sessions: { offeringId: number; roomStatus?: RoomAssignment | null }[]): Set<number> {
  return new Set(sessions.filter(needsRoomReview).map((s) => s.offeringId))
}
