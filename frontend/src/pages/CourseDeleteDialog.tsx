import { useEffect, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { AlertTriangle, Info, LoaderCircle, StopCircle, Trash2, X } from 'lucide-react'
import { api, errorMessage } from '../api/client'
import { keys, useApiMutation } from '../api/hooks'
import type { Course } from '../api/types'
import { useToast } from '../components/toast'
import './stop-offering.css'

interface CourseUsage {
  courseId: number
  code: string
  offerings: { offeringId: number; termId: number; termLabel: string; audiences: number; staff: number; sessions: number }[]
  canDelete: boolean
}

/**
 * Permanently deleting a catalogue course. A course can only go when nothing refers to it: any offering (in any
 * term) blocks it, because the offering carries the course's audiences, staff and sessions. The dialog asks the
 * server what depends on the course first and says so plainly; the server enforces the rule either way.
 * Deactivating (Edit → Inactive) is a separate action that keeps the course and its history.
 */
export default function CourseDeleteDialog({ course, onClose }: { course: Course; onClose: () => void }) {
  const usage = useQuery({
    queryKey: ['course-usage', course.id],
    queryFn: () => api.get<CourseUsage>(`/api/courses/${course.id}/usage`),
    staleTime: 0,
    gcTime: 0,
  })
  const remove = useApiMutation(() => api.del(`/api/courses/${course.id}`), [keys.courses], undefined, {
    successMessage: `${course.code} deleted`,
  })
  const cancelRef = useRef<HTMLButtonElement>(null)
  const client = useQueryClient()
  const toast = useToast()
  const [stopping, setStopping] = useState<number | null>(null)
  const [stopErrors, setStopErrors] = useState<Record<number, string>>({})
  const busy = remove.isPending || stopping !== null

  /** Same action and rules as "Stop offering" in Courses & teaching: the server refuses while sessions are scheduled,
   *  and its reason is shown on that term's row. Nothing is ever removed to get around a refusal. */
  async function stopOffering(o: CourseUsage['offerings'][number]) {
    setStopping(o.offeringId)
    setStopErrors(({ [o.offeringId]: _, ...rest }) => rest)
    try {
      await api.del(`/api/offerings/${o.offeringId}`)
      await client.invalidateQueries({ queryKey: ['course-usage', course.id] })
      void client.invalidateQueries({ queryKey: keys.offerings(o.termId) })
      toast.success(`${course.code} stopped for ${o.termLabel}`)
    } catch (e) {
      setStopErrors((prev) => ({ ...prev, [o.offeringId]: errorMessage(e) }))
    } finally {
      setStopping(null)
    }
  }

  useEffect(() => {
    cancelRef.current?.focus()
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !busy) onClose() }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [onClose, busy])

  const offerings = usage.data?.offerings ?? []
  const blocked = usage.data ? !usage.data.canDelete : false
  const sum = (pick: (o: CourseUsage['offerings'][number]) => number) => offerings.reduce((n, o) => n + pick(o), 0)
  const sessions = sum((o) => o.sessions)

  return (
    <div className="sod-overlay">
      <div className="sod-panel" role="alertdialog" aria-modal="true" aria-labelledby="cdd-title">
        <div className="sod-head">
          <div className="sod-icon"><Trash2 size={22} /></div>
          <div style={{ minWidth: 0 }}>
            <h2 className="sod-title" id="cdd-title">Delete <strong>{course.code}</strong>?</h2>
            <p className="sod-sub">{course.name}</p>
          </div>
          <button className="sod-close" aria-label="Close" onClick={onClose} disabled={busy}><X size={15} /></button>
        </div>

        <div className="sod-body">
          {usage.isLoading && (
            <div className="sod-note"><LoaderCircle size={15} className="spin" /><span>Checking what depends on this course…</span></div>
          )}
          {usage.error != null && (
            <div className="sod-error" role="alert"><AlertTriangle size={15} /><span>{errorMessage(usage.error)}</span></div>
          )}

          {usage.data && blocked && (
            <>
              <div className="sod-warn" role="alert">
                <AlertTriangle size={15} />
                <span>
                  <strong>This course can't be deleted.</strong> It is offered in {offerings.length} term{offerings.length !== 1 ? 's' : ''},
                  and those offerings hold its audiences, staff and sessions. Deleting it would orphan them, so it is refused.
                </span>
              </div>
              <div>
                <div className="sod-label">What depends on it</div>
                <div className="sod-stats">
                  <div className="sod-stat has-impact"><b>{offerings.length}</b><span>term offering{offerings.length !== 1 ? 's' : ''}</span></div>
                  <div className="sod-stat has-impact"><b>{sum((o) => o.audiences)}</b><span>audiences</span></div>
                  <div className={`sod-stat ${sessions ? 'warn' : ''}`}><b>{sessions}</b><span>scheduled session{sessions !== 1 ? 's' : ''}</span></div>
                </div>
              </div>
              <div>
                <div className="sod-label">Offered in</div>
                <div className="cdd-offerings">
                  {offerings.map((o) => (
                    <div key={o.offeringId} className="cdd-offering">
                      <div className="cdd-offering-row">
                        <div style={{ minWidth: 0 }}>
                          <div className="cdd-term">{o.termLabel}</div>
                          <div className="cdd-counts">
                            {o.audiences} audience{o.audiences !== 1 ? 's' : ''} · {o.staff} staff · {o.sessions} session{o.sessions !== 1 ? 's' : ''}
                          </div>
                        </div>
                        <button
                          className="sod-btn sod-btn-outline-danger"
                          disabled={busy}
                          title={`Stop offering ${course.code} in ${o.termLabel}`}
                          onClick={() => void stopOffering(o)}
                        >
                          {stopping === o.offeringId ? <LoaderCircle size={14} className="spin" /> : <StopCircle size={14} />}
                          {stopping === o.offeringId ? 'Stopping…' : 'Stop offering'}
                        </button>
                      </div>
                      {stopErrors[o.offeringId] ? (
                        <div className="sod-warn cdd-inline" role="alert">
                          <AlertTriangle size={14} />
                          <span><strong>Can't stop this one yet.</strong> {stopErrors[o.offeringId]}</span>
                        </div>
                      ) : o.sessions > 0 ? (
                        <div className="cdd-hint"><AlertTriangle size={12} /> {o.sessions} session{o.sessions !== 1 ? 's are' : ' is'} on the timetable. Remove {o.sessions !== 1 ? 'them' : 'it'} there first, or stopping will be refused.</div>
                      ) : null}
                    </div>
                  ))}
                </div>
              </div>
              <div className="sod-note">
                <Info size={15} />
                <span>
                  To remove it: use <strong>Stop offering</strong> on each term above (a term with scheduled sessions must have them removed from the
                  timetable first). Once none remain, <strong>Delete permanently</strong> becomes available. To keep its history instead, set it to <strong>Inactive</strong>.
                </span>
              </div>
            </>
          )}

          {usage.data && !blocked && (
            <div className="sod-warn" role="alert">
              <AlertTriangle size={15} />
              <span>
                <strong>This permanently deletes {course.code}</strong> from the catalogue. Nothing else refers to it (no term offerings,
                audiences, staff or sessions), but this can't be undone. To keep it but hide it, set it to <strong>Inactive</strong> instead.
              </span>
            </div>
          )}

          {remove.error != null && (
            <div className="sod-error" role="alert"><AlertTriangle size={15} /><span>{errorMessage(remove.error)}</span></div>
          )}
        </div>

        <div className="sod-foot">
          <button ref={cancelRef} className="sod-btn" onClick={onClose} disabled={busy}>Cancel</button>
          <button
            className="sod-btn sod-btn-danger"
            disabled={!usage.data || blocked || busy}
            title={blocked ? 'Blocked: this course is still offered in a term' : undefined}
            onClick={() => remove.mutate(undefined, { onSuccess: onClose })}
          >
            <Trash2 size={15} /> {remove.isPending ? 'Deleting…' : 'Delete permanently'}
          </button>
        </div>
      </div>
    </div>
  )
}
