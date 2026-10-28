import type { RoomType } from './types'

/**
 * How the UI classifies and groups rooms:
 *  1. Labs (معامل): rooms whose stored type is Lab (an explicit classification always wins, whatever the code ends with).
 *  2. Lecture Halls (مدرجات): rooms whose stored type is Lecture and code ENDS with "01" (101, 201, 301, B01, G01 …).
 *  3. Regular Classrooms (قاعات عادية): every other lecture room (103, 104, 203, 210, etc.).
 *
 * Each room falls into exactly one category, so a room can never be listed twice.
 * This is purely visual / presentation logic and does not alter stored room records or timetables.
 */
export type RoomCategory = 'Hall' | 'Room' | 'Lab'

export function roomCategory(room: { code: string; type: RoomType }): RoomCategory {
  if (room.type === 'Lab') return 'Lab'
  return room.code.trim().endsWith('01') ? 'Hall' : 'Room'
}

export interface RoomCategoryDefinition {
  key: RoomCategory
  label: string            // "Lecture Halls (مدرجات)"
  title: string            // "Lecture Halls"
  titleAr: string          // "مدرجات"
  badgeText: string        // "مدرج · Hall"
  shortLabel: string       // "Hall"
  description: string      // e.g. "Tiered lecture halls"
}

export const ROOM_CATEGORIES: Record<RoomCategory, RoomCategoryDefinition> = {
  Hall: {
    key: 'Hall',
    label: 'Lecture Halls (مدرجات)',
    title: 'Lecture Halls',
    titleAr: 'مدرجات',
    badgeText: 'مدرج · Hall',
    shortLabel: 'Hall',
    description: 'Tiered lecture halls (codes ending in 01)',
  },
  Room: {
    key: 'Room',
    label: 'Regular Classrooms (قاعات عادية)',
    title: 'Regular Classrooms',
    titleAr: 'قاعات عادية',
    badgeText: 'قاعة عادية · Classroom',
    shortLabel: 'Classroom',
    description: 'Standard classrooms for lecture & discussion',
  },
  Lab: {
    key: 'Lab',
    label: 'Labs (معامل)',
    title: 'Labs',
    titleAr: 'معامل',
    badgeText: 'معمل · Lab',
    shortLabel: 'Lab',
    description: 'Computer & practical laboratories',
  },
}

export const ROOM_CATEGORY_ORDER: readonly RoomCategoryDefinition[] = [
  ROOM_CATEGORIES.Hall,
  ROOM_CATEGORIES.Room,
  ROOM_CATEGORIES.Lab,
]

export function getRoomBadgeLabel(room: { code: string; type: RoomType }): string {
  return ROOM_CATEGORIES[roomCategory(room)].badgeText
}

export function getRoomCategoryTitle(room: { code: string; type: RoomType }): string {
  return ROOM_CATEGORIES[roomCategory(room)].label
}

/** The given rooms split into Halls, Classrooms and Labs (in that order), keeping their order. Empty categories are left out. */
export function groupRoomsByCategory<T extends { code: string; type: RoomType }>(
  rooms: T[],
): { key: RoomCategory; label: string; rooms: T[] }[] {
  return ROOM_CATEGORY_ORDER
    .map(({ key, label }) => ({ key, label, rooms: rooms.filter((r) => roomCategory(r) === key) }))
    .filter((group) => group.rooms.length > 0)
}

