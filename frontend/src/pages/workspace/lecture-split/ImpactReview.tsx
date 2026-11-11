import { AlertTriangle, ArrowLeft, Check, FileQuestion, Link2, Trash2 } from 'lucide-react'
import { groupShortName } from '../../../api/cardModel'
import { FIT_TEXT, driftText, type ReviewChoices } from '../../../api/lectureSplit'
import type { LectureSplitPreview, SplitGroup, SessionImpact } from '../../../api/types'
import { PlanChip, sessionLine } from './BatchEditor'


/**
 * The preview of what a change does to sessions that already exist, and the decisions it needs. Nothing happens until the user
 * confirms here: sessions are kept exactly as they are (groups, time, room, staff); a session of a removed lecture is kept unlinked
 * or deleted only because the user chose that for that session; imported sessions are linked only when ticked.
 */
export default function ImpactReview({
  mode, preview, choices, groups, lectureNames, stale, busy, onChoices, onBack, onConfirm, canConfirm, error,
}: {
  mode: 'save' | 'remove'
  preview: LectureSplitPreview
  choices: ReviewChoices
  groups: SplitGroup[]
  /** Display name of each lecture of the proposal by index (for "Link to Lecture 2"). */
  lectureNames: string[]
  stale: boolean
  busy: boolean
  onChoices: (next: ReviewChoices) => void
  onBack: () => void
  onConfirm: () => void
  canConfirm: boolean
  error: string | null
}) {
  const nameOf = (id: number) => groupShortName(groups.find((g) => g.id === id)?.name ?? `#${id}`)
  const groupsText = (ids: number[]) => ids.map(nameOf).join(', ')
  const unaffected = preview.sessions.filter((s) => s.kind === 'Unaffected')
  const matching = preview.sessions.filter((s) => s.kind === 'NowMatchesPlan')
  const differing = preview.sessions.filter((s) => s.kind === 'NowDiffersFromPlan')
  const removed = preview.sessions.filter((s) => s.kind === 'BatchRemoved')
  const changedBatches = preview.batches.filter((b) => b.change !== 'Unchanged')
  const link = (sessionId: number, batchIndex: number | undefined) => onChoices({ ...choices, links: { ...choices.links, [sessionId]: batchIndex } })

  const row = (i: SessionImpact) => (
    <li key={i.session.sessionId} className={`ls-review-row kind-${i.kind}`}>
      <div className="ls-review-main">
        <strong>{i.batchLabel}</strong>
        <span>{sessionLine(i.session)}</span>
        {i.kind !== 'BatchRemoved' && <PlanChip differs={i.kind === 'NowDiffersFromPlan'} />}
      </div>
      <div className="ls-review-sub ls-muted">
        Attends: {groupsText(i.session.groupIds) || 'no groups'}
        {i.kind === 'NowDiffersFromPlan' && i.driftAfter && <> · {driftText(i.driftAfter.added, i.driftAfter.removed, nameOf)}</>}
      </div>
      {i.kind === 'BatchRemoved' && (
        <fieldset className="ls-decision" disabled={busy}>
          <legend className="sr-only">What happens to this session</legend>
          <label className={choices.resolutions[i.session.sessionId] === 'Detach' ? 'on' : ''}>
            <input type="radio" name={`res-${i.session.sessionId}`} checked={choices.resolutions[i.session.sessionId] === 'Detach'}
              onChange={() => onChoices({ ...choices, resolutions: { ...choices.resolutions, [i.session.sessionId]: 'Detach' } })} />
            <span><strong>Keep the session</strong> and take it out of the split. Its groups, time, room and staff stay as they are.</span>
          </label>
          <label className={`danger ${choices.resolutions[i.session.sessionId] === 'Delete' ? 'on' : ''}`}>
            <input type="radio" name={`res-${i.session.sessionId}`} checked={choices.resolutions[i.session.sessionId] === 'Delete'}
              onChange={() => onChoices({ ...choices, resolutions: { ...choices.resolutions, [i.session.sessionId]: 'Delete' } })} />
            <span><strong>Delete the session</strong> from the timetable.</span>
          </label>
        </fieldset>
      )}
    </li>
  )

  return (
    <div className="ls-review" aria-label="Review the effect on scheduled sessions">
      <button type="button" className="ls-link" onClick={onBack} disabled={busy}><ArrowLeft size={13} aria-hidden="true" /> Back to the distribution</button>
      <h3>{mode === 'remove' ? 'Remove this lecture split?' : 'Review what this changes'}</h3>

      {stale && (
        <div className="ls-banner ls-banner-warn" role="alert">
          <AlertTriangle size={15} aria-hidden="true" />
          <span><strong>The timetable changed since you looked.</strong> This is the updated impact. Please review it again before confirming.</span>
        </div>
      )}
      {error && <div className="ls-banner ls-banner-bad" role="alert"><AlertTriangle size={15} aria-hidden="true" /><span>{error}</span></div>}

      {mode === 'save' && changedBatches.length > 0 && (
        <section>
          <h4>Lectures</h4>
          <ul className="ls-review-list">
            {changedBatches.map((b, k) => (
              <li key={k} className="ls-review-row">
                <div className="ls-review-main">
                  <strong>{b.newIndex !== null ? lectureNames[b.newIndex] ?? `Lecture ${b.newIndex + 1}` : 'Removed lecture'}</strong>
                  <span className={`ls-chip ls-chip-${b.change === 'Removed' ? 'bad' : b.change === 'Added' ? 'ok' : 'info'}`}>{b.change === 'Added' ? 'New' : b.change === 'Removed' ? 'Removed' : 'Changed'}</span>
                </div>
                {b.change === 'Added' && <div className="ls-review-sub ls-muted">groups {groupsText(b.groupsAdded)}</div>}
                {b.change === 'Removed' && b.groupsRemoved.length > 0 && <div className="ls-review-sub ls-muted">had {groupsText(b.groupsRemoved)}</div>}
                {b.change === 'Changed' && (
                  <div className="ls-review-sub ls-muted">
                    {b.groupsAdded.length > 0 && <>adds {groupsText(b.groupsAdded)}</>}{b.groupsAdded.length > 0 && b.groupsRemoved.length > 0 && ' · '}{b.groupsRemoved.length > 0 && <>removes {groupsText(b.groupsRemoved)}</>}
                  </div>
                )}
              </li>
            ))}
          </ul>
        </section>
      )}

      {removed.length > 0 && (
        <section>
          <h4><Trash2 size={13} aria-hidden="true" /> Sessions of a removed lecture <span className="ls-count">{removed.length}</span></h4>
          <p className="ls-muted">Each of these needs your decision. Nothing is kept or deleted unless you choose it.</p>
          <ul className="ls-review-list">{removed.map(row)}</ul>
        </section>
      )}

      {differing.length > 0 && (
        <section>
          <h4><AlertTriangle size={13} aria-hidden="true" /> Sessions that will differ from the plan <span className="ls-count">{differing.length}</span></h4>
          <p className="ls-muted">These sessions are kept exactly as they are. Their lecture’s planned groups change, so they will show “Differs from Plan”.</p>
          <ul className="ls-review-list">{differing.map(row)}</ul>
        </section>
      )}

      {matching.length > 0 && (
        <section>
          <h4><Check size={13} aria-hidden="true" /> Sessions that will match the plan <span className="ls-count">{matching.length}</span></h4>
          <ul className="ls-review-list">{matching.map(row)}</ul>
        </section>
      )}

      {unaffected.length > 0 && (
        <details className="ls-unaffected">
          <summary>{unaffected.length} scheduled session{unaffected.length === 1 ? ' is' : 's are'} not affected</summary>
          <ul className="ls-review-list">{unaffected.map(row)}</ul>
        </details>
      )}

      {mode === 'save' && preview.unlinkedSessions.length > 0 && (
        <section>
          <h4><FileQuestion size={13} aria-hidden="true" /> Existing sessions not linked to a lecture <span className="ls-count">{preview.unlinkedSessions.length}</span></h4>
          <p className="ls-muted">These were scheduled before this split (or imported). They stay unchanged. Tick one to link it to its lecture; its own groups never change.</p>
          <ul className="ls-review-list">
            {preview.unlinkedSessions.map((u) => (
              <li key={u.session.sessionId} className="ls-review-row">
                <div className="ls-review-main">
                  <span>{sessionLine(u.session)}</span>
                  <span className="ls-chip ls-chip-info">{FIT_TEXT[u.fit].short}</span>
                </div>
                <div className="ls-review-sub ls-muted">Attends: {groupsText(u.session.groupIds) || 'no groups'} — {FIT_TEXT[u.fit].long}</div>
                {u.canBeLinked && u.batchIndex !== null && (
                  <label className="ls-linkbox">
                    <input type="checkbox" disabled={busy} checked={choices.links[u.session.sessionId] === u.batchIndex}
                      onChange={(e) => link(u.session.sessionId, e.target.checked ? u.batchIndex! : undefined)} />
                    <Link2 size={13} aria-hidden="true" /> Link to {lectureNames[u.batchIndex] ?? `Lecture ${u.batchIndex + 1}`}
                    {u.fit === 'SubsetOfOneBatch' && <em> (will show “Differs from Plan”)</em>}
                  </label>
                )}
              </li>
            ))}
          </ul>
        </section>
      )}

      {preview.sessions.length === 0 && preview.unlinkedSessions.length === 0 && (
        <p className="ls-muted">No scheduled session is affected.</p>
      )}

      {preview.requiresAcknowledgement && (
        <label className="ls-ack">
          <input type="checkbox" checked={choices.acknowledged} disabled={busy} onChange={(e) => onChoices({ ...choices, acknowledged: e.target.checked })} />
          <span>I have reviewed this. {mode === 'remove'
            ? 'Sessions I chose to keep stay as they are; those I chose to delete are removed from the timetable.'
            : 'Sessions are kept as they are; those I chose to delete are removed from the timetable.'}</span>
        </label>
      )}

      <div className="ls-review-actions">
        <button type="button" className="btn" disabled={busy} onClick={onBack}>Back</button>
        <button type="button" className={`btn ${mode === 'remove' ? 'btn-danger' : 'btn-primary'}`} disabled={!canConfirm || busy} onClick={onConfirm}>
          {busy ? 'Saving…' : mode === 'remove' ? 'Remove the split' : 'Confirm and save'}
        </button>
      </div>
    </div>
  )
}
