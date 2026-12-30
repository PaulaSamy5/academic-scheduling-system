import { createContext, useCallback, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { api, ApiError, AUTH_EXPIRED_EVENT } from '../api/client'
import type { AppUser } from '../api/types'

interface AuthContextValue {
  user: AppUser
  signOut: () => Promise<void>
  /** Re-reads the signed-in user (after changing the password, for example). */
  reload: () => Promise<void>
}

const AuthContext = createContext<AuthContextValue | null>(null)
const PICKER_DISMISSED_KEY = 'tt.pickerDismissed'

export function isPickerDismissed(): boolean {
  try {
    return sessionStorage.getItem(PICKER_DISMISSED_KEY) === '1'
  } catch {
    return false
  }
}

export function setPickerDismissed(dismissed: boolean): void {
  try {
    if (dismissed) sessionStorage.setItem(PICKER_DISMISSED_KEY, '1')
    else sessionStorage.removeItem(PICKER_DISMISSED_KEY)
  } catch {
    // ignore storage errors (private mode)
  }
}

type Status = { kind: 'loading' } | { kind: 'anonymous' } | { kind: 'unreachable'; message: string } | { kind: 'signedIn'; user: AppUser }

/**
 * Decides what the whole app shows: nothing until we know, the sign-in page when nobody is signed in, and the app itself otherwise.
 * It asks the server (`/api/auth/me`), so a session that was ended there, or an account that was disabled, is noticed straight
 * away; any 401 later (an expired session) sends the person back to the sign-in page.
 */
export function AuthGate({ children, signIn }: { children: ReactNode; signIn: (onSignedIn: (u: AppUser) => void) => ReactNode }) {
  const client = useQueryClient()
  const [status, setStatus] = useState<Status>({ kind: 'loading' })

  const load = useCallback(async () => {
    try {
      setStatus({ kind: 'signedIn', user: await api.get<AppUser>('/api/auth/me') })
    } catch (e) {
      if (e instanceof ApiError && e.status === 401) setStatus({ kind: 'anonymous' })
      else setStatus({ kind: 'unreachable', message: e instanceof Error ? e.message : 'Cannot reach the server.' })
    }
  }, [])

  useEffect(() => { void load() }, [load])

  // Any request answered with 401 means the session is over: forget everything that was loaded and ask for a sign-in.
  useEffect(() => {
    const onExpired = () => { setPickerDismissed(false); client.clear(); setStatus({ kind: 'anonymous' }) }
    window.addEventListener(AUTH_EXPIRED_EVENT, onExpired)
    return () => window.removeEventListener(AUTH_EXPIRED_EVENT, onExpired)
  }, [client])

  const signOut = useCallback(async () => {
    try { await api.post('/api/auth/logout') } finally {
      setPickerDismissed(false)
      client.clear()
      setStatus({ kind: 'anonymous' })
    }
  }, [client])

  const value = useMemo<AuthContextValue | null>(() => (status.kind === 'signedIn' ? { user: status.user, signOut, reload: load } : null), [status, signOut, load])

  if (status.kind === 'loading') return <div className="auth-boot" role="status" aria-label="Loading" />
  if (status.kind === 'unreachable') {
    return (
      <div className="auth-boot auth-boot-msg" role="alert">
        <p>{status.message}</p>
        <button className="btn" onClick={() => { setStatus({ kind: 'loading' }); void load() }}>Try again</button>
      </div>
    )
  }
  if (status.kind === 'anonymous' || !value) return <>{signIn((user) => { setPickerDismissed(false); setStatus({ kind: 'signedIn', user }) })}</>
  return <AuthContext.Provider value={value}>{children}</AuthContext.Provider>
}

export function useAuth() {
  const value = useContext(AuthContext)
  if (!value) throw new Error('useAuth must be used inside AuthGate')
  return value
}
