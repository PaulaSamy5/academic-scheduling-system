/**
 * SetupOfferingModal
 *
 * Polished two-column modal for managing a course offering:
 *   Left  — Course Audience (which students attend)
 *   Right — Teaching Team (doctors + TAs)
 *
 * Header has a compact "Stop offering" action with a confirmation dialog
 * that shows the backend's actual blocking reason when the operation is
 * refused (e.g., sessions still exist).
 *
 * All mutations and validation logic are unchanged from the original
 * OfferingDetails component; only the presentation layer is new.
 */

import React, { useEffect, useMemo, useRef, useState } from 'react'
import {
  AlertTriangle,
  Check,
  ChevronDown,
  CircleAlert,
  Info,
  Plus,
  Search,
  Star,
  StopCircle,
  Trash2,
  X,
} from 'lucide-react'
import { api, errorMessage } from '../api/client'
import { describeAudience, findOverlap } from '../api/audienceRules'
import { keys, useApiMutation, usePrograms, useSections, useStaff } from '../api/hooks'
import type {
  EmploymentType,
  Offering,
  OfferingStaff,
  Program,
  Staff,
  Term,
} from '../api/types'
import { COMPONENT_LABEL, employmentTypeLabel, levelLabel, levelShortLabel, levelsForTerm, roleLabel, typesOffered, type SessionType } from '../api/types'
import { specializationsForDepartment } from '../api/specializationScope'
import { ErrorNotice, Field } from '../components/ui'
import './setup-offering.css'
import { ComponentBadges } from '../components/TeachingComponents'
import { ReuseOfferingNotice } from './courseStaff/ReuseStaffDialog'

// ─── Types ────────────────────────────────────────────────────────────────────

interface Props {
  offering: Offering
  term: Term
  onClose: () => void
}

// ─── Helpers ──────────────────────────────────────────────────────────────────

const audienceKey = (p: number | null, l: number | null, sec: number | null, spec: number | null) =>
  `${p ?? 'x'}|${l ?? 'x'}|${sec ?? 'x'}|${spec ?? 'x'}`

// ─── Main export ──────────────────────────────────────────────────────────────

