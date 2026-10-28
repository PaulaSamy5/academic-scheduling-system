import { useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { Ban, Check, DoorOpen, Globe, Star, UserRound } from 'lucide-react'
import { ApiError } from '../../api/client'
import { keys, schedulingApi } from '../../api/hooks'
import { getRoomBadgeLabel, groupRoomsByCategory } from '../../api/roomCategories'
import { periodRange, roleLabel, type Group, type Offering, type SchedulingIssue, type TeachingDay } from '../../api/types'
import { ErrorNotice, IssueList, Modal, Spinner, TypeBadge } from '../../components/ui'
import { toDraft, type Composition } from './draft'

/**
 * Step after dropping a session on a day/period: choose one of the free rooms, confirm the teaching staff, see every
 * conflict and warning, then place it (R-ROOM-06, R-STF-10, R-STF-13).
 */
export default function PlacementDialog({ termId, offering, composition, slot, groups, onClose, onDone }: {
  termId: number
  offering: Offering
  composition: Composition
  slot: { day: TeachingDay; startPeriod: number }
  groups: Group[]
  onClose: () => void
  onDone: () => void
}) {
  const client = useQueryClient()
  // When editing/moving, start from the session's current room; the check shows if it is no longer free.
  const [roomId, setRoomId] = useState<number | null>(composition.current?.roomId ?? null)
  const [staffIds, setStaffIds] = useState<number[]>(composition.offeringStaffIds)
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<unknown>(null)
  const [rejected, setRejected] = useState<SchedulingIssue[]>([])

  const draft = toDraft(composition, slot, roomId, staffIds)
  const check = useQuery({
    queryKey: ['check', termId, composition.sessionId ?? null, draft],
    queryFn: () => schedulingApi.check(termId, draft, composition.sessionId),
    placeholderData: (previous) => previous,
  })

  // Keep a previously chosen room only while it is still free.
  const rooms = check.data?.availableRooms ?? []
  const chosenRoomFree = roomId === null || rooms.some((r) => r.id === roomId)
  const staffOptions = (check.data?.staffOptions ?? []).filter((s) => s.canTeachType)
  const canPlace = !!check.data && check.data.isAllowed && (composition.isOnline || (roomId !== null && chosenRoomFree)) && !check.isFetching

  const groupNames = composition.groups
    .map((g) => {
      const name = groups.find((x) => x.id === g.groupId)?.displayName ?? `Group #${g.groupId}`
      return g.participation === 'Part' ? `${name} — part${g.partStudentCount ? ` (${g.partStudentCount})` : ''}` : name
    })
    .join('; ')

  async function place() {
    setSaving(true)
    setSaveError(null)
    setRejected([])
    try {
      if (composition.sessionId) await schedulingApi.update(composition.sessionId, draft)
      else await schedulingApi.create(termId, draft)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: keys.staff }),
        client.invalidateQueries({ queryKey: ['week', termId] }),
        client.invalidateQueries({ queryKey: ['check', termId] }),
      ])
      onDone()
    } catch (error) {
      if (error instanceof ApiError && error.issues.length) setRejected(error.issues)
      else setSaveError(error)
      await check.refetch()
    } finally {
      setSaving(false)
    }
  }

  return (
    <Modal
      wide
      title={<span className="row">{offering.courseCode} <TypeBadge type={composition.type} /> {slot.day} {periodRange(slot.startPeriod, composition.periodCount)}</span>}
      subtitle={<>{offering.courseName} · {groupNames}{composition.splitLabel && composition.groups.some((g) => g.participation === 'Part') ? ` · split “${composition.splitLabel}”` : ''}</>}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!canPlace || saving} onClick={place}>
          <Check size={16} /> {composition.sessionId ? 'Save changes' : 'Place session'}
        </button>
      </>}
    >
      <ErrorNotice error={saveError ?? check.error} />
      {rejected.length > 0 && <IssueList issues={rejected} />}

      <section className="stack-sm">
        <h3 className="row"><DoorOpen size={16} /> Room</h3>
        {composition.isOnline ? (
          <div className="notice notice-info"><Globe size={16} /><span>Online session — no room is needed.</span></div>
        ) : !check.data ? <Spinner label="Finding free rooms…" /> : rooms.length === 0 ? (
          <div className="notice notice-bad"><Ban size={16} /><span>Every room is occupied at this time. Choose another time or make the session online.</span></div>
        ) : (
          <>
            <span className="faint">{rooms.length} room(s) free for the whole {periodRange(slot.startPeriod, composition.periodCount)}. Occupied rooms are not shown.</span>
            {groupRoomsByCategory(rooms).map(({ key, label, rooms: list }) => {
              return (
                <div key={key} className="stack-sm" role="group" aria-label={`${label}, ${list.length} available`}>
                  <span className="faint" style={{ fontWeight: 600 }}>{label.toUpperCase()} <span className="room-count">{list.length}</span></span>
                  <div className="room-grid">
                    {list.map((r) => (
                      <button key={r.id} className={`room-btn ${roomId === r.id ? 'on' : ''}`} onClick={() => setRoomId(r.id)}>
                        {r.code}<small>{getRoomBadgeLabel(r)}</small>
                      </button>
                    ))}
                  </div>
                </div>
              )
            })}
          </>
        )}
      </section>

      <section className="stack-sm">
        <h3 className="row"><UserRound size={16} /> Teaching staff</h3>
        {staffOptions.length === 0 ? (
          <span className="faint">No {composition.type === 'Lecture' ? 'doctor' : 'teaching assistant'} on this course. The session will be saved as TBA.</span>
        ) : (
          <div className="row-wrap">
            {staffOptions.map((s) => {
              const on = staffIds.includes(s.offeringStaffId)
              const blocked = !on && (s.isBusy || !s.isActive)
              return (
                <button key={s.offeringStaffId} className={`chip-toggle ${on ? 'on' : ''}`} disabled={blocked}
                  title={s.isBusy ? 'Already teaching at this time' : !s.isActive ? 'Inactive' : undefined}
                  onClick={() => setStaffIds(on ? staffIds.filter((x) => x !== s.offeringStaffId) : [...staffIds, s.offeringStaffId])}>
                  {s.isPrimaryDoctor && <Star size={11} fill="currentColor" />} {s.fullName}
                  <span className="faint">{s.isBusy ? 'busy' : !s.isActive ? 'inactive' : roleLabel(s.role)}</span>
                </button>
              )
            })}
          </div>
        )}
        <span className="faint">Leave empty to save as TBA. Only staff assigned to {offering.courseCode} this term are listed.</span>
      </section>

      <section className="stack-sm">
        <h3>Check</h3>
        {check.data ? (
          <IssueList
            issues={check.data.issues.filter((i) => !(i.code === 'RoomRequired' && roomId === null))}
            emptyText="No conflicts. Ready to place."
          />
        ) : <Spinner label="Checking…" />}
        {!composition.isOnline && roomId === null && check.data?.isAllowed && rooms.length > 0 && (
          <div className="notice notice-info"><DoorOpen size={16} /><span>Choose a room to continue.</span></div>
        )}
      </section>
    </Modal>
  )
}
