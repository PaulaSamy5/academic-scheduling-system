import { useEffect, useMemo, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, BookOpen, Check, CalendarPlus, FlaskConical, Info, Plus, Presentation, Search, UserPlus, Users, X } from 'lucide-react'
import { api, errorMessage } from '../../api/client'
import { keys, useStaff } from '../../api/hooks'
import AvailabilityBadge from '../../components/AvailabilityBadge'
import { canTeach, durationLabel, minutesFor, type Course, type Offering, type Session, type Term } from '../../api/types'
import { defaultStaffFor } from './draft'
import type { UnscheduledItem } from './UnscheduledCard'
import './card-details.css'

const TYPE_ICON = { Lecture: Presentation, Tutorial: BookOpen, Lab: FlaskConical } as const

/**
 * What opens when a "To schedule" card is clicked. Looking at or editing a card never starts placing it: scheduling is
 * the separate, explicit **Schedule** button (dragging the card still works too).
 *  - Duration: a Lab is always 100 min and a Tutorial 50 min; a Lecture's length belongs to its Course and is saved there.
 *  - Staff: the Offering (Courses & teaching) is the normal source and supplies the default. A choice made here is for this
 *    session only and is labelled so; it never rewrites the offering's defaults. Someone who isn't on the course's team
 *    can be added to it, which is stated plainly because that does change the offering.
 */
