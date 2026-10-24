import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { AlertCircle, Check, CheckCircle2, Copy, Dices, KeyRound, Mail, Pencil, Shield, ShieldCheck, User, UserPlus } from 'lucide-react'
import { api } from '../api/client'
import { useApiMutation } from '../api/hooks'
import type { AppUser } from '../api/types'
import { useAuth } from '../state/AuthContext'
import { EmptyState, ErrorNotice, Modal, SkeletonRows, StatusToggle } from '../components/ui'
import './auth.css'
import './rooms-users.css'

const USERS_KEY = ['users'] as const
const MIN_PASSWORD = 10

/** A readable random password (no look-alike characters) for the admin to hand over. */
function generatePassword() {
  const alphabet = 'abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789'
  const bytes = crypto.getRandomValues(new Uint32Array(16))
  return Array.from(bytes, (b) => alphabet[b % alphabet.length]).join('')
}

const fmt = (iso: string | null) => (iso ? new Date(iso).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : 'Never')

/** Stable hue tone derived from display name — 6 variants. */
function avatarTone(name: string) {
  let h = 0
  for (let i = 0; i < name.length; i++) h = (h * 31 + name.charCodeAt(i)) >>> 0
  return h % 6
}

/** First letter of each word, capped at 2. */
function initials(name: string) {
  const p = name.trim().split(/\s+/).filter(Boolean)
  if (!p.length) return '?'
  if (p.length === 1) return p[0].slice(0, 2).toUpperCase()
  return (p[0][0] + p[p.length - 1][0]).toUpperCase()
}

