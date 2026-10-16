import { useState } from 'react'
import { KeyRound, LogOut } from 'lucide-react'
import { api } from '../api/client'
import { useApiMutation } from '../api/hooks'
import { useAuth } from '../state/AuthContext'
import { initialsOf } from './StaffCombobox'
import { ErrorNotice, Field, Modal } from './ui'
import '../pages/auth.css'

const MIN_PASSWORD = 10

/** Who is signed in, with the two things anyone can do about their own account: change the password, sign out. */
export default function AccountMenu() {
  const { user, signOut } = useAuth()
  const [changing, setChanging] = useState(false)
  return (
    <div className="account" aria-label="Your account">
      <div className="account-who">
        <span className="account-avatar" aria-hidden="true">{initialsOf(user.displayName)}</span>
        <span className="account-text"><strong title={user.displayName}>{user.displayName}</strong><small title={user.email}>{user.email}</small></span>
      </div>
      <div className="account-actions">
        <button className="btn btn-sm" onClick={() => setChanging(true)} title="Change your password"><KeyRound size={13} /> Password</button>
        <button className="btn btn-sm" onClick={() => void signOut()}><LogOut size={13} /> Sign out</button>
      </div>
      {changing && <ChangePasswordDialog onClose={() => setChanging(false)} />}
    </div>
  )
}

function ChangePasswordDialog({ onClose }: { onClose: () => void }) {
  const { reload } = useAuth()
  const [current, setCurrent] = useState('')
  const [next, setNext] = useState('')
  const [again, setAgain] = useState('')
  const [done, setDone] = useState(false)
  const save = useApiMutation(() => api.post('/api/auth/change-password', { currentPassword: current, newPassword: next }), [], () => { setDone(true); void reload() })
  const mismatch = again !== '' && again !== next
  return (
    <Modal
      title="Change your password"
      onClose={onClose}
      footer={done
        ? <button className="btn btn-primary" onClick={onClose}>Done</button>
        : <>
            <button className="btn" onClick={onClose}>Cancel</button>
            <button className="btn btn-primary" disabled={!current || next.length < MIN_PASSWORD || next !== again || save.isPending} onClick={() => save.mutate(undefined)}>{save.isPending ? 'Saving…' : 'Change password'}</button>
          </>}
    >
      <ErrorNotice error={save.error} />
      {done ? <p>Your password was changed. Any other device you were signed in on has been signed out.</p> : (
        <>
          <Field label="Current password"><input className="input" type="password" autoComplete="current-password" value={current} onChange={(e) => setCurrent(e.target.value)} autoFocus /></Field>
          <Field label="New password" hint={`At least ${MIN_PASSWORD} characters.`}><input className="input" type="password" autoComplete="new-password" value={next} onChange={(e) => setNext(e.target.value)} /></Field>
          <Field label="New password again" hint={mismatch ? 'The two passwords do not match.' : undefined}><input className="input" type="password" autoComplete="new-password" value={again} onChange={(e) => setAgain(e.target.value)} /></Field>
        </>
      )}
    </Modal>
  )
}
