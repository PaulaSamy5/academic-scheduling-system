import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Check, CircleAlert, FileQuestion, Info, Link2, Minus, Plus, Scissors, Trash2 } from 'lucide-react'
import { ApiError, errorMessage } from '../../../api/client'
import { groupShortName } from '../../../api/cardModel'
import { keys, lectureSplitApi } from '../../../api/hooks'
import {
  FIT_TEXT, buildSaveRequest, canSave, coverage, draftsFromPlan, isDirty, newDraft, ownerIndex, reviewComplete, toBatchInputs,
  type DraftBatch, type ReviewChoices,
} from '../../../api/lectureSplit'
import { levelLabel, type LectureSplitPlan, type LectureSplitPreview, type LectureSplitProblem, type LectureSplitSummary } from '../../../api/types'
import { Modal, Spinner } from '../../../components/ui'
import { useToast } from '../../../components/toast'
import BatchEditor, { sessionLine } from './BatchEditor'
import ImpactReview from './ImpactReview'
import './lecture-split.css'

export interface SplitCourse {
  offeringId: number
  courseCode: string
  courseName: string
}

type Step =
  | { kind: 'edit' }
  | { kind: 'review'; mode: 'save' | 'remove'; preview: LectureSplitPreview; stale: boolean }

const NO_CHOICES: ReviewChoices = { resolutions: {}, links: {}, acknowledged: false }
const MAX_LECTURES = 12

const problemOf = (e: unknown): LectureSplitProblem | null =>
  e instanceof ApiError && e.details && typeof e.details === 'object' && 'code' in (e.details as object) ? (e.details as LectureSplitProblem) : null

/**
 * Lecture Splitting: the administrator divides one course's lecture audience (for the Timetable's program and level) into lectures by
 * hand, and schedules each one separately. Nothing is decided for them: groups are in a lecture only because they put them there.
 * Saving previews the effect on scheduled sessions first, asks for explicit confirmation where a session would differ from its plan or
 * lose its lecture, and the server re-checks all of it (version and impact hash) when it saves.
 */
