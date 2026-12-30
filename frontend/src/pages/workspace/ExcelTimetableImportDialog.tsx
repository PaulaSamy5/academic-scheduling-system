import { useMemo, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  FileSpreadsheet,
  Info,
  Link2,
  LoaderCircle,
  Plus,
  Sparkles,
  UserX,
  XCircle,
} from 'lucide-react'
import { excelTimetableImportApi, keys, useCourses, useGroups, usePrograms, useRooms, useStaff } from '../../api/hooks'
import {
  COMPONENT_LABEL,
  LEVELS,
  OPTIONAL_COMPONENTS,
  levelsForTerm,
  levelLabel,
  type EmploymentType,
  type ExcelCellDecision,
  type ExcelCellDecisionItem,
  type ExcelDecisionKind,
  type ExcelEntityIssue,
  type ExcelEntityKind,
  type ExcelEntityResolution,
  type ExcelImportCommitResult,
  type ExcelImportPreview,
  type ExcelImportResolutions,
  type ExcelInspectResult,
  type RoomType,
  type SessionType,
  type StaffRole,
  type Term,
} from '../../api/types'
import { ErrorNotice, Field, Modal, Segmented } from '../../components/ui'
import { useToast } from '../../components/toast'
import './excel-import.css'

type Step = 'upload' | 'resolve' | 'preview' | 'done'
type ResolveTab = 'entities' | 'decisions' | 'merges' | 'skipped'

const KIND_LABEL: Record<ExcelEntityKind, string> = {
  room: 'Room',
  staff: 'Staff',
  course: 'Course',
  group: 'Group',
}

const DECISION_LABEL: Record<ExcelDecisionKind, string> = {
  sessionType: 'Session type',
  noGroup: 'Missing group',
  adjacentMerge: 'Adjacent duplicates',
  linePair: 'Line mismatch',
}

function entityKey(r: { kind: ExcelEntityKind; key: string }) {
  return `${r.kind}:${r.key}`
}

function decisionKey(d: { kind: ExcelDecisionKind; key: string }) {
  return `${d.kind}:${d.key}`
}

