import type { SessionType } from './types.ts'

/**
 * Narrowing the "To schedule" list: by what kind of session it is (lecture, section or lab) and by a search. Only what is shown changes;
 * nothing is scheduled, created or removed, and the counts always describe the whole list, so a type with nothing waiting still shows 0.
 */
export type TypeFilter = 'all' | SessionType

export interface FilterableCard {
  type: SessionType
  courseCode: string
  courseName: string
  staffNames: string[]
  groups: { displayName: string }[]
  batch?: { label: string }
}

/** Case, spacing and punctuation do not matter: "cos101" finds "COS 101", "el sayed" finds "El-Sayed". */
const squash = (text: string) => text.toLowerCase().replace(/[^a-z0-9؀-ۿ]+/g, '')

/** Everything a person might type to find a card: the course, who teaches it, its groups, and its lecture label. */
function haystack(card: FilterableCard): string {
  return squash([card.courseCode, card.courseName, card.staffNames.join(' '), card.groups.map((g) => g.displayName).join(' '), card.batch?.label ?? ''].join(' '))
}

/** Every word typed must be found somewhere on the card, in any order ("lab maged" = the labs of a course Maged teaches). */
export function matchesQuery(card: FilterableCard, query: string): boolean {
  const words = query.toLowerCase().split(/\s+/).map(squash).filter(Boolean)
  if (words.length === 0) return true
  const text = haystack(card)
  const typeWord = squash(card.type === 'Tutorial' ? 'section tutorial' : card.type)
  return words.every((w) => text.includes(w) || typeWord.includes(w))
}

export function filterCards<T extends FilterableCard>(cards: readonly T[], filter: { type: TypeFilter; query: string }): T[] {
  return cards.filter((c) => (filter.type === 'all' || c.type === filter.type) && matchesQuery(c, filter.query))
}

/** How many cards of each type are waiting (the whole list, whatever the filter), for the counts on the type buttons. */
export function countByType(cards: readonly Pick<FilterableCard, 'type'>[]): Record<TypeFilter, number> {
  const counts: Record<TypeFilter, number> = { all: cards.length, Lecture: 0, Tutorial: 0, Lab: 0 }
  for (const c of cards) counts[c.type]++
  return counts
}

/** What a type is called on screen: the course's "Tutorial" is the section everyone says. */
export const TYPE_FILTER_LABEL: Record<TypeFilter, string> = { all: 'All', Lecture: 'Lecture', Tutorial: 'Section', Lab: 'Lab' }
