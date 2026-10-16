import { Check, Clock } from 'lucide-react'
import { COMPONENT_LABEL, LAB_PERIODS, OPTIONAL_COMPONENTS, TUTORIAL_PERIODS, minutesFor, typesOffered, type SessionType } from '../api/types'
import './teaching-components.css'

/**
 * Teaching components (R-CRS-08): which session types a course has. The badges and the picker both read the labels and the
 * types from api/types, so the list of components exists in exactly one place.
 */

/** Compact, colour-coded badges for the components a course or offering has. */
export function ComponentBadges({ components, compact = false }: { components: SessionType[] | undefined; compact?: boolean }) {
  const types = typesOffered({ components })
  return (
    <span className={`tc-badges ${compact ? 'tc-compact' : ''}`} aria-label={`Teaching components: ${types.map((t) => COMPONENT_LABEL[t]).join(', ')}`}>
      {types.map((t) => (
        <span key={t} className={`tc-badge tc-${t.toLowerCase()}`} title={COMPONENT_LABEL[t]}>
          <i aria-hidden="true" />
          {t}
        </span>
      ))}
    </span>
  )
}

const periodsText = (periods: number) => `${minutesFor(periods)} min · ${periods} ${periods === 1 ? 'period' : 'periods'}`

/**
 * The selectable cards used when adding or editing a course: name and a check on the first line, the length under it, and a
 * short status line. Lecture is always on (every course has one); Tutorial / Section and Lab can be added. The lengths are
 * fixed by the scheduling rules (R-SES-12) except the Lecture's, which comes from the course.
 */
export function ComponentPicker({ value, onChange, lecturePeriods }: { value: SessionType[]; onChange: (next: SessionType[]) => void; lecturePeriods: number }) {
  const length = (t: SessionType) => periodsText(t === 'Lecture' ? lecturePeriods : t === 'Tutorial' ? TUTORIAL_PERIODS : LAB_PERIODS)
  const toggle = (t: SessionType) => onChange(value.includes(t) ? value.filter((x) => x !== t) : [...value, t])

  return (
    <div className="tc-picker" role="group" aria-label="Teaching components">
      {(['Lecture', ...OPTIONAL_COMPONENTS] as SessionType[]).map((t) => {
        const locked = t === 'Lecture'
        const on = locked || value.includes(t)
        return (
          <label key={t} className={`tc-option tc-${t.toLowerCase()} ${on ? 'on' : ''} ${locked ? 'locked' : ''}`}>
            <input type="checkbox" checked={on} disabled={locked} onChange={() => toggle(t)} />
            <span className="tc-option-head">
              <strong>{COMPONENT_LABEL[t]}</strong>
              <span className="tc-option-box" aria-hidden="true">{on && <Check size={12} strokeWidth={3} />}</span>
            </span>
            <span className="tc-option-length"><Clock size={12} aria-hidden="true" />{length(t)}</span>
            <span className="tc-option-state">{locked ? 'Always included' : on ? 'Included' : 'Not included'}</span>
          </label>
        )
      })}
    </div>
  )
}
