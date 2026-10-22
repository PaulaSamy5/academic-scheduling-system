import { useMemo, useState } from 'react'
import { AlertTriangle, Check, CheckCircle2, History, Info } from 'lucide-react'
import { api } from '../../api/client'
import { useApiMutation, useStaffReusePreview } from '../../api/hooks'
import type { ReuseResult, ReuseRow, Term } from '../../api/types'
import { ErrorNotice, Modal, Spinner } from '../../components/ui'
import { useTermSelection } from '../../state/TermContext'
import { defaultReuseSource, earlierTerms, personText } from './reuseTerms'
import './course-staff.css'

/** Everything a reuse changes is on the offerings and the timetable's cards; the yearly staff are never touched by it. */
const AFTER_REUSE = [['offerings'], ['timetable'], ['staff-reuse'], ['year-staff']] as const

const READY: ReuseRow['status'][] = ['new']

/**
 * "Reuse staff assignments from the previous term?" for the term being worked in. It only appears when there is something to offer:
 * an earlier term whose offerings of the same courses had staff the selected term's offerings are missing. Nothing is copied until the
 * person reviews and confirms; closing the review changes nothing.
 */
export function ReuseStaffBanner({ term }: { term: Term }) {
  const { years } = useTermSelection()
  const source = defaultReuseSource(term, years)
  const { data } = useStaffReusePreview(term.id, source?.id)
  const [open, setOpen] = useState(false)
  if (!source) return null
  const ready = data?.rows.filter((r) => READY.includes(r.status)) ?? []

  // The review stays mounted while it is open even when nothing is left to offer: reusing the last course empties the banner, and
  // that must not take the report of what was just added away with it.
  return (
    <>
      {data && ready.length > 0 && (
        <div className="cp-note cp-note-info cs-reuse-banner" role="status">
          <History size={15} aria-hidden="true" />
          <span>
            <strong>Reuse staff assignments from the previous term?</strong> {data.sourceTermLabel} had staff that {term.label} is still
            missing for {ready.length} course{ready.length === 1 ? '' : 's'}. Nothing is copied unless you choose to.
          </span>
          <button className="btn btn-sm" onClick={() => setOpen(true)}>Review and reuse…</button>
        </div>
      )}
      {open && <ReuseStaffDialog term={term} defaultSourceId={source.id} onClose={() => setOpen(false)} />}
    </>
  )
}

/**
 * Reviews, course by course, what reusing an earlier term's staff would add, and what cannot be matched safely and why. Only missing
 * people are added, only to the selected term's existing offerings, and only for the courses ticked. Nobody is removed or changed.
 */
