import { useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, Check, CheckCircle2, Info, Star, UsersRound, X } from 'lucide-react'
import { api } from '../../api/client'
import { keys, useApiMutation, useStaff } from '../../api/hooks'
import { COMPONENT_LABEL, typesOffered, type Course, type CourseYearStaff, type OfferingSync, type SessionType, type StaffRole, type YearStaff } from '../../api/types'
import StaffCombobox, { initialsOf } from '../../components/StaffCombobox'
import { ErrorNotice, Modal, Spinner } from '../../components/ui'
import { chooseComponent, excludedComponents, needingDecision, partlyExcluded, supportedComponents, toSavePayload } from './staffComponents'
import './course-staff.css'

interface Entry {
  staffId: number
  fullName: string
  email: string | null
  role: StaffRole
  isActive: boolean
  isPrimary: boolean
  components: SessionType[]
}

const fromYearStaff = (s: YearStaff): Entry => ({ staffId: s.staffId, fullName: s.fullName, email: s.email, role: s.role, isActive: s.isActive, isPrimary: s.isPrimaryDoctor, components: s.components })

/**
 * Who teaches one course in one academic year (R-STF-18): Doctors for the Lecture and TAs for each Tutorial / Section and Lab the
 * course has, so only the sections that apply are shown. It is saved as the year's defaults. A new offering starts with them, and
 * after saving the dialog offers, explicitly, to add whoever the year's existing offerings are missing. Nobody is ever removed from
 * an offering from here.
 */
