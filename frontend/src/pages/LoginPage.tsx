import { useState, type FormEvent } from 'react'
import { CalendarDays, CircleAlert, Eye, EyeOff, LoaderCircle, Lock, LogIn, Mail, ShieldCheck } from 'lucide-react'
import { api, errorMessage } from '../api/client'
import type { AppUser } from '../api/types'
import './auth.css'

/**
 * Modern SaaS Sign-In Page for Academic Operations.
 * Preserves all authentication logic and role gates.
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
      {/* Ambient background glows and grid */}
      <div className="login-bg-glow glow-1" aria-hidden="true" />
      <div className="login-bg-glow glow-2" aria-hidden="true" />
      <div className="login-bg-grid" aria-hidden="true" />

      <main className="login-card" aria-labelledby="login-title">
        {/* Top ambient accent lightbar */}
        <div className="login-card-lightbar" aria-hidden="true" />

        <div className="login-header">
          <div className="login-brand">
            <span className="login-logo" aria-hidden="true">
              <CalendarDays size={22} strokeWidth={2.2} />
            </span>
            <div className="login-brand-meta">
              <span className="login-brand-name">Course Scheduling</span>
              <span className="login-brand-badge">Academic Portal</span>
            </div>
          </div>

          <h1 id="login-title">Sign in to your account</h1>
          <p className="login-sub">Welcome back. Enter your university credentials to access the scheduling workspace.</p>
        </div>

        <form onSubmit={submit} className="login-form" noValidate>
          {error && (
            <div className="login-error" role="alert">
              <CircleAlert size={16} aria-hidden="true" />
              <span>{error}</span>
            </div>
          )}

          <div className="login-field">
            <label htmlFor="login-email">University E-mail</label>
            <div className="login-input-wrap">
              <span className="login-input-icon" aria-hidden="true">
                <Mail size={16} />
              </span>
              <input
                id="login-email"
                className="login-input"
                type="email"
                name="email"
                autoComplete="username"
                inputMode="email"
                autoFocus
                required
                value={email}
                onChange={(e) => setEmail(e.target.value)}
                placeholder="name@university.edu"
              />
            </div>
          </div>

          <div className="login-field">
            <label htmlFor="login-password">Password</label>
            <div className="login-input-wrap">
              <span className="login-input-icon" aria-hidden="true">
                <Lock size={16} />
              </span>
              <input
                id="login-password"
                className="login-input login-input-pw"
                type={show ? 'text' : 'password'}
                name="password"
                autoComplete="current-password"
                required
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                placeholder="••••••••••••"
              />
              <button
                type="button"
                className="login-eye"
                onClick={() => setShow((v) => !v)}
                aria-label={show ? 'Hide password' : 'Show password'}
                aria-pressed={show}
              >
                {show ? <EyeOff size={16} /> : <Eye size={16} />}
              </button>
            </div>
          </div>

          <button
            type="submit"
            className="btn btn-primary login-submit"
            disabled={busy || !email.trim() || !password}
          >
            {busy ? (
              <>
                <LoaderCircle size={16} className="login-spin" aria-hidden="true" />
                <span>Signing in…</span>
              </>
            ) : (
              <>
                <LogIn size={16} aria-hidden="true" />
                <span>Sign in</span>
              </>
            )}
          </button>
        </form>

        <div className="login-foot">
          <ShieldCheck size={14} className="login-foot-icon" aria-hidden="true" />
          <span>Managed university access. Contact your administrator if you need an account.</span>
        </div>
      </main>
    </div>
  )
}
