import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import {
  Ban,
  CheckCircle2,
  ChevronDown,
  ChevronRight,
  CircleAlert,
  CircleCheck,
  FileText,
  FileUp,
  Info,
  ListChecks,
  LoaderCircle,
  Package,
  ShieldAlert,
  Sparkles,
  TriangleAlert,
  Upload,
  UserX,
  X,
} from 'lucide-react'
import { keys, timetableImportApi } from '../../api/hooks'
import type {
  ImportCommitResult,
  ImportConflict,
  ImportIssue,
  ImportPreview,
  ImportResolution,
  ImportSession,
} from '../../api/types'
import './import-review.css'

// ─── Types & helpers ─────────────────────────────────────────────────────────

type NavTab = 'all' | 'blocking' | 'conflicts' | 'sessions' | 'plan'

function periodLabel(start: number, count: number) {
  return count <= 1 ? `P${start}` : `P${start}–P${start + count - 1}`
}

// ─── Main dialog ─────────────────────────────────────────────────────────────

/**
 * Bringing in a timetable that already exists on paper, in three steps:
 * 1. Choose the PDF file
 * 2. Review what would happen (and resolve any issues)
 * 3. Confirm — only then is anything written
 *
 * The API contracts, two-phase preview/commit workflow, and all existing
 * matching / conflict-detection logic are preserved unchanged.
 */
