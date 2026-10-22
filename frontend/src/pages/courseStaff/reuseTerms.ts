import type { SessionType, TermType } from '../../api/types'

/**
 * Which earlier term a term's staff can be reused from, and how a save into a term is described. Pure rules, kept apart from the screens
 * so they can be tested. They mirror the server's rule: staff are only ever reused from a strictly earlier term.
 */

export interface TermLike {
  id: number
  academicYearId: number
  type: TermType
  label: string
}

export interface YearLike {
  id: number
  startYear: number
  terms: TermLike[]
}

const TYPE_ORDER: Record<TermType, number> = { Fall: 0, Spring: 1, Summer: 2 }

/** Chronological position: academic years in order, and within a year Fall, Spring, Summer. */
export const termRank = (startYear: number, type: TermType): number => startYear * 10 + TYPE_ORDER[type]

/** Every term strictly earlier than `target`, nearest first. */
export function earlierTerms(target: TermLike, years: readonly YearLike[]): TermLike[] {
  const targetYear = years.find((y) => y.id === target.academicYearId)
  if (!targetYear) return []
  const here = termRank(targetYear.startYear, target.type)
  return years
    .flatMap((y) => y.terms.map((t) => ({ t, rank: termRank(y.startYear, t.type) })))
    .filter((x) => x.rank < here)
    .sort((a, b) => b.rank - a.rank)
    .map((x) => x.t)
}

/**
 * The term offered first as the source: the nearest earlier term of the same kind (Fall to the previous Fall), because that is where
 * the same courses usually ran. With none of the same kind, the nearest earlier term; with no earlier term at all, nothing is offered.
 */
export function defaultReuseSource(target: TermLike, years: readonly YearLike[]): TermLike | undefined {
  const earlier = earlierTerms(target, years)
  return earlier.find((t) => t.type === target.type) ?? earlier[0]
}

export interface SavedOffering {
  termLabel: string
  added: string[]
  alreadyThere: string[]
  differs: { name: string }[]
  skipped: { name: string; reason: string }[]
}

export interface SaveSummary {
  tone: 'info' | 'warn'
  lines: string[]
}

/**
 * What to tell the person after saving staff while a term is selected. The missing people were already added to that term's offering
 * by the save itself, so this only reports it: there is no second step to confirm.
 */
export function summariseSave(courseCode: string, termLabel: string, offerings: readonly SavedOffering[]): SaveSummary {
  if (offerings.length === 0) {
    return { tone: 'info', lines: [`${courseCode} is not offered in ${termLabel} yet. When it is, the offering starts with this staff.`] }
  }

  const lines: string[] = []
  let warn = false
  for (const o of offerings) {
    if (o.added.length > 0) lines.push(`Added to ${o.termLabel}: ${o.added.join(', ')}.`)
    else if (o.skipped.length === 0 && o.differs.length === 0) lines.push(`${o.termLabel} already has this staff.`)
    for (const d of o.differs) lines.push(`${d.name} is already on ${o.termLabel} with different components; left as it is.`)
    for (const s of o.skipped) {
      warn = true
      lines.push(`${s.name} was not added to ${o.termLabel}: ${s.reason}.`)
    }
  }

  return { tone: warn ? 'warn' : 'info', lines }
}

/** One short phrase per person for lists: "Dr Sara ★", "TA Ola (Lab)". */
export function personText(p: { fullName: string; role: 'Doctor' | 'TeachingAssistant'; isPrimaryDoctor: boolean; components: SessionType[] }): string {
  if (p.role === 'Doctor') return `Dr ${p.fullName}${p.isPrimaryDoctor ? ' ★' : ''}`
  const parts = p.components.map((c) => (c === 'Tutorial' ? 'Tutorial' : c))
  return `TA ${p.fullName} (${parts.join(' + ')})`
}
