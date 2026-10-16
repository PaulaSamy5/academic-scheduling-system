import { useState, type FormEvent } from 'react'
import { CalendarDays, CircleAlert, Eye, EyeOff, LoaderCircle, LogIn } from 'lucide-react'
import { api, errorMessage } from '../api/client'
import type { AppUser } from '../api/types'
import './auth.css'

/**
 * The only page an anonymous visitor sees. There is no sign-up: accounts are created by an administrator. The server answers a wrong
 * e-mail and a wrong password identically, and says plainly when an account has been disabled.
 */
export default function LoginPage({ onSignedIn }: { onSignedIn: (user: AppUser) => void }) {
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState('')
  const [show, setShow] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)

  const submit = async (e: FormEvent) => {
    e.preventDefault()
    if (busy) return
    setBusy(true)
    setError(null)
    try {
      onSignedIn(await api.post<AppUser>('/api/auth/login', { email, password }))
    } catch (err) {
      setError(errorMessage(err))
      setPassword('')
      setBusy(false)
    }
  }

  return (
    <div className="login-page">
      <main className="login-card" aria-labelledby="login-title">
        <div className="login-brand"><span className="login-logo" aria-hidden="true"><CalendarDays size={22} /></span> Course Scheduling</div>
        <h1 id="login-title">Sign in</h1>
        <p className="login-sub">Use the account your administrator created for you.</p>

        <form onSubmit={submit} className="login-form" noValidate>
          {error && <div className="login-error" role="alert"><CircleAlert size={16} aria-hidden="true" /><span>{error}</span></div>}
          <label className="login-field">
            <span>E-mail</span>
            <input className="input" type="email" name="email" autoComplete="username" inputMode="email" autoFocus required
              value={email} onChange={(e) => setEmail(e.target.value)} placeholder="you@university.edu" />
          </label>
          <label className="login-field">
            <span>Password</span>
            <span className="login-pw">
              <input className="input" type={show ? 'text' : 'password'} name="password" autoComplete="current-password" required
                value={password} onChange={(e) => setPassword(e.target.value)} />
              <button type="button" className="login-eye" onClick={() => setShow((v) => !v)} aria-label={show ? 'Hide password' : 'Show password'} aria-pressed={show}>
                {show ? <EyeOff size={16} /> : <Eye size={16} />}
              </button>
            </span>
          </label>
          <button type="submit" className="btn btn-primary login-submit" disabled={busy || !email.trim() || !password}>
            {busy ? <LoaderCircle size={16} className="login-spin" aria-hidden="true" /> : <LogIn size={16} aria-hidden="true" />}
            {busy ? 'Signing in…' : 'Sign in'}
          </button>
        </form>
        <p className="login-foot">There is no public sign-up. Ask an administrator if you need an account or have forgotten your password.</p>
      </main>
    </div>
  )
}
