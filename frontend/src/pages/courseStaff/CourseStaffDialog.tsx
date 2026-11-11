import { Fragment, useMemo, useState } from 'react'
import { AlertTriangle, Check, CheckCircle2, Info, Star, UsersRound, X } from 'lucide-react'
import { api } from '../../api/client'
import { useQueries } from '@tanstack/react-query'
import { keys, useApiMutation, useGroups, usePrograms, useSections, useStaff, useYears } from '../../api/hooks'
import { COMPONENT_LABEL, typesOffered, type Course, type CourseYearStaff, type Group, type Offering, type SaveToTermResult, type SessionType, type StaffRole, type Term, type YearStaff } from '../../api/types'
import StaffCombobox, { initialsOf } from '../../components/StaffCombobox'
import { ErrorNotice, Modal } from '../../components/ui'
import { chooseComponent, excludedComponents, needingDecision, partlyExcluded, supportedComponents, toSavePayload } from './staffComponents'
import { addDoctorEntry, hasNoPrimary, removeDoctorEntry, togglePrimary } from './primaryDoctor'
import { summariseSave } from './reuseTerms'
import GroupLinkEditor from './GroupLinkEditor'
import { addGroups, addTaGroups, groupsOf, linkSignature, removeGroup, scopeToAudience } from './groupLinks'
import './course-staff.css'

interface Entry {
  staffId: number
  fullName: string
  email: string | null
  role: StaffRole
  isActive: boolean
  isPrimary: boolean
  components: SessionType[]
  /** The Groups this person is responsible for (R-STF-19): a TA one, a Doctor any number. */
  groupIds: number[]
}

const fromYearStaff = (s: YearStaff): Entry => ({ staffId: s.staffId, fullName: s.fullName, email: s.email, role: s.role, isActive: s.isActive, isPrimary: s.isPrimaryDoctor, components: s.components, groupIds: s.groupIds ?? [] })

/**
 * Who teaches one course in one academic year (R-STF-18): Doctors for the Lecture and TAs for each Tutorial / Section and Lab the
 * course has, so only the sections that apply are shown. It is saved as the year's defaults, and in the same save whoever the course's
 * offering in the selected term is missing is added to it: there is no second step to confirm. Other terms are not changed, a new
 * offering still starts with the yearly staff, and nobody is ever removed from an offering from here.
 */
