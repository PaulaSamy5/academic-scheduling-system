import type { AudienceData } from './audienceSelection.ts'
import type { Group } from './types.ts'
import { orderGroups } from './groupOrder.ts'

/**
 * The Timetable's program tabs and what each one selects by default.
 *
 * Tabs are the active programs of the academic structure (never a hard-coded pair), in name order. A program with no
 * groups or departments in the selected year keeps its tab: it opens empty, and says so, instead of vanishing.
 * Each tab remembers its own Level and Group for the page session; a tab nobody has touched opens on Level 1 and
 * the first group of that level. Groups always come from the selected program and level only, so a group of one program
 * can never be offered (or stay selected) on another program's tab.
 */

export const DEFAULT_LEVEL = 1

export interface ProgramTab {
  id: number
  /** The program's real name, e.g. "Business Technology". */
  name: string
  /** What the tab shows: the short form when the name has a well-known one ("BT"), else the name. */
  label: string
}

const SHORT_LABELS: Record<string, string> = { 'business technology': 'BT' }

export function programTabs(data: AudienceData): ProgramTab[] {
  return data.programs
    .filter((p) => p.isActive)
    .sort((a, b) => a.name.localeCompare(b.name))
    .map((p) => ({ id: p.id, name: p.name, label: SHORT_LABELS[p.name.trim().toLowerCase()] ?? p.name }))
}

/**
 * The live groups of one program at one level, in the shared group order (department, then natural name, then id). Level 1-2 groups have no
 * department; Level 3-4 groups sit under one (and optionally a specialization), so the order keeps a department together.
 */
export function groupsOf(groups: Group[], programId: number | null, level: number | null): Group[] {
  if (programId === null || level === null) return []
  return orderGroups(groups.filter((g) => !g.isArchived && g.programId === programId && g.level === level))   // the one group order (api/groupOrder.ts)
}

export interface TabSelection {
  level: number
  groupId: number | null
}

/** A remembered selection checked against today's data: an unknown level falls back to Level 1, a group that is not in the program/level to its first group. */
export function resolveSelection(groups: Group[], programId: number, levels: number[], saved: Partial<TabSelection> | undefined): TabSelection {
  const level = saved?.level !== undefined && levels.includes(saved.level) ? saved.level : levels.includes(DEFAULT_LEVEL) ? DEFAULT_LEVEL : levels[0]
  const here = groupsOf(groups, programId, level)
  const groupId = here.find((g) => g.id === saved?.groupId)?.id ?? here[0]?.id ?? null
  return { level, groupId }
}