export default function SetupOfferingModal({ offering, term, onClose }: Props) {
  const [stopConfirm, setStopConfirm] = useState(false)
  const [stopError, setStopError] = useState<string | null>(null)
  const [stopping, setStopping] = useState(false)

  const invalidate = [keys.offerings(offering.termId)] as const

  const removeOffering = useApiMutation(
    () => api.del(`/api/offerings/${offering.id}`),
    invalidate,
    undefined,
    { successMessage: `${offering.courseCode} stopped for ${term.label}` },
  )

  async function handleStop() {
    setStopping(true)
    setStopError(null)
    try {
      await removeOffering.mutateAsync(undefined)
      onClose()
    } catch (e) {
      setStopError(errorMessage(e) ?? 'Could not stop this offering.')
    } finally {
      setStopping(false)
    }
  }

  const { lecture, tutorial, lab } = offering.scheduledSessions
  const totalSessions = lecture + tutorial + lab

  return (
    <>
      {/* ── Main modal ─────────────────────────────────────────────────── */}
      <div
        className="som-overlay"
      >
        <div className="som-panel" role="dialog" aria-modal="true">
          {/* Header */}
          <div className="som-header">
            <div className="som-header-info">
              <div className="som-header-title">
                <span className="som-course-code">{offering.courseCode}</span>
                <span className="som-header-sub">Set up offering</span>
              </div>
              <p className="som-course-name">{offering.courseName}</p>
              {/* The course decides what is taught (Course catalogue → Edit); the offering follows it, so only these get cards. */}
              <div className="som-components" title="Set on the course in the Course catalogue">
                <span>Teaching components</span>
                <ComponentBadges components={offering.components} compact />
              </div>
            </div>

            <div className="som-header-actions">
              <button
                className="som-stop-btn"
                title="Stop offering this term"
                onClick={() => { setStopConfirm(true); setStopError(null) }}
              >
                <StopCircle size={14} />
                Stop offering
              </button>
              <button className="som-close-btn" aria-label="Close" onClick={onClose}>
                <X size={16} />
              </button>
            </div>
          </div>

          {/* Two-column body */}
          <div className="som-body">
            <div className="som-left">
              <AudienceSection offering={offering} term={term} invalidate={invalidate} />
            </div>
            <div className="som-divider" />
            <div className="som-right">
              <TeachingTeamSection offering={offering} term={term} invalidate={invalidate} />

              {/* Scheduled session count — small footer info */}
              {totalSessions > 0 && (
                <div className="som-sessions-info">
                  <span>Scheduled:</span>
                  {lecture > 0 && <span className="som-session-pill lec">{lecture} lec</span>}
                  {tutorial > 0 && <span className="som-session-pill tut">{tutorial} tut</span>}
                  {lab > 0 && <span className="som-session-pill lab">{lab} lab</span>}
                </div>
              )}
            </div>
          </div>
        </div>
      </div>

      {/* ── Stop-offering confirmation ─────────────────────────────────── */}
      {stopConfirm && (
        <div className="som-overlay som-overlay-top">
          <div className="som-confirm-panel" role="dialog" aria-modal="true">
            <div className="som-confirm-header">
              <StopCircle size={20} style={{ color: 'var(--bad)', flexShrink: 0 }} />
              <span>Stop offering <strong>{offering.courseCode}</strong> this term?</span>
              <button
                className="som-close-btn"
                aria-label="Close"
                onClick={() => setStopConfirm(false)}
              >
                <X size={16} />
              </button>
            </div>

            <div className="som-confirm-body">
              <p className="som-confirm-text">
                <strong>{offering.courseCode}</strong> will no longer be offered in{' '}
                <strong>{term.label}</strong>. All associated audience records and staff
                assignments for this term will also be removed.
              </p>

              {totalSessions > 0 && (
                <div className="som-confirm-warn">
                  <AlertTriangle size={14} />
                  <span>
                    This offering has{' '}
                    <strong>{totalSessions} scheduled session{totalSessions !== 1 ? 's' : ''}</strong>.
                    You must remove all sessions from the timetable before stopping the offering.
                  </span>
                </div>
              )}

              {stopError && (
                <div className="som-confirm-error">
                  <CircleAlert size={14} />
                  <span>{stopError}</span>
                </div>
              )}
            </div>

            <div className="som-confirm-footer">
              <button
                className="som-btn"
                disabled={stopping}
                onClick={() => { setStopConfirm(false); setStopError(null) }}
              >
                Cancel
              </button>
              <button
                className="som-btn som-btn-danger"
                disabled={stopping}
                onClick={handleStop}
              >
                <Trash2 size={14} />
                {stopping ? 'Stopping…' : 'Stop offering'}
              </button>
            </div>
          </div>
        </div>
      )}
    </>
  )
}

// ─── Audience Section ─────────────────────────────────────────────────────────

