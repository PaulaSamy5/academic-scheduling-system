import { useEffect, useMemo, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { AlertTriangle, ArrowRight, Check, CheckCircle2, Copy, Info } from 'lucide-react'
import { api } from '../../api/client'
import { useApiMutation } from '../../api/hooks'
import { COMPONENT_LABEL, type AcademicYear, type CopyMode, type CopyPreview, type CopyResult, type CopyRow, type YearStaff } from '../../api/types'
import { ErrorNotice, Modal, Spinner } from '../../components/ui'
import './course-staff.css'

const roleShort = (s: YearStaff) => (s.role === 'Doctor' ? (s.isPrimaryDoctor ? 'Dr ★' : 'Dr') : s.components.map((c) => COMPONENT_LABEL[c].split(' ')[0]).join('+'))

/** A few people as small chips, with the rest summarised; the full list is in the tooltip. */
function StaffChips({ staff, empty = 'none' }: { staff: YearStaff[]; empty?: string }) {
  if (staff.length === 0) return <span className="cs-none">{empty}</span>
  const shown = staff.slice(0, 3)
  return (
    <span className="cs-chips" title={staff.map((s) => `${s.fullName} (${roleShort(s)})`).join('\n')}>
      {shown.map((s) => <span key={s.staffId} className="cs-chip"><b>{roleShort(s)}</b>{s.fullName}</span>)}
      {staff.length > shown.length && <span className="cs-chip cs-chip-more">+{staff.length - shown.length}</span>}
    </span>
  )
}

const MODES: { id: CopyMode; title: string; text: (target: string) => string }[] = [
  { id: 'fill', title: 'Fill only what is missing', text: (t) => `Add the people ${t} lacks. Everyone already assigned there stays exactly as they are.` },
  { id: 'skip', title: 'Skip courses that already have staff', text: (t) => `Copy only courses with nobody assigned in ${t}. Matching and differing ones are left alone.` },
  { id: 'overwrite', title: 'Overwrite existing staff', text: (t) => `Replace ${t}'s staff with the source's for the differing courses you tick. You confirm before anything is replaced.` },
]

const nameList = (people: YearStaff[]) => people.map((p) => p.fullName).join(', ')
const roleText = (s: YearStaff) => (s.role === 'Doctor' ? (s.isPrimaryDoctor ? 'primary Doctor' : 'Doctor') : `TA · ${s.components.map((c) => COMPONENT_LABEL[c]).join(' + ')}`)

/** Whether the mode has anything to do for this row (a row that is the same, needs review, or is only kept has nothing to select). */
const actionable = (r: CopyRow, mode: CopyMode) =>
  r.status === 'new' || (r.status === 'update' && (mode === 'fill' ? !!r.afterFill : mode === 'overwrite' ? !!r.afterOverwrite : false))

/** What a row will do under the chosen mode, and the target's staff afterwards (null when it stays as it is). */
function outcome(r: CopyRow, mode: CopyMode, included: boolean): { label: string; cls: string; after: YearStaff[] | null; note?: string } {
  if (actionable(r, mode) && !included) return { label: 'Not selected', cls: 'cs-status-same', after: null }
  switch (r.status) {
    case 'new': return { label: 'Add', cls: 'cs-status-new', after: r.afterOverwrite }
    case 'same': return { label: 'Already matches', cls: 'cs-status-same', after: null }
    case 'skipped': return { label: 'Nothing to copy', cls: 'cs-status-skipped', after: null }
    case 'review': return { label: 'Needs review', cls: 'cs-status-skipped', after: null, note: r.reviewReason ?? undefined }
    default:
      if (mode === 'fill') {
        if (r.afterFill) return { label: `Add ${r.missing.length} missing`, cls: 'cs-status-new', after: r.afterFill }
        if (r.fillBlocked) return { label: 'Kept', cls: 'cs-status-skipped', after: null, note: `Not filled: ${r.fillBlocked}` }
        return { label: 'Kept', cls: 'cs-status-same', after: null, note: 'Nothing is missing; the differences stay as they are.' }
      }
      if (mode === 'overwrite') return { label: 'Overwrite', cls: 'cs-status-replace', after: r.afterOverwrite }
      return { label: 'Kept', cls: 'cs-status-same', after: null }
  }
}

/**
 * Copies one academic year's staff to another. Both years are read from what is actually stored (saved yearly staff, or what each
 * year's offerings amount to) and compared course by course: new, already matching, differing (who is missing, who differs, who is
 * extra) or needing review. The preview shows exactly what each mode would leave in the target year, and the copy writes exactly that.
 * Existing staff are only ever replaced by the Overwrite mode, for courses ticked and after an explicit confirmation. Offerings that
 * already exist are never touched, because this only sets the yearly defaults.
 */
export default function CopyAssignmentsDialog({ years, defaultTargetId, onClose }: { years: AcademicYear[]; defaultTargetId: number | undefined; onClose: () => void }) {
  const [targetId, setTargetId] = useState<number | undefined>(defaultTargetId ?? years[0]?.id)
  const [sourceId, setSourceId] = useState<number | undefined>(() => years.find((y) => y.id !== (defaultTargetId ?? years[0]?.id))?.id)
  const [mode, setMode] = useState<CopyMode>('fill')
  const [included, setIncluded] = useState<Set<number>>(new Set())
  const [ack, setAck] = useState(false)
  const [result, setResult] = useState<CopyResult | null>(null)

  const ready = sourceId !== undefined && targetId !== undefined && sourceId !== targetId
  const preview = useQuery({
    queryKey: ['copy-preview', sourceId, targetId],
    queryFn: () => api.get<CopyPreview>(`/api/course-staff/copy-preview?sourceYearId=${sourceId}&targetYearId=${targetId}`),
    enabled: ready,
    gcTime: 0,
  })
  const rows = preview.data?.rows ?? []
  const byStatus = (s: CopyRow['status']) => rows.filter((r) => r.status === s)
  const target = preview.data?.targetYearLabel ?? ''
  const source = preview.data?.sourceYearLabel ?? ''

  // Which courses are selected starts from what the mode does on its own: new courses always, missing people in fill mode, and
  // nothing that replaces existing staff until it is ticked. A new preview or another mode starts again from there.
  useEffect(() => {
    setIncluded(new Set(rows.filter((r) => actionable(r, mode) && (r.status === 'new' || mode === 'fill')).map((r) => r.courseId)))
    setAck(false)
  }, [preview.data, mode]) // eslint-disable-line react-hooks/exhaustive-deps

  const selectable = rows.filter((r) => actionable(r, mode))
  const chosen = selectable.filter((r) => included.has(r.courseId))
  const chosenReplace = mode === 'overwrite' ? chosen.filter((r) => r.status === 'update') : []
  const toCopy = chosen.length

  const copy = useApiMutation(
    () => api.post<CopyResult>('/api/course-staff/copy', {
      sourceYearId: sourceId, targetYearId: targetId, mode,
      courseIds: chosen.map((r) => r.courseId),
      acknowledgeReplace: chosenReplace.length > 0 ? ack : undefined,
    }),
    // The Course Catalogue reads these: refreshing them is what makes the Teaching staff column show the saved data at once.
    [['year-staff'], ['copy-preview'], ['year-staff-offerings']],
    (r) => setResult(r),
  )

  const toggle = (id: number) => setIncluded((prev) => { const next = new Set(prev); if (next.has(id)) next.delete(id); else next.add(id); return next })
  const allTicked = selectable.length > 0 && chosen.length === selectable.length
  const sameYears = sourceId !== undefined && sourceId === targetId
  const canCopy = ready && !preview.isLoading && !preview.isFetching && toCopy > 0 && (chosenReplace.length === 0 || ack) && !copy.isPending
  const counts = useMemo(
    () => ({ n: byStatus('new').length, s: byStatus('same').length, u: byStatus('update').length, r: byStatus('review').length, k: byStatus('skipped').length }),
    [rows], // eslint-disable-line react-hooks/exhaustive-deps
  )

  const copyLabel = copy.isPending ? 'Copying…'
    : mode === 'overwrite' && chosenReplace.length > 0 ? `Copy and overwrite ${chosenReplace.length}`
    : `Copy ${toCopy} course${toCopy === 1 ? '' : 's'}`

  return (
    <Modal
      className="cd-modal cs-modal cs-modal-wide"
      title={<span className="cd-title"><span className="cd-title-icon" aria-hidden="true"><Copy size={18} /></span><span className="cd-title-text">Copy staff assignments</span></span>}
      subtitle="Compare two academic years' Doctors and TAs, choose how to copy, and see exactly what each course ends up with."
      onClose={onClose}
      busy={copy.isPending}
      footer={result
        ? <button className="btn btn-primary" onClick={onClose}>Done</button>
        : <>
            <button className="btn" onClick={onClose} disabled={copy.isPending}>Cancel</button>
            <button className="btn btn-primary" disabled={!canCopy} onClick={() => copy.mutate(undefined)}>
              <Check size={15} aria-hidden="true" /> {copyLabel}
            </button>
          </>}
    >
      <ErrorNotice error={copy.error} />
      {result ? (
        <div className="cp-note cp-note-info" role="status">
          <CheckCircle2 size={15} />
          <div>
            <strong>Copied to {target}</strong>
            <p>
              {result.added} new course{result.added === 1 ? '' : 's'}
              {result.filled > 0 ? `, ${result.peopleAdded} missing ${result.peopleAdded === 1 ? 'person' : 'people'} added to ${result.filled} course${result.filled === 1 ? '' : 's'}` : ''}
              {result.replaced > 0 ? `, ${result.replaced} overwritten` : ''}
              {result.keptExisting > 0 ? `, ${result.keptExisting} kept as they were` : ''}
              {result.same > 0 ? `, ${result.same} already matching` : ''}
              {result.review > 0 ? `, ${result.review} not copied because the source needs review` : ''}
              {result.skipped > 0 ? `, ${result.skipped} with nothing to copy` : ''}.
              Offerings that already exist were not changed.
            </p>
          </div>
        </div>
      ) : (
        <>
          <div className="cs-years">
            <label className="cs-year"><span>From</span>
              <select className="select" value={sourceId ?? ''} onChange={(e) => setSourceId(Number(e.target.value))} aria-label="Copy from academic year">
                {years.map((y) => <option key={y.id} value={y.id}>{y.label}</option>)}
              </select>
            </label>
            <ArrowRight size={18} className="cs-arrow" aria-hidden="true" />
            <label className="cs-year"><span>To</span>
              <select className="select" value={targetId ?? ''} onChange={(e) => setTargetId(Number(e.target.value))} aria-label="Copy to academic year">
                {years.map((y) => <option key={y.id} value={y.id}>{y.label}</option>)}
              </select>
            </label>
          </div>

          {sameYears && <div className="cp-note cp-note-warn" role="alert"><AlertTriangle size={15} /><span>Choose two different academic years.</span></div>}
          {ready && preview.isLoading && <div className="cp-note cp-note-info" role="status"><Spinner /> <span>Comparing the two years…</span></div>}
          <ErrorNotice error={preview.error} />

          {ready && preview.data && rows.length === 0 && (
            <div className="cp-note cp-note-info" role="status"><Info size={15} /><span>{source} has no staff assignments to copy yet.</span></div>
          )}

          {rows.length > 0 && (
            <>
              <p className="cs-summary" aria-live="polite">
                <span className="cs-status cs-status-new">{counts.n} new</span>
                <span className="cs-status cs-status-same">{counts.s} already matching</span>
                <span className="cs-status cs-status-replace">{counts.u} differ</span>
                {counts.r > 0 && <span className="cs-status cs-status-skipped">{counts.r} need review</span>}
                {counts.k > 0 && <span className="cs-status cs-status-skipped">{counts.k} nothing to copy</span>}
              </p>

              <fieldset className="cs-modes">
                <legend className="cd-section-label">How should existing staff in {target} be treated?</legend>
                {MODES.map((m) => (
                  <label key={m.id} className={`cs-mode ${mode === m.id ? 'on' : ''}`}>
                    <input type="radio" name="copy-mode" value={m.id} checked={mode === m.id} onChange={() => setMode(m.id)} />
                    <span><strong>{m.title}</strong><small>{m.text(target)}</small></span>
                  </label>
                ))}
              </fieldset>

              {mode === 'overwrite' && chosenReplace.length > 0 && (
                <div className="cp-note cp-note-warn" role="alert">
                  <AlertTriangle size={15} />
                  <div>
                    <strong>{chosenReplace.length} course{chosenReplace.length === 1 ? '' : 's'} will lose the staff {target} has now</strong>
                    <p>Their {target} staff becomes exactly {source}'s. Only the yearly defaults change: offerings that already exist are not touched.</p>
                    <label className="cp-ack"><input type="checkbox" checked={ack} onChange={(e) => setAck(e.target.checked)} /><span>I understand {chosenReplace.length} course{chosenReplace.length === 1 ? '' : 's'} will be overwritten</span></label>
                  </div>
                </div>
              )}

              <div className="cs-table-wrap">
                <table className="cs-table">
                  <thead>
                    <tr>
                      <th className="cs-c-replace">
                        {selectable.length > 0 && <input type="checkbox" aria-label="Select every course that can be copied" checked={allTicked} onChange={() => setIncluded(allTicked ? new Set() : new Set(selectable.map((r) => r.courseId)))} />}
                      </th>
                      <th>Course</th>
                      <th>{source}</th>
                      <th>{target} now</th>
                      <th className="cs-c-after">{target} after copy</th>
                    </tr>
                  </thead>
                  <tbody>
                    {rows.map((r) => {
                      const ticked = included.has(r.courseId)
                      const out = outcome(r, mode, ticked)
                      return (
                        <tr key={r.courseId} className={`cs-row-${r.status} ${out.after ? '' : 'cs-kept'}`} data-course={r.courseCode} data-status={r.status}>
                          <td className="cs-c-replace">
                            {actionable(r, mode) && <input type="checkbox" aria-label={r.status === 'update' && mode === 'overwrite' ? `Overwrite the ${target} staff of ${r.courseCode}` : `Copy ${r.courseCode}`} checked={ticked} onChange={() => toggle(r.courseId)} />}
                          </td>
                          <td><span className="cs-code">{r.courseCode}</span><span className="cs-cname" title={r.courseName}>{r.courseName}</span></td>
                          <td>
                            <StaffChips staff={r.source} empty={r.status === 'review' ? 'needs review' : 'none'} />
                            {r.skipped.length > 0 && <small className="cs-skip" title={r.skipped.map((s) => `${s.name}: ${s.reason}`).join('\n')}>{r.skipped.length} left out</small>}
                          </td>
                          <td>
                            <StaffChips staff={r.target} />
                            {r.targetPending.length > 0 && <small className="cs-skip" title={r.targetPending.map((p) => `${p.fullName}: ${p.reason}`).join('\n')}>{r.targetPending.length} to review</small>}
                            {r.status === 'update' && (
                              <span className="cs-detail">
                                {r.missing.length > 0 && <small title={nameList(r.missing)}><b>Missing:</b> {nameList(r.missing)}</small>}
                                {r.differs.map((d) => <small key={d.source.staffId} title={`${d.source.fullName}: ${roleText(d.source)} in ${source}, ${roleText(d.target)} in ${target}`}><b>Differs:</b> {d.source.fullName} ({roleText(d.target)} → {roleText(d.source)})</small>)}
                                {r.extra.length > 0 && <small title={nameList(r.extra)}><b>Only in {target}:</b> {nameList(r.extra)}</small>}
                              </span>
                            )}
                          </td>
                          <td className="cs-c-after">
                            <span className={`cs-status ${out.cls}`}>{out.label}</span>
                            {out.after && <StaffChips staff={out.after} />}
                            {out.note && <small className={out.cls === 'cs-status-skipped' ? 'cs-skip' : 'cs-note'} title={out.note}>{out.note}</small>}
                          </td>
                        </tr>
                      )
                    })}
                  </tbody>
                </table>
              </div>
            </>
          )}
        </>
      )}
    </Modal>
  )
}
