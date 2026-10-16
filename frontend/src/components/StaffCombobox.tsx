import { useEffect, useId, useMemo, useRef, useState } from 'react'
import { ChevronDown, Search } from 'lucide-react'
import type { Staff } from '../api/types'
import { employmentTypeLabel } from '../api/types'
import './staff-combobox.css'

/** Case, spacing and punctuation do not matter: "elsayed" finds "El-Sayed", "ahm" finds "Ahmed". */
const squash = (text: string) => text.toLowerCase().replace(/[^a-z0-9؀-ۿ]+/g, '')

export const initialsOf = (name: string) => {
  const words = name.trim().split(/\s+/).filter(Boolean)
  return (words.length === 0 ? '?' : words.length === 1 ? words[0].slice(0, 2) : words[0][0] + words[1][0]).toUpperCase()
}

/**
 * A searchable list of staff to pick one from. It is only a picker: the caller decides who is on offer (role, active, not already
 * chosen) and what picking does. Keyboard: type to filter, Up/Down to move, Enter to pick, Escape to close (and only that: the
 * dialog around it stays open).
 */
export default function StaffCombobox({ options, placeholder, ariaLabel, emptyText = 'No matching staff', onPick, disabled }: {
  options: Staff[]
  placeholder: string
  ariaLabel: string
  emptyText?: string
  onPick: (staff: Staff) => void
  disabled?: boolean
}) {
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(false)
  const [active, setActive] = useState(0)
  const root = useRef<HTMLDivElement>(null)
  const list = useRef<HTMLUListElement>(null)
  const id = useId()

  const shown = useMemo(() => {
    const q = squash(query)
    return (q ? options.filter((s) => squash(`${s.fullName}${s.email ?? ''}`).includes(q)) : options).slice(0, 60)
  }, [options, query])

  useEffect(() => { setActive(0) }, [query, open])
  useEffect(() => {
    if (!open) return
    const onDown = (e: MouseEvent) => { if (root.current && !root.current.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('mousedown', onDown)
    return () => document.removeEventListener('mousedown', onDown)
  }, [open])
  // keep the highlighted option in view while arrowing through a long list
  useEffect(() => { list.current?.querySelector('[aria-selected="true"]')?.scrollIntoView({ block: 'nearest' }) }, [active, open])

  const pick = (s: Staff) => {
    onPick(s)
    setQuery('')
    setOpen(false)
  }

  const onKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'ArrowDown') { e.preventDefault(); setOpen(true); setActive((a) => Math.min(a + 1, shown.length - 1)) }
    else if (e.key === 'ArrowUp') { e.preventDefault(); setActive((a) => Math.max(a - 1, 0)) }
    else if (e.key === 'Enter' && open && shown[active]) { e.preventDefault(); pick(shown[active]) }
    else if (e.key === 'Escape' && open) { e.stopPropagation(); setOpen(false) }
  }

  return (
    <div className={`scb ${disabled ? 'disabled' : ''}`} ref={root}>
      <div className="scb-field">
        <Search size={15} aria-hidden="true" />
        <input
          role="combobox"
          aria-expanded={open}
          aria-controls={`${id}-list`}
          aria-activedescendant={open && shown[active] ? `${id}-opt-${shown[active].id}` : undefined}
          aria-autocomplete="list"
          aria-label={ariaLabel}
          placeholder={placeholder}
          value={query}
          disabled={disabled}
          onChange={(e) => { setQuery(e.target.value); setOpen(true) }}
          onFocus={() => setOpen(true)}
          onKeyDown={onKeyDown}
        />
        <button type="button" tabIndex={-1} className="scb-toggle" aria-label="Show the list" disabled={disabled} onMouseDown={(e) => e.preventDefault()} onClick={() => setOpen((o) => !o)}>
          <ChevronDown size={15} />
        </button>
      </div>
      {open && (
        <ul className="scb-list" id={`${id}-list`} role="listbox" ref={list}>
          {shown.length === 0 && <li className="scb-empty">{emptyText}</li>}
          {shown.map((s, i) => (
            <li
              key={s.id}
              id={`${id}-opt-${s.id}`}
              role="option"
              aria-selected={i === active}
              className={i === active ? 'on' : ''}
              onMouseDown={(e) => e.preventDefault()}
              onMouseEnter={() => setActive(i)}
              onClick={() => pick(s)}
            >
              <span className="scb-avatar" aria-hidden="true">{initialsOf(s.fullName)}</span>
              <span className="scb-name">{s.fullName}</span>
              {s.email && <span className="scb-email">{s.email}</span>}
              {s.employmentType === 'PartTime' && <span className="scb-tag">{employmentTypeLabel(s.employmentType)}</span>}
            </li>
          ))}
        </ul>
      )}
    </div>
  )
}
