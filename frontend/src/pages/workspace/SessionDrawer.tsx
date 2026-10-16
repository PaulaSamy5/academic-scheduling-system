import { useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { DoorOpen, Globe, MoveRight, Pencil, Trash, UserRound, Users, X } from 'lucide-react'
import { keys, schedulingApi } from '../../api/hooks'
import { periodRange, roleLabel, type Session } from '../../api/types'
import { ErrorNotice, IssueList, TypeBadge } from '../../components/ui'

/** Details of one placed session, with its current issues and the actions a scheduler needs. */
export default function SessionDrawer({ session, termId, onClose, onEdit, onChangeRoomOrStaff }: {
  session: Session
  termId: number
  onClose: () => void
  onEdit: () => void
  onChangeRoomOrStaff: () => void
}) {
  const client = useQueryClient()
  const [confirming, setConfirming] = useState(false)
  const [error, setError] = useState<unknown>(null)

  async function remove() {
    try {
      await schedulingApi.remove(session.id)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: ['week', termId] }),
      ])
      onClose()
    } catch (e) {
      setError(e)
    }
  }

  return (
    <aside className="drawer" aria-label="Session details">
      <div className="modal-head">
        <div className="grow">
          <h2 className="row">{session.courseCode} <TypeBadge type={session.type} /></h2>
          <p className="muted small" style={{ marginTop: 4 }}>{session.courseName}</p>
        </div>
        <button className="icon-btn" onClick={onClose} aria-label="Close"><X size={18} /></button>
      </div>
      <div className="modal-body">
        <ErrorNotice error={error} />
        <div className="stack-sm">
          <div className="row"><MoveRight size={15} className="muted" /> <strong>{session.day}</strong> {periodRange(session.startPeriod, session.periodCount)} <span className="faint">({session.periodCount * 50} min)</span></div>
          <div className="row">
            {session.isOnline ? <><Globe size={15} className="muted" /> <span className="badge badge-online">Online — no room</span></> : <><DoorOpen size={15} className="muted" /> Room <strong>{session.roomCode}</strong></>}
          </div>
        </div>

        <section className="stack-sm">
          <h3 className="row"><Users size={15} /> Groups</h3>
          {session.groups.map((g) => (
            <div key={g.groupId} className="row small">
              <span className="grow">{g.displayName}</span>
              {g.participation === 'Part'
                ? <span className="badge">{session.splitLabel ?? 'Split'}{g.partStudentCount ? ` · ${g.partStudentCount} students` : ''}</span>
                : <span className="badge">Whole group</span>}
            </div>
          ))}
        </section>

        <section className="stack-sm">
          <h3 className="row"><UserRound size={15} /> Teaching staff</h3>
          {session.isStaffPending ? <span className="badge badge-warn">TBA — not assigned yet</span> : session.staff.map((s) => (
            <div key={s.offeringStaffId} className="row small">
              <span className="grow">{s.fullName}</span>
              <span className="badge">{roleLabel(s.role)}</span>
              {!s.isActive && <span className="badge badge-warn">Inactive</span>}
            </div>
          ))}
        </section>

        <section className="stack-sm">
          <h3>Status</h3>
          <IssueList issues={session.issues} emptyText="No conflicts or warnings." />
        </section>

        <section className="stack-sm">
          <button className="btn" onClick={onChangeRoomOrStaff}><DoorOpen size={15} /> Change room or staff</button>
          <button className="btn" onClick={onEdit}><Pencil size={15} /> Edit type, length or groups</button>
          <p className="faint">To move it, drag the session to another time on the timetable.</p>
          {confirming ? (
            <div className="row">
              <span className="grow small">Remove this session from the timetable?</span>
              <button className="btn btn-sm" onClick={() => setConfirming(false)}>Keep</button>
              <button className="btn btn-sm btn-danger" onClick={remove}>Remove</button>
            </div>
          ) : (
            <button className="btn btn-danger" onClick={() => setConfirming(true)}><Trash size={15} /> Remove from timetable</button>
          )}
        </section>
      </div>
    </aside>
  )
}