function AudienceSection({
  offering,
  term,
  invalidate,
}: {
  offering: Offering
  term: Term
  invalidate: readonly (readonly unknown[])[]
}) {
  const { data: programs = [] } = usePrograms()
  const { data: sections = [] } = useSections(term.academicYearId, term.id)

  const [showForm, setShowForm] = useState(false)
  const [programSel, setProgramSel] = useState<'' | 'common' | number>('')
  const [level, setLevel] = useState<number | ''>('')
  const [sectionId, setSectionId] = useState<number | ''>('')
  const [specializationId, setSpecializationId] = useState<number | ''>('')

  const isCommon = programSel === 'common'
  const program = typeof programSel === 'number' ? programs.find((p) => p.id === programSel) : undefined
  const currentLevel = level === '' ? null : level
  const currentSectionId = sectionId === '' ? null : sectionId

  const programSections =
    typeof programSel === 'number' && level !== ''
      ? sections.filter((s) => s.programId === programSel && s.level === level)
      : []

  // A specialization belongs to a Department: it is only offered once a Department is chosen, and then only that
  // Department's own specializations that have started by its Level.
  const specializationOptionsFor = (p: Program, forSectionId: number | null) =>
    forSectionId === null
      ? []
      : specializationsForDepartment(p.specializations.filter((s) => s.isActive), sections, sections.find((s) => s.id === forSectionId))

  const specializationsForForm = program ? specializationOptionsFor(program, currentSectionId) : []

  // A field is only offered when it has options for the current context; otherwise it is hidden entirely.
  const showDepartment = !isCommon && programSections.length > 0

  // Drop a child selection as soon as it is no longer one of the available options
  // (parent changed, or the field was hidden because nothing matches any more).
  useEffect(() => {
    if (sectionId !== '' && !programSections.some((s) => s.id === sectionId)) setSectionId('')
  }, [sectionId, programSections])

  useEffect(() => {
    if (specializationId !== '' && !specializationsForForm.some((s) => s.id === specializationId)) {
      setSpecializationId('')
    }
  }, [specializationId, specializationsForForm])

  const usedKeys = useMemo(
    () => new Set(offering.audiences.map((a) => audienceKey(a.programId, a.level, a.sectionId, a.specializationId))),
    [offering.audiences],
  )

  // One course may not reach the same students twice (mirrors the backend's AudienceOverlap rule): Common covers every
  // program at its Level, a program covers its departments, and only two different departments are separate.
  const clashFor = (programId: number | null, lvl: number, sec: number | null) =>
    findOverlap(offering.audiences, { programId, level: lvl, sectionId: sec })
  const reasonText = (programId: number | null, lvl: number, sec: number | null) => {
    const clash = clashFor(programId, lvl, sec)
    return clash ? `Already assigned to ${describeAudience(clash)}` : null
  }
  const deptsAt = (programId: number, lvl: number) => sections.filter((s) => s.programId === programId && s.level === lvl)
  // A level is closed to a program when its program-wide audience and every department there are all taken.
  const levelClosed = (programId: number, lvl: number) =>
    !!clashFor(programId, lvl, null) && deptsAt(programId, lvl).every((d) => !!clashFor(programId, lvl, d.id))

  const termLevels = levelsForTerm(term.type)
  const commonClosed = termLevels.every((l) => !!clashFor(null, l, null))
  const programClosed = (p: Program) => termLevels.every((l) => levelClosed(p.id, l))

  const currentBlocked =
    programSel !== '' && level !== '' &&
    !!clashFor(isCommon ? null : (programSel as number), level, isCommon ? null : currentSectionId)

  const showSpecialization = !isCommon && level !== '' && !currentBlocked && specializationsForForm.length > 0

  // Why options are greyed out, shown beneath the form so the user is never left guessing.
  const unavailable: { label: string; reason: string }[] = []
  if (programSel !== '') {
    const owner = isCommon ? null : (programSel as number)
    for (const l of termLevels) {
      const closed = isCommon ? !!clashFor(null, l, null) : levelClosed(owner!, l)
      const reason = closed ? reasonText(owner, l, null) : null
      if (reason) unavailable.push({ label: levelLabel(l), reason })
    }
    if (!isCommon && level !== '') {
      if (programSections.length > 0) {
        const wholeProgram = reasonText(owner, level, null)
        if (wholeProgram && !levelClosed(owner!, level)) unavailable.push({ label: 'Any department', reason: wholeProgram })
        for (const d of programSections) {
          const reason = reasonText(owner, level, d.id)
          if (reason) unavailable.push({ label: d.name, reason })
        }
      }
    }
  }

  const isCurrentCombinationUsed =
    programSel !== '' &&
    usedKeys.has(
      audienceKey(
        isCommon ? null : (programSel as number),
        currentLevel,
        isCommon ? null : currentSectionId,
        isCommon ? null : specializationId === '' ? null : specializationId,
      ),
    )

  const canAdd = programSel !== '' && level !== '' && !currentBlocked && !isCurrentCombinationUsed

  const addAudience = useApiMutation(
    () =>
      api.post(`/api/offerings/${offering.id}/audiences`, {
        programId: isCommon ? null : programSel || null,
        specializationId: isCommon ? null : specializationId || null,
        sectionId: isCommon ? null : sectionId || null,
        level,
      }),
    invalidate,
    undefined,
    { successMessage: 'Audience added' },
  )

  const removeAudience = useApiMutation(
    (id: number) => api.del(`/api/offerings/${offering.id}/audiences/${id}`),
    invalidate,
    undefined,
    { successMessage: 'Audience removed' },
  )

  const resetForm = () => {
    setProgramSel(''); setLevel(''); setSectionId(''); setSpecializationId('')
    setShowForm(false)
  }

  return (
    <div className="som-section">
      <div className="som-section-header">
        <span className="som-section-label">Course Audience</span>
        <span className="som-section-hint">Who takes this course this term</span>
      </div>

      <ErrorNotice error={addAudience.error ?? removeAudience.error} />

      {/* Existing audiences as chips */}
      {offering.audiences.length > 0 ? (
        <div className="som-audience-list">
          {offering.audiences.map((a) => (
            <div key={a.id} className="som-audience-chip">
              <div className="som-audience-chip-tags">
                <span className="som-chip-tag som-chip-accent">{a.programName ?? 'Common'}</span>
                {a.level !== null && <span className="som-chip-tag">{levelShortLabel(a.level)}</span>}
                {a.sectionName && <span className="som-chip-tag som-chip-info">{a.sectionName}</span>}
                {a.specializationName && <span className="som-chip-tag">{a.specializationName}</span>}
              </div>
              <button
                className="som-chip-remove"
                aria-label="Remove audience"
                title="Remove"
                onClick={() => removeAudience.mutate(a.id)}
              >
                <X size={11} />
              </button>
            </div>
          ))}
        </div>
      ) : (
        <p className="som-empty">No audience defined yet.</p>
      )}

      {/* Add audience form */}
      {!showForm ? (
        <button className="som-add-btn" onClick={() => setShowForm(true)}>
          <Plus size={13} /> Add audience
        </button>
      ) : (
        <div className="som-form-card">
          <Field label="Program">
            <select
              className="select"
              value={programSel}
              onChange={(e) => {
                const v = e.target.value
                setProgramSel(v === '' ? '' : v === 'common' ? 'common' : Number(v))
                setLevel(''); setSectionId(''); setSpecializationId('')
              }}
            >
              <option value="">Choose a program…</option>
              <option value="common" disabled={commonClosed}>
                Common (every program){commonClosed ? ' — already assigned' : ''}
              </option>
              {programs.filter((p) => p.isActive).map((p) => (
                <option key={p.id} value={p.id} disabled={programClosed(p)}>
                  {p.name}{programClosed(p) ? ' — already assigned' : ''}
                </option>
              ))}
            </select>
          </Field>

          <Field label="Level" hint="Required">
            <select
              className="select"
              value={level}
              required
              disabled={programSel === ''}
              onChange={(e) => {
                setLevel(e.target.value ? Number(e.target.value) : '')
                setSectionId(''); setSpecializationId('')
              }}
            >
              <option value="" disabled>Choose a level…</option>
              {termLevels.map((l) => {
                const closed = isCommon ? !!clashFor(null, l, null) : !!program && levelClosed(program.id, l)
                return (
                  <option key={l} value={l} disabled={closed}>
                    {levelLabel(l)}{closed ? ' — already assigned' : ''}
                  </option>
                )
              })}
            </select>
          </Field>

          {showDepartment && (
            <Field label="Department" hint="Optional">
              <select
                className="select"
                value={sectionId}
                onChange={(e) => {
                  setSectionId(e.target.value ? Number(e.target.value) : '')
                  setSpecializationId('')
                }}
              >
                <option value="" disabled={!!program && currentLevel !== null && !!clashFor(program.id, currentLevel, null)}>
                  Any department
                </option>
                {programSections.map((s) => {
                  const taken = !!program && currentLevel !== null && !!clashFor(program.id, currentLevel, s.id)
                  return (
                    <option key={s.id} value={s.id} disabled={taken}>
                      {s.name}{taken ? ' — already assigned' : ''}
                    </option>
                  )
                })}
              </select>
            </Field>
          )}

          {showSpecialization && (
            <Field label="Specialization" hint="Optional">
              <select
                className="select"
                value={specializationId}
                onChange={(e) => setSpecializationId(e.target.value ? Number(e.target.value) : '')}
              >
                <option
                  value=""
                  disabled={!!program && usedKeys.has(audienceKey(program.id, currentLevel, currentSectionId, null))}
                >
                  Any specialization
                </option>
                {specializationsForForm.map((s) => (
                  <option
                    key={s.id}
                    value={s.id}
                    disabled={!!program && usedKeys.has(audienceKey(program.id, currentLevel, currentSectionId, s.id))}
                  >
                    {s.name}
                  </option>
                ))}
              </select>
            </Field>
          )}

          {unavailable.length > 0 && (
            <div className="som-unavail-note">
              <Info size={13} />
              <ul>
                {unavailable.map((u) => <li key={u.label}><strong>{u.label}</strong> — {u.reason}</li>)}
              </ul>
            </div>
          )}

          <div className="som-form-footer">
            <button className="som-btn" onClick={resetForm}>Cancel</button>
            <button
              className="som-btn som-btn-primary"
              disabled={!canAdd || addAudience.isPending}
              onClick={() => addAudience.mutate(undefined, { onSuccess: resetForm })}
            >
              <Check size={13} /> Add
            </button>
          </div>
        </div>
      )}
    </div>
  )
}

