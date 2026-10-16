import { useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Dices, KeyRound, Pencil, ShieldCheck, UserPlus } from 'lucide-react'
import { api } from '../api/client'
import { useApiMutation } from '../api/hooks'
import type { AppUser } from '../api/types'
import { useAuth } from '../state/AuthContext'
import { EmptyState, ErrorNotice, Field, Modal, Segmented, Spinner } from '../components/ui'
import './auth.css'

const USERS_KEY = ['users'] as const
const MIN_PASSWORD = 10

/** A readable random password (no look-alike characters) for the admin to hand over. */
function generatePassword() {
  const alphabet = 'abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789'
  const bytes = crypto.getRandomValues(new Uint32Array(16))
  return Array.from(bytes, (b) => alphabet[b % alphabet.length]).join('')
}

const fmt = (iso: string | null) => (iso ? new Date(iso).toLocaleString([], { dateStyle: 'medium', timeStyle: 'short' }) : 'Never')

/** Accounts: only an admin gets here. There is no public sign-up; people are added, switched off or given a new password from this page. */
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

      <ErrorNotice error={users.error} />
      {users.isLoading ? <Spinner /> : list.length === 0 ? (
        <div className="card"><EmptyState title="No users yet" /></div>
      ) : (
        <div className="card users-wrap">
          <table className="users-table">
            <thead><tr><th>Person</th><th>Access</th><th>Status</th><th>Last sign-in</th><th /></tr></thead>
            <tbody>
              {list.map((u) => (
                <tr key={u.id} className={u.isActive ? '' : 'off'} data-email={u.email}>
                  <td><span className="u-name"><strong>{u.displayName}{u.id === me.id ? ' (you)' : ''}</strong><small>{u.email}</small></span></td>
                  <td>{u.isAdmin ? <span className="badge badge-accent"><ShieldCheck size={12} /> Admin</span> : <span className="badge">Scheduler</span>}</td>
                  <td>{u.isActive ? <span className="badge" style={{ background: 'var(--ok-soft)', color: 'var(--ok)' }}>Active</span> : <span className="badge" style={{ background: 'var(--bad-soft)', color: 'var(--bad)' }}>Disabled</span>}</td>
                  <td className="muted">{fmt(u.lastLoginAtUtc)}</td>
                  <td className="u-actions">
                    <button className="btn btn-sm" onClick={() => setDialog({ kind: 'edit', user: u })} aria-label={`Edit ${u.displayName}`}><Pencil size={13} /> Edit</button>
                    <button className="btn btn-sm" onClick={() => setDialog({ kind: 'password', user: u })} aria-label={`Reset the password of ${u.displayName}`}><KeyRound size={13} /> Reset password</button>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}

      {dialog?.kind === 'add' && <AddUserDialog onClose={() => setDialog(null)} />}
      {dialog?.kind === 'edit' && <EditUserDialog user={dialog.user} isMe={dialog.user.id === me.id} onClose={() => setDialog(null)} />}
      {dialog?.kind === 'password' && <ResetPasswordDialog user={dialog.user} onClose={() => setDialog(null)} />}
    </div>
  )
}

function AddUserDialog({ onClose }: { onClose: () => void }) {
  const [displayName, setDisplayName] = useState('')
  const [email, setEmail] = useState('')
  const [password, setPassword] = useState(generatePassword)
  const [isAdmin, setIsAdmin] = useState(false)
  const [created, setCreated] = useState<AppUser | null>(null)
  const save = useApiMutation(() => api.post<AppUser>('/api/users', { displayName, email, password, isAdmin }), [USERS_KEY], (u) => setCreated(u))
  const valid = displayName.trim() && email.includes('@') && password.length >= MIN_PASSWORD

  if (created) {
    return (
      <Modal title="User created" onClose={onClose} footer={<button className="btn btn-primary" onClick={onClose}>Done</button>}>
        <p>Give <strong>{created.displayName}</strong> these details. The password is not shown again, and they can change it after signing in.</p>
        <Field label="E-mail"><input className="input" readOnly value={created.email} onFocus={(e) => e.currentTarget.select()} /></Field>
        <Field label="Temporary password"><input className="input" readOnly value={password} onFocus={(e) => e.currentTarget.select()} /></Field>
      </Modal>
    )
  }

  return (
    <Modal
      title="Add user"
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!valid || save.isPending} onClick={() => save.mutate(undefined)}>{save.isPending ? 'Creating…' : 'Create account'}</button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <Field label="Name"><input className="input" value={displayName} onChange={(e) => setDisplayName(e.target.value)} autoFocus /></Field>
      <Field label="E-mail (used to sign in)"><input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} /></Field>
      <Field label="Temporary password" hint={`At least ${MIN_PASSWORD} characters. Generated for you; change it if you prefer.`}>
        <span className="row" style={{ gap: 8 }}>
          <input className="input" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="off" />
          <button type="button" className="btn" onClick={() => setPassword(generatePassword())} title="Generate another"><Dices size={15} /> New</button>
        </span>
      </Field>
      <Field label="Access" hint="Admins can also add and disable users. Everyone can manage the schedule.">
        <Segmented options={[{ value: 'user', label: 'Scheduler' }, { value: 'admin', label: 'Admin' }]} value={isAdmin ? 'admin' : 'user'} onChange={(v) => setIsAdmin(v === 'admin')} />
      </Field>
    </Modal>
  )
}