export function ReuseStaffDialog({ term, defaultSourceId, onClose }: { term: Term; defaultSourceId: number; onClose: () => void }) {
  const { years } = useTermSelection()
  const sources = useMemo(() => earlierTerms(term, years), [term, years])
  const [sourceId, setSourceId] = useState(defaultSourceId)
  const [unticked, setUnticked] = useState<ReadonlySet<number>>(new Set())
  const [result, setResult] = useState<ReuseResult | null>(null)
  const { data, isLoading, error } = useStaffReusePreview(term.id, sourceId)

  const rows = data?.rows ?? []
  const ready = rows.filter((r) => r.status === 'new')
  const chosen = ready.filter((r) => !unticked.has(r.courseId))
  const attention = rows.filter((r) => r.status === 'skipped' || r.skipped.length > 0 || r.differs.length > 0)
  const notMatched = rows.filter((r) => ['noSource', 'noStaff', 'differentAudience', 'notOffered'].includes(r.status))
  const sameCount = rows.filter((r) => r.status === 'same').length
  const addCount = chosen.reduce((n, r) => n + r.toAdd.length, 0)

  const apply = useApiMutation(
    () => api.post<ReuseResult>(`/api/terms/${term.id}/staff-reuse`, { sourceTermId: sourceId, courses: chosen.map((r) => ({ courseId: r.courseId, planCode: r.planCode })) }),
    AFTER_REUSE,
    (res) => setResult(res),
    { refreshInBackground: true },   // the report is the server's response; the lists reload behind it
  )

  const toggle = (courseId: number) => setUnticked((prev) => {
    const next = new Set(prev)
    if (!next.delete(courseId)) next.add(courseId)
    return next
  })

  if (result) {
    return (
      <Modal
        className="cd-modal cs-modal"
        title={<span className="cd-title"><span className="cd-title-icon" aria-hidden="true"><CheckCircle2 size={18} /></span><span className="cd-title-text">Staff reused for {result.targetTermLabel}</span></span>}
        subtitle={`From ${result.sourceTermLabel}`}
        onClose={onClose}
        footer={<button className="btn btn-primary" onClick={onClose}>Done</button>}
      >
        {result.applied.map((a) => (
          <div key={a.courseId} className="cs-reuse-row">
            <div className="cs-who">
              <strong>{a.courseCode}</strong>
              <small>{a.added.length > 0 ? `Added: ${a.added.join(', ')}` : 'Nothing was added'}</small>
              {a.skipped.map((s) => <small key={s.name}>{s.name} was not added: {s.reason}.</small>)}
            </div>
          </div>
        ))}
        <p className="cs-hint">Only missing people were added. Everyone already on an offering, the yearly staff and other terms are unchanged.</p>
      </Modal>
    )
  }

  return (
    <Modal
      className="cd-modal cs-modal cs-reuse-modal"
      title={<span className="cd-title"><span className="cd-title-icon" aria-hidden="true"><History size={18} /></span><span className="cd-title-text">Reuse staff for {term.label}</span></span>}
      subtitle="Copy an earlier term's teaching staff onto this term's offerings"
      onClose={onClose}
      busy={apply.isPending}
      footer={<>
        <button className="btn" onClick={onClose} disabled={apply.isPending}>Cancel</button>
        <button className="btn btn-primary" disabled={chosen.length === 0 || apply.isPending} onClick={() => apply.mutate(undefined)}>
          <Check size={15} aria-hidden="true" /> {apply.isPending ? 'Adding…' : `Add ${addCount} assignment${addCount === 1 ? '' : 's'} to ${chosen.length} course${chosen.length === 1 ? '' : 's'}`}
        </button>
      </>}
    >
      <ErrorNotice error={error ?? apply.error} />
      <label className="cs-reuse-source">
        <span>Reuse staff from</span>
        <select className="select" value={sourceId} onChange={(e) => { setSourceId(Number(e.target.value)); setUnticked(new Set()) }} aria-label="Term to reuse staff from">
          {sources.map((t) => <option key={t.id} value={t.id}>{t.label}</option>)}
        </select>
      </label>
      <p className="cs-hint">
        Courses are matched by the course itself and only when they are for the same students. Only people a course is missing are added;
        everyone already assigned, the yearly staff and other terms are left exactly as they are. Cancel leaves everything unchanged.
      </p>

      {isLoading && <div className="cp-note cp-note-info" role="status"><Spinner /> <span>Comparing {term.label} with the earlier term…</span></div>}

      {data && (
        <>
          <section className="cs-section" aria-label="Will be added">
            <h3 className="cd-section-label">Will be added <span className="cs-badge">{ready.length}</span></h3>
            {ready.length === 0 && <p className="cs-empty">Nothing to add: every matched course already has the staff {data.sourceTermLabel} had.</p>}
            {ready.map((r) => (
              <label key={r.courseId} className="cs-reuse-row">
                <input type="checkbox" checked={!unticked.has(r.courseId)} onChange={() => toggle(r.courseId)} aria-label={`Reuse staff for ${r.courseCode}`} />
                <span className="cs-who">
                  <strong>{r.courseCode} <small>{r.courseName}</small></strong>
                  <span className="cs-reuse-people">{r.toAdd.map((p) => <span key={p.staffId} className="cs-chip">{personText(p)}</span>)}</span>
                  {r.skipped.map((s) => <small key={s.name} className="cs-reuse-note">{s.name} will not be added: {s.reason}.</small>)}
                </span>
              </label>
            ))}
          </section>

          {attention.length > 0 && (
            <section className="cs-section" aria-label="Needs attention">
              <h3 className="cd-section-label">Needs attention <span className="cs-badge cs-badge-warn">{attention.length}</span></h3>
              {attention.map((r) => (
                <div key={r.courseId} className="cs-reuse-row cs-reuse-attention">
                  <AlertTriangle size={15} aria-hidden="true" />
                  <span className="cs-who">
                    <strong>{r.courseCode} <small>{r.courseName}</small></strong>
                    {r.skipped.map((s) => <small key={s.name}>{s.name} not added: {s.reason}.</small>)}
                    {r.differs.map((d) => <small key={d.name}>{d.name} is already on this term with different components; left as it is.</small>)}
                  </span>
                </div>
              ))}
            </section>
          )}

          {notMatched.length > 0 && (
            <details className="cs-section cs-reuse-unmatched">
              <summary className="cd-section-label">Not matched safely, so skipped <span className="cs-badge cs-badge-warn">{notMatched.length}</span></summary>
              {notMatched.map((r) => (
                <div key={`${r.courseId}-${r.status}`} className="cs-reuse-row">
                  <Info size={15} aria-hidden="true" />
                  <span className="cs-who"><strong>{r.courseCode} <small>{r.courseName}</small></strong><small>{r.reason}</small></span>
                </div>
              ))}
            </details>
          )}

          {sameCount > 0 && <p className="cs-hint">{sameCount} course{sameCount === 1 ? '' : 's'} already {sameCount === 1 ? 'has' : 'have'} everything {data.sourceTermLabel} had.</p>}
        </>
      )}
    </Modal>
  )
}

