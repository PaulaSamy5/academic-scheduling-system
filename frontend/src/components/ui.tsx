import { useCallback, useEffect, useState, type ReactNode } from 'react'
import { CircleAlert, CircleCheck, Info, LoaderCircle, TriangleAlert, X } from 'lucide-react'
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