export default function ExcelTimetableImportDialog({
  term,
  onClose,
}: {
  term: Term
  onClose: () => void
}) {
  const client = useQueryClient()
  const toast = useToast()
  const inputRef = useRef<HTMLInputElement>(null)

  const { data: rooms = [] } = useRooms()
  const { data: staff = [] } = useStaff()
  const { data: courses = [] } = useCourses()
  const { data: programs = [] } = usePrograms()
  const { data: groups = [] } = useGroups(term.academicYearId, term.id)

  const [step, setStep] = useState<Step>('upload')
  const [resolveTab, setResolveTab] = useState<ResolveTab>('entities')
  const [dragOver, setDragOver] = useState(false)
  const [busy, setBusy] = useState(false)
  const [error, setError] = useState<unknown>(null)

  const [file, setFile] = useState<File | null>(null)
  const [inspect, setInspect] = useState<ExcelInspectResult | null>(null)
  const [coursesSheet, setCoursesSheet] = useState('')
  const [staffSheet, setStaffSheet] = useState('')

  const [entityMap, setEntityMap] = useState<Map<string, ExcelEntityResolution>>(() => new Map())
  const [decisionMap, setDecisionMap] = useState<Map<string, ExcelCellDecision>>(() => new Map())
  const [preview, setPreview] = useState<ExcelImportPreview | null>(null)
  const [commitResult, setCommitResult] = useState<ExcelImportCommitResult | null>(null)

  const [addModal, setAddModal] = useState<ExcelEntityIssue | null>(null)
  const [sessionFilter, setSessionFilter] = useState<'all' | 'conflicts' | 'warnings' | 'skipped'>('all')

  const buildResolutions = (
    eMap: Map<string, ExcelEntityResolution> = entityMap,
    dMap: Map<string, ExcelCellDecision> = decisionMap,
  ): ExcelImportResolutions => ({
    entities: [...eMap.values()],
    decisions: [...dMap.values()],
  })

  async function handleFile(chosen: File) {
    if (!chosen.name.toLowerCase().endsWith('.xlsx')) {
      setError('Only .xlsx Excel files are supported.')
      return
    }
    setBusy(true)
    setError(null)
    try {
      const info = await excelTimetableImportApi.inspect(term.id, chosen)
      setFile(chosen)
      setInspect(info)
      setCoursesSheet(info.suggestedCoursesSheet ?? info.sheets[0]?.name ?? '')
      setStaffSheet(info.suggestedStaffSheet ?? info.sheets[1]?.name ?? '')
      setEntityMap(new Map())
      setDecisionMap(new Map())
      setPreview(null)
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

  async function refreshPreview(
    eMap: Map<string, ExcelEntityResolution> = entityMap,
    dMap: Map<string, ExcelCellDecision> = decisionMap,
    goToResolve = false,
  ) {
    if (!file || !coursesSheet || !staffSheet) return
    setBusy(true)
    setError(null)
    try {
      const p = await excelTimetableImportApi.preview(term.id, file, coursesSheet, staffSheet, buildResolutions(eMap, dMap))
      setPreview(p)
      if (goToResolve) {
        setStep('resolve')
        if (p.totals.pendingEntityDecisions > 0) setResolveTab('entities')
        else if (p.totals.pendingCellDecisions > 0) setResolveTab('decisions')
        else setStep('preview')
      }
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

  function applyEntityResolution(res: ExcelEntityResolution) {
    const next = new Map(entityMap)
    next.set(entityKey(res), res)
    setEntityMap(next)
    void refreshPreview(next, decisionMap)
  }

  function applyDecision(dec: ExcelCellDecision) {
    const next = new Map(decisionMap)
    next.set(decisionKey(dec), dec)
    setDecisionMap(next)
    void refreshPreview(entityMap, next)
  }

  function applyBulkSuggested(kind?: ExcelDecisionKind) {
    if (!preview) return
    const next = new Map(decisionMap)
    for (const d of preview.cellDecisions) {
      if (kind && d.kind !== kind) continue
      if (d.suggestedChoice) {
        next.set(decisionKey(d), { kind: d.kind, key: d.key, choice: d.suggestedChoice })
      }
    }
    setDecisionMap(next)
    void refreshPreview(entityMap, next)
  }

  function applyBulkDecision(kind: ExcelDecisionKind, choice: string) {
    if (!preview) return
    const next = new Map(decisionMap)
    for (const d of preview.cellDecisions) {
      if (d.kind === kind) {
        next.set(decisionKey(d), { kind: d.kind, key: d.key, choice })
      }
    }
    setDecisionMap(next)
    void refreshPreview(entityMap, next)
  }

  async function handleCommit() {
    if (!file || !preview || !preview.canCommit) return
    setBusy(true)
    setError(null)
    try {
      const res = await excelTimetableImportApi.commit(term.id, file, coursesSheet, staffSheet, buildResolutions())
      setCommitResult(res)
      setStep('done')
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(term.id) }),
        client.invalidateQueries({ queryKey: keys.offerings(term.id) }),
        client.invalidateQueries({ queryKey: keys.rooms }),
        client.invalidateQueries({ queryKey: keys.staff }),
        client.invalidateQueries({ queryKey: keys.courses }),
        client.invalidateQueries({ queryKey: keys.groups(term.academicYearId) }),
      ])
      toast.success(`Imported ${res.sessionsCreated} session(s) into ${term.label}`)
    } catch (e) {
      setError(e)
    } finally {
      setBusy(false)
    }
  }

  const existingOptionsFor = (kind: ExcelEntityKind): { id: number; label: string }[] => {
    switch (kind) {
      case 'room': return rooms.map((r) => ({ id: r.id, label: `${r.code} (${r.type})` }))
      case 'staff': return staff.map((s) => ({ id: s.id, label: `${s.fullName} (${s.role === 'Doctor' ? 'Dr' : 'TA'})` }))
      case 'course': return courses.map((c) => ({ id: c.id, label: `${c.code} — ${c.name}` }))
      case 'group': return groups.map((g) => ({ id: g.id, label: g.displayName }))
    }
  }

  const decisionGroups = useMemo(() => {
    const map = new Map<ExcelDecisionKind, ExcelCellDecisionItem[]>()
    for (const d of preview?.cellDecisions ?? []) {
      const arr = map.get(d.kind) ?? []
      arr.push(d)
      map.set(d.kind, arr)
    }
    return map
  }, [preview])

  const filteredSessions = useMemo(() => {
    const list = preview?.sessions ?? []
    if (sessionFilter === 'conflicts') return list.filter((s) => s.issues.some((i) => i.severity === 'Conflict'))
    if (sessionFilter === 'warnings') return list.filter((s) => s.issues.some((i) => i.severity === 'Warning'))
    if (sessionFilter === 'skipped') return list.filter((s) => !s.willImport)
    return list
  }, [preview, sessionFilter])

  const canAnalyze = !!file && !!coursesSheet && !!staffSheet && coursesSheet !== staffSheet && !inspect?.termHasExistingSessions

  const footer = step === 'upload' ? (
    <>
      <button type="button" className="btn" onClick={onClose} disabled={busy}>Cancel</button>
      <button type="button" className="btn btn-primary" disabled={!canAnalyze || busy} onClick={() => void refreshPreview(entityMap, decisionMap, true)}>
        {busy ? <LoaderCircle size={14} className="spin" /> : <Sparkles size={14} />}
        Analyze sheets
      </button>
    </>
  ) : step === 'resolve' ? (
    <>
      <button type="button" className="btn" onClick={() => setStep('upload')} disabled={busy}>Back</button>
      <button type="button" className="btn" onClick={onClose} disabled={busy}>Cancel</button>
      <button type="button" className="btn btn-primary" disabled={busy || !preview} onClick={() => setStep('preview')}>
        Preview import
        {preview && (preview.totals.pendingEntityDecisions + preview.totals.pendingCellDecisions > 0) && (
          <span> ({preview.totals.pendingEntityDecisions + preview.totals.pendingCellDecisions} pending)</span>
        )}
      </button>
    </>
  ) : step === 'preview' ? (
    <>
      <button type="button" className="btn" onClick={() => setStep('resolve')} disabled={busy}>Back to review</button>
      <button type="button" className="btn" onClick={onClose} disabled={busy}>Cancel (write nothing)</button>
      <button type="button" className="btn btn-primary" disabled={busy || !preview?.canCommit} onClick={() => void handleCommit()}>
        {busy ? <LoaderCircle size={14} className="spin" /> : <CheckCircle2 size={14} />}
        Confirm &amp; import {preview?.totals.sessionsToCreate ?? 0} session(s)
      </button>
    </>
  ) : (
    <button type="button" className="btn btn-primary" onClick={onClose}>Done</button>
  )

  return (
    <>
      <Modal
        wide
        title="Import timetable from Excel"
        subtitle={`${term.label} · 2-sheet grid (.xlsx) · Nothing is saved until final confirm`}
        onClose={onClose}
        busy={busy}
        footer={footer}
      >
        <div className="exi-steps" aria-label="Import steps">
          <span className={`exi-step ${step === 'upload' ? 'is-active' : 'is-done'}`}>1. Upload &amp; sheets</span>
          <span className={`exi-step ${step === 'resolve' ? 'is-active' : step === 'preview' || step === 'done' ? 'is-done' : ''}`}>2. Match &amp; resolve</span>
          <span className={`exi-step ${step === 'preview' ? 'is-active' : step === 'done' ? 'is-done' : ''}`}>3. Preview &amp; confirm</span>
        </div>

        <ErrorNotice error={error} />

        {inspect?.termHasExistingSessions && (
          <div className="notice notice-bad" role="alert" style={{ marginBottom: 12 }}>
            <XCircle size={16} />
            <span>
              <strong>Import blocked:</strong> {term.label} already has <strong>{inspect.existingSessionCount}</strong> session(s) on the timetable.
              To protect existing data, Excel import only runs on an empty term.
            </span>
          </div>
        )}

        {/* ── STEP 1: Upload & sheet mapping ── */}
        {step === 'upload' && (
          <div className="stack">
            <div
              className={`exi-drop ${dragOver ? 'is-over' : ''}`}
              role="button"
              tabIndex={0}
              onClick={() => inputRef.current?.click()}
              onKeyDown={(e) => { if (e.key === 'Enter' || e.key === ' ') inputRef.current?.click() }}
              onDragOver={(e) => { e.preventDefault(); setDragOver(true) }}
              onDragLeave={() => setDragOver(false)}
              onDrop={(e) => {
                e.preventDefault()
                setDragOver(false)
                const dropped = e.dataTransfer.files?.[0]
                if (dropped) void handleFile(dropped)
              }}
            >
              <input
                ref={inputRef}
                type="file"
                accept=".xlsx"
                hidden
                onChange={(e) => {
                  const picked = e.target.files?.[0]
                  if (picked) void handleFile(picked)
                  e.target.value = ''
                }}
              />
              <span className="exi-drop-icon">{busy ? <LoaderCircle size={22} className="spin" /> : <FileSpreadsheet size={22} />}</span>
              <strong>{file ? file.name : 'Choose an Excel (.xlsx) workbook'}</strong>
              <span className="muted small">
                {inspect
                  ? `${inspect.sheets.length} sheet(s) detected · click or drop another file to replace`
                  : '2 sheets: Row 1 = Days, Row 2 = Periods 1–7, Column A = Rooms, merged cells = duration'}
              </span>
            </div>

            {inspect && inspect.sheets.length > 0 && (
              <div className="exi-sheet-grid">
                <Field label="Courses sheet" hint="Sheet with course names, codes and groups">
                  <select className="select" value={coursesSheet} onChange={(e) => setCoursesSheet(e.target.value)}>
                    {inspect.sheets.map((s) => (
                      <option key={s.name} value={s.name}>
                        {s.name} ({s.mergedCellCount} merged)
                      </option>
                    ))}
                  </select>
                </Field>
                <Field label="Staff sheet" hint="Sheet with Dr / TA names">
                  <select className="select" value={staffSheet} onChange={(e) => setStaffSheet(e.target.value)}>
                    {inspect.sheets.map((s) => (
                      <option key={s.name} value={s.name}>
                        {s.name} ({s.mergedCellCount} merged)
                      </option>
                    ))}
                  </select>
                </Field>
              </div>
            )}

            {inspect && coursesSheet && staffSheet && coursesSheet === staffSheet && (
              <p className="small" style={{ color: 'var(--bad)' }}>Choose two different sheets for courses and staff.</p>
            )}
          </div>
        )}

        {/* ── STEP 2: Resolve entities & cell rules ── */}
        {step === 'resolve' && preview && (
          <div>
            <div className="exi-tabs" role="tablist">
              <button type="button" role="tab" aria-selected={resolveTab === 'entities'} className={`exi-tab ${resolveTab === 'entities' ? 'on' : ''}`} onClick={() => setResolveTab('entities')}>
                Entities <span className="exi-tab-count">{preview.totals.pendingEntityDecisions}/{preview.entityIssues.length}</span>
              </button>
              <button type="button" role="tab" aria-selected={resolveTab === 'decisions'} className={`exi-tab ${resolveTab === 'decisions' ? 'on' : ''}`} onClick={() => setResolveTab('decisions')}>
                Cell decisions <span className="exi-tab-count">{preview.totals.pendingCellDecisions}/{preview.cellDecisions.length}</span>
              </button>
              <button type="button" role="tab" aria-selected={resolveTab === 'merges'} className={`exi-tab ${resolveTab === 'merges' ? 'on' : ''}`} onClick={() => setResolveTab('merges')}>
                Merge mismatches <span className="exi-tab-count">{preview.mergeMismatches.length}</span>
              </button>
              <button type="button" role="tab" aria-selected={resolveTab === 'skipped'} className={`exi-tab ${resolveTab === 'skipped' ? 'on' : ''}`} onClick={() => setResolveTab('skipped')}>
                Skipped / excluded <span className="exi-tab-count">{preview.skippedCells.length}</span>
              </button>
            </div>

            {resolveTab === 'entities' && (
              <div className="exi-list">
                {preview.entityIssues.length === 0 ? (
                  <p className="muted">All rooms, staff, courses and groups matched existing records exactly.</p>
                ) : preview.entityIssues.map((issue) => (
                  <div key={entityKey(issue)} className={`exi-card ${issue.resolved ? 'is-resolved' : ''}`}>
                    <div className="exi-card-head">
                      <div className="exi-card-title">
                        <span className="badge">{KIND_LABEL[issue.kind]}</span>
                        <span>{issue.rawText}</span>
                        <span className="badge">{issue.status}</span>
                        <span className="faint small">×{issue.occurrences}</span>
                      </div>
                      {issue.resolved && (
                        <span className="badge badge-ok"><Check size={11} /> {issue.resolutionSummary ?? 'Resolved'}</span>
                      )}
                    </div>
                    <div className="exi-cells">Cells: {issue.cellAddresses.slice(0, 8).join(', ')}{issue.cellAddresses.length > 8 ? ` (+${issue.cellAddresses.length - 8} more)` : ''}</div>

                    {issue.candidates.length > 0 && (
                      <div className="exi-actions">
                        <span className="faint small">Suggested:</span>
                        {issue.candidates.map((c) => (
                          <button
                            key={c.id}
                            type="button"
                            className="btn btn-sm"
                            title={`${c.reason} (${Math.round(c.score * 100)}%)`}
                            onClick={() => applyEntityResolution({ kind: issue.kind, key: issue.key, action: 'link', existingId: c.id })}
                          >
                            <Link2 size={12} /> {c.label}
                          </button>
                        ))}
                      </div>
                    )}

                    <div className="exi-actions">
                      <select
                        className="select"
                        style={{ maxWidth: 280, height: 30, fontSize: 12.5 }}
                        defaultValue=""
                        onChange={(e) => {
                          if (!e.target.value) return
                          applyEntityResolution({ kind: issue.kind, key: issue.key, action: 'link', existingId: Number(e.target.value) })
                        }}
                      >
                        <option value="">Link to existing {KIND_LABEL[issue.kind].toLowerCase()}…</option>
                        {existingOptionsFor(issue.kind).map((o) => (
                          <option key={o.id} value={o.id}>{o.label}</option>
                        ))}
                      </select>

                      <button type="button" className="btn btn-sm btn-primary" onClick={() => setAddModal(issue)}>
                        <Plus size={12} /> Add new
                      </button>

                      {issue.kind === 'staff' ? (
                        <button type="button" className="btn btn-sm" onClick={() => applyEntityResolution({ kind: 'staff', key: issue.key, action: 'tba' })}>
                          <UserX size={12} /> Leave Staff TBA
                        </button>
                      ) : (
                        <button type="button" className="btn btn-sm" onClick={() => applyEntityResolution({ kind: issue.kind, key: issue.key, action: 'skip' })}>
                          Skip
                        </button>
                      )}
                    </div>
                  </div>
                ))}
              </div>
            )}

            {resolveTab === 'decisions' && (
              <div>
                {preview.cellDecisions.length > 0 && (
                  <div className="exi-bulk-bar">
                    <span>Confirm suggested rules in bulk (never applied silently):</span>
                    <div className="exi-actions">
                      {decisionGroups.has('sessionType') && (
                        <button type="button" className="btn btn-sm btn-primary" onClick={() => applyBulkSuggested('sessionType')}>
                          Accept all suggested types
                        </button>
                      )}
                      {decisionGroups.has('noGroup') && (
                        <button type="button" className="btn btn-sm" onClick={() => applyBulkDecision('noGroup', 'wholeLevel')}>
                          Whole level for all missing groups
                        </button>
                      )}
                      {decisionGroups.has('adjacentMerge') && (
                        <>
                          <button type="button" className="btn btn-sm" onClick={() => applyBulkDecision('adjacentMerge', 'merge')}>
                            Merge all adjacent
                          </button>
                          <button type="button" className="btn btn-sm" onClick={() => applyBulkDecision('adjacentMerge', 'separate')}>
                            Keep all separate
                          </button>
                        </>
                      )}
                    </div>
                  </div>
                )}

                <div className="exi-list">
                  {preview.cellDecisions.length === 0 ? (
                    <p className="muted">No cell decisions needed.</p>
                  ) : preview.cellDecisions.map((d) => (
                    <div key={decisionKey(d)} className={`exi-card ${d.resolved ? 'is-resolved' : ''}`}>
                      <div className="exi-card-head">
                        <div className="exi-card-title">
                          <span className="badge">{DECISION_LABEL[d.kind]}</span>
                          <span>{d.title}</span>
                        </div>
                        {d.resolved && <span className="badge badge-ok"><Check size={11} /> {d.chosen}</span>}
                      </div>
                      <p className="muted small">{d.detail}</p>
                      <div className="exi-cells">Cells: {d.cellAddresses.join(', ')}</div>
                      <div className="exi-actions">
                        {d.options.map((opt) => (
                          <button
                            key={opt.value}
                            type="button"
                            className={`btn btn-sm ${d.chosen === opt.value ? 'btn-primary' : ''}`}
                            onClick={() => applyDecision({ kind: d.kind, key: d.key, choice: opt.value })}
                          >
                            {opt.label}{d.suggestedChoice === opt.value ? ' (suggested)' : ''}
                          </button>
                        ))}
                      </div>
                    </div>
                  ))}
                </div>
              </div>
            )}

            {resolveTab === 'merges' && (
              <div className="exi-list">
                {preview.mergeMismatches.length === 0 ? (
                  <p className="muted">All merged cell ranges match between the two sheets.</p>
                ) : preview.mergeMismatches.map((m) => (
                  <div key={m.cellAddress} className="exi-card">
                    <div className="exi-card-title">
                      <AlertTriangle size={14} style={{ color: 'var(--warn)' }} />
                      <span className="mono">{m.cellAddress}</span>
                    </div>
                    <p className="muted small">{m.detail}</p>
                  </div>
                ))}
              </div>
            )}

            {resolveTab === 'skipped' && (
              <div className="exi-list">
                {preview.skippedCells.length === 0 ? (
                  <p className="muted">No excluded or unreadable cells found.</p>
                ) : preview.skippedCells.map((sc, i) => (
                  <div key={`${sc.cellAddress}-${i}`} className="exi-card">
                    <div className="exi-card-title">
                      <span className="mono">{sc.cellAddress}</span>
                      <span className="badge">{sc.roomCode}</span>
                    </div>
                    <p className="small">{sc.reason}</p>
                    {(sc.rawCourse || sc.rawStaff) && (
                      <p className="faint small">{[sc.rawCourse, sc.rawStaff].filter(Boolean).join(' · ')}</p>
                    )}
                  </div>
                ))}
              </div>
            )}
          </div>
        )}

        {/* ── STEP 3: Preview & final confirm ── */}
        {step === 'preview' && preview && (
          <div>
            {(preview.totals.pendingEntityDecisions > 0 || preview.totals.pendingCellDecisions > 0) && (
              <div className="notice notice-warn" role="alert" style={{ marginBottom: 12 }}>
                <AlertTriangle size={15} />
                <span>
                  Still pending: <strong>{preview.totals.pendingEntityDecisions}</strong> entity match(es) and{' '}
                  <strong>{preview.totals.pendingCellDecisions}</strong> cell decision(s). Go back to resolve them before importing.
                </span>
              </div>
            )}

            <div className="exi-kpis">
              <div className="exi-kpi is-accent"><b>{preview.totals.sessionsToCreate}</b><span>Sessions to create</span></div>
              <div className={`exi-kpi ${preview.totals.withConflicts > 0 ? 'is-bad' : 'is-ok'}`}><b>{preview.totals.withConflicts}</b><span>With conflicts</span></div>
              <div className={`exi-kpi ${preview.totals.withWarnings > 0 ? 'is-warn' : ''}`}><b>{preview.totals.withWarnings}</b><span>With warnings</span></div>
              <div className="exi-kpi"><b>{preview.totals.newRooms + preview.totals.newStaff + preview.totals.newCourses + preview.totals.newGroups}</b><span>New records</span></div>
              <div className="exi-kpi"><b>{preview.totals.mergeMismatches}</b><span>Merge mismatches</span></div>
              <div className="exi-kpi"><b>{preview.totals.excludedRoomCells}</b><span>Excluded/skipped</span></div>
            </div>

            {(preview.totals.newRooms + preview.totals.newStaff + preview.totals.newCourses + preview.totals.newGroups) > 0 && (
              <p className="muted small" style={{ marginBottom: 10 }}>
                <Info size={12} style={{ verticalAlign: -2 }} /> Staged new records (created in the same transaction on confirm):{' '}
                {preview.totals.newRooms} room(s), {preview.totals.newStaff} staff, {preview.totals.newCourses} course(s), {preview.totals.newGroups} group(s).
              </p>
            )}

            <div className="exi-tabs">
              {(['all', 'conflicts', 'warnings', 'skipped'] as const).map((f) => (
                <button key={f} type="button" className={`exi-tab ${sessionFilter === f ? 'on' : ''}`} onClick={() => setSessionFilter(f)}>
                  {f === 'all' ? 'All' : f === 'conflicts' ? 'Conflicts' : f === 'warnings' ? 'Warnings' : 'Skipped'}
                </button>
              ))}
            </div>

            <div className="exi-table-wrap">
              <table className="exi-table">
                <thead>
                  <tr>
                    <th>Cell</th>
                    <th>Day / Periods</th>
                    <th>Room</th>
                    <th>Course</th>
                    <th>Type</th>
                    <th>Groups</th>
                    <th>Staff</th>
                    <th>Issues</th>
                  </tr>
                </thead>
                <tbody>
                  {filteredSessions.map((s) => (
                    <tr key={s.key} className={s.willImport ? '' : 'is-skipped'}>
                      <td className="mono">{s.cellAddress}</td>
                      <td>{s.day} P{s.startPeriod}{s.periodCount > 1 ? `–P${s.startPeriod + s.periodCount - 1}` : ''}</td>
                      <td>{s.isOnline ? 'Online' : s.roomLabel ?? '—'}</td>
                      <td><strong>{s.courseCode}</strong><br /><span className="faint">{s.courseName}</span></td>
                      <td>{s.type ?? <span style={{ color: 'var(--warn)' }}>Pending</span>}</td>
                      <td>{s.wholeLevel ? <span className="faint">Whole level</span> : s.groups.length > 0 ? s.groups.join(', ') : '—'}</td>
                      <td>{s.staffTba ? <span className="faint">TBA</span> : s.staff.join(', ')}</td>
                      <td>
                        {!s.willImport && <span className="faint">{s.skipReason ?? 'Skipped'}</span>}
                        {s.issues.map((iss, idx) => (
                          <div key={idx} className={`exi-issue-line ${iss.severity === 'Conflict' ? 'conflict' : 'warning'}`}>
                            {iss.severity === 'Conflict' ? <XCircle size={11} /> : <AlertTriangle size={11} />}
                            <span>{iss.message}</span>
                          </div>
                        ))}
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          </div>
        )}

        {/* ── STEP 4: Done ── */}
        {step === 'done' && commitResult && (
          <div className="exi-done-box">
            <CheckCircle2 size={38} style={{ color: 'var(--ok)' }} />
            <h3>Import completed for {term.label}</h3>
            <p className="muted">
              Created <strong>{commitResult.sessionsCreated}</strong> session(s),{' '}
              <strong>{commitResult.offeringsCreated}</strong> offering(s),{' '}
              <strong>{commitResult.roomsCreated}</strong> room(s),{' '}
              <strong>{commitResult.staffCreated}</strong> staff,{' '}
              <strong>{commitResult.coursesCreated}</strong> course(s), and{' '}
              <strong>{commitResult.groupsCreated}</strong> group(s).
            </p>
            {commitResult.sessionsSkipped > 0 && (
              <p className="faint small">{commitResult.sessionsSkipped} cell(s) were skipped.</p>
            )}
          </div>
        )}
      </Modal>

      {addModal && (
        <AddEntityModal
          issue={addModal}
          term={term}
          programs={programs}
          onClose={() => setAddModal(null)}
          onStage={(res) => {
            applyEntityResolution(res)
            setAddModal(null)
          }}
        />
      )}
    </>
  )
}

/** Staged "Add new" modal matching existing Room / Staff / Course / Group forms — writes nothing until final commit. */
function AddEntityModal({
  issue,
  term,
  programs,
  onClose,
  onStage,
}: {
  issue: ExcelEntityIssue
  term: Term
  programs: { id: number; name: string; isActive: boolean }[]
  onClose: () => void
  onStage: (res: ExcelEntityResolution) => void
}) {
  // Room state
  const [roomCode, setRoomCode] = useState(issue.rawText)
  const [roomType, setRoomType] = useState<RoomType | ''>('')

  // Staff state
  const [fullName, setFullName] = useState(issue.rawText.replace(/^(dr|prof|t\.?\s*a)\.?\s*/i, '').trim() || issue.rawText)
  const [role, setRole] = useState<StaffRole>(/^(t\.?\s*a\.?)\b/i.test(issue.rawText) ? 'TeachingAssistant' : 'Doctor')
  const [email, setEmail] = useState('')
  const [employmentType, setEmploymentType] = useState<EmploymentType>('FullTime')

  // Course state
  const codeGuess = issue.rawText.match(/[A-Za-z]{2,6}[\s.-]*\d{3}[A-Za-z]?/)?.[0]?.replace(/[-.]/g, ' ').replace(/\s+/, ' ').toUpperCase() ?? ''
  const [courseCode, setCourseCode] = useState(codeGuess)
  const [courseName, setCourseName] = useState(issue.rawText)
  const [lecturePeriods, setLecturePeriods] = useState(2)
  const [components, setComponents] = useState<SessionType[]>(['Lecture', 'Tutorial', 'Lab'])

  // Group state
  const [groupName, setGroupName] = useState(issue.rawText)
  const [programId, setProgramId] = useState<number | ''>(programs.find((p) => p.isActive)?.id ?? '')
  const [level, setLevel] = useState<number>(LEVELS[0])
  const [studentCount, setStudentCount] = useState('')

  const [formError, setFormError] = useState<string | null>(null)

  const handleSave = () => {
    setFormError(null)
    if (issue.kind === 'room') {
      if (!roomCode.trim()) return setFormError('Room code is required.')
      if (!roomType) return setFormError('Room type is required (Lecture or Lab).')
      onStage({ kind: 'room', key: issue.key, action: 'create', newRoom: { code: roomCode.trim(), type: roomType } })
    } else if (issue.kind === 'staff') {
      if (!fullName.trim()) return setFormError('Full name is required.')
      onStage({
        kind: 'staff',
        key: issue.key,
        action: 'create',
        newStaff: { fullName: fullName.trim(), role, email: email.trim() || null, employmentType },
      })
    } else if (issue.kind === 'course') {
      if (!courseCode.trim() || !courseName.trim()) return setFormError('Course code and name are required.')
      onStage({
        kind: 'course',
        key: issue.key,
        action: 'create',
        newCourse: { code: courseCode.trim().toUpperCase(), name: courseName.trim(), lecturePeriods, components },
      })
    } else {
      if (!groupName.trim()) return setFormError('Group name is required.')
      onStage({
        kind: 'group',
        key: issue.key,
        action: 'create',
        newGroup: {
          name: groupName.trim(),
          programId: programId === '' ? null : programId,
          level,
          studentCount: studentCount.trim() ? Number(studentCount) : null,
        },
      })
    }
  }

  const toggleComp = (c: SessionType) =>
    setComponents((prev) => (prev.includes(c) ? prev.filter((x) => x !== c) : [...prev, c]))

  return (
    <Modal
      title={`Add new ${KIND_LABEL[issue.kind].toLowerCase()}`}
      subtitle="Staged in memory — saved only when you confirm the import."
      onClose={onClose}
      footer={
        <>
          <button type="button" className="btn" onClick={onClose}>Cancel</button>
          <button type="button" className="btn btn-primary" onClick={handleSave}>Stage for import</button>
        </>
      }
    >
      {formError && <div className="notice notice-bad" role="alert"><AlertTriangle size={14} /><span>{formError}</span></div>}

      {issue.kind === 'room' && (
        <div className="stack-sm">
          <Field label="Room code">
            <input className="input" autoFocus value={roomCode} onChange={(e) => setRoomCode(e.target.value)} />
          </Field>
          <Field label="Room type (required)">
            <select className="select" value={roomType} onChange={(e) => setRoomType(e.target.value as RoomType | '')}>
              <option value="">Choose room type…</option>
              <option value="Lecture">Lecture</option>
              <option value="Lab">Lab</option>
            </select>
          </Field>
        </div>
      )}

      {issue.kind === 'staff' && (
        <div className="stack-sm">
          <Field label="Full name">
            <input className="input" autoFocus value={fullName} onChange={(e) => setFullName(e.target.value)} />
          </Field>
          <Field label="Role">
            <Segmented
              options={[{ value: 'Doctor', label: 'Doctor' }, { value: 'TeachingAssistant', label: 'Teaching Assistant' }]}
              value={role}
              onChange={(v) => setRole(v as StaffRole)}
            />
          </Field>
          <Field label="Employment type">
            <Segmented
              options={[{ value: 'FullTime', label: 'Full-time' }, { value: 'PartTime', label: 'Part-time' }]}
              value={employmentType}
              onChange={(v) => setEmploymentType(v as EmploymentType)}
            />
          </Field>
          <Field label="Email (optional)">
            <input className="input" type="email" value={email} onChange={(e) => setEmail(e.target.value)} placeholder="name@university.edu" />
          </Field>
        </div>
      )}

      {issue.kind === 'course' && (
        <div className="stack-sm">
          <Field label="Course code" hint='Example: "COS 203"'>
            <input className="input" autoFocus value={courseCode} onChange={(e) => setCourseCode(e.target.value)} />
          </Field>
          <Field label="Course name">
            <input className="input" value={courseName} onChange={(e) => setCourseName(e.target.value)} />
          </Field>
          <Field label="Lecture periods (50 min each)">
            <input className="input" type="number" min={1} max={7} value={lecturePeriods} onChange={(e) => setLecturePeriods(Number(e.target.value) || 2)} />
          </Field>
          <Field label="Components">
            <div className="row-wrap" style={{ gap: 8 }}>
              <span className="badge badge-ok">Lecture (always)</span>
              {OPTIONAL_COMPONENTS.map((c) => (
                <label key={c} className="check-row">
                  <input type="checkbox" checked={components.includes(c)} onChange={() => toggleComp(c)} />
                  <span>{COMPONENT_LABEL[c]}</span>
                </label>
              ))}
            </div>
          </Field>
        </div>
      )}

      {issue.kind === 'group' && (
        <div className="stack-sm">
          <Field label="Group name">
            <input className="input" autoFocus value={groupName} onChange={(e) => setGroupName(e.target.value)} />
          </Field>
          <Field label="Program (optional)">
            <select className="select" value={programId} onChange={(e) => setProgramId(e.target.value ? Number(e.target.value) : '')}>
              <option value="">Unassigned</option>
              {programs.filter((p) => p.isActive).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
            </select>
          </Field>
          <Field label="Level">
            <select className="select" value={level} onChange={(e) => setLevel(Number(e.target.value))}>
              {levelsForTerm(term.type).map((l) => <option key={l} value={l}>{levelLabel(l)}</option>)}
            </select>
          </Field>
          <Field label="Student count (optional)">
            <input className="input" type="number" min={1} value={studentCount} onChange={(e) => setStudentCount(e.target.value)} />
          </Field>
        </div>
      )}
    </Modal>
  )
}