function EditUserDialog({ user, isMe, onClose }: { user: AppUser; isMe: boolean; onClose: () => void }) {
  const [displayName, setDisplayName] = useState(user.displayName)
  const [isAdmin, setIsAdmin] = useState(user.isAdmin)
  const [isActive, setIsActive] = useState(user.isActive)
  const save = useApiMutation(() => api.put<AppUser>(`/api/users/${user.id}`, { displayName, isAdmin, isActive }), [USERS_KEY])
  return (
    <Modal
      title={`Edit ${user.displayName}`}
      subtitle={user.email}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!displayName.trim() || save.isPending} onClick={() => save.mutate(undefined, { onSuccess: onClose })}>Save</button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <Field label="Name"><input className="input" value={displayName} onChange={(e) => setDisplayName(e.target.value)} autoFocus /></Field>
      <Field label="Access" hint={isMe ? 'You cannot change your own access. Ask another admin.' : undefined}>
        <Segmented options={[{ value: 'user', label: 'Scheduler' }, { value: 'admin', label: 'Admin' }]} value={isAdmin ? 'admin' : 'user'} onChange={(v) => !isMe && setIsAdmin(v === 'admin')} />
      </Field>
      <Field label="Status" hint={isMe ? undefined : 'A disabled person cannot sign in, and is signed out immediately. Their account is kept.'}>
        <Segmented options={[{ value: 'active', label: 'Active' }, { value: 'disabled', label: 'Disabled' }]} value={isActive ? 'active' : 'disabled'} onChange={(v) => !isMe && setIsActive(v === 'active')} />
      </Field>
    </Modal>
  )
}

function ResetPasswordDialog({ user, onClose }: { user: AppUser; onClose: () => void }) {
  const [password, setPassword] = useState(generatePassword)
  const [done, setDone] = useState(false)
  const save = useApiMutation(() => api.post<AppUser>(`/api/users/${user.id}/password`, { password }), [USERS_KEY], () => setDone(true))
  return (
    <Modal
      title={`Reset password for ${user.displayName}`}
      subtitle={user.email}
      onClose={onClose}
      footer={done
        ? <button className="btn btn-primary" onClick={onClose}>Done</button>
        : <>
            <button className="btn" onClick={onClose}>Cancel</button>
            <button className="btn btn-primary" disabled={password.length < MIN_PASSWORD || save.isPending} onClick={() => save.mutate(undefined)}>{save.isPending ? 'Saving…' : 'Set password'}</button>
          </>}
    >
      <ErrorNotice error={save.error} />
      {done ? (
        <>
          <p>The password was changed and any session this person had is now signed out. Give them the new password; it is not shown again.</p>
          <Field label="New password"><input className="input" readOnly value={password} onFocus={(e) => e.currentTarget.select()} /></Field>
        </>
      ) : (
        <Field label="New password" hint={`At least ${MIN_PASSWORD} characters.`}>
          <span className="row" style={{ gap: 8 }}>
            <input className="input" value={password} onChange={(e) => setPassword(e.target.value)} autoComplete="off" autoFocus />
            <button type="button" className="btn" onClick={() => setPassword(generatePassword())}><Dices size={15} /> New</button>
          </span>
        </Field>
      )}
    </Modal>
  )
}
