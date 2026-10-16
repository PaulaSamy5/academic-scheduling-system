import { useEffect, useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { CalendarDays, CircleAlert, FileUp, Globe, TriangleAlert } from 'lucide-react'
import { Link } from 'react-router-dom'
import { schedulingApi, useGroups, useOfferings, usePrograms, useRooms, useStaff, useTimetable } from '../../api/hooks'
import type { Session, SlotAvailability, TeachingDay } from '../../api/types'
import { EmptyState, ErrorNotice, Spinner } from '../../components/ui'
import { useTermSelection } from '../../state/TermContext'
import Composer from './Composer'
import ImportTimetableDialog from './ImportTimetableDialog'
import CourseCardList from './CourseCardList'
import PlacementDialog from './PlacementDialog'
import SessionDrawer from './SessionDrawer'
import TimetableGrid from './TimetableGrid'
import { compositionFromSession, isReady, newComposition, sessionMatchesLens, toDraft, type Composition, type Lens } from './draft'

export default function WorkspacePage() {
  const { term, year } = useTermSelection()
  const termId = term?.id
  const timetable = useTimetable(termId)
  const { data: offerings = [] } = useOfferings(termId)
  const { data: groups = [] } = useGroups(year?.id)
  const { data: programs = [] } = usePrograms()
  const { data: staff = [] } = useStaff()
  const { data: rooms = [] } = useRooms()

  const [composition, setComposition] = useState<Composition | null>(null)
  const [lens, setLens] = useState<Lens>({ kind: 'all' })
  const [placement, setPlacement] = useState<{ composition: Composition; slot: { day: TeachingDay; startPeriod: number } } | null>(null)
  const [drawerId, setDrawerId] = useState<number | null>(null)
  const [moving, setMoving] = useState<Session | null>(null)
  const [importing, setImporting] = useState(false)

  const sessions = timetable.data?.sessions ?? []
  const drawerSession = sessions.find((s) => s.id === drawerId) ?? null
  const offering = offerings.find((o) => o.id === composition?.offeringId)

  // Reset when the term changes.
  useEffect(() => {
    setComposition(null)
    setPlacement(null)
    setDrawerId(null)
    setLens({ kind: 'all' })
  }, [termId])

  // While composing, focus the timetable on the chosen groups (the scheduler can switch back).
  const composingGroupIds = composition?.groups.map((g) => g.groupId) ?? []
  const hasComposingGroups = composingGroupIds.length > 0
  useEffect(() => {
    if (hasComposingGroups) setLens((l) => (l.kind === 'all' ? { kind: 'composing' } : l))
    else setLens((l) => (l.kind === 'composing' ? { kind: 'all' } : l))
  }, [hasComposingGroups])

  // Availability of every start period for what is being placed or moved.
  const template = moving ? compositionFromSession(moving) : isReady(composition) ? composition : null
  const weekDraft = template ? toDraft(template) : null
  const week = useQuery({
    queryKey: ['week', termId, template?.sessionId ?? null, weekDraft],
    queryFn: () => schedulingApi.week(termId!, weekDraft!, template?.sessionId),
    enabled: !!termId && !!weekDraft,
    placeholderData: (previous) => previous,
  })
  const slots = useMemo(() => {
    if (!template || !week.data) return null
    return new Map<string, SlotAvailability>(week.data.map((s) => [`${s.day}-${s.startPeriod}`, s]))
  }, [template, week.data])

  const visibleSessions = sessions.filter((s) => sessionMatchesLens(s, lens, composingGroupIds))
  const flagged = sessions.filter((s) => s.issues.length > 0).length
  const tba = sessions.filter((s) => s.isStaffPending).length

  if (!term || !year) {
    return (
      <div className="page">
        <div className="card"><EmptyState icon={<CalendarDays />} title="No term to schedule yet">
          Create an academic year and its terms under <Link to="/structure">Academic structure</Link>, then choose the term in the sidebar.
        </EmptyState></div>
      </div>
    )
  }

  return (
    <div className="workspace">
      <section className="panel">
        <div className="panel-head">
          <h2>Courses this term</h2>
          <span className="faint">Choose a course, describe the session, then drag it onto the timetable.</span>
        </div>
        <div className="panel-body">
          {composition && offering && (
            <Composer
              offering={offering}
              term={term}
              groups={groups}
              composition={composition}
              onChange={setComposition}
              onClose={() => setComposition(null)}
              onKeepTime={() => composition.current && setPlacement({ composition, slot: composition.current })}
            />
          )}
          <CourseCardList
            offerings={offerings}
            programs={programs}
            selectedId={composition?.offeringId ?? null}
            onSelect={(o) => setComposition(newComposition(o))}
          />
        </div>
      </section>

      <section className="board">
        <div className="page-header">
          <div>
            <h1>Timetable · {term.label}</h1>
            <p>
              {sessions.length} session(s)
              {flagged > 0 && <> · <span style={{ color: 'var(--warn)' }}><TriangleAlert size={12} /> {flagged} need attention</span></>}
              {tba > 0 && <> · {tba} with staff TBA</>}
            </p>
          </div>
          <div className="row">
            <button className="btn" onClick={() => setImporting(true)} title="Bring in a timetable that already exists as a PDF">
              <FileUp size={15} /> Import existing timetable
            </button>
            <LensPicker lens={lens} onChange={setLens} composing={hasComposingGroups} groups={groups} staff={staff} rooms={rooms} />
          </div>
        </div>

        <div className="legend">
          <span><i className="swatch" style={{ background: 'var(--ok-soft)' }} /> Available</span>
          <span><i className="swatch" style={{ background: 'var(--warn-soft)' }} /> Available with warning</span>
          <span><i className="swatch" style={{ background: 'repeating-linear-gradient(135deg, var(--bad-soft), var(--bad-soft) 3px, transparent 3px, transparent 6px)' }} /> Conflict</span>
          <span><i className="swatch" style={{ background: 'color-mix(in srgb, var(--lecture) 20%, var(--surface))' }} /> Occupied</span>
          <span><span className="badge badge-warn">TBA</span> Staff not assigned</span>
          <span><Globe size={12} /> Online (dashed)</span>
          <span><CircleAlert size={12} color="var(--bad)" /> / <TriangleAlert size={12} color="var(--warn)" /> Needs attention</span>
        </div>

        {template && (
          <div className="notice notice-info">
            <CalendarDays size={16} />
            <span>
              {moving ? `Moving ${moving.courseCode} ${moving.type}: drop it on a green cell.` : 'Green cells are free for this session. Drag the session there or click a green cell.'}
              {week.isFetching && ' Checking…'}
            </span>
          </div>
        )}

        <ErrorNotice error={timetable.error ?? week.error} />
        {timetable.isLoading ? <Spinner label="Loading timetable…" /> : (
          <TimetableGrid
            sessions={visibleSessions}
            slots={slots}
            periodCount={template?.periodCount ?? 1}
            onPlace={(day, startPeriod) => composition && isReady(composition) && setPlacement({ composition, slot: { day, startPeriod } })}
            onMove={(sessionId, day, startPeriod) => {
              const s = sessions.find((x) => x.id === sessionId)
              setMoving(null)
              if (s) setPlacement({ composition: compositionFromSession(s), slot: { day, startPeriod } })
            }}
            onOpen={(s) => setDrawerId(s.id)}
            onDragSession={setMoving}
          />
        )}
        {lens.kind !== 'all' && <p className="faint">Showing {visibleSessions.length} of {sessions.length} sessions. Switch the view to “Everything” to see all.</p>}
      </section>

      {placement && offerings.find((o) => o.id === placement.composition.offeringId) && (
        <PlacementDialog
          termId={term.id}
          offering={offerings.find((o) => o.id === placement.composition.offeringId)!}
          composition={placement.composition}
          slot={placement.slot}
          groups={groups}
          onClose={() => setPlacement(null)}
          onDone={() => {
            const edited = placement.composition.sessionId !== undefined
            setPlacement(null)
            if (edited) {
              setComposition((c) => (c?.sessionId === placement.composition.sessionId ? null : c))
            }
          }}
        />
      )}

      {importing && (
        <ImportTimetableDialog termId={term.id} termLabel={term.label} onClose={() => setImporting(false)} />
      )}

      {drawerSession && (
        <SessionDrawer
          session={drawerSession}
          termId={term.id}
          onClose={() => setDrawerId(null)}
          onEdit={() => { setComposition(compositionFromSession(drawerSession)); setDrawerId(null) }}
          onChangeRoomOrStaff={() => {
            setPlacement({ composition: compositionFromSession(drawerSession), slot: { day: drawerSession.day, startPeriod: drawerSession.startPeriod } })
            setDrawerId(null)
          }}
        />
      )}
    </div>
  )
}

function LensPicker({ lens, onChange, composing, groups, staff, rooms }: {
  lens: Lens
  onChange: (lens: Lens) => void
  composing: boolean
  groups: { id: number; displayName: string; isArchived: boolean }[]
  staff: { id: number; fullName: string }[]
  rooms: { id: number; code: string }[]
}) {
  const value = lens.kind === 'all' || lens.kind === 'composing' ? lens.kind : `${lens.kind}:${lens.id}`
  return (
    <label className="row small">
      <span className="muted">Show</span>
      <select
        className="select"
        style={{ width: 260 }}
        value={value}
        onChange={(e) => {
          const [kind, id] = e.target.value.split(':')
          onChange(kind === 'all' || kind === 'composing' ? { kind } : { kind: kind as 'group' | 'staff' | 'room', id: Number(id) })
        }}
      >
        <option value="all">Everything</option>
        {composing && <option value="composing">Groups being scheduled</option>}
        <optgroup label="A group's week">
          {groups.filter((g) => !g.isArchived).map((g) => <option key={g.id} value={`group:${g.id}`}>{g.displayName}</option>)}
        </optgroup>
        <optgroup label="A teacher's week">
          {staff.map((s) => <option key={s.id} value={`staff:${s.id}`}>{s.fullName}</option>)}
        </optgroup>
        <optgroup label="A room's week">
          {rooms.map((r) => <option key={r.id} value={`room:${r.id}`}>{r.code}</option>)}
        </optgroup>
      </select>
    </label>
  )
}
