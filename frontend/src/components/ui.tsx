import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { Check, CircleAlert, CircleCheck, Info, LoaderCircle, TriangleAlert, X } from 'lucide-react'
import type { SchedulingIssue, SessionType } from '../api/types'
import { countsAsEdit, escapeAction } from './modalDismiss'

export function Modal({
  title,
  subtitle,
  onClose,
  children,
  footer,
  wide,
  className,
  dirty,
  busy,
}: {
  title: ReactNode
  subtitle?: ReactNode
  onClose: () => void
  children: ReactNode
  footer?: ReactNode
  wide?: boolean
  /** Extra class on the dialog panel, so one dialog can be styled without touching the others. */
  className?: string
  /** The dialog holds changes that are not saved yet (beyond what typing in its fields already shows). Escape then asks first. */
  dirty?: boolean
  /** A save or upload is running: Escape waits for it. The Close button and Cancel are the dialog's own business. */
  busy?: boolean
}) {
  const [isClosing, setIsClosing] = useState(false)
  const [confirming, setConfirming] = useState(false)
  // Typing in any of the dialog's fields counts as unsaved work, so every form is covered without each one reporting it.
  const [edited, setEdited] = useState(false)
  const unsaved = !!dirty || edited

  const handleClose = useCallback(() => {
    if (isClosing) return
    setIsClosing(true)
    setTimeout(() => {
      onClose()
    }, 150)
  }, [isClosing, onClose])

  // Clicking outside the dialog does nothing: only Close, Cancel, a finished action, or Escape (with nothing to lose) close it.
  useEffect(() => {
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      const action = escapeAction({ busy: !!busy, dirty: unsaved, confirming })
      if (action === 'close') handleClose()
      else if (action === 'confirm') setConfirming(true)
      else if (action === 'keep') setConfirming(false)
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [handleClose, busy, unsaved, confirming])

  return (
    <div className={`overlay ${isClosing ? 'closing' : ''}`}>
      <div
        className={`modal ${wide ? 'modal-wide' : ''} ${className ?? ''} ${isClosing ? 'closing' : ''}`}
        role="dialog"
        aria-modal="true"
      >
        <div className="modal-head">
          <div className="grow">
            <h2>{title}</h2>
            {subtitle && <p className="muted small" style={{ marginTop: 4 }}>{subtitle}</p>}
          </div>
          <button className="icon-btn" onClick={handleClose} aria-label="Close"><X size={18} /></button>
        </div>
        <div className="modal-body" onInput={(e) => {
          const el = e.target as HTMLInputElement
          if (countsAsEdit({ tagName: el.tagName, type: el.type, role: el.getAttribute('role') })) setEdited(true)
        }}>{children}</div>
        {confirming && (
          <div className="modal-discard" role="alertdialog" aria-label="Discard your changes?">
            <span><strong>Discard your changes?</strong> What you entered here has not been saved.</span>
            <span className="modal-discard-actions">
              <button className="btn" autoFocus onClick={() => setConfirming(false)}>Keep editing</button>
              <button className="btn btn-danger" onClick={handleClose}>Discard changes</button>
            </span>
          </div>
        )}
        {footer && <div className="modal-foot">{footer}</div>}
      </div>
    </div>
  )
}

export function Field({ label, hint, children, className }: { label: string; hint?: ReactNode; children: ReactNode; className?: string }) {
  return (
    <label className={`field ${className ?? ''}`}>
      <span>{label}</span>
      {children}
      {hint && <small>{hint}</small>}
    </label>
  )
}

export function Segmented<T extends string | number>({
  options,
  value,
  onChange,
  disabled,
}: {
  options: { value: T; label: ReactNode; disabled?: boolean }[]
  value: T
  onChange: (value: T) => void
  disabled?: boolean
}) {
  return (
    <div className="seg" role="radiogroup">
      {options.map((o) => (
        <button
          key={String(o.value)}
          type="button"
          role="radio"
          aria-checked={o.value === value}
          className={o.value === value ? 'on' : ''}
          disabled={disabled || o.disabled}
          onClick={() => onChange(o.value)}
        >
          {o.label}
        </button>
      ))}
    </div>
  )
}

export interface StatusToggleOption<T> {
  value: T
  label: ReactNode
  color?: 'active' | 'inactive' | 'danger' | 'warning'
  title?: string
}

/**
 * Modern SaaS Status Control for Active/Inactive/Disabled/Archived states.
 * Provides clear visual dots, semantic color states, smooth transitions, and accessible focus.
 */
export function StatusToggle<T extends string | number | boolean>({
  value,
  onChange,
  options,
  disabled,
  ariaLabel = 'Status',
  className,
}: {
  value: T
  onChange: (value: T) => void
  options?: StatusToggleOption<T>[]
  disabled?: boolean
  ariaLabel?: string
  className?: string
}) {
  const defaultOptions: StatusToggleOption<T>[] = [
    { value: true as unknown as T, label: 'Active', color: 'active' },
    { value: false as unknown as T, label: 'Inactive', color: 'inactive' },
  ]
  const opts = options ?? defaultOptions

  return (
    <div
      className={`status-toggle ${disabled ? 'disabled' : ''} ${className ?? ''}`}
      role="radiogroup"
      aria-label={ariaLabel}
    >
      {opts.map((o) => {
        const isSelected = o.value === value
        const color = o.color ?? (o.value === true || o.value === 'active' ? 'active' : 'inactive')
        return (
          <button
            key={String(o.value)}
            type="button"
            role="radio"
            aria-checked={isSelected}
            title={o.title}
            className={`status-toggle-item ${isSelected ? `on status-${color}` : ''}`}
            disabled={disabled}
            onClick={() => onChange(o.value)}
          >
            <span className={`status-toggle-dot dot-${color} ${isSelected ? 'on' : ''}`} aria-hidden="true" />
            <span className="status-toggle-label">{o.label}</span>
            {isSelected && <Check size={11} strokeWidth={3} className="status-toggle-check" aria-hidden="true" />}
          </button>
        )
      })}
    </div>
  )
}

export const TypeBadge = ({ type }: { type: SessionType }) => <span className={`badge badge-type type-${type}`}>{type}</span>

export function Spinner({ label = 'Loading…' }: { label?: string }) {
  return (
    <div className="empty">
      <LoaderCircle size={20} className="spin" style={{ animation: 'spin 1s linear infinite' }} />
      <span>{label}</span>
      <style>{'@keyframes spin { to { transform: rotate(360deg) } }'}</style>
    </div>
  )
}

/** A shimmering placeholder for a table-like list that is still loading, shaped roughly like the rows it will become. */
export function SkeletonRows({ count = 6, label = 'Loading…' }: { count?: number; label?: string }) {
  return (
    <div className="card" role="status" aria-label={label}>
      <div className="skeleton-head" />
      {Array.from({ length: count }, (_, i) => (
        <div key={i} className="skeleton-row">
          <span className="skeleton-block" style={{ width: 70 + (i % 3) * 10 }} />
          <span className="skeleton-block" style={{ width: `${30 + ((i * 7) % 25)}%` }} />
          <span className="skeleton-block" style={{ width: 150 }} />
        </div>
      ))}
    </div>
  )
}

/** A shimmering placeholder for a card grid that is still loading (e.g. an offering or room grid). */
export function SkeletonCards({ count = 6, label = 'Loading…' }: { count?: number; label?: string }) {
  return (
    <div className="skeleton-cards" role="status" aria-label={label}>
      {Array.from({ length: count }, (_, i) => (
        <div key={i} className="card skeleton-card">
          <span className="skeleton-block" style={{ width: '45%', height: 14 }} />
          <span className="skeleton-block" style={{ width: `${65 + (i % 3) * 10}%` }} />
          <span className="skeleton-block" style={{ width: '55%' }} />
        </div>
      ))}
    </div>
  )
}

export function EmptyState({ icon, title, children }: { icon?: ReactNode; title: string; children?: ReactNode }) {
  return (
    <div className="empty">
      {icon}
      <strong>{title}</strong>
      {children && <div className="small">{children}</div>}
    </div>
  )
}

export function ErrorNotice({ error }: { error: unknown }) {
  if (!error) return null
  return (
    <div className="notice notice-bad">
      <CircleAlert size={16} />
      <span>{error instanceof Error ? error.message : 'Something went wrong.'}</span>
    </div>
  )
}

/** Conflicts (red), warnings (amber) and info (grey) in plain language, with the rule they come from. */
export function IssueList({ issues, emptyText }: { issues: SchedulingIssue[]; emptyText?: string }) {
  const order = { Conflict: 0, Warning: 1, Info: 2 } as const
  const sorted = [...issues].sort((a, b) => order[a.severity] - order[b.severity])
  if (sorted.length === 0) {
    return emptyText ? (
      <div className="notice notice-ok"><CircleCheck size={16} /><span>{emptyText}</span></div>
    ) : null
  }

  return (
    <div className="stack-sm">
      {sorted.map((issue, i) => {
        const cls = issue.severity === 'Conflict' ? 'notice-bad' : issue.severity === 'Warning' ? 'notice-warn' : 'notice-info'
        const Icon = issue.severity === 'Conflict' ? CircleAlert : issue.severity === 'Warning' ? TriangleAlert : Info
        return (
          <div key={`${issue.code}-${i}`} className={`notice ${cls}`}>
            <Icon size={16} />
            <span>
              {issue.message}
              <span className="rule">{issue.ruleId}</span>
            </span>
          </div>
        )
      })}
    </div>
  )
}