export default function CourseStaffDialog({ course, year, term, record, onClose }: {
  course: Course
  year: { id: number; label: string }
  /** The term being worked in, when it belongs to this year. Its offering of the course receives the missing staff on Save. */
  term?: Term
  /** What is stored for this course and year: saved yearly staff, or what its existing offerings amount to (not saved yet). */
  record: CourseYearStaff | undefined
  onClose: () => void
}) {
  const { data: allStaff = [] } = useStaff()
  const { data: yearGroups = [] } = useGroups(year.id)
  const { data: programs = [] } = usePrograms()
  const { data: sections = [] } = useSections(year.id)
  // The course is only for its own audience, so the Group picker offers that audience's groups and skips the questions it answers. The
  // audience is read from the course's offerings in every term of this year (the yearly staff covers all of them).
  const { data: years = [] } = useYears()
  const termIds = years.find((y) => y.id === year.id)?.terms.map((t) => t.id) ?? (term ? [term.id] : [])
  const offeringQueries = useQueries({ queries: termIds.map((id) => ({ queryKey: keys.offerings(id), queryFn: () => api.get<Offering[]>(`/api/terms/${id}/offerings`) })) })
  const courseAudiences = offeringQueries.flatMap((q) => (q.data ?? []).filter((o) => o.courseId === course.id).flatMap((o) => o.audiences))
  const audienceKey = JSON.stringify(courseAudiences.map((a) => [a.programId, a.level, a.sectionId, a.specializationId]))
  const { data: audienceData, scoped } = useMemo(() => scopeToAudience({ programs, sections, groups: yearGroups }, courseAudiences), [programs, sections, yearGroups, audienceKey]) // eslint-disable-line react-hooks/exhaustive-deps
  const scopeNote = scoped
    ? `Showing only the groups ${course.code} is offered to.`
    : `${course.code} is not offered in ${year.label} yet, so every group of the year is shown. Set its audience under Courses & teaching.`
  // Why the last Group choice for a person was refused (another TA already has it), shown under that person.
  const [linkNotice, setLinkNotice] = useState<{ staffId: number; text: string } | null>(null)
  const initial = useMemo(() => record?.staff ?? [], [record])
  const recognized = record?.source === 'recognized'
  const [entries, setEntries] = useState<Entry[]>(() => initial.map(fromYearStaff))
  const [stage, setStage] = useState<'edit' | 'saved'>('edit')
  const [result, setResult] = useState<SaveToTermResult | null>(null)

  const courseTypes = typesOffered(course)
  const taTypes = courseTypes.filter((t): t is 'Tutorial' | 'Lab' => t !== 'Lecture')
  const taken = new Set(entries.map((e) => e.staffId))

  const doctors = entries.filter((e) => e.role === 'Doctor')
  const tas = entries.filter((e) => e.role === 'TeachingAssistant')

  // People the existing records identify but do not settle (never guessed): shown until the person decides what they teach.
  const pendingLeft = (record?.pending ?? []).filter((p) => !taken.has(p.staffId))
  // The primary Doctor is optional. The one thing left to settle is when the existing records name different primaries.
  const primaryConflict = !!record?.primaryCandidates && !doctors.some((d) => d.isPrimary)
  // Who was primary before they were removed here: "no primary chosen" and "the primary was taken off" are different things to say.
  const [removedPrimary, setRemovedPrimary] = useState<string | null>(null)

  // A TA can be saved with a component the course no longer has. It is never sent (the server would refuse it) and never dropped
  // quietly: a person who keeps another component gets a warning, and a person left with nothing must be given one (or removed).
  const excluded = excludedComponents(entries, courseTypes)
  const undecided = needingDecision(excluded)
  const partlyLeftOut = partlyExcluded(excluded)

  // ── editing the list ────────────────────────────────────────────────────
  const addDoctor = (id: number) => {
    const s = allStaff.find((x) => x.id === id)
    if (!s) return
    // A Doctor is never made primary for the person, not even the first one: only the star does that.
    setEntries((prev) => addDoctorEntry(prev, { staffId: s.id, fullName: s.fullName, email: s.email, role: s.role, isActive: s.isActive, isPrimary: false, components: ['Lecture'], groupIds: [] }))
  }
  const removeDoctor = (staffId: number) => {
    const { entries: next, removedPrimary: gone } = removeDoctorEntry(entries, staffId)
    setEntries(next)
    if (gone) setRemovedPrimary(gone.fullName)
  }
  const makePrimary = (staffId: number) => {
    setEntries((prev) => togglePrimary(prev, staffId))
    setRemovedPrimary(null)
  }
  const addTa = (id: number, type: SessionType) => {
    const s = allStaff.find((x) => x.id === id)
    if (!s) return
    setEntries((prev) => prev.some((e) => e.staffId === id)
      ? prev.map((e) => (e.staffId === id && !e.components.includes(type) ? { ...e, components: [...e.components, type] } : e))
      : [...prev, { staffId: s.id, fullName: s.fullName, email: s.email, role: s.role, isActive: s.isActive, isPrimary: false, components: [type], groupIds: [] }])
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

  // ── the Groups each teacher is responsible for (R-STF-19) ───────────────
  const pickTaGroups = (staffId: number, groups: Group[]) => {
    const { entries: next, refused } = addTaGroups(entries, staffId, groups.map((g) => g.id))
    setEntries(next)
    if (refused.length === 0) { setLinkNotice(null); return }
    const names = refused.map((id) => yearGroups.find((g) => g.id === id)?.displayName ?? `#${id}`)
    const holder = entries.find((e) => e.staffId !== staffId && e.role === 'TeachingAssistant' && e.groupIds.includes(refused[0]))
    setLinkNotice({ staffId, text: `${names.join(', ')} already ${names.length === 1 ? 'has' : 'have'} a TA${holder ? ` (${holder.fullName})` : ''}, so ${names.length === 1 ? 'it was' : 'they were'} not added. A group has one TA for each of Tutorial and Lab.` })
  }
  const pickDoctorGroups = (staffId: number, groups: Group[]) => { setLinkNotice(null); setEntries((prev) => addGroups(prev, staffId, groups.map((g) => g.id))) }
  const dropGroup = (staffId: number, group: Group) => { setLinkNotice(null); setEntries((prev) => removeGroup(prev, staffId, group.id)) }

  // ── saving ──────────────────────────────────────────────────────────────
  const save = useApiMutation(
    // Only components the course offers are sent; nothing is written until Save is pressed. With a term selected, the same request
    // adds the missing people to that term's offering (one transaction), so the person is never asked to add the same people twice.
    async (): Promise<SaveToTermResult> => {
      const body = toSavePayload(entries, courseTypes)
      if (term) return api.put<SaveToTermResult>(`/api/courses/${course.id}/year-staff/${year.id}/save-to-term/${term.id}`, body)
      return { staff: await api.put<YearStaff[]>(`/api/courses/${course.id}/year-staff/${year.id}`, body), termLabel: '', offerings: [] }
    },
    [keys.yearStaff(year.id), ['offerings'], ['timetable'], ['staff-reuse']],
    (saved) => setResult(saved),
    // The confirmation is built from the save's own response, so it does not wait for the lists behind the dialog to reload.
    { refreshInBackground: true },
  )

  const doSave = async () => {
    await save.mutateAsync(undefined)
    setStage('saved')
  }
  const filled = (result?.offerings ?? []).filter((o) => (o.sessionsFilled ?? 0) > 0)
  const leftTba = (result?.offerings ?? []).flatMap((o) => o.sessionsLeftTba ?? [])
  const summary = result && term ? summariseSave(course.code, term.label, result.offerings.map((o) => ({ ...o, differs: o.differs, skipped: o.skipped }))) : null

  // Staff recognised from the offerings are only a starting point until saved, so saving them is a change in itself.
  const changed = useMemo(
    () => JSON.stringify(entries.map((e) => [e.staffId, e.isPrimary, [...e.components].sort()]).sort()) !== JSON.stringify(initial.map(fromYearStaff).map((e) => [e.staffId, e.isPrimary, [...e.components].sort()]).sort())
      || linkSignature(entries) !== linkSignature(initial.map(fromYearStaff)),
    [entries, initial],
  )
  // Leaving out a component the course does not have is itself a change the person confirms by pressing Save.
  const dirty = recognized || changed || excluded.length > 0

  // ── the saved stage: what the save did to the selected term's offering ──
  if (stage === 'saved') {
    return (
      <Modal
        className="cd-modal cs-modal"
        title={<span className="cd-title"><span className="cd-title-icon" aria-hidden="true"><CheckCircle2 size={18} /></span><span className="cd-title-text">Saved for {year.label}</span></span>}
        subtitle={`${course.code} · ${course.name}`}
        onClose={onClose}
        footer={<button className="btn btn-primary" onClick={onClose}>Done</button>}
      >
        {summary
          ? (
            <div className={`cp-note ${summary.tone === 'warn' ? 'cp-note-warn' : 'cp-note-info'}`} role="status">
              {summary.tone === 'warn' ? <AlertTriangle size={15} /> : <CheckCircle2 size={15} />}
              <span>{summary.lines.map((line) => <span key={line} style={{ display: 'block' }}>{line}</span>)}</span>
            </div>
          )
          : (
            <div className="cp-note cp-note-info" role="status">
              <Info size={15} />
              <span>The staff are saved for {year.label}. A new offering of {course.code} starts with them.</span>
            </div>
          )}
        {filled.length > 0 && (
          <div className="cp-note cp-note-info" role="status">
            <CheckCircle2 size={15} />
            <span>{filled.reduce((n, o) => n + (o.sessionsFilled ?? 0), 0)} session(s) that had no staff now have the teacher responsible for their group.</span>
          </div>
        )}
        {leftTba.length > 0 && (
          <div className="cp-note cp-note-warn" role="status">
            <AlertTriangle size={15} />
            <span>{leftTba.length} session(s) stayed without staff, because adding the teacher would break a rule: {leftTba.slice(0, 3).join(' · ')}{leftTba.length > 3 ? ` · and ${leftTba.length - 3} more` : ''}</span>
          </div>
        )}
        <p className="cs-hint">Other terms and the people already on an offering are not changed.</p>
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
      dirty={changed || excluded.length > 0}
      busy={save.isPending}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!dirty || undecided.length > 0 || save.isPending} onClick={() => void doSave().catch(() => undefined)}>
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

      {(pendingLeft.length > 0 || primaryConflict || undecided.length > 0) && (
        <section className="cs-section cs-review" aria-label="Needs your review">
          <h3 className="cd-section-label">Needs your review <span className="cs-badge cs-badge-warn">{pendingLeft.length + undecided.length + (primaryConflict ? 1 : 0)}</span></h3>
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
          {primaryConflict && (
            <div className="cs-pending">
              <span className="cs-who"><strong>Primary Doctor</strong><small>{record?.primaryReason ?? 'The records name different primary Doctors.'} Press the star next to a Doctor below to choose one, or save with none: a primary Doctor is optional.</small></span>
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
        {doctors.length > 1 && <p className="cs-hint">Several Doctors can share the course. Marking one primary (the star) is optional; with none marked, the scheduler picks the Doctor for each Lecture.</p>}
        {doctors.length === 0 && <p className="cs-empty">No Doctor yet.</p>}
        {removedPrimary && hasNoPrimary(entries) && (
          <p className="cs-hint" role="status">{removedPrimary} was the primary Doctor and was removed. No Doctor is primary now; no one is chosen in their place.</p>
        )}
        {doctors.map((d) => (
          <Fragment key={d.staffId}>
          <div className="cs-row">
            <span className="cs-avatar" aria-hidden="true">{initialsOf(d.fullName)}</span>
            <span className="cs-who"><strong>{d.fullName}</strong>{d.email && <small>{d.email}</small>}</span>
            {!d.isActive && <span className="cs-flag">Inactive</span>}
            <button type="button" className={`cs-star ${d.isPrimary ? 'on' : ''}`} aria-pressed={d.isPrimary} aria-label={d.isPrimary ? `${d.fullName} is the primary Doctor. Press to clear` : `Make ${d.fullName} the primary Doctor`} title={d.isPrimary ? 'Primary Doctor: the default for Lectures. Press to clear.' : 'Make primary (optional)'} onClick={() => makePrimary(d.staffId)}>
              <Star size={14} fill={d.isPrimary ? 'currentColor' : 'none'} /> {d.isPrimary ? 'Primary' : ''}
            </button>
            <button type="button" className="cs-remove" aria-label={`Remove ${d.fullName}`} title="Remove" onClick={() => removeDoctor(d.staffId)}><X size={15} /></button>
          </div>
          <GroupLinkEditor
            data={audienceData} scopeNote={scopeNote} single={false} who={d.fullName} chosen={groupsOf(d.groupIds, yearGroups)}
            notice={linkNotice?.staffId === d.staffId ? linkNotice.text : null}
            onPick={(g) => pickDoctorGroups(d.staffId, [g])} onPickMany={(gs) => pickDoctorGroups(d.staffId, gs)} onRemove={(g) => dropGroup(d.staffId, g)}
          />
          </Fragment>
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
              <Fragment key={e.staffId}>
              <div className="cs-row">
                <span className="cs-avatar" aria-hidden="true">{initialsOf(e.fullName)}</span>
                <span className="cs-who"><strong>{e.fullName}</strong>{e.components.length > 1 && <small>Also teaches {e.components.filter((c) => c !== t).map((c) => (courseTypes.includes(c) ? COMPONENT_LABEL[c] : `${COMPONENT_LABEL[c]} (not on this course, left out when you save)`)).join(', ')}</small>}</span>
                {!e.isActive && <span className="cs-flag">Inactive</span>}
                <button type="button" className="cs-remove" aria-label={`Remove ${e.fullName} from ${COMPONENT_LABEL[t]}`} title={`Remove from ${COMPONENT_LABEL[t]}`} onClick={() => removeTa(e.staffId, t)}><X size={15} /></button>
              </div>
              {taTypes.find((x) => e.components.includes(x)) === t && (
                <GroupLinkEditor
                  data={audienceData} scopeNote={scopeNote} single={false} who={e.fullName} chosen={groupsOf(e.groupIds, yearGroups)}
                  notice={linkNotice?.staffId === e.staffId ? linkNotice.text : null}
                  onPick={(g) => pickTaGroups(e.staffId, [g])} onPickMany={(gs) => pickTaGroups(e.staffId, gs)} onRemove={(g) => dropGroup(e.staffId, g)}
                />
              )}
              </Fragment>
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