export default function ImportTimetableDialog({
  termId,
  termLabel,
  onClose,
}: {
  termId: number
  termLabel: string
  onClose: () => void
}) {
  const client = useQueryClient()
  const inputRef = useRef<HTMLInputElement>(null)
  const [file, setFile] = useState<File | null>(null)
  const [answers, setAnswers] = useState<Record<string, string | null>>({})
  const [preview, setPreview] = useState<ImportPreview | null>(null)
  const [done, setDone] = useState<ImportCommitResult | null>(null)
  const [dragging, setDragging] = useState(false)
  const [isClosing, setIsClosing] = useState(false)
  const [activeTab, setActiveTab] = useState<NavTab>('all')
  /** True once the first successful preview has been received; prevents re-reads from resetting the active tab. */
  const [firstPreviewDone, setFirstPreviewDone] = useState(false)

  const resolutions = useMemo<ImportResolution[]>(
    () => Object.entries(answers).map(([issueId, choice]) => ({ issueId, choice })),
    [answers],
  )

  const read = useMutation({
    mutationFn: (next: { file: File; resolutions: ImportResolution[] }) =>
      timetableImportApi.preview(termId, next.file, next.resolutions),
    onSuccess: (data) => {
      setPreview(data)
      if (!firstPreviewDone) {
        setFirstPreviewDone(true)
        // Auto-navigate to blocking tab only on the initial file load
        if (data.needsAttention.some((i) => i.blocking)) {
          setActiveTab('blocking')
        }
      }
    },
  })

  const commit = useMutation({
    mutationFn: () => timetableImportApi.commit(termId, file!, resolutions),
    onSuccess: async (result) => {
      setDone(result)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: keys.courses }),
        client.invalidateQueries({ queryKey: keys.programs }),
      ])
    },
  })

  function choose(next: File | null) {
    if (!next) return
    setFile(next)
    setAnswers({})
    setPreview(null)
    setActiveTab('all')
    setFirstPreviewDone(false)
    read.mutate({ file: next, resolutions: [] })
  }

  function answer(issueId: string, choice: string | null) {
    const next = { ...answers, [issueId]: choice }
    setAnswers(next)
    if (file) {
      read.mutate({
        file,
        resolutions: Object.entries(next).map(([id, c]) => ({ issueId: id, choice: c })),
      })
    }
  }

  // Animated close
  const handleClose = useCallback(() => {
    if (isClosing) return
    setIsClosing(true)
    setTimeout(onClose, 150)
  }, [isClosing, onClose])

  useEffect(() => {
    // Escape never throws away a chosen file and the answers given for it, and waits for a read or import in progress.
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape') return
      if (read.isPending || commit.isPending || (file && !done)) return
      handleClose()
    }
    window.addEventListener('keydown', onKey)
    return () => window.removeEventListener('keydown', onKey)
  }, [handleClose, read.isPending, commit.isPending, file, done])

  // ── Step 3: Done ────────────────────────────────────────────────────────────
  if (done) {
    return (
      <div className={`ir-overlay ${isClosing ? 'closing' : ''}`}>
        <div className="ir-dialog" role="dialog" aria-modal="true">
          <IrHead title="Import complete" subtitle={termLabel} onClose={handleClose} />
          <div className="ir-done-body">
            <div className="ir-notice ok">
              <CircleCheck size={18} />
              <div>
                <strong>{done.sessionsCreated} class{done.sessionsCreated !== 1 ? 'es' : ''} added to the timetable.</strong>
              </div>
            </div>

            {/* What got created */}
            {(done.programsCreated + done.specializationsCreated + done.departmentsCreated +
              done.groupsCreated + done.coursesCreated + done.offeringsCreated +
              done.staffAssignmentsCreated) > 0 && (
              <div className="ir-notice info">
                <Info size={16} />
                <ul style={{ margin: 0, padding: '0 0 0 16px', lineHeight: 1.9, fontSize: 13 }}>
                  {done.programsCreated > 0 && <li>{done.programsCreated} programme{done.programsCreated !== 1 ? 's' : ''} added</li>}
                  {done.specializationsCreated > 0 && <li>{done.specializationsCreated} specialization{done.specializationsCreated !== 1 ? 's' : ''} added</li>}
                  {done.departmentsCreated > 0 && <li>{done.departmentsCreated} department{done.departmentsCreated !== 1 ? 's' : ''} added</li>}
                  {done.groupsCreated > 0 && <li>{done.groupsCreated} student group{done.groupsCreated !== 1 ? 's' : ''} added</li>}
                  {done.coursesCreated > 0 && <li>{done.coursesCreated} course{done.coursesCreated !== 1 ? 's' : ''} added to the catalogue</li>}
                  {done.offeringsCreated > 0 && <li>{done.offeringsCreated} course offering{done.offeringsCreated !== 1 ? 's' : ''} for this term</li>}
                  {done.staffAssignmentsCreated > 0 && <li>{done.staffAssignmentsCreated} teaching assignment{done.staffAssignmentsCreated !== 1 ? 's' : ''} added</li>}
                </ul>
              </div>
            )}

            {done.sessionsWithWarnings > 0 && (
              <div className="ir-notice warn">
                <TriangleAlert size={16} />
                <span>
                  <strong>{done.sessionsWithWarnings} class{done.sessionsWithWarnings !== 1 ? 'es' : ''}</strong> came in with a scheduling clash and
                  are flagged on the timetable. You can move them to free slots at any time.
                </span>
              </div>
            )}

            {done.sessionsAlreadyPresent > 0 && (
              <div className="ir-notice info">
                <Info size={16} />
                <span>
                  {done.sessionsAlreadyPresent} class{done.sessionsAlreadyPresent !== 1 ? 'es were' : ' was'} already on the
                  timetable and {done.sessionsAlreadyPresent !== 1 ? 'were' : 'was'} not added again.
                </span>
              </div>
            )}

            {done.sessionsSkipped > 0 && (
              <div className="ir-notice warn">
                <CircleAlert size={16} />
                <span>
                  {done.sessionsSkipped} class{done.sessionsSkipped !== 1 ? 'es were' : ' was'} left out because something
                  essential was missing or unresolved.
                </span>
              </div>
            )}
          </div>
          <div className="ir-foot">
            <div className="ir-foot-info" />
            <button className="btn btn-primary" onClick={handleClose}>Done</button>
          </div>
        </div>
      </div>
    )
  }

  // ── Step 1: Upload ──────────────────────────────────────────────────────────
  if (!preview) {
    return (
      <div className={`ir-overlay ${isClosing ? 'closing' : ''}`}>
        <div className="ir-dialog" style={{ maxWidth: 520 }} role="dialog" aria-modal="true">
          <IrHead title="Import existing timetable" subtitle={termLabel} onClose={handleClose} />

          <div className="ir-upload-step">
            {read.error && (
              <div className="ir-notice bad">
                <CircleAlert size={16} />
                <span>{read.error instanceof Error ? read.error.message : 'Could not read the file. Please try again.'}</span>
              </div>
            )}

            {read.isPending ? (
              <div style={{ display: 'flex', flexDirection: 'column', alignItems: 'center', gap: 12, padding: '32px 0' }}>
                <LoaderCircle size={28} className="ir-spin" style={{ color: 'var(--accent)' }} />
                <span style={{ color: 'var(--text-muted)', fontSize: 14 }}>Reading the timetable…</span>
              </div>
            ) : (
              <>
                <div
                  className={`upload-dropzone ${dragging ? 'drag-active' : ''}`}
                  onDragOver={(e) => { e.preventDefault(); setDragging(true) }}
                  onDragLeave={() => setDragging(false)}
                  onDrop={(e) => {
                    e.preventDefault()
                    setDragging(false)
                    choose(e.dataTransfer.files[0] ?? null)
                  }}
                  onClick={() => inputRef.current?.click()}
                >
                  <FileUp size={28} />
                  <strong>Drop the timetable PDF here</strong>
                  <span className="small muted">or click to browse files</span>
                  <input
                    ref={inputRef}
                    type="file"
                    accept="application/pdf,.pdf"
                    hidden
                    onChange={(e) => choose(e.target.files?.[0] ?? null)}
                  />
                </div>

                <p className="faint" style={{ fontSize: 12, lineHeight: 1.6 }}>
                  The file is read and checked first — you will see a full review of what would be added,
                  any clashes, and anything that needs your attention before anything is saved.
                </p>
              </>
            )}
          </div>

          <div className="ir-foot">
            <div className="ir-foot-info" />
            <button className="btn" onClick={handleClose}>Cancel</button>
          </div>
        </div>
      </div>
    )
  }

  // ── Step 2: Review ──────────────────────────────────────────────────────────
  const t = preview.totals
  const blockingIssues = preview.needsAttention.filter((i) => i.blocking)
  const warnIssues = preview.needsAttention.filter((i) => !i.blocking)
  const unresolvedBlocking = blockingIssues.filter((i) => !answers[i.id])
  const canCommit = !commit.isPending && !read.isPending && t.willImport > 0

  const showConflicts = activeTab === 'all' || activeTab === 'conflicts'
  const showSessions = activeTab === 'all' || activeTab === 'sessions'
  const showPlan = activeTab === 'all' || activeTab === 'plan'
  const showIssues = activeTab === 'all' || activeTab === 'blocking'

  return (
    <div
      className={`ir-overlay ${isClosing ? 'closing' : ''}`}
    >
      <div className="ir-dialog" role="dialog" aria-modal="true">
        {/* ── Header ── */}
        <IrHead
          title="Review before importing"
          subtitle={<>{preview.fileName} · <span style={{ color: 'var(--accent)' }}>{preview.termLabel}</span></>}
          onClose={handleClose}
        />

        {/* ── Summary stat cards ── */}
        <div className="ir-stats">
          <IrStat
            value={t.willImport}
            label="Ready to import"
            tone={t.willImport > 0 ? 'ok' : undefined}
            icon={<Sparkles size={14} />}
          />
          <IrStat value={t.sessions} label="Classes found" icon={<FileText size={14} />} />
          <IrStat
            value={t.withWarnings}
            label="With a clash"
            tone={t.withWarnings > 0 ? 'warn' : undefined}
            icon={<TriangleAlert size={14} />}
          />
          <IrStat
            value={t.staffPending}
            label="Teacher not set"
            tone={t.staffPending > 0 ? 'warn' : undefined}
            icon={<UserX size={14} />}
          />
          <IrStat
            value={t.needsAttention}
            label="Need attention"
            tone={t.needsAttention > 0 ? 'warn' : undefined}
            icon={<ShieldAlert size={14} />}
          />
          <IrStat
            value={t.skipped}
            label="Cannot import"
            tone={t.skipped > 0 ? 'bad' : undefined}
            icon={<Ban size={14} />}
          />
        </div>

        {/* ── Body: nav sidebar + content ── */}
        <div className="ir-body">
          {/* Left nav */}
          <nav className="ir-nav">
            <span className="ir-nav-label">View</span>

            <button
              className={`ir-nav-btn ${activeTab === 'all' ? 'active' : ''}`}
              onClick={() => setActiveTab('all')}
            >
              <ListChecks size={14} />
              All issues
              <span className={`ir-nav-count ${preview.needsAttention.length > 0 ? 'warn' : ''}`}>
                {preview.needsAttention.length + preview.conflicts.length}
              </span>
            </button>

            {blockingIssues.length > 0 && (
              <button
                className={`ir-nav-btn ${activeTab === 'blocking' ? 'active' : ''}`}
                onClick={() => setActiveTab('blocking')}
              >
                <span className="ir-nav-dot bad" />
                Blocked
                <span className={`ir-nav-count ${unresolvedBlocking.length > 0 ? 'bad' : 'ok'}`}>
                  {unresolvedBlocking.length > 0 ? unresolvedBlocking.length : '✓'}
                </span>
              </button>
            )}

            {preview.conflicts.length > 0 && (
              <button
                className={`ir-nav-btn ${activeTab === 'conflicts' ? 'active' : ''}`}
                onClick={() => setActiveTab('conflicts')}
              >
                <span className="ir-nav-dot warn" />
                Clashes
                <span className="ir-nav-count warn">{preview.conflicts.length}</span>
              </button>
            )}

            <span className="ir-nav-label">Data</span>

            <button
              className={`ir-nav-btn ${activeTab === 'sessions' ? 'active' : ''}`}
              onClick={() => setActiveTab('sessions')}
            >
              <FileText size={14} />
              All classes
              <span className="ir-nav-count">{t.sessions}</span>
            </button>

            <button
              className={`ir-nav-btn ${activeTab === 'plan' ? 'active' : ''}`}
              onClick={() => setActiveTab('plan')}
            >
              <Package size={14} />
              What gets added
            </button>
          </nav>

          {/* Main content */}
          <div className="ir-content">
            {/* Global error */}
            {!!(commit.error ?? read.error) && (() => {
              const err = commit.error ?? read.error
              return (
                <div className="ir-notice bad">
                  <CircleAlert size={16} />
                  <span>
                    {err instanceof Error ? err.message : 'Something went wrong. Please try again.'}
                  </span>
                </div>
              )
            })()}

            {/* Re-checking bar */}
            {read.isPending && (
              <div className="ir-recheck-bar">
                <LoaderCircle size={14} className="ir-spin" />
                Rechecking the file with your selections…
              </div>
            )}

            {/* Already-on-timetable notice */}
            {t.alreadyOnTimetable > 0 && (activeTab === 'all' || activeTab === 'sessions') && (
              <div className="ir-notice info">
                <Info size={16} />
                <span>
                  {t.willImport === 0
                    ? `Every class in this file is already on the ${preview.termLabel} timetable — importing would add nothing.`
                    : `${t.alreadyOnTimetable} class${t.alreadyOnTimetable !== 1 ? 'es are' : ' is'} already on the timetable and will not be added again.`}
                </span>
              </div>
            )}

            {/* ── Issues needing attention ── */}
            {showIssues && preview.needsAttention.length > 0 && (
              <section>
                <div className="ir-section-head">
                  <div>
                    <h3>
                      {activeTab === 'blocking' ? 'Blocked items' : 'Items needing attention'}
                    </h3>
                    <p>
                      {blockingIssues.length > 0
                        ? 'Blocked items must be resolved or excluded before you can import.'
                        : 'Each issue covers every class it affects — answer once.'}
                      {warnIssues.length > 0 && blockingIssues.length > 0
                        ? ' Warnings can be imported as-is.'
                        : ''}
                    </p>
                  </div>
                </div>

                <div style={{ display: 'flex', flexDirection: 'column', gap: 8 }}>
                  {(activeTab === 'blocking' ? blockingIssues : preview.needsAttention).map((issue) => (
                    <IssueCard
                      key={issue.id}
                      issue={issue}
                      value={answers[issue.id] ?? null}
                      onChange={answer}
                    />
                  ))}
                </div>
              </section>
            )}

            {/* ── Conflicts ── */}
            {showConflicts && preview.conflicts.length > 0 && (
              <section>
                <div className="ir-section-head">
                  <div>
                    <h3>Scheduling clashes ({preview.conflicts.length})</h3>
                    <p>
                      These come in as-is and are flagged on the timetable. Nothing from the
                      original schedule is silently lost — you can move them afterwards.
                    </p>
                  </div>
                </div>
                <div style={{ display: 'flex', flexDirection: 'column', gap: 6 }}>
                  {preview.conflicts.map((c, i) => (
                    <ConflictRow key={`${c.code}-${i}`} conflict={c} />
                  ))}
                </div>
              </section>
            )}

            {/* Empty state for blocking tab when all resolved */}
            {activeTab === 'blocking' && blockingIssues.length > 0 && unresolvedBlocking.length === 0 && (
              <div className="ir-notice ok">
                <CircleCheck size={16} />
                <strong>All blocked items have been resolved. Ready to import.</strong>
              </div>
            )}

            {/* ── Session table ── */}
            {showSessions && preview.sessions.length > 0 && (
              <SessionsSection sessions={preview.sessions} />
            )}

            {/* ── What gets created ── */}
            {showPlan && preview.willCreate.some((c) => c.willBeAdded > 0) && (
              <section>
                <div className="ir-section-head">
                  <div>
                    <h3>Records that will be created</h3>
                    <p>New programmes, groups, courses, and teaching assignments that do not yet exist.</p>
                  </div>
                </div>
                <div className="ir-table-wrap">
                  <table className="ir-plan-table">
                    <thead>
                      <tr>
                        <th>Record type</th>
                        <th>Already in system</th>
                        <th>Will be added</th>
                        <th>Examples</th>
                      </tr>
                    </thead>
                    <tbody>
                      {preview.willCreate
                        .filter((c) => c.willBeAdded > 0)
                        .map((c) => (
                          <tr key={c.recordType}>
                            <td><strong>{c.recordType}</strong></td>
                            <td style={{ color: 'var(--text-muted)' }}>{c.alreadyThere}</td>
                            <td className="added-count">+{c.willBeAdded}</td>
                            <td className="examples-cell">{c.examples.join(' · ')}</td>
                          </tr>
                        ))}
                    </tbody>
                  </table>
                </div>
              </section>
            )}

            {/* Per-tab empty states */}
            {activeTab === 'conflicts' && preview.conflicts.length === 0 && (
              <div className="ir-empty">
                <CircleCheck size={32} style={{ color: 'var(--ok)' }} />
                <strong>No scheduling clashes</strong>
                <span>All classes in this file fit without conflicts.</span>
              </div>
            )}
            {activeTab === 'blocking' && blockingIssues.length === 0 && (
              <div className="ir-empty">
                <CircleCheck size={32} style={{ color: 'var(--ok)' }} />
                <strong>No blocked items</strong>
                <span>All classes can be imported without mandatory resolutions.</span>
              </div>
            )}
            {activeTab === 'plan' && !preview.willCreate.some((c) => c.willBeAdded > 0) && (
              <div className="ir-empty">
                <CircleCheck size={32} style={{ color: 'var(--ok)' }} />
                <strong>Nothing new to create</strong>
                <span>All programmes, groups, and courses already exist in the system.</span>
              </div>
            )}
          </div>
        </div>

        {/* ── Sticky footer ── */}
        <div className="ir-foot">
          <div className="ir-foot-info">
            {unresolvedBlocking.length > 0 ? (
              <span className="ir-foot-blocking">
                <CircleAlert size={14} />
                {unresolvedBlocking.length} blocking issue{unresolvedBlocking.length !== 1 ? 's' : ''} must be resolved
              </span>
            ) : t.willImport > 0 ? (
              <>
                <span className="ir-foot-count">{t.willImport}</span>
                {' '}class{t.willImport !== 1 ? 'es' : ''} ready to import
                {t.withWarnings > 0 && (
                  <span style={{ color: 'var(--warn)', marginLeft: 8 }}>
                    · {t.withWarnings} with clash warning{t.withWarnings !== 1 ? 's' : ''}
                  </span>
                )}
              </>
            ) : (
              <span>No classes to import</span>
            )}
          </div>

          <button className="btn" onClick={handleClose}>Cancel</button>

          <button
            className="btn btn-primary"
            disabled={!canCommit}
            onClick={() => commit.mutate()}
            title={
              unresolvedBlocking.length > 0
                ? 'Resolve all blocked items first'
                : t.willImport === 0
                ? 'There are no classes to import'
                : undefined
            }
          >
            <Upload size={15} />
            {commit.isPending
              ? 'Importing…'
              : `Confirm import · ${t.willImport} class${t.willImport !== 1 ? 'es' : ''}`}
          </button>
        </div>
      </div>
    </div>
  )
}

