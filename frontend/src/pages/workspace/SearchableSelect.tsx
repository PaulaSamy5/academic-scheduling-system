import { useEffect, useId, useLayoutEffect, useMemo, useRef, useState } from 'react'
import { createPortal } from 'react-dom'
import { Check, ChevronDown, Search } from 'lucide-react'

export interface SearchableOption {
  value: string
  label: string
  hint?: string
  group?: string
}

/**
 * Compact searchable dropdown rendered in a fixed-position portal so scrollable modal lists
 * never clip it. Supports filtering by label/hint/group and keyboard navigation.
 */
export default function SearchableSelect({
  value,
  placeholder,
  options,
  onChange,
  disabled = false,
  ariaLabel,
  isSuggestion = false,
  searchPlaceholder = 'Search…',
}: {
  value: string
  placeholder: string
  options: SearchableOption[]
  onChange: (value: string) => void
  disabled?: boolean
  ariaLabel?: string
  isSuggestion?: boolean
  searchPlaceholder?: string
}) {
  const uid = useId()
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const [active, setActive] = useState(0)
  const [place, setPlace] = useState<{ left: number; top?: number; bottom?: number; width: number; maxHeight: number }>({
    left: 0,
    top: 0,
    width: 280,
    maxHeight: 280,
  })

  const btnRef = useRef<HTMLButtonElement>(null)
  const menuRef = useRef<HTMLDivElement>(null)
  const searchRef = useRef<HTMLInputElement>(null)

  const selected = useMemo(() => options.find((o) => o.value === value) ?? null, [options, value])

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (!q) return options
    return options.filter((o) =>
      o.label.toLowerCase().includes(q)
      || (o.hint?.toLowerCase().includes(q) ?? false)
      || (o.group?.toLowerCase().includes(q) ?? false),
    )
  }, [options, query])

  const grouped = useMemo(() => {
    const groups: { name: string | null; items: { option: SearchableOption; flatIndex: number }[] }[] = []
    const byName = new Map<string, { name: string | null; items: { option: SearchableOption; flatIndex: number }[] }>()
    filtered.forEach((opt, i) => {
      const key = opt.group ?? '__default__'
      let bucket = byName.get(key)
      if (!bucket) {
        bucket = { name: opt.group ?? null, items: [] }
        byName.set(key, bucket)
        groups.push(bucket)
      }
      bucket.items.push({ option: opt, flatIndex: i })
    })
    return groups
  }, [filtered])

  function updatePosition() {
    const btn = btnRef.current
    if (!btn) return
    const r = btn.getBoundingClientRect()
    const width = Math.max(r.width, 270)
    const clampedW = Math.min(width, window.innerWidth - 16)
    const left = Math.max(8, Math.min(r.left, window.innerWidth - clampedW - 8))
    const below = window.innerHeight - r.bottom - 12
    const above = r.top - 12
    const openUp = below < 220 && above > below
    const maxHeight = Math.max(150, Math.min(300, openUp ? above : below))
    setPlace(openUp
      ? { left, bottom: window.innerHeight - r.top + 4, width: clampedW, maxHeight }
      : { left, top: r.bottom + 4, width: clampedW, maxHeight })
  }

  useLayoutEffect(() => {
    if (!open) return
    updatePosition()
    const idx = filtered.findIndex((o) => o.value === value)
    setActive(idx >= 0 ? idx : 0)
    const t = window.setTimeout(() => searchRef.current?.focus(), 0)
    return () => window.clearTimeout(t)
  }, [open])

  useEffect(() => {
    if (!open) return
    setActive((a) => (filtered.length === 0 ? -1 : Math.min(a, filtered.length - 1)))
  }, [filtered.length, open])

  useEffect(() => {
    if (!open) return
    const onDown = (e: MouseEvent) => {
      const target = e.target as Node
      if (btnRef.current?.contains(target) || menuRef.current?.contains(target)) return
      setOpen(false)
    }
    const onMove = (e: Event) => {
      if (e.target instanceof Node && menuRef.current?.contains(e.target)) return
      setOpen(false)
    }
    document.addEventListener('mousedown', onDown)
    window.addEventListener('resize', onMove)
    window.addEventListener('scroll', onMove, true)
    return () => {
      document.removeEventListener('mousedown', onDown)
      window.removeEventListener('resize', onMove)
      window.removeEventListener('scroll', onMove, true)
    }
  }, [open])

  function choose(opt: SearchableOption) {
    onChange(opt.value)
    setOpen(false)
    setQuery('')
    btnRef.current?.focus()
  }

  function handleKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'Escape') {
      e.preventDefault()
      setOpen(false)
      btnRef.current?.focus()
    } else if (e.key === 'ArrowDown') {
      e.preventDefault()
      if (filtered.length > 0) setActive((i) => (i + 1) % filtered.length)
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      if (filtered.length > 0) setActive((i) => (i - 1 + filtered.length) % filtered.length)
    } else if (e.key === 'Enter' && open && active >= 0 && filtered[active]) {
      e.preventDefault()
      choose(filtered[active])
    }
  }

  return (
    <>
      <button
        ref={btnRef}
        type="button"
        className={`exi-ssel-trigger ${isSuggestion ? 'is-suggested' : ''}`}
        aria-label={ariaLabel}
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? `${uid}-list` : undefined}
        disabled={disabled}
        onClick={() => {
          if (open) {
            setOpen(false)
            setQuery('')
          } else {
            setQuery('')
            setOpen(true)
          }
        }}
      >
        <span className={`exi-ssel-value ${selected ? '' : 'is-placeholder'}`}>
          {selected ? selected.label : placeholder}
          {isSuggestion && selected && <span className="exi-ssel-tag">Suggested</span>}
        </span>
        <ChevronDown size={13} className={`exi-ssel-chev ${open ? 'is-open' : ''}`} />
      </button>

      {open && createPortal(
        <div
          ref={menuRef}
          className="exi-ssel-menu"
          style={{
            left: place.left,
            top: place.top,
            bottom: place.bottom,
            width: place.width,
            maxHeight: place.maxHeight,
          }}
          onKeyDown={handleKeyDown}
        >
          <div className="exi-ssel-search">
            <Search size={13} className="exi-ssel-search-icon" />
            <input
              ref={searchRef}
              type="text"
              className="exi-ssel-input"
              value={query}
              placeholder={searchPlaceholder}
              onChange={(e) => {
                setQuery(e.target.value)
                setActive(0)
              }}
            />
          </div>
          <div id={`${uid}-list`} role="listbox" className="exi-ssel-list">
            {filtered.length === 0 ? (
              <div className="exi-ssel-empty">No matches for “{query}”</div>
            ) : (
              grouped.map((g) => (
                <div key={g.name ?? '__default__'}>
                  {g.name && <div className="exi-ssel-group">{g.name}</div>}
                  {g.items.map(({ option, flatIndex }) => {
                    const isSelected = option.value === value
                    const isAct = flatIndex === active
                    return (
                      <button
                        key={option.value}
                        type="button"
                        role="option"
                        aria-selected={isSelected}
                        className={`exi-ssel-option ${isAct ? 'is-active' : ''} ${isSelected ? 'is-selected' : ''}`}
                        onMouseEnter={() => setActive(flatIndex)}
                        onClick={() => choose(option)}
                      >
                        <div className="exi-ssel-opt-main">
                          <span className="exi-ssel-opt-label">{option.label}</span>
                          {option.hint && <span className="exi-ssel-opt-hint">{option.hint}</span>}
                        </div>
                        {isSelected && <Check size={13} className="exi-ssel-check" />}
                      </button>
                    )
                  })}
                </div>
              ))
            )}
          </div>
        </div>,
        document.body,
      )}
    </>
  )
}