/**
 * The same offer for one course, inside its Teaching Team: "Reuse staff assignments from the previous term?". It is shown only when the
 * earlier term's offering of this course had people this one is missing, and nothing is added until the person presses the button.
 */
export function ReuseOfferingNotice({ term, courseId, courseCode }: { term: Term; courseId: number; courseCode: string }) {
  const { years } = useTermSelection()
  const source = defaultReuseSource(term, years)
  const { data } = useStaffReusePreview(term.id, source?.id, courseId)
  const [result, setResult] = useState<ReuseResult | null>(null)
  const row = data?.rows.find((r) => r.courseId === courseId)

  const apply = useApiMutation(
    () => api.post<ReuseResult>(`/api/terms/${term.id}/staff-reuse`, { sourceTermId: source!.id, courses: [{ courseId, planCode: row!.planCode }] }),
    AFTER_REUSE,
    (res) => setResult(res),
    { refreshInBackground: true },
  )

  if (result) {
    const a = result.applied[0]
    return (
      <div className="cp-note cp-note-info" role="status">
        <CheckCircle2 size={15} />
        <span>
          {a && a.added.length > 0 ? `Added from ${result.sourceTermLabel}: ${a.added.join(', ')}.` : 'Nothing needed adding.'}
          {a?.skipped.map((s) => ` ${s.name} was not added: ${s.reason}.`)}
        </span>
      </div>
    )
  }

  if (!source || !data || !row) return null
  if (row.status === 'new') {
    return (
      <div className="cp-note cp-note-info cs-reuse-banner" role="status">
        <History size={15} aria-hidden="true" />
        <span>
          <strong>Reuse staff assignments from the previous term?</strong> {data.sourceTermLabel} had {row.toAdd.map(personText).join(', ')} on {courseCode}. Only
          people missing here are added; nobody already assigned is changed.
          {row.skipped.map((s) => ` ${s.name} will not be added: ${s.reason}.`)}
        </span>
        <button className="btn btn-sm" disabled={apply.isPending} onClick={() => apply.mutate(undefined)}>{apply.isPending ? 'Adding…' : 'Reuse'}</button>
        {apply.error && <ErrorNotice error={apply.error} />}
      </div>
    )
  }

  if (row.status === 'differentAudience' || row.status === 'skipped') {
    return (
      <div className="cp-note cp-note-warn" role="status">
        <AlertTriangle size={15} />
        <span>
          {row.status === 'differentAudience'
            ? row.reason
            : `Staff from ${data.sourceTermLabel} cannot be reused for ${courseCode}: ${row.skipped.map((s) => `${s.name} (${s.reason})`).join('; ')}.`}
        </span>
      </div>
    )
  }

  return null
}