export default function LectureSplitDialog({
  termId, termLabel, programId, programName, level, courses, plans, initialOfferingId, onClose,
}: {
  termId: number
  termLabel: string
  programId: number
  programName: string
  level: number
  /** The courses whose audience reaches this program and level. */
  courses: SplitCourse[]
  plans: LectureSplitSummary[]
  initialOfferingId: number | null
  onClose: () => void
}) {
  const client = useQueryClient()
  const toast = useToast()
  const [offeringId, setOfferingId] = useState<number | null>(initialOfferingId ?? courses[0]?.offeringId ?? null)
  const [pendingOffering, setPendingOffering] = useState<number | null>(null)

  const planQuery = useQuery({
    queryKey: keys.lectureSplit(termId, offeringId ?? 0, programId, level),
    queryFn: () => lectureSplitApi.get(termId, offeringId!, programId, level),
    enabled: offeringId !== null,
    staleTime: 0,
    gcTime: 0,
  })
  const plan = planQuery.data ?? null

  const [drafts, setDrafts] = useState<DraftBatch[]>([])
  const [step, setStep] = useState<Step>({ kind: 'edit' })
  const [choices, setChoices] = useState<ReviewChoices>(NO_CHOICES)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [issues, setIssues] = useState<string[]>([])
  const keyCounter = useRef(0)
  const nextKey = () => `new-${++keyCounter.current}`

  // The drafts follow the saved plan: loaded when a course is opened and again after each save (a new version).
  const loadedKey = plan ? `${plan.offeringId}:${plan.planId ?? 'none'}:${plan.version}` : null
  useEffect(() => {
    if (!plan) return
    const orderedIds = plan.groups.filter((g) => g.isEligible).map((g) => g.id)
    setDrafts(plan.batches.length > 0 ? draftsFromPlan(plan, orderedIds) : [newDraft(nextKey()), newDraft(nextKey())])
    setStep({ kind: 'edit' })
    setChoices(NO_CHOICES)
    setError(null)
    setIssues([])
  }, [loadedKey]) // eslint-disable-line react-hooks/exhaustive-deps

  const groups = plan?.groups ?? []
  const eligibleIds = useMemo(() => groups.filter((g) => g.isEligible).map((g) => g.id), [groups])
  const allIds = useMemo(() => groups.map((g) => g.id), [groups])
  const byId = useMemo(() => new Map(groups.map((g) => [g.id, g])), [groups])
  const cov = useMemo(() => coverage(eligibleIds, drafts), [eligibleIds, drafts])
  const owners = useMemo(() => ownerIndex(drafts), [drafts])
  const dirty = !!plan && isDirty(drafts, plan.planId === null ? null : plan)
  const valid = canSave(cov, drafts, eligibleIds)
  const lectureNames = drafts.map((d, i) => d.label.trim() || `Lecture ${i + 1}`)
  const hasDepartments = groups.some((g) => g.sectionName)
  const gname = (id: number) => groupShortName(byId.get(id)?.name ?? `#${id}`)

  // ── changing course ──
  function chooseOffering(id: number) {
    if (id === offeringId) return
    if (dirty) { setPendingOffering(id); return }
    setOfferingId(id)
  }

  // ── number of lectures ──
  function setCount(n: number) {
    const target = Math.max(1, Math.min(MAX_LECTURES, eligibleIds.length || MAX_LECTURES, n))
    setDrafts((d) => (target > d.length ? [...d, ...Array.from({ length: target - d.length }, () => newDraft(nextKey()))] : d.slice(0, target)))
  }
  const update = (key: string, next: DraftBatch) => { setDrafts((d) => d.map((x) => (x.key === key ? next : x))) }
  const remove = (key: string) => { setDrafts((d) => d.filter((x) => x.key !== key)) }

  // ── saving ──
  async function refreshAfterWrite() {
    await Promise.all([
      client.invalidateQueries({ queryKey: keys.lectureSplits(termId) }),
      client.invalidateQueries({ queryKey: keys.timetable(termId) }),
      client.invalidateQueries({ queryKey: keys.offerings(termId) }),
      client.invalidateQueries({ queryKey: ['week', termId] }),
      client.invalidateQueries({ queryKey: ['check', termId] }),
      client.invalidateQueries({ queryKey: keys.lectureSplit(termId, offeringId ?? 0, programId, level) }),
    ])
  }

  async function startSave() {
    if (!plan || offeringId === null) return
    setBusy(true)
    setError(null)
    setIssues([])
    try {
      const preview = await lectureSplitApi.preview(termId, offeringId, programId, level, toBatchInputs(drafts, allIds))
      if (!preview.isValid) { setIssues(preview.issues.map((i) => i.message)); return }
      const needsReview = preview.requiresAcknowledgement || preview.sessionsNeedingDecision.length > 0
        || preview.unlinkedSessions.some((u) => u.canBeLinked) || (plan.planId === null && preview.unlinkedSessions.length > 0)
      if (!needsReview) { await save(preview.impactHash, NO_CHOICES); return }
      setChoices(NO_CHOICES)
      setStep({ kind: 'review', mode: 'save', preview, stale: false })
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function save(hash: string, withChoices: ReviewChoices) {
    if (!plan || offeringId === null) return
    setBusy(true)
    setError(null)
    try {
      await lectureSplitApi.save(termId, offeringId, programId, level, buildSaveRequest(plan.version, hash, drafts, allIds, withChoices))
      await refreshAfterWrite()
      toast.success(`Lecture split saved for ${plan.courseCode}`)
      onClose()   // the work is done: back to the timetable, where each lecture now has its own card
    } catch (e) {
      await handleWriteError(e, 'save')
    } finally {
      setBusy(false)
    }
  }

  async function startRemove() {
    if (!plan || offeringId === null) return
    setBusy(true)
    setError(null)
    try {
      const preview = await lectureSplitApi.removePreview(termId, offeringId, programId, level)
      setChoices(NO_CHOICES)
      setStep({ kind: 'review', mode: 'remove', preview, stale: false })
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  async function confirmRemove(hash: string, withChoices: ReviewChoices) {
    if (!plan || offeringId === null) return
    setBusy(true)
    setError(null)
    try {
      await lectureSplitApi.remove(termId, offeringId, programId, level, {
        expectedVersion: plan.version, acknowledgedImpactHash: hash,
        resolutions: Object.entries(withChoices.resolutions).filter(([, a]) => a).map(([id, action]) => ({ sessionId: Number(id), action: action! })),
      })
      await refreshAfterWrite()
      toast.success(`Lecture split removed for ${plan.courseCode}. It uses one lecture card again.`)
      onClose()
    } catch (e) {
      await handleWriteError(e, 'remove')
    } finally {
      setBusy(false)
    }
  }

  /** A stale confirmation or version: show the fresh impact (or reload) instead of failing silently, and never keep an old confirmation. */
  async function handleWriteError(e: unknown, mode: 'save' | 'remove') {
    const problem = problemOf(e)
    if (problem?.code === 'SplitImpactStale' || problem?.code === 'SplitImpactNotAcknowledged') {
      try {
        const preview = mode === 'save'
          ? await lectureSplitApi.preview(termId, offeringId!, programId, level, toBatchInputs(drafts, allIds))
          : await lectureSplitApi.removePreview(termId, offeringId!, programId, level)
        setChoices((c) => ({ ...c, acknowledged: false }))
        setStep({ kind: 'review', mode, preview, stale: true })
        return
      } catch (inner) {
        setError(errorMessage(inner))
        return
      }
    }
    if (problem?.code === 'SplitVersionStale') {
      setError(`${(e as Error).message} Your changes are still on screen; reload to see the latest version.`)
      await planQuery.refetch()
      return
    }
    if (problem?.issues?.length) setIssues(problem.issues.map((i) => i.message))
    setError(errorMessage(e))
  }

  async function linkSession(sessionId: number, batchId: number) {
    setBusy(true)
    setError(null)
    try {
      await lectureSplitApi.setSessionBatch(sessionId, batchId)
      await refreshAfterWrite()
      toast.success('Session linked to its lecture. Its groups were not changed.')
    } catch (e) {
      setError(errorMessage(e))
    } finally {
      setBusy(false)
    }
  }

  const [linking, setLinking] = useState<number | null>(null)
  const planStatusFor = (id: number) => plans.find((p) => p.offeringId === id && p.programId === programId && p.level === level)?.status

  // ── render ──
  const reviewing = step.kind === 'review'
  const review = step.kind === 'review' ? step : null
  const selectedCourse = courses.find((c) => c.offeringId === offeringId)
  const title = <span className="row"><Scissors size={17} aria-hidden="true" /> Lecture Splitting</span>

  const footer = !reviewing && plan ? (
    <>
      {plan.planId !== null && (
        <button type="button" className="btn btn-quiet-danger ls-foot-left" disabled={busy} onClick={startRemove}><Trash2 size={14} /> Remove split</button>
      )}
      <button type="button" className="btn" onClick={onClose} disabled={busy}>Cancel</button>
      <button type="button" className="btn btn-primary" disabled={!valid || !dirty || busy} onClick={startSave}
        title={!valid ? 'Put every group in exactly one lecture first' : !dirty ? 'Nothing has changed' : undefined}>
        <Check size={15} /> {busy ? 'Checking…' : plan.planId === null ? 'Save lecture split' : 'Save changes'}
      </button>
    </>
  ) : undefined

  return (
    <Modal wide className="ls-dialog" title={title} subtitle={`${programName} · ${levelLabel(level)} · ${termLabel}`} onClose={onClose} dirty={dirty && !reviewing} busy={busy} footer={footer}>
      {courses.length === 0 ? (
        <div className="ls-empty"><Info size={18} aria-hidden="true" /> No course is offered to {programName} at Level {level} yet. Set a course audience under Courses &amp; teaching first.</div>
      ) : (
        <div className="ls-body">
          {/* Course */}
          <div className="ls-course">
            <label className="ls-field ls-field-wide">
              <span>Course</span>
              <select className="select" value={offeringId ?? ''} disabled={busy} onChange={(e) => chooseOffering(Number(e.target.value))} aria-label="Course to split">
                {courses.map((c) => {
                  const s = planStatusFor(c.offeringId)
                  return <option key={c.offeringId} value={c.offeringId}>{c.courseCode} · {c.courseName}{s === 'NeedsAttention' ? '  — needs attention' : s ? '  — split' : ''}</option>
                })}
              </select>
            </label>
            {plan && (
              <div className="ls-context">
                <span className="ls-chip ls-chip-info">{eligibleIds.length} group{eligibleIds.length === 1 ? '' : 's'}</span>
              </div>
            )}
          </div>

          {pendingOffering !== null && (
            <div className="ls-banner ls-banner-warn" role="alertdialog" aria-label="Discard your changes?">
              <AlertTriangle size={15} aria-hidden="true" />
              <span><strong>Discard your changes to {selectedCourse?.courseCode}?</strong> They have not been saved.</span>
              <span className="ls-banner-actions">
                <button className="btn btn-sm" onClick={() => setPendingOffering(null)}>Keep editing</button>
                <button className="btn btn-sm btn-danger" onClick={() => { setOfferingId(pendingOffering); setPendingOffering(null) }}>Discard</button>
              </span>
            </div>
          )}

          {planQuery.isLoading && <Spinner label="Loading the groups…" />}
          {planQuery.isError && <div className="ls-banner ls-banner-bad" role="alert"><CircleAlert size={15} aria-hidden="true" /><span>{errorMessage(planQuery.error)}</span></div>}

          {plan && review && (
            <ImpactReview
              mode={review.mode}
              preview={review.preview}
              choices={choices}
              groups={groups}
              lectureNames={lectureNames}
              stale={review.stale}
              busy={busy}
              error={error}
              onChoices={setChoices}
              onBack={() => { setStep({ kind: 'edit' }); setError(null) }}
              canConfirm={reviewComplete(review.preview.sessionsNeedingDecision, review.preview.requiresAcknowledgement, choices)}
              onConfirm={() => (review.mode === 'save' ? save(review.preview.impactHash, choices) : confirmRemove(review.preview.impactHash, choices))}
            />
          )}

          {plan && !reviewing && (
            <>
              <StatusBanner plan={plan} gname={gname} onFix={() => document.getElementById('ls-coverage')?.scrollIntoView({ block: 'center', behavior: 'smooth' })} />

              {eligibleIds.length === 0 ? (
                <div className="ls-empty"><Info size={18} aria-hidden="true" /> {plan.courseCode} has no groups in {plan.programName} at Level {plan.level} to divide. Add groups, or check the course audience.</div>
              ) : (
                <>
                  <div className="ls-toolbar">
                    <div className="ls-stepper" role="group" aria-label="Number of lectures">
                      <span className="ls-stepper-label">Number of lectures</span>
                      <button type="button" className="icon-btn" aria-label="Fewer lectures" disabled={busy || drafts.length <= 1} onClick={() => setCount(drafts.length - 1)}><Minus size={15} /></button>
                      <output aria-live="polite">{drafts.length}</output>
                      <button type="button" className="icon-btn" aria-label="More lectures" disabled={busy || drafts.length >= Math.min(MAX_LECTURES, eligibleIds.length)} onClick={() => setCount(drafts.length + 1)}><Plus size={15} /></button>
                    </div>
                    {hasDepartments && <span className="ls-muted ls-hint">Groups are listed by department.</span>}
                  </div>

                  <div className="ls-batches">
                    {drafts.map((d, i) => (
                      <BatchEditor
                        key={d.key}
                        index={i}
                        draft={d}
                        saved={plan.batches.find((b) => b.id === d.id)}
                        groups={groups}
                        eligibleIds={eligibleIds}
                        owners={owners}
                        duplicates={cov.duplicates}
                        unassigned={cov.unassigned}
                        canRemove={drafts.length > 1}
                        disabled={busy}
                        onChange={(next) => update(d.key, next)}
                        onRemove={() => remove(d.key)}
                      />
                    ))}
                  </div>

                  <div id="ls-coverage" className={`ls-coverage ${valid ? 'ok' : ''}`} aria-live="polite">
                    <div className="ls-coverage-row">
                      <strong>{cov.assigned} / {cov.total} assigned</strong>
                      <div className="ls-strip" role="img" aria-label={`Distribution of the groups: ${cov.assigned} of ${cov.total} assigned`}>
                        {groups.filter((g) => g.isEligible).map((g) => {
                          const owner = owners.get(g.id)?.[0]
                          const dup = cov.duplicates.has(g.id)
                          return (
                            <span key={g.id} data-hue={owner === undefined ? undefined : owner % 6}
                              className={`ls-cell ${owner === undefined ? 'free' : ''} ${dup ? 'dup' : ''}`}
                              title={`${g.displayName} · ${owner === undefined ? 'not in any lecture yet' : dup ? `in more than one lecture` : lectureNames[owner]}`}>
                              {gname(g.id)}
                            </span>
                          )
                        })}
                      </div>
                      {valid && <span className="ls-chip ls-chip-ok"><Check size={11} aria-hidden="true" /> Ready</span>}
                    </div>
                    {cov.emptyBatches.length > 0 && <p className="ls-problem"><AlertTriangle size={13} aria-hidden="true" /> {cov.emptyBatches.map((i) => lectureNames[i]).join(', ')} {cov.emptyBatches.length === 1 ? 'has' : 'have'} no groups.</p>}
                  </div>
                </>
              )}

              {(error || issues.length > 0) && (
                <div className="ls-banner ls-banner-bad" role="alert">
                  <CircleAlert size={15} aria-hidden="true" />
                  <span>{error}{issues.length > 0 && <ul>{issues.map((m, i) => <li key={i}>{m}</li>)}</ul>}</span>
                </div>
              )}

              {plan.planId !== null && plan.unlinkedSessions.length > 0 && (
                <section className="ls-unlinked" aria-label="Existing sessions not linked to a lecture">
                  <h4><FileQuestion size={14} aria-hidden="true" /> Existing sessions not linked to a lecture <span className="ls-count">{plan.unlinkedSessions.length}</span></h4>
                  <p className="ls-muted">They stay as they are. Link one only if it should count as that lecture.</p>
                  <ul className="ls-review-list">
                    {plan.unlinkedSessions.map((u) => (
                      <li key={u.session.sessionId} className="ls-review-row">
                        <div className="ls-review-main"><span>{sessionLine(u.session)}</span><span className="ls-chip ls-chip-info">{FIT_TEXT[u.fit].short}</span></div>
                        <div className="ls-review-sub ls-muted">Attends: {u.session.groupIds.map(gname).join(', ') || 'no groups'} — {FIT_TEXT[u.fit].long}</div>
                        {u.canBeLinked && u.batchId !== null && (
                          linking === u.session.sessionId ? (
                            <div className="ls-inline-confirm">
                              <span>Link to <strong>{plan.batches.find((b) => b.id === u.batchId)?.displayLabel}</strong>? Its groups are not changed.</span>
                              <button className="btn btn-sm btn-primary" disabled={busy} onClick={async () => { await linkSession(u.session.sessionId, u.batchId!); setLinking(null) }}><Link2 size={13} /> Link</button>
                              <button className="btn btn-sm" disabled={busy} onClick={() => setLinking(null)}>Cancel</button>
                            </div>
                          ) : (
                            <button className="btn btn-sm" disabled={busy || dirty} title={dirty ? 'Save or discard your changes first' : undefined} onClick={() => setLinking(u.session.sessionId)}><Link2 size={13} /> Link to {plan.batches.find((b) => b.id === u.batchId)?.displayLabel}…</button>
                          )
                        )}
                      </li>
                    ))}
                  </ul>
                </section>
              )}
            </>
          )}
        </div>
      )}
    </Modal>
  )
}

function StatusBanner({ plan, gname, onFix }: { plan: LectureSplitPlan; gname: (id: number) => string; onFix: () => void }) {
  if (plan.status === 'NotCreated') {
    return (
      <div className="ls-banner ls-banner-info">
        <Info size={15} aria-hidden="true" />
        <span><strong>No split yet.</strong> One lecture card for all groups.</span>
      </div>
    )
  }

  if (plan.status === 'NeedsAttention') {
    return (
      <div className="ls-banner ls-banner-warn" role="status">
        <AlertTriangle size={15} aria-hidden="true" />
        <span>
          <strong>Needs Attention.</strong>{' '}
          {plan.unassignedGroupIds.length > 0 && <>Not in any lecture: <b>{plan.unassignedGroupIds.map(gname).join(', ')}</b>. </>}
          {plan.ineligibleGroupIds.length > 0 && <>No longer eligible (archived or moved): <b>{plan.ineligibleGroupIds.map(gname).join(', ')}</b>. </>}
          Edit the lectures below and save.
        </span>
        <button type="button" className="btn btn-sm" onClick={onFix}>Fix</button>
      </div>
    )
  }

  return (
    <div className="ls-banner ls-banner-ok">
      <Check size={15} aria-hidden="true" />
      <span><strong>Complete.</strong> Every group is in one lecture.</span>
    </div>
  )
}