// ─── Sub-components ───────────────────────────────────────────────────────────

function IrHead({
  title,
  subtitle,
  onClose,
}: {
  title: string
  subtitle: React.ReactNode
  onClose: () => void
}) {
  return (
    <div className="ir-head">
      <div className="ir-head-text">
        <h2>{title}</h2>
        <p>{subtitle}</p>
      </div>
      <button className="icon-btn" onClick={onClose} aria-label="Close">
        <X size={18} />
      </button>
    </div>
  )
}

function IrStat({
  value,
  label,
  tone,
  icon,
}: {
  value: number
  label: string
  tone?: 'ok' | 'warn' | 'bad' | 'info'
  icon: React.ReactNode
}) {
  return (
    <div className={`ir-stat ${tone ?? ''}`}>
      <div className="ir-stat-icon" style={{ color: tone ? `var(--${tone})` : 'var(--text-faint)' }}>
        {icon}
      </div>
      <div className="ir-stat-value">{value}</div>
      <div className="ir-stat-label">{label}</div>
    </div>
  )
}

function IssueCard({
  issue,
  value,
  onChange,
}: {
  issue: ImportIssue
  value: string | null
  onChange: (id: string, choice: string | null) => void
}) {
  const [showClasses, setShowClasses] = useState(false)
  const answered = value !== null && value !== ''
  const tone = answered ? 'ok' : issue.blocking ? 'bad' : 'warn'

  return (
    <div className={`ir-issue-card ${answered ? 'resolved' : issue.blocking ? 'blocking' : 'warning'}`}>
      {/* Card header */}
      <div className="ir-issue-header" onClick={() => setShowClasses((s) => !s)}>
        <div className={`ir-issue-icon ${tone}`}>
          {answered
            ? <CheckCircle2 size={14} />
            : issue.blocking
            ? <CircleAlert size={14} />
            : <TriangleAlert size={14} />}
        </div>

        <div className="ir-issue-meta">
          <div className="ir-issue-title">
            {issue.title}
            <span className={`ir-issue-chip ${issue.blocking && !answered ? 'bad' : answered ? '' : 'warn'}`}>
              {issue.blocking && !answered ? 'Blocked' : answered ? 'Resolved' : 'Warning'}
            </span>
            <span className="ir-issue-chip">
              {issue.affectedClasses} class{issue.affectedClasses !== 1 ? 'es' : ''}
            </span>
          </div>
          <div className="ir-issue-detail">{issue.detail}</div>
          {!answered && issue.whatHappensIfIgnored && (
            <div style={{ fontSize: 11, color: issue.blocking ? 'var(--bad)' : 'var(--text-faint)', marginTop: 4 }}>
              {issue.whatHappensIfIgnored}
            </div>
          )}
        </div>

        <div style={{ color: 'var(--text-faint)', flexShrink: 0 }}>
          {showClasses ? <ChevronDown size={16} /> : <ChevronRight size={16} />}
        </div>
      </div>

      {/* Affected classes (collapsible) */}
      {showClasses && issue.where.length > 0 && (
        <div className="ir-issue-classes">
          <div className="ir-classes-list">
            {issue.where.map((w, i) => (
              <span key={i} className="ir-class-tag">{w}</span>
            ))}
          </div>
        </div>
      )}

      {/* Resolution row */}
      <div className="ir-issue-resolve">
        <span className="ir-resolve-label">
          {issue.blocking ? 'Resolution' : 'Set teacher to'}
        </span>
        <select
          className="ir-resolve-select"
          value={value ?? ''}
          onChange={(e) => onChange(issue.id, e.target.value || null)}
          aria-label={issue.title}
        >
          <option value="">
            {issue.blocking ? '— Leave this class out' : '— Leave unset (TBA)'}
          </option>
          {issue.options.map((o) => (
            <option key={o.value} value={o.value}>
              {o.label}{o.value === issue.suggestedValue ? ' ✓ suggested' : ''}
            </option>
          ))}
        </select>

        {answered && (
          <span className="badge badge-ok ir-resolve-badge">
            <CheckCircle2 size={10} /> Resolved
          </span>
        )}
        {!answered && issue.blocking && (
          <span className="badge badge-bad ir-resolve-badge">Required</span>
        )}
      </div>
    </div>
  )
}

