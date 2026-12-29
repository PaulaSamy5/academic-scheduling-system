import { levelLabel, type Audience, type RoomAssignment } from './types.ts'

/** What a schedule card shows, worked out once so the layout stays simple and the rules are testable. */

export interface ChipGroup { id: number; displayName: string }

/** "A · Business Technology · L1" -> "A": inside a card the program and level are shown once, not on every chip. */
export const groupChipLabel = (displayName: string): string => displayName.split(' · ')[0].trim() || displayName

/** "Group A" -> "A": where space is tight (the timetable cell) the word "Group" adds nothing. The full name stays in the tooltip. */
export const groupShortName = (name: string): string => name.replace(/^group\s+/i, '').trim() || name

export interface GroupChips {
  shown: { id: number; label: string; title: string }[]
  hidden: number
  total: number
}

/**
 * Compact chips for the groups of a session. Two groups with the same short name (for example "A" of two programs) keep
 * their full name so they stay distinguishable. Over the limit, the rest are summarised as "+N more" until expanded.
 */
export function groupChips(groups: readonly ChipGroup[], opts: { limit?: number; expanded?: boolean } = {}): GroupChips {
  const limit = opts.limit ?? 3
  const counts = new Map<string, number>()
  for (const g of groups) counts.set(groupChipLabel(g.displayName), (counts.get(groupChipLabel(g.displayName)) ?? 0) + 1)
  const chips = groups.map((g) => {
    const short = groupChipLabel(g.displayName)
    return { id: g.id, label: (counts.get(short) ?? 0) > 1 ? g.displayName : short, title: g.displayName }
  })
  const showAll = opts.expanded || chips.length <= limit
  return { shown: showAll ? chips : chips.slice(0, limit), hidden: showAll ? 0 : chips.length - limit, total: chips.length }
}

/**
 * The audience as short readable lines, one per distinct program/level/department, instead of one long truncated string:
 * "Business Technology · Level 1", "Business · Level 3 · Accounting", "All programs · Level 1".
 */
export function audienceLines(audiences: readonly Pick<Audience, 'programName' | 'level' | 'sectionName' | 'specializationName'>[], limit = 2): { lines: string[]; hidden: number } {
  const seen = new Set<string>()
  const all: string[] = []
  for (const a of audiences) {
    const parts = [a.programName ?? 'All programs', a.level !== null ? levelLabel(a.level) : 'All levels']
    if (a.sectionName) parts.push(a.sectionName)
    if (a.specializationName) parts.push(a.specializationName)
    const line = parts.join(' · ')
    if (!seen.has(line)) { seen.add(line); all.push(line) }
  }
  return { lines: all.slice(0, limit), hidden: Math.max(0, all.length - limit) }
}

export interface StaffDisplay { text: string; tba: boolean; note: string | null }

/** The instructor as a name, or a distinct TBA state when nobody is assigned. */
export function staffDisplay(names: readonly string[], source: 'offering' | 'session' | 'none'): StaffDisplay {
  if (names.length === 0) return { text: 'Instructor TBA', tba: true, note: null }
  return { text: names.join(', '), tba: false, note: source === 'session' ? 'this session only' : null }
}

export type RoomState = 'confirmed' | 'tba' | 'review' | 'online' | 'later'
export interface RoomDisplay { text: string; state: RoomState; note: string | null }

/** The room on a card. A card still waiting to be placed has none yet ("later"); placed sessions show the code, TBA or the review state. */
export function roomDisplay(s: { placed: boolean; isOnline: boolean; roomCode?: string | null; roomStatus?: RoomAssignment | null }): RoomDisplay {
  if (s.isOnline) return { text: 'Online', state: 'online', note: 'no room needed' }
  if (!s.placed) return { text: 'Room chosen when placed', state: 'later', note: null }
  if (s.roomStatus === 'Tba') return { text: 'Room TBA', state: 'tba', note: null }
  const code = s.roomCode ?? '—'
  if (s.roomStatus === 'NeedsReview') return { text: `Room ${code}`, state: 'review', note: 'Review room assignment' }
  return { text: `Room ${code}`, state: 'confirmed', note: null }
}

export const sessionTypeLabel = (type: 'Lecture' | 'Tutorial' | 'Lab'): string => type
