import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { Check, ChevronDown } from 'lucide-react'
import { moveActive, typeAhead } from '../api/listboxNav'
import './filter-select.css'

export interface FilterOption<V extends string | number> {
  value: V
  label: string
  /** Quiet second line / suffix, e.g. a specialization. */
  hint?: string
  /** Options sharing a section are listed under one heading (a Department). */
  section?: string
}

/**
 * A compact dropdown for the Timetable's filter bar (Level, Group). A select-only combobox: the button shows the choice,
 * the list is a listbox. Arrow keys, Home/End, type-ahead, Enter/Space and Escape work; the list closes on an outside
 * click. It opens and closes with a short fade/slide and the arrow turns, both switched off for reduced motion.
 */
export default function FilterSelect<V extends string | number>({ label, icon, value, options, onChange, emptyText = 'Nothing to choose', ariaLabel, id, showLabel = true }: {
  label: string
  icon?: ReactNode
  value: V | null
  options: FilterOption<V>[]
  onChange: (value: V) => void
  emptyText?: string
  ariaLabel?: string
  id?: string
  /** Show the small caps label beside the value (off where the value already says it, e.g. "Level 2"). */
  showLabel?: boolean
}) {
  const uid = useId()
  const listId = `${uid}-list`
  const [open, setOpen] = useState(false)
  const [mounted, setMounted] = useState(false)          // stays true while the closing animation plays
  const [active, setActive] = useState(-1)
  // Where the list sits, in window coordinates: it is drawn `fixed` so no surrounding container (the page shell clips with
  // overflow: hidden) can cut it off.
  const [place, setPlace] = useState<{ up: boolean; left: number; top?: number; bottom?: number; maxHeight: number; minWidth: number }>({ up: false, left: 0, top: 0, maxHeight: 340, minWidth: 168 })
  const wrap = useRef<HTMLDivElement>(null)
  const btn = useRef<HTMLButtonElement>(null)
  const menu = useRef<HTMLUListElement>(null)
  const typed = useRef({ text: '', at: 0 })

  const selectedIndex = options.findIndex((o) => o.value === value)
  const selected = selectedIndex >= 0 ? options[selectedIndex] : null
  const labels = useMemo(() => options.map((o) => o.label), [options])

  function openMenu(startAt?: number) {
    if (options.length === 0) return
    setMounted(true)
    setOpen(true)
    setActive(startAt ?? (selectedIndex >= 0 ? selectedIndex : 0))
  }
  function closeMenu(refocus = false) {
    setOpen(false)
    if (refocus) btn.current?.focus()
  }
  function choose(i: number) {
    const o = options[i]
    if (!o) return
    if (o.value !== value) onChange(o.value)
    closeMenu(true)
  }

  // Unmount once the closing animation has had time to finish.
  useEffect(() => {
    if (open || !mounted) return
    const t = window.setTimeout(() => setMounted(false), 160)
    return () => window.clearTimeout(t)
  }, [open, mounted])

  useEffect(() => {
    if (!open) return
    const away = (e: MouseEvent) => { if (wrap.current && !wrap.current.contains(e.target as Node)) setOpen(false) }
    document.addEventListener('mousedown', away)
    return () => document.removeEventListener('mousedown', away)
  }, [open])

  // Place the list under the button, or above it when there is more room there, and keep it inside the window sideways.
  useLayoutEffect(() => {
    if (!mounted || !menu.current || !btn.current) return
    const r = btn.current.getBoundingClientRect()
    const width = Math.max(r.width, 168)
    const w = Math.min(menu.current.offsetWidth || width, window.innerWidth - 16)
    const left = Math.max(8, Math.min(r.left, window.innerWidth - w - 8))
    const below = window.innerHeight - r.bottom - 14
    const above = r.top - 14
    const wanted = Math.min(340, menu.current.scrollHeight)
    const up = below < wanted && above > below
    const maxHeight = Math.max(120, Math.min(340, up ? above : below))
    setPlace(up
      ? { up, left, bottom: window.innerHeight - r.top + 6, maxHeight, minWidth: width }
      : { up, left, top: r.bottom + 6, maxHeight, minWidth: width })
  }, [mounted, options])

  // The list is detached from the page flow, so a resize or a scroll of the page closes it (scrolling the list itself does not).
  useEffect(() => {
    if (!open) return
    const close = (e: Event) => { if (e.target instanceof Node && menu.current?.contains(e.target)) return; setOpen(false) }
    window.addEventListener('resize', close)
    window.addEventListener('scroll', close, true)
    return () => { window.removeEventListener('resize', close); window.removeEventListener('scroll', close, true) }
  }, [open])

  // Scroll the active option into view while moving with the keys.
  useEffect(() => {
    if (open && active >= 0) menu.current?.querySelector<HTMLElement>(`[data-index="${active}"]`)?.scrollIntoView({ block: 'nearest' })
  }, [open, active])

  function onKeyDown(e: React.KeyboardEvent) {
    const nav = moveActive(e.key, open ? active : selectedIndex, options.length)
    if (nav !== null) {
      e.preventDefault()
      if (!open) openMenu(nav)
      else setActive(nav)
      return
    }
    if (e.key === 'Enter' || e.key === ' ') {
      e.preventDefault()
      if (!open) openMenu()
      else choose(active)
    } else if (e.key === 'Escape' && open) {
      e.preventDefault()
      e.stopPropagation()
      closeMenu(true)
    } else if (e.key === 'Tab' && open) {
      setOpen(false)
    } else if (e.key.length === 1 && !e.ctrlKey && !e.metaKey && !e.altKey) {
      const now = Date.now()
      typed.current = { text: now - typed.current.at > 700 ? e.key : typed.current.text + e.key, at: now }
      const hit = typeAhead(labels, typed.current.text, open ? active : selectedIndex)
      if (hit >= 0) {
        if (!open) openMenu(hit)
        else setActive(hit)
      }
    }
  }

  let lastSection: string | undefined
  return (
    <div className="fs" ref={wrap} data-open={open || undefined}>
      <button
        ref={btn}
        id={id}
        type="button"
        className="fs-btn"
        role="combobox"
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={mounted ? listId : undefined}
        aria-activedescendant={open && active >= 0 ? `${uid}-opt-${active}` : undefined}
        aria-label={ariaLabel ?? `${label}: ${selected?.label ?? 'none chosen'}`}
        disabled={options.length === 0}
        onClick={() => (open ? closeMenu() : openMenu())}
        onKeyDown={onKeyDown}
      >
        {icon && <span className="fs-icon" aria-hidden="true">{icon}</span>}
        {showLabel && <span className="fs-label">{label}</span>}
        <span className="fs-value" title={selected ? `${selected.label}${selected.hint ? ` · ${selected.hint}` : ''}` : undefined}>
          {selected ? selected.label : <em>Choose…</em>}
        </span>
        {selected?.hint && <span className="fs-hint">{selected.hint}</span>}
        <ChevronDown size={15} className="fs-chevron" aria-hidden="true" />
      </button>

      {mounted && (
        <ul ref={menu} id={listId} role="listbox" aria-label={label} className="fs-menu" data-state={open ? 'open' : 'closed'} data-side={place.up ? 'top' : undefined} style={{ left: place.left, top: place.top, bottom: place.bottom, maxHeight: place.maxHeight, minWidth: place.minWidth }}>
          {options.length === 0 && <li className="fs-empty" role="presentation">{emptyText}</li>}
          {options.map((o, i) => {
            const heading = o.section !== undefined && o.section !== lastSection ? o.section : null
            lastSection = o.section
            return (
              <li key={String(o.value)} role="presentation" className="fs-row">
                {heading && <div className="fs-section" role="presentation">{heading}</div>}
                <div
                  id={`${uid}-opt-${i}`}
                  data-index={i}
                  role="option"
                  aria-selected={o.value === value}
                  className={`fs-option ${i === active ? 'is-active' : ''} ${o.value === value ? 'is-selected' : ''}`}
                  title={o.hint ? `${o.label} · ${o.hint}` : o.label}
                  onMouseMove={() => active !== i && setActive(i)}
                  onMouseDown={(e) => e.preventDefault()}
                  onClick={() => choose(i)}
                >
                  <span className="fs-option-text">
                    <span className="fs-option-label">{o.label}</span>
                    {o.hint && <span className="fs-option-hint">{o.hint}</span>}
                  </span>
                  {o.value === value && <Check size={14} className="fs-check" aria-hidden="true" />}
                </div>
              </li>
            )
          })}
        </ul>
      )}
    </div>
  )
}