/**
 * Searchable multi-select dropdown rendered in a fixed-position portal.
 * Stays open while checking/unchecking options so the user can adjust multiple scopes in one go.
 */
export function MultiSearchableSelect({
  values,
  placeholder,
  options,
  onChange,
  disabled = false,
  ariaLabel,
  searchPlaceholder = 'Search…',
}: {
  values: string[]
  placeholder: string
  options: SearchableOption[]
  onChange: (nextValues: string[]) => void
  disabled?: boolean
  ariaLabel?: string
  searchPlaceholder?: string
}) {
  const uid = useId()
  const [open, setOpen] = useState(false)
  const [query, setQuery] = useState('')
  const [place, setPlace] = useState<{ left: number; top?: number; bottom?: number; width: number; maxHeight: number }>({
    left: 0,
    top: 0,
    width: 300,
    maxHeight: 300,
  })

  const btnRef = useRef<HTMLButtonElement>(null)
  const menuRef = useRef<HTMLDivElement>(null)
  const searchRef = useRef<HTMLInputElement>(null)

  const selectedSet = useMemo(() => new Set(values), [values])

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (!q) return options
    return options.filter((o) =>
      o.label.toLowerCase().includes(q)
      || (o.hint?.toLowerCase().includes(q) ?? false)
      || (o.group?.toLowerCase().includes(q) ?? false),
    )
  }, [options, query])

  const grouped = useMemo(() => {
    const groups: { name: string | null; items: SearchableOption[] }[] = []
    const byName = new Map<string, { name: string | null; items: SearchableOption[] }>()
    for (const opt of filtered) {
      const key = opt.group ?? '__default__'
      let bucket = byName.get(key)
      if (!bucket) {
        bucket = { name: opt.group ?? null, items: [] }
        byName.set(key, bucket)
        groups.push(bucket)
      }
      bucket.items.push(opt)
    }
    return groups
  }, [filtered])

  useLayoutEffect(() => {
    if (!open || !btnRef.current) return
    const r = btnRef.current.getBoundingClientRect()
    const width = Math.max(r.width, 300)
    const clampedW = Math.min(width, window.innerWidth - 16)
    const left = Math.max(8, Math.min(r.left, window.innerWidth - clampedW - 8))
    const below = window.innerHeight - r.bottom - 12
    const above = r.top - 12
    const openUp = below < 220 && above > below
    const maxHeight = Math.max(160, Math.min(320, openUp ? above : below))
    setPlace(openUp
      ? { left, bottom: window.innerHeight - r.top + 4, width: clampedW, maxHeight }
      : { left, top: r.bottom + 4, width: clampedW, maxHeight })
    const t = window.setTimeout(() => searchRef.current?.focus(), 0)
    return () => window.clearTimeout(t)
  }, [open])

  useEffect(() => {
    if (!open) return
    const onDown = (e: MouseEvent) => {
      const target = e.target as Node
      if (btnRef.current?.contains(target) || menuRef.current?.contains(target)) return
      setOpen(false)
    }
    const onMove = (e: Event) => {
      if (e.target instanceof Node && menuRef.current?.contains(e.target)) return
      setOpen(false)
    }
    document.addEventListener('mousedown', onDown)
    window.addEventListener('resize', onMove)
    window.addEventListener('scroll', onMove, true)
    return () => {
      document.removeEventListener('mousedown', onDown)
      window.removeEventListener('resize', onMove)
      window.removeEventListener('scroll', onMove, true)
    }
  }, [open])

  function toggle(optVal: string) {
    if (selectedSet.has(optVal)) {
      if (values.length <= 1) return // Keep at least one scope selected (use Omit/Skip to remove all)
      onChange(values.filter((v) => v !== optVal))
    } else {
      onChange([...values, optVal])
    }
  }

  return (
    <>
      <button
        ref={btnRef}
        type="button"
        className="exi-ssel-trigger"
        aria-label={ariaLabel}
        aria-haspopup="listbox"
        aria-expanded={open}
        aria-controls={open ? `${uid}-list` : undefined}
        disabled={disabled}
        onClick={() => {
          if (open) {
            setOpen(false)
            setQuery('')
          } else {
            setQuery('')
            setOpen(true)
          }
        }}
      >
        <span className={`exi-ssel-value ${values.length > 0 ? '' : 'is-placeholder'}`}>
          {values.length > 0 ? `${values.length} scope${values.length === 1 ? '' : 's'} selected` : placeholder}
        </span>
        <ChevronDown size={13} className={`exi-ssel-chev ${open ? 'is-open' : ''}`} />
      </button>

      {open && createPortal(
        <div
          ref={menuRef}
          className="exi-ssel-menu"
          style={{
            left: place.left,
            top: place.top,
            bottom: place.bottom,
            width: place.width,
            maxHeight: place.maxHeight,
          }}
          onKeyDown={(e) => {
            if (e.key === 'Escape') {
              e.preventDefault()
              setOpen(false)
              btnRef.current?.focus()
            }
          }}
        >
          <div className="exi-ssel-search">
            <Search size={13} className="exi-ssel-search-icon" />
            <input
              ref={searchRef}
              type="text"
              className="exi-ssel-input"
              value={query}
              placeholder={searchPlaceholder}
              onChange={(e) => setQuery(e.target.value)}
            />
          </div>
          <div id={`${uid}-list`} role="listbox" aria-multiselectable="true" className="exi-ssel-list">
            {filtered.length === 0 ? (
              <div className="exi-ssel-empty">No matches for “{query}”</div>
            ) : (
              grouped.map((g) => (
                <div key={g.name ?? '__default__'}>
                  {g.name && <div className="exi-ssel-group">{g.name}</div>}
                  {g.items.map((opt) => {
                    const checked = selectedSet.has(opt.value)
                    const isOnly = checked && values.length <= 1
                    return (
                      <label
                        key={opt.value}
                        className={`exi-ssel-option exi-ssel-check-row ${checked ? 'is-selected' : ''}`}
                      >
                        <input
                          type="checkbox"
                          checked={checked}
                          disabled={isOnly}
                          onChange={() => toggle(opt.value)}
                        />
                        <div className="exi-ssel-opt-main">
                          <span className="exi-ssel-opt-label" style={{ whiteSpace: 'normal' }}>{opt.label}</span>
                          {opt.hint && <span className="exi-ssel-opt-hint">{opt.hint}</span>}
                        </div>
                      </label>
                    )
                  })}
                </div>
              ))
            )}
          </div>
        </div>,
        document.body,
      )}
    </>
  )
}