// ─── Teaching Team Section ────────────────────────────────────────────────────

function TeachingTeamSection({
  offering,
  term,
  invalidate,
}: {
  offering: Offering
  term: Term
  invalidate: readonly (readonly unknown[])[]
}) {
  const { data: staff = [] } = useStaff()

  const addStaff = useApiMutation(
    (staffId: number) => api.post(`/api/offerings/${offering.id}/staff`, { staffId }),
    invalidate,
    undefined,
    { successMessage: (_, staffId) => `${staff.find((s) => s.id === staffId)?.fullName ?? 'Staff member'} added to the teaching team` },
  )
  // The primary Doctor is optional (R-STF-09): the star chooses one, and pressing it again on the primary clears it.
  const makePrimary = useApiMutation(
    ({ id, clear }: { id: number; clear: boolean }) => (clear ? api.del(`/api/offerings/${offering.id}/staff/${id}/primary`) : api.put(`/api/offerings/${offering.id}/staff/${id}/primary`)),
    invalidate,
  )
  const removeStaff = useApiMutation(
    (id: number) => api.del(`/api/offerings/${offering.id}/staff/${id}`),
    invalidate,
    undefined,
    { successMessage: (_, id) => `${offering.staff.find((s) => s.id === id)?.fullName ?? 'Staff member'} removed from the teaching team` },
  )
  // What a TA teaches here (R-STF-18): it decides whose name a Tutorial or Lab card starts with.
  const setComponents = useApiMutation(({ id, components }: { id: number; components: SessionType[] }) => api.put(`/api/offerings/${offering.id}/staff/${id}/components`, { components }), invalidate)

  const assignable = staff.filter((s) => s.isActive && !offering.staff.some((o) => o.staffId === s.id))
  const doctors = offering.staff.filter((s) => s.role === 'Doctor')
  const tas = offering.staff.filter((s) => s.role === 'TeachingAssistant')
  const employmentTypeOf = (staffId: number) => staff.find((s) => s.id === staffId)?.employmentType

  const error = addStaff.error ?? makePrimary.error ?? removeStaff.error ?? setComponents.error
  const taChoices = typesOffered(offering).filter((t) => t !== 'Lecture')

  return (
    <div className="som-section">
      <div className="som-section-header">
        <span className="som-section-label">Teaching Team</span>
        <span className="som-section-hint">Only these people can teach this course's sessions</span>
      </div>

      <ErrorNotice error={error} />

      <ReuseOfferingNotice term={term} courseId={offering.courseId} courseCode={offering.courseCode} />

      <StaffGroup
        title="Doctors"
        entries={doctors}
        employmentTypeOf={employmentTypeOf}
        showPrimary
        assignable={assignable.filter((s) => s.role === 'Doctor')}
        addPending={addStaff.isPending}
        onMakePrimary={(id) => makePrimary.mutate({ id, clear: doctors.some((d) => d.id === id && d.isPrimaryDoctor) })}
        onRemove={(id) => removeStaff.mutate(id)}
        onAdd={(id) => addStaff.mutate(id)}
      />

      <div className="som-team-divider" />

      <StaffGroup
        title="Teaching Assistants"
        entries={tas}
        employmentTypeOf={employmentTypeOf}
        assignable={assignable.filter((s) => s.role === 'TeachingAssistant')}
        addPending={addStaff.isPending}
        componentChoices={taChoices}
        onSetComponents={(id, components) => setComponents.mutate({ id, components })}
        onRemove={(id) => removeStaff.mutate(id)}
        onAdd={(id) => addStaff.mutate(id)}
      />
    </div>
  )
}