function ConflictRow({ conflict }: { conflict: ImportConflict }) {
  return (
    <div className="ir-conflict-row">
      <TriangleAlert size={16} />
      <div className="ir-conflict-row-body">
        <div className="ir-conflict-row-msg">{conflict.message}</div>
        {conflict.where && <div className="ir-conflict-row-where">{conflict.where}</div>}
      </div>
    </div>
  )
}

function SessionsSection({ sessions }: { sessions: ImportSession[] }) {
  const [showAll, setShowAll] = useState(false)
  const [filter, setFilter] = useState<'all' | 'warn' | 'skip'>('all')

  const filtered = sessions.filter((s) => {
    if (filter === 'warn') return s.willImport && s.warnings.length > 0
    if (filter === 'skip') return !s.willImport
    return true
  })

  const visible = showAll ? filtered : filtered.slice(0, 15)

  const warnCount = sessions.filter((s) => s.willImport && s.warnings.length > 0).length
  const skipCount = sessions.filter((s) => !s.willImport).length

  return (
    <section>
      <div className="ir-section-head" style={{ justifyContent: 'space-between' }}>
        <div>
          <h3>All classes ({sessions.length})</h3>
          <p>Full list of classes parsed from the PDF.</p>
        </div>
        {/* Filter buttons */}
        <div className="seg" style={{ flexShrink: 0 }}>
          <button
            className={filter === 'all' ? 'on' : ''}
            onClick={() => { setFilter('all'); setShowAll(false) }}
          >
            All
          </button>
          {warnCount > 0 && (
            <button
              className={filter === 'warn' ? 'on' : ''}
              onClick={() => { setFilter('warn'); setShowAll(false) }}
            >
              Clashes ({warnCount})
            </button>
          )}
          {skipCount > 0 && (
            <button
              className={filter === 'skip' ? 'on' : ''}
              onClick={() => { setFilter('skip'); setShowAll(false) }}
            >
              Skipped ({skipCount})
            </button>
          )}
        </div>
      </div>

      <div className="ir-table-wrap">
        <div className="ir-table-scroll">
          <table className="ir-session-table">
            <thead>
              <tr>
                <th style={{ width: 6 }}></th>
                <th>Day</th>
                <th>Periods</th>
                <th>Course</th>
                <th>Type</th>
                <th>Room</th>
                <th>Teacher</th>
                <th>Groups</th>
              </tr>
            </thead>
            <tbody>
              {visible.map((s) => {
                const status = !s.willImport ? 'bad' : s.warnings.length > 0 ? 'warn' : 'ok'
                return (
                  <tr
                    key={s.index}
                    className={`${!s.willImport ? 'skipped' : ''} ${s.warnings.length > 0 ? 'has-warn' : ''}`}
                  >
                    <td>
                      <span className={`ir-session-status ${status}`} title={
                        status === 'bad' ? 'Will be skipped' : status === 'warn' ? 'Has clash warning' : 'Ready to import'
                      } />
                    </td>
                    <td style={{ whiteSpace: 'nowrap', fontWeight: 500 }}>{s.day}</td>
                    <td style={{ whiteSpace: 'nowrap', fontVariantNumeric: 'tabular-nums', fontWeight: 600 }}>
                      {periodLabel(s.startPeriod, s.periodCount)}
                    </td>
                    <td>
                      <span style={{ fontWeight: 700 }}>{s.courseCode ?? '—'}</span>
                      {s.courseName && <div style={{ fontSize: 11, color: 'var(--text-muted)', marginTop: 1 }}>{s.courseName}</div>}
                      {!s.willImport && s.skipReason && (
                        <div className="ir-session-skip-reason">{s.skipReason}</div>
                      )}
                      {s.warnings.map((w, i) => (
                        <div key={i} className="ir-session-warning">{w}</div>
                      ))}
                    </td>
                    <td>
                      <span className={`badge badge-type type-${s.type}`}>{s.type}</span>
                    </td>
                    <td style={{ fontVariantNumeric: 'tabular-nums', color: s.roomCode ? 'var(--text)' : 'var(--text-faint)' }}>
                      {s.roomCode ?? '—'}
                    </td>
                    <td>
                      {s.staffPending
                        ? <span className="badge badge-warn">TBA</span>
                        : <span style={{ fontSize: 12 }}>{s.staff.join(', ')}</span>}
                    </td>
                    <td style={{ fontSize: 11, color: 'var(--text-muted)' }}>
                      {s.groups.join(', ')}
                    </td>
                  </tr>
                )
              })}
            </tbody>
          </table>
        </div>
      </div>

      {filtered.length > visible.length && (
        <button
          className="btn btn-sm"
          style={{ marginTop: 8 }}
          onClick={() => setShowAll(true)}
        >
          Show all {filtered.length} classes
        </button>
      )}

      {filtered.length === 0 && (
        <div className="ir-empty">
          <CircleCheck size={24} style={{ color: 'var(--ok)' }} />
          <span>No classes match this filter</span>
        </div>
      )}
    </section>
  )
}
