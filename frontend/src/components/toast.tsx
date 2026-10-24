import { createContext, useCallback, useContext, useMemo, useState, type ReactNode } from 'react'
import { CheckCircle2, CircleAlert, X } from 'lucide-react'

type ToastKind = 'ok' | 'bad'
interface ToastItem { id: number; kind: ToastKind; text: string }

interface ToastApi {
  success: (text: string) => void
  error: (text: string) => void
}

const ToastContext = createContext<ToastApi | null>(null)

/** Fire a short-lived, top-of-screen toast for a successful or failed action. Mounted once via `ToastProvider`. */
export function useToast(): ToastApi {
  const ctx = useContext(ToastContext)
  if (!ctx) throw new Error('useToast must be used within a ToastProvider')
  return ctx
}

let nextToastId = 1

export function ToastProvider({ children }: { children: ReactNode }) {
  const [items, setItems] = useState<ToastItem[]>([])

  const dismiss = useCallback((id: number) => {
    setItems((list) => list.filter((t) => t.id !== id))
  }, [])

  const push = useCallback((kind: ToastKind, text: string) => {
    const id = nextToastId++
    setItems((list) => [...list, { id, kind, text }])
    setTimeout(() => dismiss(id), kind === 'ok' ? 3500 : 6500)
  }, [dismiss])

  const api = useMemo<ToastApi>(() => ({
    success: (text) => push('ok', text),
    error: (text) => push('bad', text),
  }), [push])

  return (
    <ToastContext.Provider value={api}>
      {children}
      <div className="toast-stack" role="region" aria-label="Notifications">
        {items.map((t) => (
          <div key={t.id} className={`toast toast-${t.kind}`} role={t.kind === 'bad' ? 'alert' : 'status'}>
            {t.kind === 'ok' ? <CheckCircle2 size={16} /> : <CircleAlert size={16} />}
            <span>{t.text}</span>
            <button className="toast-x" aria-label="Dismiss" onClick={() => dismiss(t.id)}><X size={13} /></button>
          </div>
        ))}
      </div>
    </ToastContext.Provider>
  )
}