// ─── Staff Group ──────────────────────────────────────────────────────────────

function StaffGroup({
  title,
  entries,
  employmentTypeOf,
  showPrimary = false,
  assignable,
  addPending,
  componentChoices,
  onSetComponents,
  onMakePrimary,
  onRemove,
  onAdd,
}: {
  title: string
  entries: OfferingStaff[]
  employmentTypeOf: (staffId: number) => EmploymentType | undefined
  showPrimary?: boolean
  assignable: Staff[]
  addPending: boolean
  /** For TAs: the components the course has, offered as toggles on each person. */
  componentChoices?: SessionType[]
  onSetComponents?: (id: number, components: SessionType[]) => void
  onMakePrimary?: (id: number) => void
  onRemove: (id: number) => void
  onAdd: (staffId: number) => void
}) {
  const [adding, setAdding] = useState(false)
  const [picked, setPicked] = useState<number | ''>('')

  function handleAdd() {
    if (!picked) return
    onAdd(picked)
    setAdding(false)
    setPicked('')
  }

  return (
    <div className="som-staff-group">
      <div className="som-staff-group-title">{title}</div>

      {entries.length > 0 ? (
        <div className="som-staff-list">
          {entries.map((s) => {
            const empType = employmentTypeOf(s.staffId)
            return (
              <div key={s.id} className={`som-staff-row ${s.isPrimaryDoctor ? 'primary' : ''}`}>
                <div className="som-staff-row-left">
                  {showPrimary && (
                    <button
                      className={`som-star-btn ${s.isPrimaryDoctor ? 'active' : ''}`}
                      title={s.isPrimaryDoctor ? 'Primary Doctor. Press to clear.' : 'Make Primary Doctor (optional)'}
                      aria-label={s.isPrimaryDoctor ? `${s.fullName} is the Primary Doctor. Press to clear` : `Make ${s.fullName} Primary Doctor`}
                      aria-pressed={s.isPrimaryDoctor}
                      onClick={() => onMakePrimary?.(s.id)}
                    >
                      <Star size={13} fill={s.isPrimaryDoctor ? 'currentColor' : 'none'} />
                    </button>
                  )}
                  <div className="som-staff-info">
                    <span className="som-staff-name">
                      {s.fullName}
                      {!s.isActive && <span className="som-staff-inactive">Inactive</span>}
                    </span>
                    <div className="som-staff-meta">
                      <span className={`som-role-tag ${s.role === 'Doctor' ? 'doctor' : 'ta'}`}>
                        {roleLabel(s.role)}
                      </span>
                      {empType && (
                        <span className="som-emp-tag">{employmentTypeLabel(empType)}</span>
                      )}
                      {s.isPrimaryDoctor && (
                        <span className="som-primary-tag">Primary</span>
                      )}
                    </div>
                    {componentChoices && componentChoices.length > 0 && (
                      <div className="som-comp-toggles" role="group" aria-label={`What ${s.fullName} teaches`}>
                        {componentChoices.map((t) => {
                          const on = s.components?.includes(t) ?? true
                          const only = on && (s.components ?? componentChoices).filter((c) => componentChoices.includes(c)).length <= 1
                          return (
                            <button
                              key={t}
                              type="button"
                              className={`som-comp-toggle ${on ? 'on' : ''}`}
                              aria-pressed={on}
                              disabled={only}
                              title={only ? 'A TA teaches at least one component' : `${on ? 'Stop teaching' : 'Teach'} ${COMPONENT_LABEL[t]} here`}
                              onClick={() => onSetComponents?.(s.id, componentChoices.filter((c) => (c === t ? !on : (s.components ?? componentChoices).includes(c))))}
                            >
                              {COMPONENT_LABEL[t]}
                            </button>
                          )
                        })}
                      </div>
                    )}
                  </div>
                </div>
                <button
                  className="som-remove-btn"
                  title={`Remove ${s.fullName}`}
                  aria-label={`Remove ${s.fullName}`}
                  onClick={() => onRemove(s.id)}
                >
                  <X size={13} />
                </button>
              </div>
            )
          })}
        </div>
      ) : (
        <p className="som-empty">No {title.toLowerCase()} assigned yet.</p>
      )}

      {/* Inline add row */}
      {!adding ? (
        <button
          className="som-add-btn"
          disabled={assignable.length === 0}
          title={assignable.length === 0 ? `No eligible ${title.toLowerCase()} to add` : undefined}
          onClick={() => setAdding(true)}
        >
          <Plus size={12} /> Add {title === 'Doctors' ? 'doctor' : 'teaching assistant'}
        </button>
      ) : (
        <div className="som-add-inline">
          <StaffCombobox
            options={assignable}
            value={picked}
            onChange={setPicked}
            placeholder={`Search ${title === 'Doctors' ? 'doctors' : 'teaching assistants'}…`}
          />
          <button className="som-btn" onClick={() => { setAdding(false); setPicked('') }}>Cancel</button>
          <button
            className="som-btn som-btn-primary"
            disabled={!picked || addPending}
            onClick={handleAdd}
          >
            Add
          </button>
        </div>
      )}
    </div>
  )
}