export default function CourseStaffDialog({ course, year, record, onClose }: {
  course: Course
  year: { id: number; label: string }
  /** What is stored for this course and year: saved yearly staff, or what its existing offerings amount to (not saved yet). */
  record: CourseYearStaff | undefined
  onClose: () => void
}) {
  const { data: allStaff = [] } = useStaff()
  const initial = useMemo(() => record?.staff ?? [], [record])
  const recognized = record?.source === 'recognized'
  const [entries, setEntries] = useState<Entry[]>(() => initial.map(fromYearStaff))
  const [stage, setStage] = useState<'edit' | 'saved'>('edit')
  const [applied, setApplied] = useState<OfferingSync[] | null>(null)

  const courseTypes = typesOffered(course)
  const taTypes = courseTypes.filter((t): t is 'Tutorial' | 'Lab' => t !== 'Lecture')
  const taken = new Set(entries.map((e) => e.staffId))

  const doctors = entries.filter((e) => e.role === 'Doctor')
  const tas = entries.filter((e) => e.role === 'TeachingAssistant')

  // People the existing records identify but do not settle (never guessed): shown until the person decides what they teach.
  const pendingLeft = (record?.pending ?? []).filter((p) => !taken.has(p.staffId))
  const needsPrimary = doctors.length > 0 && !doctors.some((d) => d.isPrimary)

  // A TA can be saved with a component the course no longer has. It is never sent (the server would refuse it) and never dropped
  // quietly: a person who keeps another component gets a warning, and a person left with nothing must be given one (or removed).
  const excluded = excludedComponents(entries, courseTypes)
  const undecided = needingDecision(excluded)
  const partlyLeftOut = partlyExcluded(excluded)

  // ── editing the list ────────────────────────────────────────────────────
  const addDoctor = (id: number) => {
    const s = allStaff.find((x) => x.id === id)
    if (!s) return
    setEntries((prev) => [...prev, { staffId: s.id, fullName: s.fullName, email: s.email, role: s.role, isActive: s.isActive, isPrimary: !prev.some((e) => e.role === 'Doctor'), components: ['Lecture'] }])
  }
  const removeDoctor = (staffId: number) => setEntries((prev) => {
    const next = prev.filter((e) => e.staffId !== staffId)
    const docs = next.filter((e) => e.role === 'Doctor')
    return docs.length > 0 && !docs.some((d) => d.isPrimary) ? next.map((e) => (e.staffId === docs[0].staffId ? { ...e, isPrimary: true } : e)) : next
  })
  const makePrimary = (staffId: number) => setEntries((prev) => prev.map((e) => (e.role === 'Doctor' ? { ...e, isPrimary: e.staffId === staffId } : e)))
  const addTa = (id: number, type: SessionType) => {
    const s = allStaff.find((x) => x.id === id)
    if (!s) return
    setEntries((prev) => prev.some((e) => e.staffId === id)
      ? prev.map((e) => (e.staffId === id && !e.components.includes(type) ? { ...e, components: [...e.components, type] } : e))
      : [...prev, { staffId: s.id, fullName: s.fullName, email: s.email, role: s.role, isActive: s.isActive, isPrimary: false, components: [type] }])
  }
  const removeTa = (staffId: number, type: SessionType) => setEntries((prev) => prev.flatMap((e) => {
    if (e.staffId !== staffId) return [e]
    const left = e.components.filter((c) => c !== type)
    // Someone left with only a component the course does not have is not teaching anything here any more.
    return supportedComponents(left, courseTypes).length ? [{ ...e, components: left }] : []
  }))
  // For a TA whose saved components are all unusable here: give exactly the chosen one (the unusable ones are not carried along).
  const chooseTa = (staffId: number, type: SessionType) => setEntries((prev) => prev.map((e) => (e.staffId === staffId ? chooseComponent(e, type, courseTypes) : e)))
  const removeEntry = (staffId: number) => setEntries((prev) => prev.filter((e) => e.staffId !== staffId))

  // ── saving ──────────────────────────────────────────────────────────────
  const save = useApiMutation(
    // Only components the course offers are sent; nothing is written until Save is pressed.
    () => api.put<YearStaff[]>(`/api/courses/${course.id}/year-staff/${year.id}`, toSavePayload(entries, courseTypes)),
    [keys.yearStaff(year.id)],
  )

  // After saving: what the year's existing offerings of this course are missing (nothing is changed by looking).
  const sync = useQuery({
    queryKey: ['year-staff-offerings', course.id, year.id, stage],
    queryFn: () => api.get<OfferingSync[]>(`/api/courses/${course.id}/year-staff/${year.id}/offerings`),
    enabled: stage === 'saved',
  })
  const pending = (sync.data ?? []).filter((o) => o.added.length > 0)
  const apply = useApiMutation(
    () => api.post<OfferingSync[]>(`/api/courses/${course.id}/year-staff/${year.id}/apply`, {}),
    [['offerings'], ['timetable'], ['year-staff-offerings']],
    (result) => setApplied(result),
  )

  const doSave = async () => {
    await save.mutateAsync(undefined)
    setStage('saved')
  }

  // Staff recognised from the offerings are only a starting point until saved, so saving them is a change in itself.
  const changed = useMemo(() => JSON.stringify(entries.map((e) => [e.staffId, e.isPrimary, [...e.components].sort()]).sort()) !== JSON.stringify(initial.map(fromYearStaff).map((e) => [e.staffId, e.isPrimary, [...e.components].sort()]).sort()), [entries, initial])
  // Leaving out a component the course does not have is itself a change the person confirms by pressing Save.
  const dirty = recognized || changed || excluded.length > 0

  // ── the saved stage: offer to add what the offerings are missing, or finish ──
  if (stage === 'saved') {
    const done = applied !== null
    const nothingToAdd = sync.isSuccess && pending.length === 0
    return (
      <Modal
        className="cd-modal cs-modal"
        title={<span className="cd-title"><span className="cd-title-icon" aria-hidden="true"><CheckCircle2 size={18} /></span><span className="cd-title-text">Saved for {year.label}</span></span>}
        subtitle={`${course.code} · ${course.name}`}
        onClose={onClose}
        footer={done || nothingToAdd
          ? <button className="btn btn-primary" onClick={onClose}>Done</button>
          : <>
              <button className="btn" onClick={onClose} disabled={apply.isPending}>Not now</button>
              <button className="btn btn-primary" disabled={!sync.isSuccess || pending.length === 0 || apply.isPending} onClick={() => apply.mutate(undefined)}>
                <Check size={15} aria-hidden="true" /> {apply.isPending ? 'Adding…' : 'Add missing staff to these offerings'}
              </button>
            </>}
      >
        <ErrorNotice error={apply.error ?? sync.error} />
        {sync.isLoading && <div className="cp-note cp-note-info" role="status"><Spinner /> <span>Checking this year's offerings of {course.code}…</span></div>}
        {nothingToAdd && !done && (
          <div className="cp-note cp-note-info" role="status">
            <Info size={15} />
            <span>{(sync.data ?? []).length === 0
              ? `${course.code} is not offered in any term of ${year.label} yet. When it is, the offering starts with this staff.`
              : `Every ${year.label} offering of ${course.code} already has this staff.`}</span>
          </div>
        )}
        {!done && pending.length > 0 && (
          <section className="cs-section">
            <p className="cs-hint">These offerings already exist, so they did not change when you saved. Choose whether to add the people they are missing. Nobody is removed and nobody already there is changed.</p>
            {pending.map((o) => (
              <div key={o.offeringId} className="cs-offering">
                <strong>{o.termLabel}</strong>
                <span>will add {o.added.join(', ')}</span>
                {o.differs.map((d) => <small key={d.name}>{d.name} is already there with different components; left as it is.</small>)}
                {o.skipped.map((s) => <small key={s.name}>{s.name} skipped: {s.reason}</small>)}
              </div>
            ))}
          </section>
        )}
        {done && (
          <div className="cp-note cp-note-info" role="status">
            <CheckCircle2 size={15} />
            <span>{applied!.filter((o) => o.added.length > 0).map((o) => `${o.termLabel}: added ${o.added.join(', ')}`).join('. ') || 'Nothing needed adding.'}</span>
          </div>
        )}
      </Modal>
    )
  }

  // ── the editing stage ─────────────────────────────────────────────────────
  const doctorOptions = allStaff.filter((s) => s.role === 'Doctor' && s.isActive && !taken.has(s.id))
  return (
    <Modal
      className="cd-modal cs-modal"
      title={<span className="cd-title"><span className="cd-title-icon" aria-hidden="true"><UsersRound size={18} /></span><span className="cd-title-text">Assign staff <strong>{course.code}</strong></span></span>}
      subtitle={`${course.name} · ${year.label}`}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!dirty || needsPrimary || undecided.length > 0 || save.isPending} onClick={() => void doSave().catch(() => undefined)}>
          <Check size={15} aria-hidden="true" /> {save.isPending ? 'Saving…' : 'Save'}
        </button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <p className="cs-hint cs-hint-top">
        Staff for <strong>{year.label}</strong> only. They are the starting staff for this year's offerings; other years are not affected.
      </p>

      {recognized && (
        <div className="cp-note cp-note-info" role="status">
          <Info size={15} />
          <span>
            {record!.staff.length > 0 ? 'Already filled in from the existing records: ' : 'Nothing could be settled from the existing records. '}
            {record!.terms.length > 0 ? `found on ${record!.terms.join(' and ')}. ` : ''}
            They are not saved as {year.label}'s staff until you press Save. Offerings are not changed.
          </span>
        </div>
      )}

      {(pendingLeft.length > 0 || needsPrimary || undecided.length > 0) && (
        <section className="cs-section cs-review" aria-label="Needs your review">
          <h3 className="cd-section-label">Needs your review <span className="cs-badge cs-badge-warn">{pendingLeft.length + undecided.length + (needsPrimary ? 1 : 0)}</span></h3>
          <p className="cs-hint">The existing records do not settle these, so nothing was guessed. Decide each one; a person you leave out is not added to {year.label}'s staff.</p>
          {undecided.map((u) => (
            <div key={`undecided-${u.staffId}`} className="cs-pending" role="group" aria-label={`${u.fullName} has no component on this course`}>
              <span className="cs-avatar" aria-hidden="true">{initialsOf(u.fullName)}</span>
              <span className="cs-who">
                <strong>{u.fullName}</strong>
                <small>Saved as teaching {u.excluded.map((c) => COMPONENT_LABEL[c]).join(' and ')}, which {course.code} does not have. Choose what they teach here, or remove them. Nothing changes until you press Save.</small>
              </span>
              <span className="cs-choices" role="group" aria-label={`What ${u.fullName} teaches`}>
                {taTypes.map((t) => <button key={t} type="button" className="cs-choice" aria-label={`${u.fullName} teaches ${COMPONENT_LABEL[t]}`} onClick={() => chooseTa(u.staffId, t)}>{t === 'Tutorial' ? 'Tutorial' : 'Lab'}</button>)}
                <button type="button" className="cs-choice" aria-label={`Remove ${u.fullName}`} onClick={() => removeEntry(u.staffId)}>Remove</button>
              </span>
            </div>
          ))}
          {needsPrimary && (
            <div className="cs-pending">
              <span className="cs-who"><strong>Primary Doctor</strong><small>{record?.primaryReason ?? 'Choose which Doctor is primary.'} Press the star next to a Doctor below.</small></span>
            </div>
          )}
          {pendingLeft.map((p) => {
            const member = allStaff.find((x) => x.id === p.staffId)
            const isDoctor = (member?.role ?? p.role) === 'Doctor'
            return (
              <div key={p.staffId} className="cs-pending">
                <span className="cs-avatar" aria-hidden="true">{initialsOf(p.fullName)}</span>
                <span className="cs-who">
                  <strong>{p.fullName}</strong>
                  <small>{p.reason}{p.suggested && p.suggested.length > 0 ? ` Suggested: ${p.suggested.map((c) => COMPONENT_LABEL[c]).join(' + ')}.` : ''}</small>
                </span>
                {!p.isActive && <span className="cs-flag">Inactive</span>}
                <span className="cs-choices" role="group" aria-label={`What ${p.fullName} teaches`}>
                  {isDoctor
                    ? <button type="button" className="cs-choice" onClick={() => addDoctor(p.staffId)}>Add as Doctor</button>
                    : taTypes.length === 0
                      ? <span className="cs-none">No TA component</span>
                      : taTypes.map((t) => <button key={t} type="button" className="cs-choice" aria-label={`${p.fullName} teaches ${COMPONENT_LABEL[t]}`} onClick={() => addTa(p.staffId, t)}>{t === 'Tutorial' ? 'Tutorial' : 'Lab'}</button>)}
                </span>
              </div>
            )
          })}
        </section>
      )}

      {partlyLeftOut.length > 0 && (
        <div className="cp-note cp-note-warn" role="alert">
          <AlertTriangle size={15} />
          <span>
            <strong>Not saved: {partlyLeftOut.map((p) => `${p.fullName} (${p.excluded.map((c) => COMPONENT_LABEL[c]).join(', ')})`).join('; ')}.</strong>{' '}
            {course.code} does not have {partlyLeftOut.some((p) => p.excluded.length > 1) ? 'these components' : 'this component'}, so
            {partlyLeftOut.length > 1 ? ' they are ' : ' it is '}left out when you press Save. Nothing is changed until then. To keep
            {partlyLeftOut.length > 1 ? ' them' : ' it'}, add the component to the course first.
          </span>
        </div>
      )}

      <section className="cs-section" aria-label="Doctors">
        <h3 className="cd-section-label">Doctors <span className="cs-badge">Lecture</span></h3>
        {doctors.length === 0 && <p className="cs-empty">No Doctor yet.</p>}
        {doctors.map((d) => (
          <div key={d.staffId} className="cs-row">
            <span className="cs-avatar" aria-hidden="true">{initialsOf(d.fullName)}</span>
            <span className="cs-who"><strong>{d.fullName}</strong>{d.email && <small>{d.email}</small>}</span>
            {!d.isActive && <span className="cs-flag">Inactive</span>}
            <button type="button" className={`cs-star ${d.isPrimary ? 'on' : ''}`} aria-pressed={d.isPrimary} aria-label={d.isPrimary ? `${d.fullName} is the primary Doctor` : `Make ${d.fullName} the primary Doctor`} title={d.isPrimary ? 'Primary Doctor: the default for Lectures' : 'Make primary'} onClick={() => makePrimary(d.staffId)}>
              <Star size={14} fill={d.isPrimary ? 'currentColor' : 'none'} /> {d.isPrimary ? 'Primary' : ''}
            </button>
            <button type="button" className="cs-remove" aria-label={`Remove ${d.fullName}`} title="Remove" onClick={() => removeDoctor(d.staffId)}><X size={15} /></button>
          </div>
        ))}
        <StaffCombobox options={doctorOptions} placeholder="Add a Doctor — type to search" ariaLabel="Add a Doctor" emptyText={allStaff.some((s) => s.role === 'Doctor') ? 'Every active Doctor is already added' : 'No Doctors in the staff list yet'} onPick={(s) => addDoctor(s.id)} />
      </section>

      {taTypes.length === 0 ? (
        <div className="cp-note cp-note-info" role="status">
          <Info size={15} />
          <span>{course.code} is a Lecture-only course, so it needs a Doctor and no TAs. To add TAs, give the course a Tutorial / Section or a Lab first.</span>
        </div>
      ) : taTypes.map((t) => {
        const here = tas.filter((e) => e.components.includes(t))
        const options = allStaff.filter((s) => s.role === 'TeachingAssistant' && s.isActive && !here.some((e) => e.staffId === s.id))
        return (
          <section key={t} className="cs-section" aria-label={`${COMPONENT_LABEL[t]} TAs`}>
            <h3 className="cd-section-label">{COMPONENT_LABEL[t]} TAs <span className={`cs-badge cs-badge-${t.toLowerCase()}`}>{t === 'Tutorial' ? '50 min' : '100 min'}</span></h3>
            {here.length === 0 && <p className="cs-empty">No TA for {COMPONENT_LABEL[t]} yet.</p>}
            {here.map((e) => (
              <div key={e.staffId} className="cs-row">
                <span className="cs-avatar" aria-hidden="true">{initialsOf(e.fullName)}</span>
                <span className="cs-who"><strong>{e.fullName}</strong>{e.components.length > 1 && <small>Also teaches {e.components.filter((c) => c !== t).map((c) => (courseTypes.includes(c) ? COMPONENT_LABEL[c] : `${COMPONENT_LABEL[c]} (not on this course, left out when you save)`)).join(', ')}</small>}</span>
                {!e.isActive && <span className="cs-flag">Inactive</span>}
                <button type="button" className="cs-remove" aria-label={`Remove ${e.fullName} from ${COMPONENT_LABEL[t]}`} title={`Remove from ${COMPONENT_LABEL[t]}`} onClick={() => removeTa(e.staffId, t)}><X size={15} /></button>
              </div>
            ))}
            <StaffCombobox options={options} placeholder={`Add a TA for ${COMPONENT_LABEL[t]} — type to search`} ariaLabel={`Add a TA for ${COMPONENT_LABEL[t]}`} emptyText={allStaff.some((s) => s.role === 'TeachingAssistant') ? 'Every active TA is already added' : 'No TAs in the staff list yet'} onPick={(s) => addTa(s.id, t)} />
          </section>
        )
      })}

      {entries.some((e) => !e.isActive) && (
        <div className="cp-note cp-note-warn" role="status">
          <AlertTriangle size={15} />
          <span>Inactive staff stay on the list but can't be put on new sessions (R-STF-14). Remove them, or reactivate them on the Staff page.</span>
        </div>
      )}
    </Modal>
  )
}
