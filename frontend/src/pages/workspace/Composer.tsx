import { useMemo, useState } from 'react'
import { Globe, GripVertical, Search, Star, Users, X } from 'lucide-react'
import { Link } from 'react-router-dom'
import { canTeach, periodRange, roleLabel, typesOffered, type Group, type Offering, type Term } from '../../api/types'
import { Segmented } from '../../components/ui'
import { isReady, withType, type Composition } from './draft'

export const DRAG_COMPOSITION = 'application/x-scheduling-composition'

export default function Composer({ offering, term, groups, composition, onChange, onClose, onKeepTime }: {
  offering: Offering
  term: Term
  groups: Group[]
  composition: Composition
  onChange: (c: Composition) => void
  onClose: () => void
  onKeepTime: () => void
}) {
  const [query, setQuery] = useState('')
  const c = composition
  const editing = c.sessionId !== undefined
  const lengths = Array.from({ length: term.maxPeriodsPerSession }, (_, i) => i + 1)

  // Groups that take this course (its audience) are listed first. A Common audience (no Program, R-ACAD-09)
  // matches groups from every Program at that Level. A Department (sectionId), when set, narrows further.
  const candidates = useMemo(() => {
    const q = query.trim().toLowerCase()
    const matchesAudience = (g: Group) => offering.audiences.some((a) =>
      (a.programId === null || a.programId === g.programId) &&
      (a.level === null || a.level === g.level) &&
      (a.sectionId === null || a.sectionId === g.sectionId) &&
      (a.specializationId === null || a.specializationId === g.specializationId))
    return groups
      .filter((g) => !g.isArchived && !c.groups.some((x) => x.groupId === g.id))
      .filter((g) => !q || g.displayName.toLowerCase().includes(q))
      .sort((a, b) => Number(matchesAudience(b)) - Number(matchesAudience(a)) || a.displayName.localeCompare(b.displayName))
      .map((g) => ({ group: g, suggested: matchesAudience(g) }))
  }, [groups, c.groups, query, offering.audiences])

  const eligibleStaff = offering.staff.filter((s) => s.isActive && canTeach(s.role, c.type))
  const hasPart = c.groups.some((g) => g.participation === 'Part')
  const groupName = (id: number) => groups.find((g) => g.id === id)?.displayName ?? `Group #${id}`
  const ready = isReady(c)

  return (
    <div className="composer">
      <div className="row">
        <h3 className="grow">{editing ? 'Editing' : 'New session'} · {offering.courseCode}</h3>
        <button className="icon-btn" onClick={onClose} aria-label="Close composer"><X size={16} /></button>
      </div>

      <div className="step">
        <span className="step-title"><span className="num">1</span> Session type</span>
        <Segmented options={typesOffered(offering).map((t) => ({ value: t, label: t }))} value={c.type} onChange={(t) => onChange(withType(c, offering, t))} />
        <span className="faint">Doctors teach lectures; teaching assistants teach tutorials and labs.</span>
      </div>

      <div className="step">
        <span className="step-title"><span className="num">2</span> Length</span>
        <Segmented options={lengths.map((n) => ({ value: n, label: `${n}` }))} value={Math.min(c.periodCount, term.maxPeriodsPerSession)} onChange={(n) => onChange({ ...c, periodCount: n })} />
        <span className="faint">{c.periodCount} period(s) · {c.periodCount * 50} minutes</span>
      </div>

      <div className="step">
        <span className="step-title"><span className="num">3</span> Groups attending</span>
        {c.groups.length === 0 && (
          <span className="faint">
            Optional. With no groups it is one session for the whole level, checked as one cohort rather than against
            individual groups. You can assign groups later.
          </span>
        )}
        {c.groups.map((g, i) => (
          <div key={g.groupId} className="group-row">
            <span className="small"><Users size={12} /> {groupName(g.groupId)}</span>
            <Segmented
              options={[{ value: 'Whole', label: 'Whole' }, { value: 'Part', label: 'Part' }]}
              value={g.participation}
              onChange={(p) => onChange({ ...c, groups: c.groups.map((x, j) => (j === i ? { ...x, participation: p, partStudentCount: p === 'Whole' ? null : x.partStudentCount } : x)) })}
            />
            <button className="icon-btn" aria-label="Remove group" onClick={() => onChange({ ...c, groups: c.groups.filter((_, j) => j !== i) })}><X size={14} /></button>
            {g.participation === 'Part' && (
              <label className="row small" style={{ gridColumn: '1 / -1' }}>
                Students from this group
                <input className="input" type="number" min={1} placeholder="?" value={g.partStudentCount ?? ''}
                  onChange={(e) => onChange({ ...c, groups: c.groups.map((x, j) => (j === i ? { ...x, partStudentCount: e.target.value ? Number(e.target.value) : null } : x)) })} />
                <span className="faint">optional</span>
              </label>
            )}
          </div>
        ))}
        {hasPart && (
          <label className="row small">
            Split label
            <input className="input" style={{ width: 90, height: 26 }} placeholder="e.g. G1" value={c.splitLabel} onChange={(e) => onChange({ ...c, splitLabel: e.target.value })} />
          </label>
        )}
        <div className="row"><Search size={14} className="muted" /><input className="input" style={{ height: 28 }} placeholder="Add a group…" value={query} onChange={(e) => setQuery(e.target.value)} /></div>
        <div className="picker-list">
          {candidates.length === 0 && <p className="faint" style={{ padding: 8 }}>No groups found for this academic year yet. You can still place the session for the whole level and assign groups later. <Link to="/structure">Add groups</Link></p>}
          {candidates.map(({ group, suggested }) => (
            <button key={group.id} className="picker-item small" onClick={() => onChange({ ...c, groups: [...c.groups, { groupId: group.id, participation: 'Whole', partStudentCount: null }] })}>
              <Users size={12} className="muted" /> {group.displayName}
              {suggested && <span className="badge badge-accent tag">takes this course</span>}
            </button>
          ))}
        </div>
      </div>

      <div className="step">
        <span className="step-title"><span className="num">4</span> Where</span>
        <Segmented options={[{ value: 'room', label: 'In a room' }, { value: 'online', label: <><Globe size={12} /> Online</> }]}
          value={c.isOnline ? 'online' : 'room'} onChange={(v) => onChange({ ...c, isOnline: v === 'online' })} />
        <span className="faint">{c.isOnline ? 'Online sessions have no room, but group and staff clashes still apply.' : 'Free rooms appear after you choose a time.'}</span>
      </div>

      <div className="step">
        <span className="step-title"><span className="num">5</span> Teaching staff <span style={{ textTransform: 'none', fontWeight: 400 }}>(optional now)</span></span>
        {eligibleStaff.length === 0 ? (
          <span className="faint">No {c.type === 'Lecture' ? 'doctor' : 'teaching assistant'} is assigned to this course yet — the session will be TBA. <Link to="/courses">Assign staff</Link></span>
        ) : (
          <div className="row-wrap">
            {eligibleStaff.map((s) => {
              const on = c.offeringStaffIds.includes(s.id)
              return (
                <button key={s.id} className={`chip-toggle ${on ? 'on' : ''}`}
                  onClick={() => onChange({ ...c, offeringStaffIds: on ? c.offeringStaffIds.filter((x) => x !== s.id) : [...c.offeringStaffIds, s.id] })}>
                  {s.isPrimaryDoctor && <Star size={11} fill="currentColor" />} {s.fullName} <span className="faint">{roleLabel(s.role)}</span>
                </button>
              )
            })}
          </div>
        )}
      </div>

      <div
        className={`drag-token ${ready ? '' : 'disabled'}`}
        draggable={ready}
        onDragStart={(e) => { e.dataTransfer.setData(DRAG_COMPOSITION, '1'); e.dataTransfer.effectAllowed = 'copy' }}
        title={ready ? 'Drag onto a green cell, or click a green cell' : 'Choose a length first'}
      >
        <GripVertical size={16} />
        <span className="grow">{ready ? `Drag ${offering.courseCode} ${c.type} onto the timetable` : 'Select a group to continue'}</span>
      </div>
      {ready && <span className="faint">Green cells are free for these groups{c.offeringStaffIds.length ? ' and staff' : ''}. You can also click a cell.</span>}
      {editing && c.current && (
        <button className="btn" onClick={onKeepTime}>Keep current time ({c.current.day} {periodRange(c.current.startPeriod, c.periodCount)})</button>
      )}
    </div>
  )
}