/** Accounts: only an admin gets here. */
export default function UsersPage() {
  const { user: me } = useAuth()
  const users = useQuery({ queryKey: USERS_KEY, queryFn: () => api.get<AppUser[]>('/api/users') })
  const [dialog, setDialog] = useState<{ kind: 'add' } | { kind: 'edit'; user: AppUser } | { kind: 'password'; user: AppUser } | null>(null)
  const list = users.data ?? []

  return (
    <div className="page">
      <div className="page-header">
        <div>
          <h1>Users</h1>
          <p>Only people listed here can sign in. Everyone signed in can manage the schedule; admins can also manage accounts.</p>
        </div>
        <button className="btn btn-primary" onClick={() => setDialog({ kind: 'add' })}><UserPlus size={16} /> Add user</button>
      </div>

      {list.length > 0 && (
        <div className="card stat-strip">
          <div className="stat-chip"><span className="stat-value">{list.length}</span><span className="stat-label">Total</span></div>
          <div className="stat-divider" />
          <div className="stat-chip"><span className="stat-value">{list.filter((u) => u.isAdmin).length}</span><span className="stat-label">Admins</span></div>
          <div className="stat-chip"><span className="stat-value">{list.filter((u) => !u.isAdmin).length}</span><span className="stat-label">Schedulers</span></div>
          <div className="stat-divider" />
          <div className="stat-chip"><span className="stat-value ok">{list.filter((u) => u.isActive).length}</span><span className="stat-label">Active</span></div>
          <div className="stat-chip"><span className="stat-value faint">{list.filter((u) => !u.isActive).length}</span><span className="stat-label">Disabled</span></div>
        </div>
      )}

      <ErrorNotice error={users.error} />
      {users.isLoading ? <SkeletonRows count={4} label="Loading users" /> : list.length === 0 ? (
        <div className="card"><EmptyState title="No users yet" /></div>
      ) : (
        <div className="card table-scroll">
          <table className="table users-table">
            <thead>
              <tr>
                <th>Person</th>
                <th>Access</th>
                <th>Status</th>
                <th>Last sign-in</th>
                <th style={{ textAlign: 'right' }}>Actions</th>
              </tr>
            </thead>
            <tbody>
              {list.map((u) => (
                <tr key={u.id} className={u.isActive ? '' : 'user-disabled'} data-email={u.email}>
                  <td>
                    <div className="user-identity">
                      <span className={`avatar-circle avatar-tone-${avatarTone(u.displayName)}`}>
                        {initials(u.displayName)}
                      </span>
                      <div className="user-name-wrap">
                        <span className="user-name">
                          {u.displayName}
                          {u.id === me.id ? <span className="user-you-tag">you</span> : null}
                        </span>
                        <span className="user-email">{u.email}</span>
                      </div>
                    </div>
                  </td>
                  <td>
                    {u.isAdmin
                      ? <span className="user-access-badge admin"><ShieldCheck size={12} /> Admin</span>
                      : <span className="user-access-badge scheduler">Scheduler</span>}
                  </td>
                  <td>
                    {u.isActive
                      ? <span className="user-status-pill active"><span className="user-status-dot" /> Active</span>
                      : <span className="user-status-pill disabled"><span className="user-status-dot" /> Disabled</span>}
                  </td>
                  <td className="user-last-login">
                    {fmt(u.lastLoginAtUtc)}
                  </td>
                  <td>
                    <div className="user-row-actions">
                      <button
                        className="u-action-btn"
                        onClick={() => setDialog({ kind: 'edit', user: u })}
                        aria-label={`Edit ${u.displayName}`}
                      >
                        <Pencil size={12} /> Edit
                      </button>
                      <button
                        className="u-action-btn key-btn"
                        onClick={() => setDialog({ kind: 'password', user: u })}
                        aria-label={`Reset password for ${u.displayName}`}
                        title={`Reset password for ${u.displayName}`}
                      >
                        <KeyRound size={12} />
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {dialog?.kind === 'add' && (
        <AddUserDialog
          existingEmails={new Set(list.map((u) => u.email.trim().toLowerCase()))}
          onClose={() => setDialog(null)}
        />
      )}
      {dialog?.kind === 'edit' && <EditUserDialog user={dialog.user} isMe={dialog.user.id === me.id} onClose={() => setDialog(null)} />}
      {dialog?.kind === 'password' && <ResetPasswordDialog user={dialog.user} onClose={() => setDialog(null)} />}
    </div>
  )
}


function CopyField({ label, value }: { label: string; value: string }) {
  const [copied, setCopied] = useState(false)
  const copy = () => {
    navigator.clipboard.writeText(value)
    setCopied(true)
    setTimeout(() => setCopied(false), 2000)
  }
  return (
    <div className="dialog-copy-row">
      <span className="dialog-copy-label">{label}</span>
      <div className="dialog-copy-box">
        <input className="dialog-copy-input" readOnly value={value} onFocus={(e) => e.currentTarget.select()} />
        <button type="button" className={`dialog-copy-btn ${copied ? 'copied' : ''}`} onClick={copy} title="Copy to clipboard">
          {copied ? <><Check size={13} /> Copied</> : <><Copy size={13} /> Copy</>}
        </button>
      </div>
    </div>
  )
}

function AddUserDialog({ existingEmails, onClose }: { existingEmails: Set<string>; onClose: () => void }) {
  const [displayName, setDisplayName] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState(generatePassword)
  const [isAdmin, setIsAdmin] = useState(false)
  const [created, setCreated] = useState<AppUser | null>(null)
  const save = useApiMutation(() => api.post<AppUser>('/api/users', { displayName, email, password, isAdmin }), [USERS_KEY], (u) => setCreated(u))

  const trimmedEmail = email.trim().toLowerCase()
  const isDuplicate = trimmedEmail.length > 0 && existingEmails.has(trimmedEmail)
  const validFormat = email.includes('@') && email.indexOf('@') > 0 && email.indexOf('@') < email.length - 1
  const valid = displayName.trim().length > 0 && validFormat && !isDuplicate && password.length >= MIN_PASSWORD

  if (created) {
    return (
      <Modal
        className="modern-dialog"
        title={
          <div className="dialog-head-wrap">
            <div className="dialog-icon-badge" style={{ color: '#10b981', background: 'rgba(16, 185, 129, 0.14)', borderColor: 'rgba(16, 185, 129, 0.3)' }}>
              <CheckCircle2 size={18} />
            </div>
            <div className="dialog-head-titles">
              <h2 className="dialog-head-title">User created</h2>
              <p className="dialog-head-sub">Account is ready for sign in</p>
            </div>
          </div>
        }
        onClose={onClose}
        footer={<button className="btn btn-primary" onClick={onClose}>Done</button>}
      >
        <p style={{ margin: 0, fontSize: 13, color: 'var(--text-muted)' }}>
          Share these credentials with <strong>{created.displayName}</strong>. The temporary password will not be shown again.
        </p>
        <div className="dialog-success-card">
          <CopyField label="E-mail" value={created.email} />
          <CopyField label="Temporary password" value={password} />
        </div>
      </Modal>
    )
  }

  return (
    <Modal
      className="modern-dialog"
      title={
        <div className="dialog-head-wrap">
          <div className="dialog-icon-badge"><UserPlus size={18} /></div>
          <div className="dialog-head-titles">
            <h2 className="dialog-head-title">Add user</h2>
            <p className="dialog-head-sub">Create a new login account for a team member</p>
          </div>
        </div>
      }
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button
          className="btn btn-primary"
          disabled={!valid || save.isPending}
          onClick={() => save.mutate(undefined)}
          title={isDuplicate ? 'An account with this email already exists' : undefined}
        >
          {save.isPending ? 'Creating…' : 'Create account'}
        </button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <div className="dialog-field">
        <label className="dialog-label" htmlFor="user-name-input"><User size={13} /> Name</label>
        <input
          id="user-name-input"
          className="dialog-input"
          value={displayName}
          onChange={(e) => setDisplayName(e.target.value)}
          placeholder="e.g. Sarah Connor"
          autoFocus
        />
      </div>

      <div className="dialog-field">
        <label className="dialog-label" htmlFor="user-email-input"><Mail size={13} /> E-mail (used to sign in)</label>
        <div className="dialog-input-wrap">
          <input
            id="user-email-input"
            className={`dialog-input ${isDuplicate ? 'input-error' : ''}`}
            type="email"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            placeholder="user@example.com"
            aria-invalid={isDuplicate}
          />
        </div>
        {isDuplicate && (
          <span className="dialog-field-error" role="alert">
            <AlertCircle size={13} /> An account with this email already exists
          </span>
        )}
      </div>

      <div className="dialog-field">
        <label className="dialog-label" htmlFor="user-pwd-input"><KeyRound size={13} /> Temporary password</label>
        <div className="dialog-pwd-row">
          <input
            id="user-pwd-input"
            className="dialog-input"
            value={password}
            onChange={(e) => setPassword(e.target.value)}
            autoComplete="off"
          />
          <button type="button" className="dialog-dice-btn" onClick={() => setPassword(generatePassword())} title="Generate another password">
            <Dices size={14} /> New
          </button>
        </div>
        <span className="dialog-hint">At least {MIN_PASSWORD} characters. Generated for you; change it if you prefer.</span>
      </div>

      <div className="dialog-field">
        <span className="dialog-label"><Shield size={13} /> Access level</span>
        <div className="dialog-cards-picker" role="radiogroup" aria-label="Access level">
          <button
            type="button"
            className={`dialog-card-option ${!isAdmin ? 'selected' : ''}`}
            onClick={() => setIsAdmin(false)}
            role="radio"
            aria-checked={!isAdmin}
          >
            <div className="dialog-card-top">
              <span className="dialog-card-title">Scheduler</span>
              <span className="dialog-card-radio">{!isAdmin && <Check size={11} strokeWidth={3} />}</span>
            </div>
            <span className="dialog-card-desc">Can view, build and manage timetable schedules.</span>
          </button>
          <button
            type="button"
            className={`dialog-card-option ${isAdmin ? 'selected' : ''}`}
            onClick={() => setIsAdmin(true)}
            role="radio"
            aria-checked={isAdmin}
          >
            <div className="dialog-card-top">
              <span className="dialog-card-title"><ShieldCheck size={14} /> Admin</span>
              <span className="dialog-card-radio">{isAdmin && <Check size={11} strokeWidth={3} />}</span>
            </div>
            <span className="dialog-card-desc">Full access: manage schedules plus accounts & permissions.</span>
          </button>
        </div>
      </div>
    </Modal>
  )
}

function EditUserDialog({ user, isMe, onClose }: { user: AppUser; isMe: boolean; onClose: () => void }) {
  const [displayName, setDisplayName] = useState(user.displayName)
  const [isAdmin, setIsAdmin] = useState(user.isAdmin)
  const [isActive, setIsActive] = useState(user.isActive)
  const save = useApiMutation(() => api.put<AppUser>(`/api/users/${user.id}`, { displayName, isAdmin, isActive }), [USERS_KEY], undefined, {
    successMessage: `${displayName} updated`,
  })
  return (
    <Modal
      className="modern-dialog"
      title={
        <div className="dialog-head-wrap">
          <div className="dialog-icon-badge"><Pencil size={18} /></div>
          <div className="dialog-head-titles">
            <h2 className="dialog-head-title">Edit user</h2>
            <p className="dialog-head-sub">{user.email}</p>
          </div>
        </div>
      }
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!displayName.trim() || save.isPending} onClick={() => save.mutate(undefined, { onSuccess: onClose })}>
          {save.isPending ? 'Saving…' : 'Save changes'}
        </button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <div className="dialog-field">
        <label className="dialog-label" htmlFor="edit-user-name"><User size={13} /> Name</label>
        <input
          id="edit-user-name"
          className="dialog-input"
          value={displayName}
          onChange={(e) => setDisplayName(e.target.value)}
          autoFocus
        />
      </div>

      <div className="dialog-field">
        <span className="dialog-label"><Shield size={13} /> Access level</span>
        <div className="dialog-cards-picker" role="radiogroup" aria-label="Access level">
          <button
            type="button"
            className={`dialog-card-option ${!isAdmin ? 'selected' : ''}`}
            disabled={isMe}
            onClick={() => !isMe && setIsAdmin(false)}
            role="radio"
            aria-checked={!isAdmin}
          >
            <div className="dialog-card-top">
              <span className="dialog-card-title">Scheduler</span>
              <span className="dialog-card-radio">{!isAdmin && <Check size={11} strokeWidth={3} />}</span>
            </div>
            <span className="dialog-card-desc">Can view, build and manage timetable schedules.</span>
          </button>
          <button
            type="button"
            className={`dialog-card-option ${isAdmin ? 'selected' : ''}`}
            disabled={isMe}
            onClick={() => !isMe && setIsAdmin(true)}
            role="radio"
            aria-checked={isAdmin}
          >
            <div className="dialog-card-top">
              <span className="dialog-card-title"><ShieldCheck size={14} /> Admin</span>
              <span className="dialog-card-radio">{isAdmin && <Check size={11} strokeWidth={3} />}</span>
            </div>
            <span className="dialog-card-desc">Full access: schedules plus accounts & permissions.</span>
          </button>
        </div>
        {isMe && <span className="dialog-hint">You cannot change your own access. Ask another admin.</span>}
      </div>

      <div className="dialog-field">
        <span className="dialog-label">Account status</span>
        <StatusToggle
          value={isActive}
          onChange={(v) => !isMe && setIsActive(v)}
          options={[
            { value: true, label: 'Active', color: 'active' },
            { value: false, label: 'Disabled', color: 'danger' },
          ]}
          disabled={isMe}
          ariaLabel="User status"
        />
        {isMe && <span className="dialog-hint">You cannot disable your own account.</span>}
      </div>
    </Modal>
  )
}

function ResetPasswordDialog({ user, onClose }: { user: AppUser; onClose: () => void }) {
  const [password, setPassword] = useState(generatePassword)
  const [done, setDone] = useState(false)
  const save = useApiMutation(() => api.post<AppUser>(`/api/users/${user.id}/password`, { password }), [USERS_KEY], () => setDone(true))
  return (
    <Modal
      className="modern-dialog"
      title={
        <div className="dialog-head-wrap">
          <div className="dialog-icon-badge" style={{ color: 'var(--warn)', background: 'rgba(245, 158, 11, 0.14)', borderColor: 'rgba(245, 158, 11, 0.3)' }}>
            <KeyRound size={18} />
          </div>
          <div className="dialog-head-titles">
            <h2 className="dialog-head-title">Reset password</h2>
            <p className="dialog-head-sub">{user.displayName} ({user.email})</p>
          </div>
        </div>
      }
      onClose={onClose}
      footer={done
        ? <button className="btn btn-primary" onClick={onClose}>Done</button>
        : <>
            <button className="btn" onClick={onClose}>Cancel</button>
            <button className="btn btn-primary" disabled={password.length < MIN_PASSWORD || save.isPending} onClick={() => save.mutate(undefined)}>
              {save.isPending ? 'Saving…' : 'Set password'}
            </button>
          </>}
    >
      <ErrorNotice error={save.error} />
      {done ? (
        <>
          <p style={{ margin: 0, fontSize: 13, color: 'var(--text-muted)' }}>
            The password was changed and any active sessions for this person are signed out. Give them the new password:
          </p>
          <div className="dialog-success-card">
            <CopyField label="New temporary password" value={password} />
          </div>
        </>
      ) : (
        <>
          <p style={{ margin: 0, fontSize: 13, color: 'var(--text-muted)' }}>
            Setting a new password will immediately sign out all active sessions for this account.
          </p>
          <div className="dialog-field">
            <label className="dialog-label" htmlFor="reset-pwd-input"><KeyRound size={13} /> New password</label>
            <div className="dialog-pwd-row">
              <input
                id="reset-pwd-input"
                className="dialog-input"
                value={password}
                onChange={(e) => setPassword(e.target.value)}
                autoComplete="off"
                autoFocus
              />
              <button type="button" className="dialog-dice-btn" onClick={() => setPassword(generatePassword())} title="Generate another">
                <Dices size={14} /> New
              </button>
            </div>
            <span className="dialog-hint">At least {MIN_PASSWORD} characters.</span>
          </div>
        </>
      )}
    </Modal>
  )
}