export default function CardDetailsPanel({ item, offering, term, course, sessionsOfCourse, staffOverride, onStaffChange, onSchedule, onClose }: {
  item: UnscheduledItem
  offering: Offering
  term: Term
  course: Course | undefined
  sessionsOfCourse: Session[]
  /** This card's own staff choice, or undefined to use the offering's default. */
  staffOverride: number[] | undefined
  onStaffChange: (ids: number[] | null) => void
  onSchedule: () => void
  onClose: () => void
}) {
  const client = useQueryClient()
  const { data: allStaff = [] } = useStaff()
  const isLecture = item.type === 'Lecture'
  const TypeIcon = TYPE_ICON[item.type]
  const roleLabel = isLecture ? 'Doctor' : 'TA'

  // ── duration ──────────────────────────────────────────────────────────────────────────────────
  const [periods, setPeriods] = useState(offering.lecturePeriods)
  useEffect(() => setPeriods(offering.lecturePeriods), [offering.lecturePeriods])
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<unknown>(null)
  const [saved, setSaved] = useState(false)
  const lengthChanged = isLecture && periods !== offering.lecturePeriods
  const shownPeriods = isLecture ? offering.lecturePeriods : item.periodCount
  const mismatched = isLecture ? sessionsOfCourse.filter((s) => s.type === 'Lecture' && s.periodCount !== offering.lecturePeriods) : []

  async function saveLength() {
    if (!course) return
    setSaving(true)
    setSaveError(null)
    setSaved(false)
    try {
      await api.put(`/api/courses/${course.id}`, { code: course.code, name: course.name, isActive: course.isActive, lecturePeriods: periods })
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.courses }),
        client.invalidateQueries({ queryKey: keys.offerings(term.id) }),
      ])
      setSaved(true)
    } catch (e) {
      setSaveError(e)   // the typed value stays in the control so nothing is lost
    } finally {
      setSaving(false)
    }
  }

  // ── staff ─────────────────────────────────────────────────────────────────────────────────────
  const team = useMemo(() => offering.staff.filter((s) => s.isActive && canTeach(s.role, item.type)), [offering.staff, item.type])
  const offeringDefault = useMemo(() => defaultStaffFor(offering, item.type, item.groups.map((g) => g.id)), [offering, item.type, item.groups])
  const chosen = staffOverride ?? offeringDefault
  const source: 'session' | 'offering' | 'none' = staffOverride ? 'session' : offeringDefault.length > 0 ? 'offering' : 'none'
  const [query, setQuery] = useState('')
  const [addQuery, setAddQuery] = useState('')
  const [pendingAdd, setPendingAdd] = useState<{ id: number; fullName: string } | null>(null)
  const [adding, setAdding] = useState(false)
  const [staffError, setStaffError] = useState<unknown>(null)

  const shownTeam = team.filter((s) => !query.trim() || s.fullName.toLowerCase().includes(query.trim().toLowerCase()))
  const candidates = useMemo(() => {
    const q = addQuery.trim().toLowerCase()
    const onTeam = new Set(offering.staff.map((s) => s.staffId))
    return allStaff
      .filter((s) => s.isActive && !onTeam.has(s.id) && canTeach(s.role, item.type))
      .filter((s) => !q || s.fullName.toLowerCase().includes(q))
      .slice(0, 8)
  }, [allStaff, offering.staff, item.type, addQuery])

  const toggle = (id: number) => {
    const next = chosen.includes(id) ? chosen.filter((x) => x !== id) : [...chosen, id]
    onStaffChange(next)
  }

  async function addToTeam() {
    if (!pendingAdd) return
    setAdding(true)
    setStaffError(null)
    try {
      const updated = await api.post<Offering>(`/api/offerings/${offering.id}/staff`, { staffId: pendingAdd.id })
      await client.invalidateQueries({ queryKey: keys.offerings(term.id) })
      const joined = updated.staff.find((s) => s.staffId === pendingAdd.id)
      if (joined) onStaffChange([...chosen, joined.id])
      setPendingAdd(null)
      setAddQuery('')
    } catch (e) {
      setStaffError(e)
    } finally {
      setAdding(false)
    }
  }

  useEffect(() => {
    // Escape waits for a save, and never discards a length that was changed but not saved, or a person picked but not added.
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !saving && !adding && !lengthChanged && !pendingAdd) onClose() }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [onClose, saving, adding, lengthChanged, pendingAdd])

  const tooLong = item.periodCount > term.maxPeriodsPerSession
  const groupText = item.groups.length === 0
    ? 'Whole level · groups can be assigned later'
    : item.groups.length === 1 ? item.groups[0].displayName : `${item.groups.length} groups: ${item.groups.map((g) => g.displayName).join(', ')}`

  return (
    <div className="cdp-overlay">
      <div className={`cdp-panel type-${item.type}`} role="dialog" aria-modal="true" aria-labelledby="cdp-title" style={{ ['--type' as string]: `var(--${item.type.toLowerCase()})` }}>
        <div className="cdp-head">
          <span className="cdp-icon"><TypeIcon size={20} /></span>
          <div className="cdp-title-wrap">
            <h2 id="cdp-title" className="cdp-title">{item.courseCode} <span className="cdp-pill">{item.type}</span>{item.batch && <span className="cdp-pill">{item.batch.label}</span>}</h2>
            <p className="cdp-sub">{item.courseName}</p>
          </div>
          <button className="cdp-close" aria-label="Close" onClick={onClose}><X size={16} /></button>
        </div>

        <div className="cdp-body">
          <div className="cdp-status"><span className="status-dot" /> {item.isExtraSlot && item.batch ? `Another weekly session for ${item.batch.label}` : 'Not scheduled yet'} · <span className="cdp-muted">{groupText}</span></div>

          {/* Duration */}
          <section className="cdp-section">
            <div className="cdp-label">Duration</div>
            {isLecture ? (
              <>
                <div className="cdp-row">
                  <select className="select cdp-select" value={periods} onChange={(e) => { setPeriods(Number(e.target.value)); setSaved(false) }} aria-label="Lecture length">
                    {[1, 2, 3, 4, 5, 6, 7].map((n) => <option key={n} value={n}>{n} period{n === 1 ? '' : 's'} · {minutesFor(n)} min</option>)}
                  </select>
                  <button className="cdp-btn" disabled={!lengthChanged || saving || !course} onClick={() => void saveLength()}>
                    {saving ? 'Saving…' : <><Check size={14} /> Save length</>}
                  </button>
                  {saved && !lengthChanged && <span className="cdp-ok"><Check size={13} /> Saved</span>}
                </div>
                <p className="cdp-hint">Set on the course, so it applies to this course in every term. Saved sessions are not changed.</p>
              </>
            ) : (
              <div className="cdp-fixed">
                <strong>{durationLabel(shownPeriods)}</strong>
                <span>Always, for {item.type === 'Lab' ? 'labs' : 'tutorials'}. This can't be changed.</span>
              </div>
            )}
            {mismatched.length > 0 && (
              <p className="cdp-note"><Info size={13} /> {mismatched.length} saved lecture{mismatched.length === 1 ? '' : 's'} of this course use{mismatched.length === 1 ? 's' : ''} a different length ({[...new Set(mismatched.map((s) => s.periodCount))].map((p) => `${p} period${p === 1 ? '' : 's'}`).join(', ')}). They are left as they are.</p>
            )}
            {tooLong && (
              <p className="cdp-warn"><AlertTriangle size={13} /> {term.type} sessions last at most {term.maxPeriodsPerSession} periods, so this length can't be placed in this term.</p>
            )}
            {saveError != null && <p className="cdp-error" role="alert"><AlertTriangle size={13} /> {errorMessage(saveError)}</p>}
          </section>

          {/* Staff */}
          <section className="cdp-section">
            <div className="cdp-label">{isLecture ? 'Doctor' : 'Teaching assistant'}
              <span className={`cdp-source ${source}`}>
                {source === 'session' ? 'Set for this session' : source === 'offering' ? 'From the course offering' : 'Not assigned'}
              </span>
            </div>

            {team.length === 0 ? (
              <p className="cdp-note"><Info size={13} /> No {roleLabel} is assigned to this course offering yet. Assign one in Courses &amp; teaching, or add one to the team below.</p>
            ) : (
              <>
                {team.length > 5 && (
                  <div className="cdp-search"><Search size={13} /><input value={query} onChange={(e) => setQuery(e.target.value)} placeholder={`Search ${roleLabel === 'TA' ? 'TAs' : 'doctors'}…`} aria-label="Search the team" /></div>
                )}
                <div className="cdp-list" role="group" aria-label="Course team">
                  {shownTeam.map((s) => {
                    const on = chosen.includes(s.id)
                    return (
                      <button key={s.id} type="button" className={`cdp-person ${on ? 'on' : ''}`} aria-pressed={on} onClick={() => toggle(s.id)}>
                        <span className="cdp-check">{on && <Check size={12} />}</span>
                        <span className="cdp-person-name">{s.fullName}</span>
                        {s.isPrimaryDoctor && <span className="cdp-tag">Primary</span>}
                        {(() => { const m = allStaff.find((x) => x.id === s.staffId); return m ? <AvailabilityBadge staff={m} compact /> : null })()}
                      </button>
                    )
                  })}
                  {shownTeam.length === 0 && <p className="cdp-hint">No match.</p>}
                </div>
              </>
            )}
            {staffOverride && (
              <button className="cdp-link" onClick={() => onStaffChange(null)}>Use the offering's default ({offeringDefault.length ? offering.staff.filter((s) => offeringDefault.includes(s.id)).map((s) => s.fullName).join(', ') : 'none'})</button>
            )}
            <p className="cdp-hint">
              {source === 'offering' ? 'The offering is the normal place for staff. Changing this here affects only this session.'
                : source === 'session' ? 'Only this session uses this choice. The offering\'s own team and defaults are unchanged.'
                : 'Optional: the session is saved as "staff to be assigned" if you leave this empty.'}
            </p>

            <details className="cdp-add">
              <summary><UserPlus size={13} /> Not on this course's team? Add {roleLabel === 'TA' ? 'a TA' : 'a doctor'}</summary>
              <div className="cdp-search"><Search size={13} /><input value={addQuery} onChange={(e) => { setAddQuery(e.target.value); setPendingAdd(null) }} placeholder="Search staff…" aria-label="Search staff to add" /></div>
              <div className="cdp-list">
                {candidates.map((s) => (
                  <button key={s.id} type="button" className={`cdp-person ${pendingAdd?.id === s.id ? 'on' : ''}`} onClick={() => setPendingAdd({ id: s.id, fullName: s.fullName })}>
                    <span className="cdp-check"><Plus size={12} /></span>
                    <span className="cdp-person-name">{s.fullName}</span>
                  </button>
                ))}
                {candidates.length === 0 && <p className="cdp-hint">No one else available.</p>}
              </div>
              {pendingAdd && (
                <div className="cdp-confirm">
                  <span><strong>{pendingAdd.fullName}</strong> will be added to this course's teaching team. That changes the offering, not just this session.</span>
                  <button className="cdp-btn" disabled={adding} onClick={() => void addToTeam()}>{adding ? 'Adding…' : 'Add to team and use'}</button>
                  <button className="cdp-link" onClick={() => setPendingAdd(null)}>Cancel</button>
                </div>
              )}
            </details>
            {staffError != null && <p className="cdp-error" role="alert"><AlertTriangle size={13} /> {errorMessage(staffError)}</p>}
            <p className="cdp-hint"><Users size={12} /> Availability and clashes for the staff you choose are checked when you place the session.</p>
          </section>
        </div>

        <div className="cdp-foot">
          <span className="cdp-foot-hint">You can also drag the card onto the timetable.</span>
          <button className="cdp-btn" onClick={onClose}>Close</button>
          <button className="cdp-btn cdp-btn-primary" onClick={onSchedule} disabled={tooLong} title={tooLong ? 'This length does not fit this term' : 'Start placing this on the timetable'}>
            <CalendarPlus size={15} /> Schedule
          </button>
        </div>
      </div>
    </div>
  )
}
