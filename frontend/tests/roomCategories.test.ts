import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  roomCategory,
  groupRoomsByCategory,
  getRoomBadgeLabel,
  getRoomCategoryTitle,
  ROOM_CATEGORIES,
} from '../src/api/roomCategories.ts'
import type { RoomType } from '../src/api/types.ts'

describe('Room classification (Hall vs Room vs Lab)', () => {
  it('classifies rooms ending with "01" as lecture halls (مدرجات) when type is Lecture', () => {
    const hallRooms = ['101', '201', '301', 'B01', 'G01', 'HALL-01', ' 101 ']
    for (const code of hallRooms) {
      assert.equal(
        roomCategory({ code, type: 'Lecture' }),
        'Hall',
        `Expected ${code} to be classified as Hall`,
      )
    }
  })

  it('classifies all other lecture rooms as regular classrooms (قاعات عادية)', () => {
    const regularRooms = ['102', '103', '104', '105', '202', '203', '209', '210', '211', '302', '311', 'B04']
    for (const code of regularRooms) {
      assert.equal(
        roomCategory({ code, type: 'Lecture' }),
        'Room',
        `Expected ${code} to be classified as Room`,
      )
    }
  })

  it('keeps lab rooms separate as Lab (معامل) regardless of their code', () => {
    const labCases: { code: string; type: RoomType }[] = [
      { code: 'LAB-1', type: 'Lab' },
      { code: 'LAB-01', type: 'Lab' },
      { code: '101', type: 'Lab' }, // Lab type explicitly takes precedence
      { code: 'B01', type: 'Lab' },
      { code: 'G03', type: 'Lab' },
      { code: 'G09', type: 'Lab' },
    ]
    for (const room of labCases) {
      assert.equal(
        roomCategory(room),
        'Lab',
        `Expected ${room.code} with type Lab to remain separate as Lab`,
      )
    }
  })

  it('provides bilingual badge labels distinguishing lecture halls, classrooms, and labs', () => {
    assert.equal(getRoomBadgeLabel({ code: '101', type: 'Lecture' }), 'مدرج · Hall')
    assert.equal(getRoomBadgeLabel({ code: '103', type: 'Lecture' }), 'قاعة عادية · Classroom')
    assert.equal(getRoomBadgeLabel({ code: 'G03', type: 'Lab' }), 'معمل · Lab')
    assert.equal(getRoomBadgeLabel({ code: '101', type: 'Lab' }), 'معمل · Lab')
  })

  it('provides bilingual category titles', () => {
    assert.equal(getRoomCategoryTitle({ code: '201', type: 'Lecture' }), 'Lecture Halls (مدرجات)')
    assert.equal(getRoomCategoryTitle({ code: '205', type: 'Lecture' }), 'Regular Classrooms (قاعات عادية)')
    assert.equal(getRoomCategoryTitle({ code: 'B09', type: 'Lab' }), 'Labs (معامل)')
  })

  it('groups rooms preserving order and separating Halls, Classrooms, and Labs', () => {
    const sampleRooms = [
      { id: 1, code: '103', type: 'Lecture' as RoomType },
      { id: 2, code: '101', type: 'Lecture' as RoomType },
      { id: 3, code: 'G03', type: 'Lab' as RoomType },
      { id: 4, code: '201', type: 'Lecture' as RoomType },
      { id: 5, code: '205', type: 'Lecture' as RoomType },
      { id: 6, code: 'LAB-01', type: 'Lab' as RoomType },
    ]

    const groups = groupRoomsByCategory(sampleRooms)
    assert.equal(groups.length, 3)

    // Halls first
    assert.equal(groups[0].key, 'Hall')
    assert.equal(groups[0].label, 'Lecture Halls (مدرجات)')
    assert.deepEqual(groups[0].rooms.map((r) => r.code), ['101', '201'])

    // Regular Classrooms second
    assert.equal(groups[1].key, 'Room')
    assert.equal(groups[1].label, 'Regular Classrooms (قاعات عادية)')
    assert.deepEqual(groups[1].rooms.map((r) => r.code), ['103', '205'])

    // Labs third
    assert.equal(groups[2].key, 'Lab')
    assert.equal(groups[2].label, 'Labs (معامل)')
    assert.deepEqual(groups[2].rooms.map((r) => r.code), ['G03', 'LAB-01'])
  })
})