// ─── Searchable Staff Select ──────────────────────────────────────────────────
// Trigger button + dropdown panel with the search box inside it.

function StaffCombobox({
  options,
  value,
  onChange,
  placeholder,
}: {
  options: Staff[]
  value: number | ''
  onChange: (id: number | '') => void
  placeholder: string
}) {
  const [query, setQuery] = useState('')
  const [open, setOpen] = useState(true) // opens straight away when "Add" is clicked
  const [active, setActive] = useState(0)
  const wrapRef = useRef<HTMLDivElement>(null)
  const triggerRef = useRef<HTMLButtonElement>(null)
  const searchRef = useRef<HTMLInputElement>(null)
  const listRef = useRef<HTMLDivElement>(null)

  const selected = value !== '' ? options.find((o) => o.id === value) : undefined
  const q = query.trim().toLowerCase()
  const filtered = useMemo(
    () => (q ? options.filter((o) => o.fullName.toLowerCase().includes(q)) : options),
    [options, q],
  )

  // Close on outside click.
  useEffect(() => {
    if (!open) return
    function onDown(e: MouseEvent) {
      if (wrapRef.current && !wrapRef.current.contains(e.target as Node)) setOpen(false)
    }
    document.addEventListener('mousedown', onDown)
    return () => document.removeEventListener('mousedown', onDown)
  }, [open])

  // Focus the search box whenever the panel opens.
  useEffect(() => {
    if (open) searchRef.current?.focus()
  }, [open])

  // Keep the highlighted row in range and scrolled into view.
  useEffect(() => { setActive(0) }, [q])
  useEffect(() => {
    listRef.current?.children[active]?.scrollIntoView({ block: 'nearest' })
  }, [active])

  function openPanel() {
    setQuery('')
    const i = filtered.findIndex((o) => o.id === value)
    setActive(i > 0 ? i : 0)
    setOpen(true)
  }

  function closePanel() {
    setOpen(false)
    triggerRef.current?.focus()
  }

  function pick(id: number) {
    onChange(id)
    closePanel()
  }

  function onSearchKeyDown(e: React.KeyboardEvent) {
    if (e.key === 'ArrowDown') {
      e.preventDefault()
      setActive((i) => Math.min(i + 1, filtered.length - 1))
    } else if (e.key === 'ArrowUp') {
      e.preventDefault()
      setActive((i) => Math.max(i - 1, 0))
    } else if (e.key === 'Enter') {
      e.preventDefault()
      const o = filtered[active]
      if (o) pick(o.id)
    } else if (e.key === 'Escape') {
      e.preventDefault()
      e.stopPropagation()
      closePanel()
    }
  }

  return (
    <div className="scb-wrap" ref={wrapRef}>
      <button
        ref={triggerRef}
        type="button"
        className={`scb-trigger ${open ? 'open' : ''}`}
        aria-haspopup="listbox"
        aria-expanded={open}
        onClick={() => (open ? setOpen(false) : openPanel())}
      >
        <span className={selected ? 'scb-trigger-value' : 'scb-trigger-placeholder'}>
          {selected ? selected.fullName : placeholder}
        </span>
        <ChevronDown size={14} className="scb-chevron" />
      </button>

      {open && (
        <div className="scb-dropdown">
          <div className="scb-search">
            <Search size={13} className="scb-search-icon" />
            <input
              ref={searchRef}
              className="scb-search-input"
              type="text"
              value={query}
              placeholder="Search by name…"
              onChange={(e) => setQuery(e.target.value)}
              onKeyDown={onSearchKeyDown}
              autoComplete="off"
              aria-label="Search staff by name"
            />
            {query && (
              <button
                type="button"
                className="scb-clear"
                aria-label="Clear search"
                tabIndex={-1}
                onMouseDown={(e) => { e.preventDefault(); setQuery(''); searchRef.current?.focus() }}
              >
                <X size={12} />
              </button>
            )}
          </div>

          <div className="scb-list" role="listbox" ref={listRef}>
            {filtered.length === 0 ? (
              <div className="scb-no-results">No match found</div>
            ) : (
              filtered.map((o, i) => (
                <button
                  key={o.id}
                  type="button"
                  role="option"
                  aria-selected={value === o.id}
                  className={`scb-option ${value === o.id ? 'selected' : ''} ${i === active ? 'active' : ''}`}
                  onMouseEnter={() => setActive(i)}
                  onMouseDown={(e) => { e.preventDefault(); pick(o.id) }}
                >
                  <span className="scb-option-name">{highlightMatch(o.fullName, q)}</span>
                  {value === o.id && <Check size={13} className="scb-option-check" />}
                </button>
              ))
            )}
          </div>
        </div>
      )}
    </div>
  )
}

function highlightMatch(name: string, q: string): React.ReactNode {
  if (!q) return name
  const idx = name.toLowerCase().indexOf(q)
  if (idx === -1) return name
  return (
    <>
      {name.slice(0, idx)}
      <strong className="scb-match">{name.slice(idx, idx + q.length)}</strong>
      {name.slice(idx + q.length)}
    </>
  )
}
