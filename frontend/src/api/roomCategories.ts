import type { RoomType } from './types'

/**
 * How the room pickers group rooms. This is only a way of showing them: it reads the room's code and stored type and never
 * changes either, and the backend still decides which rooms are free and which are allowed.
 *
 *  1. Labs  : rooms whose stored type is Lab (an explicit classification always wins, whatever the code ends with).
 *  2. Halls : the remaining rooms whose code ENDS with "01" (101, 201, 301, B01, G01 …). Only the end of the code is
 *             checked, not whether it merely contains a 1, so 103, 210, 211 and 311 are regular rooms.
 *  3. Rooms : every other regular room.
 *
 * Each room falls into exactly one category, so a room can never be listed twice.
 */
export type RoomCategory = 'Hall' | 'Room' | 'Lab'

export function roomCategory(room: { code: string; type: RoomType }): RoomCategory {
  if (room.type === 'Lab') return 'Lab'
  return room.code.trim().endsWith('01') ? 'Hall' : 'Room'
}

const ORDER: { key: RoomCategory; label: string }[] = [
  { key: 'Hall', label: 'Halls' },
  { key: 'Room', label: 'Rooms' },
  { key: 'Lab', label: 'Labs' },
]

/** The given rooms split into Halls, Rooms and Labs (in that order), keeping their order. Empty categories are left out. */
export function groupRoomsByCategory<T extends { code: string; type: RoomType }>(rooms: T[]): { key: RoomCategory; label: string; rooms: T[] }[] {
  return ORDER
    .map(({ key, label }) => ({ key, label, rooms: rooms.filter((r) => roomCategory(r) === key) }))
    .filter((group) => group.rooms.length > 0)
}
