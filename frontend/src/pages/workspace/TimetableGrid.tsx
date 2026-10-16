import { Fragment, useState, type DragEvent } from 'react'
import { CircleAlert, Globe, TriangleAlert } from 'lucide-react'
import { DAYS, PERIODS, type Session, type SlotAvailability, type TeachingDay } from '../../api/types'
import { DRAG_COMPOSITION } from './Composer'

export const DRAG_SESSION = 'application/x-scheduling-session'
const MAX_CHIPS = 4
const key = (day: TeachingDay, period: number) => `${day}-${period}`
const shortType = { Lecture: 'Lec', Tutorial: 'Tut', Lab: 'Lab' } as const

export default function TimetableGrid({
  sessions,
  slots,
  periodCount,
  onPlace,
  onMove,
  onOpen,
  onDragSession,
}: {
  /** Sessions to show (already filtered by the current view). */
  sessions: Session[]
  /** Availability of every start period for the session being placed, or null when nothing is being placed. */
  slots: Map<string, SlotAvailability> | null
  /** Length of the session being placed, for highlighting the periods it would cover. */
  periodCount: number
  onPlace: (day: TeachingDay, startPeriod: number) => void
  onMove: (sessionId: number, day: TeachingDay, startPeriod: number) => void
  onOpen: (session: Session) => void
  onDragSession: (session: Session | null) => void
}) {
  const [hover, setHover] = useState<{ day: TeachingDay; period: number } | null>(null)
  const [expanded, setExpanded] = useState<string | null>(null)

  const slotAt = (day: TeachingDay, period: number) => slots?.get(key(day, period))
  const canDrop = (day: TeachingDay, period: number) => {
    const slot = slotAt(day, period)
    return !!slot && slot.status !== 'Conflict'
  }
  const inHoverSpan = (day: TeachingDay, period: number) =>
    !!slots && !!hover && hover.day === day && period >= hover.period && period < hover.period + periodCount

  const onDragOver = (e: DragEvent, day: TeachingDay, period: number) => {
    const types = e.dataTransfer.types
    if ((types.includes(DRAG_COMPOSITION) || types.includes(DRAG_SESSION)) && canDrop(day, period)) {
      e.preventDefault()
      e.dataTransfer.dropEffect = types.includes(DRAG_SESSION) ? 'move' : 'copy'
    }
    if (hover?.day !== day || hover.period !== period) setHover({ day, period })
  }

  const onDrop = (e: DragEvent, day: TeachingDay, period: number) => {
    e.preventDefault()
    setHover(null)
    const sessionId = e.dataTransfer.getData(DRAG_SESSION)
    if (sessionId) onMove(Number(sessionId), day, period)
    else if (e.dataTransfer.getData(DRAG_COMPOSITION)) onPlace(day, period)
  }

  return (
    <div className="grid" onMouseLeave={() => setHover(null)}>
      <div className="grid-head">Day</div>
      {PERIODS.map((p) => <div key={p} className="grid-head">Period {p}</div>)}
      {DAYS.map(renderDay)}
    </div>
  )

  // A render function, not a nested component, so cells are not remounted on every hover (which would break dragging).
  function renderDay(day: TeachingDay) {
    return (
      <Fragment key={day}>
        <div className="grid-day">{day}</div>
        {PERIODS.map((period) => {
          const slot = slotAt(day, period)
          const covering = sessions.filter((s) => s.day === day && period >= s.startPeriod && period < s.startPeriod + s.periodCount)
          const cellKey = key(day, period)
          const visible = expanded === cellKey ? covering : covering.slice(0, MAX_CHIPS)
          const stateClass = slots ? (slot ? `slot-${slot.status}` : 'slot-None') : ''
          const reasons = slot?.issues.filter((i) => i.severity !== 'Info').map((i) => `• ${i.message}`).join('\n')

          return (
            <div
              key={period}
              className={`cell ${stateClass} ${inHoverSpan(day, period) ? 'span-hover' : ''}`}
              title={slot ? (slot.status === 'Available' ? `Free — ${slot.freeRoomCount} room(s) available` : reasons) : undefined}
              onMouseEnter={() => slots && setHover({ day, period })}
              onDragOver={(e) => onDragOver(e, day, period)}
              onDrop={(e) => onDrop(e, day, period)}
              onClick={(e) => {
                if (e.target === e.currentTarget && canDrop(day, period)) onPlace(day, period)
              }}
            >
              {visible.map((s) => (
                <SessionChip key={s.id} session={s} continuation={s.startPeriod !== period} onOpen={onOpen} onDragSession={onDragSession} />
              ))}
              {covering.length > MAX_CHIPS && expanded !== cellKey && (
                <button className="more btn-ghost" style={{ border: 'none', cursor: 'pointer', textAlign: 'left' }} onClick={() => setExpanded(cellKey)}>
                  +{covering.length - MAX_CHIPS} more
                </button>
              )}
              {slot && (
                <span className="cell-hint">
                  {slot.status === 'Conflict' ? 'busy' : slot.freeRoomCount > 0 ? `${slot.freeRoomCount} rooms` : slot.status === 'Warning' ? 'check' : 'free'}
                </span>
              )}
            </div>
          )
        })}
      </Fragment>
    )
  }
}

function SessionChip({ session: s, continuation, onOpen, onDragSession }: {
  session: Session
  continuation: boolean
  onOpen: (s: Session) => void
  onDragSession: (s: Session | null) => void
}) {
  const hasConflict = s.issues.some((i) => i.severity === 'Conflict')
  const hasWarning = s.issues.some((i) => i.severity === 'Warning')
  const groups = s.groups.map((g) => (g.participation === 'Part' ? `${g.name} (${s.splitLabel ?? 'part'})` : g.name)).join(', ')

  if (continuation) {
    return (
      <button className={`chip type-${s.type} ${s.isOnline ? 'online' : ''}`} onClick={() => onOpen(s)}>
        <span className="cont">↳ {s.courseCode} {shortType[s.type]}</span>
      </button>
    )
  }

  return (
    <button
      className={`chip type-${s.type} ${s.isOnline ? 'online' : ''} ${hasConflict ? 'has-conflict' : hasWarning ? 'has-warning' : ''}`}
      draggable
      // The state update is deferred: re-rendering the workspace synchronously inside dragstart makes
      // Chromium-based browsers cancel the drag before it begins.
      onDragStart={(e) => { e.dataTransfer.setData(DRAG_SESSION, String(s.id)); e.dataTransfer.effectAllowed = 'move'; setTimeout(() => onDragSession(s), 0) }}
      onDragEnd={() => onDragSession(null)}
      onClick={() => onOpen(s)}
      title={`${s.courseCode} ${s.type} — ${s.courseName}\nGroups: ${groups}\nDrag to move, click for details`}
    >
      <span className="chip-title">
        {s.courseCode} {shortType[s.type]}
        {s.isOnline && <Globe size={11} />}
        {hasConflict ? <CircleAlert size={11} color="var(--bad)" /> : hasWarning ? <TriangleAlert size={11} color="var(--warn)" /> : null}
      </span>
      <span className="chip-sub">{s.isOnline ? 'Online' : s.roomCode} · {groups}</span>
      <span className="chip-sub">{s.isStaffPending ? <span className="tba">TBA</span> : s.staff.map((x) => x.fullName).join(', ')}</span>
    </button>
  )
}
