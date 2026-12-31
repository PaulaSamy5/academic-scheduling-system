import { useMemo, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  AlertTriangle,
  Check,
  CheckCircle2,
  ChevronDown,
  FileSpreadsheet,
  Info,
  LoaderCircle,
  Sparkles,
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
import SearchableSelect, { MultiSearchableSelect, type SearchableOption } from './SearchableSelect'
import './excel-import.css'

type Step = 'upload' | 'resolve' | 'preview' | 'done'

const KIND_ORDER: ExcelEntityKind[] = ['staff', 'room', 'course', 'group']

const KIND_LABEL: Record<ExcelEntityKind, string> = {
  room: 'Room',
  staff: 'Staff',
  course: 'Course',
  group: 'Group',
}

const KIND_PLURAL: Record<ExcelEntityKind, string> = {
  staff: 'Staff',
  room: 'Rooms',
  course: 'Courses',
  group: 'Groups',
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

/**
 * Returns the single suggested match for an unresolved entity, or null when ambiguous / manual choice is needed.
 * - Staff: ONLY when exactly ONE candidate matches (never picks between 2+ people, e.g. two "Omar").
 * - Courses/Rooms: 1 candidate, or top candidate clearly leads (>= 90% and >= 5% ahead).
 */
function pickSingleSuggestion(issue: ExcelEntityIssue) {
  if (issue.resolved || issue.requiresGroupScope || issue.status === 'ambiguous' || issue.candidates.length === 0) return null
  if (issue.kind === 'staff') {
    return issue.candidates.length === 1 ? issue.candidates[0] : null
  }
  if (issue.candidates.length === 1) return issue.candidates[0]
  const [first, second] = issue.candidates
  if (first.score >= 0.9 && first.score - second.score >= 0.05) return first
  return null
}

function encodeScope(s: { programId: number; level: number; sectionId: number | null }) {
  return `scope:${s.programId}:${s.level}:${s.sectionId ?? 'none'}`
}

function decodeScope(val: string) {
  const parts = val.split(':')
  return {
    programId: Number(parts[1]),
    level: Number(parts[2]),
    sectionId: parts[3] === 'none' ? null : Number(parts[3]),
  }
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
  const [ruleFilter, setRuleFilter] = useState<'all' | ExcelDecisionKind>('all')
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
  const [expandedDetails, setExpandedDetails] = useState<Set<string>>(() => new Set())
  const [sessionFilter, setSessionFilter] = useState<'all' | 'conflicts' | 'warnings' | 'skipped'>('all')

  const toggleDetail = (id: string) => {
    setExpandedDetails((prev) => {
      const next = new Set(prev)
      if (next.has(id)) next.delete(id)
      else next.add(id)
      return next
    })
  }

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
        if (p.totals.pendingEntityDecisions > 0 || p.totals.pendingCellDecisions > 0) setStep('resolve')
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

  function applyBulkEntitySuggestions() {
    if (!preview) return
    const next = new Map(entityMap)
    let applied = 0
    for (const issue of preview.entityIssues) {
      const best = pickSingleSuggestion(issue)
      if (!best) continue
      next.set(entityKey(issue), { kind: issue.kind, key: issue.key, action: 'link', existingId: best.id })
      applied++
    }
    if (applied === 0) return
    setEntityMap(next)
    void refreshPreview(next, decisionMap)
  }

  function applyDecision(dec: ExcelCellDecision) {
    const next = new Map(decisionMap)
    next.set(decisionKey(dec), dec)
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

  const entitySuggestionStats = useMemo(() => {
    const issues = (preview?.entityIssues ?? []).filter((i) => !i.resolved)
    let single = 0
    let ambiguous = 0
    let noMatch = 0
    for (const i of issues) {
      if (pickSingleSuggestion(i)) single++
      else if (i.candidates.length > 0 || (i.scopeOptions && i.scopeOptions.length > 0)) ambiguous++
      else noMatch++
    }
    return { single, ambiguous, noMatch }
  }, [preview])

  const pendingEntitiesByKind = useMemo(() => {
    const map = new Map<ExcelEntityKind, ExcelEntityIssue[]>()
    for (const k of KIND_ORDER) map.set(k, [])
    for (const i of preview?.entityIssues ?? []) {
      if (!i.resolved) map.get(i.kind)?.push(i)
    }
    // Sort items with suggestions first (single -> ambiguous/multiple -> no suggestion)
    const rank = (i: ExcelEntityIssue) => {
      if (pickSingleSuggestion(i)) return 0
      if (i.candidates.length > 0 || (i.scopeOptions && i.scopeOptions.length > 0)) return 1
      return 2
    }
    for (const k of KIND_ORDER) {
      map.get(k)?.sort((a, b) => rank(a) - rank(b) || a.rawText.localeCompare(b.rawText))
    }
    return map
  }, [preview])

  const groupsToCreate = preview?.groupsToCreate ?? []

  const sharedCourses = useMemo(
    () => (preview?.entityIssues ?? []).filter((i) => i.requiresGroupScope && i.isSharedDefault),
    [preview],
  )

  const resolvedEntities = useMemo(
    () => (preview?.entityIssues ?? []).filter((i) => i.resolved && !(i.requiresGroupScope && i.isSharedDefault)),
    [preview],
  )

  const allCellRules = preview?.cellDecisions ?? []

  const cellRuleCounts = useMemo(() => {
    const counts = new Map<ExcelDecisionKind, number>()
    for (const d of allCellRules) counts.set(d.kind, (counts.get(d.kind) ?? 0) + 1)
    return counts
  }, [allCellRules])

  const filteredCellRules = useMemo(() => {
    const rank = (k: ExcelDecisionKind) => (k === 'linePair' ? 0 : k === 'adjacentMerge' ? 1 : k === 'noGroup' ? 2 : 3)
    const list = ruleFilter === 'all' ? allCellRules : allCellRules.filter((d) => d.kind === ruleFilter)
    return [...list].sort((a, b) => Number(a.resolved) - Number(b.resolved) || rank(a.kind) - rank(b.kind))
  }, [allCellRules, ruleFilter])

  const autoMatchedList = preview?.autoMatched ?? []

  const renderEntityRow = (issue: ExcelEntityIssue) => {
    const eKey = entityKey(issue)
    const isExpanded = expandedDetails.has(eKey)
    const current = entityMap.get(eKey)

    if (issue.requiresGroupScope) {
      const candidateScopes = issue.scopeOptions ?? []
      const candidateKeys = new Set(candidateScopes.map(encodeScope))
      const allScopes = (preview?.groupScopeOptions ?? []).filter((s) => !candidateKeys.has(encodeScope(s)))
      const scopeLabelByKey = new Map<string, string>()
      for (const s of [...candidateScopes, ...allScopes]) scopeLabelByKey.set(encodeScope(s), s.label)

      const scopeOptions: SearchableOption[] = [
        ...candidateScopes.map((s) => ({ value: encodeScope(s), label: s.label, group: 'Course scopes' })),
        ...allScopes.map((s) => ({ value: encodeScope(s), label: s.label, group: 'Other programs / levels / departments' })),
      ]

      const selectedValues = issue.selectedScopes && issue.selectedScopes.length > 0
        ? issue.selectedScopes.map(encodeScope)
        : current?.action === 'scope' && current.groupScopes && current.groupScopes.length > 0
          ? current.groupScopes.map(encodeScope)
          : current?.action === 'scope' && current.groupScope
            ? [encodeScope(current.groupScope)]
            : []

      const selectedLabels = selectedValues
        .map((v) => scopeLabelByKey.get(v) ?? v)

      return (
        <div key={eKey} className={issue.isSharedDefault ? 'exi-shared-wrap' : `exi-row-wrap ${issue.resolved ? 'is-resolved' : ''}`}>
          <div className="exi-shared-head">
            <div style={{ minWidth: 0 }}>
              <div className="exi-shared-title">
                {issue.rawText}
              </div>
              {selectedLabels.length > 0 && (
                <div className="exi-scope-chips" style={{ marginTop: 6 }}>
                  {selectedLabels.map((lbl, idx) => (
                    <span key={`${selectedValues[idx]}-${idx}`} className="exi-scope-chip">{lbl}</span>
                  ))}
                </div>
              )}
              {!issue.resolved && selectedLabels.length === 0 && (
                <div className="exi-row-sub" style={{ whiteSpace: 'normal', marginTop: 4 }}>
                  No saved audience found — pick one or more scopes for this course.
                </div>
              )}
            </div>
            <MultiSearchableSelect
              values={selectedValues}
              placeholder="Choose scopes…"
              searchPlaceholder="Search program, level or department…"
              options={scopeOptions}
              disabled={busy}
              ariaLabel={`Select scopes for ${issue.rawText}`}
              onChange={(nextVals) => {
                applyEntityResolution({
                  kind: 'group',
                  key: issue.key,
                  action: 'scope',
                  groupScopes: nextVals.map(decodeScope),
                })
              }}
            />
            <button
              type="button"
              className="btn btn-sm exi-details-btn"
              aria-expanded={isExpanded}
              onClick={() => toggleDetail(eKey)}
            >
              Details
            </button>
          </div>
          {isExpanded && (
            <div className="exi-row-details">
              <div>
                {issue.isSharedDefault
                  ? 'Shared course: all scopes are selected by default and do not block Confirm. Uncheck any scope that does not apply. Each shared lecture creates one session with all selected audiences.'
                  : 'Scope needed once for this course so its groups can be reused or created automatically on Confirm.'}
              </div>
              <div className="exi-cells">Cells: {issue.cellAddresses.join(', ')}</div>
              <div style={{ marginTop: 2 }}>
                <button
                  type="button"
                  className="btn btn-sm"
                  disabled={busy}
                  onClick={() => applyEntityResolution({ kind: 'group', key: issue.key, action: 'skip' })}
                >
                  Omit groups for this course
                </button>
              </div>
            </div>
          )}
        </div>
      )
    }

    const existing = existingOptionsFor(issue.kind)
    const suggestedIds = new Set(issue.candidates.map((c) => c.id))
    const otherExisting = existing.filter((o) => !suggestedIds.has(o.id))
    const singleSuggestion = pickSingleSuggestion(issue)
    const hasExplicitValue = !!(current?.action === 'link' && current.existingId) || current?.action === 'tba' || current?.action === 'skip'
    const currentValue = current?.action === 'link' && current.existingId
      ? `link:${current.existingId}`
      : current?.action === 'tba'
        ? '__tba__'
        : current?.action === 'skip'
          ? '__skip__'
          : singleSuggestion
            ? `link:${singleSuggestion.id}`
            : ''
    const isPreselectedSuggestion = !hasExplicitValue && !!singleSuggestion
    const isMultiStaff = issue.kind === 'staff' && issue.candidates.length >= 2

    const dropdownOptions: SearchableOption[] = [
      ...issue.candidates.map((c) => ({
        value: `link:${c.id}`,
        label: c.label,
        hint: `${c.reason} · ${Math.round(c.score * 100)}%`,
        group: 'Suggested matches',
      })),
      ...otherExisting.map((o) => ({
        value: `link:${o.id}`,
        label: o.label,
        group: `All existing ${KIND_PLURAL[issue.kind].toLowerCase()}`,
      })),
      { value: '__add__', label: `+ Add new ${KIND_LABEL[issue.kind].toLowerCase()}…`, group: 'Other' },
      issue.kind === 'staff'
        ? { value: '__tba__', label: 'Leave Staff TBA', group: 'Other' }
        : { value: '__skip__', label: 'Skip', group: 'Other' },
    ]

    return (
      <div key={eKey} className={`exi-row-wrap ${issue.resolved ? 'is-resolved' : ''}`}>
        <div className="exi-row">
          <div className="exi-row-label-col">
            <div className="exi-row-label" title={issue.rawText}>
              <span>{issue.rawText}</span>
              {issue.occurrences > 1 && <span className="faint small">×{issue.occurrences}</span>}
              {issue.resolved && (
                <span className="badge badge-ok" style={{ fontSize: 11 }}>
                  <Check size={10} /> {issue.resolutionSummary ?? 'Done'}
                </span>
              )}
            </div>
            {isMultiStaff && !issue.resolved && (
              <div className="exi-row-sub" title={issue.candidates.map((c) => c.label).join(', ')}>
                {issue.candidates.length} matches: {issue.candidates.map((c) => c.label).join(', ')}
              </div>
            )}
          </div>
          <span className="exi-row-arrow" aria-hidden="true">→</span>
          <SearchableSelect
            value={currentValue}
            placeholder={
              issue.candidates.length > 1
                ? `Choose among ${issue.candidates.length} matches…`
                : `Choose match or action for ${KIND_LABEL[issue.kind].toLowerCase()}…`
            }
            searchPlaceholder={`Search ${KIND_PLURAL[issue.kind].toLowerCase()}…`}
            options={dropdownOptions}
            disabled={busy}
            isSuggestion={isPreselectedSuggestion}
            ariaLabel={`Choose match for ${issue.rawText}`}
            onChange={(v) => {
              if (v === '__add__') {
                setAddModal(issue)
                return
              }
              if (v === '__tba__') {
                applyEntityResolution({ kind: 'staff', key: issue.key, action: 'tba' })
                return
              }
              if (v === '__skip__') {
                applyEntityResolution({ kind: issue.kind, key: issue.key, action: 'skip' })
                return
              }
              if (v.startsWith('link:')) {
                applyEntityResolution({ kind: issue.kind, key: issue.key, action: 'link', existingId: Number(v.slice(5)) })
              }
            }}
          />
          {isPreselectedSuggestion && singleSuggestion ? (
            <button
              type="button"
              className="btn btn-sm btn-primary exi-confirm-btn"
              disabled={busy}
              title={`Confirm link to ${singleSuggestion.label}`}
              onClick={() => applyEntityResolution({ kind: issue.kind, key: issue.key, action: 'link', existingId: singleSuggestion.id })}
            >
              <Check size={12} /> Confirm
            </button>
          ) : (
            <span />
          )}
          <button
            type="button"
            className="btn btn-sm exi-details-btn"
            aria-expanded={isExpanded}
            onClick={() => toggleDetail(eKey)}
          >
            Details
          </button>
        </div>
        {isExpanded && (
          <div className="exi-row-details">
            <div>Status: <strong>{issue.status}</strong> · Seen {issue.occurrences} time(s)</div>
            <div className="exi-cells">Cells: {issue.cellAddresses.join(', ')}</div>
            {issue.candidates.length > 0 && (
              <div>
                Matches:{' '}
                {issue.candidates.map((c) => `${c.label} [${c.reason} · ${Math.round(c.score * 100)}%]`).join(' | ')}
              </div>
            )}
          </div>
        )}
      </div>
    )
  }

  const renderDecisionRow = (d: ExcelCellDecisionItem) => {
    const dKey = decisionKey(d)
    const isExpanded = expandedDetails.has(dKey)
    const decisionOptions: SearchableOption[] = d.options.map((opt) => ({
      value: opt.value,
      label: opt.label,
      hint: d.suggestedChoice === opt.value ? 'Suggested' : undefined,
    }))
    return (
      <div key={dKey} className={`exi-row-wrap ${d.resolved ? 'is-resolved' : ''}`}>
        <div className="exi-row">
          <div className="exi-row-label" title={d.title}>
            <span className="badge" style={{ fontSize: 10.5 }}>{DECISION_LABEL[d.kind]}</span>
            <span>{d.title}</span>
          </div>
          <span className="exi-row-arrow" aria-hidden="true">→</span>
          <SearchableSelect
            value={d.chosen ?? ''}
            placeholder="Choose option…"
            searchPlaceholder="Search options…"
            options={decisionOptions}
            disabled={busy}
            ariaLabel={`Choose option for ${d.title}`}
            onChange={(v) => {
              if (!v) return
              applyDecision({ kind: d.kind, key: d.key, choice: v })
            }}
          />
          <span />
          <button
            type="button"
            className="btn btn-sm exi-details-btn"
            aria-expanded={isExpanded}
            onClick={() => toggleDetail(dKey)}
          >
            Details
          </button>
        </div>
        {isExpanded && (
          <div className="exi-row-details">
            <div>{d.detail}</div>
            <div className="exi-cells">Cells: {d.cellAddresses.join(', ')}</div>
          </div>
        )}
      </div>
    )
  }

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

        {/* ── STEP 2: Single clean review page ── */}
        {step === 'resolve' && preview && (
          <div>
            <div className="exi-bulk-bar">
              <div className="row-wrap" style={{ gap: 8, alignItems: 'center' }}>
                <strong>{preview.totals.pendingEntityDecisions + preview.totals.pendingCellDecisions} remaining</strong>
                {resolvedEntities.length > 0 && (
                  <span className="faint small">· {resolvedEntities.length} resolved</span>
                )}
                {sharedCourses.length > 0 && (
                  <span className="faint small">· {sharedCourses.length} shared</span>
                )}
                {autoMatchedList.length > 0 && (
                  <span className="faint small">· {autoMatchedList.length} auto-matched</span>
                )}
                {groupsToCreate.length > 0 && (
                  <span className="faint small">· {groupsToCreate.length} group(s) to auto-create</span>
                )}
              </div>
              {entitySuggestionStats.single > 0 && (
                <button
                  type="button"
                  id="exi-accept-all-entities"
                  className="btn btn-sm btn-primary"
                  disabled={busy}
                  onClick={applyBulkEntitySuggestions}
                >
                  <Sparkles size={12} /> Accept all single suggestions ({entitySuggestionStats.single})
                </button>
              )}
            </div>

            <div className="exi-scroll">
              {preview.totals.pendingEntityDecisions === 0 && preview.totals.pendingCellDecisions === 0 ? (
                <div className="notice notice-ok">
                  <CheckCircle2 size={15} />
                  <span>All items are matched or auto-handled — click Preview import to confirm.</span>
                </div>
              ) : (
                KIND_ORDER.map((kind) => {
                  const items = pendingEntitiesByKind.get(kind) ?? []
                  if (items.length === 0) return null
                  return (
                    <section key={kind} className="exi-group">
                      <div className="exi-group-head">
                        <span>{KIND_PLURAL[kind]}</span>
                        <span>{items.length} left</span>
                      </div>
                      {items.map(renderEntityRow)}
                    </section>
                  )
                })
              )}

              {sharedCourses.length > 0 && (
                <section className="exi-group">
                  <div className="exi-group-head">
                    <span>Shared courses (all scopes selected by default)</span>
                    <span>{sharedCourses.length} shared · doesn’t block Confirm</span>
                  </div>
                  {sharedCourses.map(renderEntityRow)}
                </section>
              )}

              {resolvedEntities.length > 0 && (
                <details className="exi-collapse">
                  <summary>
                    <span>Resolved ({resolvedEntities.length})</span>
                    <ChevronDown size={14} />
                  </summary>
                  <div className="exi-collapse-body">
                    {resolvedEntities.map(renderEntityRow)}
                  </div>
                </details>
              )}

              {groupsToCreate.length > 0 && (
                <details className="exi-collapse">
                  <summary>
                    <span>Groups to create on Confirm ({groupsToCreate.length})</span>
                    <ChevronDown size={14} />
                  </summary>
                  <div className="exi-collapse-body">
                    <div className="exi-planned-groups">
                      {groupsToCreate.map((g) => (
                        <span key={g.key} className="exi-planned-chip">
                          <strong>{g.name}</strong>
                          <span>{g.programName} · {levelLabel(g.level)}{g.departmentName ? ` · ${g.departmentName}` : ''}</span>
                        </span>
                      ))}
                    </div>
                  </div>
                </details>
              )}

              {allCellRules.length > 0 && (
                <details className="exi-collapse">
                  <summary>
                    <span>Auto-applied cell rules ({allCellRules.length})</span>
                    <ChevronDown size={14} />
                  </summary>
                  <div className="exi-collapse-body">
                    <div className="exi-filter-chips">
                      <button
                        type="button"
                        className={`exi-chip-btn ${ruleFilter === 'all' ? 'on' : ''}`}
                        onClick={() => setRuleFilter('all')}
                      >
                        All ({allCellRules.length})
                      </button>
                      {(['linePair', 'adjacentMerge', 'noGroup', 'sessionType'] as ExcelDecisionKind[]).map((kind) => {
                        const count = cellRuleCounts.get(kind) ?? 0
                        if (count === 0) return null
                        return (
                          <button
                            key={kind}
                            type="button"
                            className={`exi-chip-btn ${ruleFilter === kind ? 'on' : ''}`}
                            onClick={() => setRuleFilter(kind)}
                          >
                            {DECISION_LABEL[kind]} ({count})
                          </button>
                        )
                      })}
                    </div>
                    {filteredCellRules.map(renderDecisionRow)}
                  </div>
                </details>
              )}

              {autoMatchedList.length > 0 && (
                <details className="exi-collapse">
                  <summary>
                    <span>Auto-matched ({autoMatchedList.length})</span>
                    <ChevronDown size={14} />
                  </summary>
                  <div className="exi-collapse-body">
                    {autoMatchedList.map((a) => (
                      <div key={`${a.kind}:${a.key}`} className="exi-auto-row">
                        <span style={{ display: 'inline-flex', alignItems: 'center', gap: 6, minWidth: 0 }}>
                          <span className="badge" style={{ fontSize: 10.5 }}>{KIND_LABEL[a.kind]}</span>
                          <span style={{ fontWeight: 500 }}>{a.rawText}</span>
                          <span className="faint">→</span>
                          <span className="muted">{a.matchedLabel}</span>
                        </span>
                        {a.occurrences > 1 && <span className="faint small">×{a.occurrences}</span>}
                      </div>
                    ))}
                  </div>
                </details>
              )}

              {(preview.mergeMismatches.length > 0 || preview.skippedCells.length > 0) && (
                <details className="exi-collapse">
                  <summary>
                    <span>Import notes ({preview.mergeMismatches.length + preview.skippedCells.length})</span>
                    <ChevronDown size={14} />
                  </summary>
                  <div className="exi-collapse-body">
                    {preview.mergeMismatches.map((m) => (
                      <div key={m.cellAddress} className="exi-auto-row" style={{ alignItems: 'flex-start' }}>
                        <span className="mono" style={{ color: 'var(--warn)', whiteSpace: 'nowrap' }}>{m.cellAddress}</span>
                        <span className="muted small" style={{ flex: 1 }}>{m.detail}</span>
                      </div>
                    ))}
                    {preview.skippedCells.map((sc, i) => (
                      <div key={`${sc.cellAddress}-${i}`} className="exi-auto-row" style={{ alignItems: 'flex-start', flexDirection: 'column', gap: 2 }}>
                        <div style={{ display: 'flex', alignItems: 'center', gap: 6 }}>
                          <span className="mono">{sc.cellAddress}</span>
                          <span className="badge" style={{ fontSize: 10.5 }}>{sc.roomCode}</span>
                          <span className="small">{sc.reason}</span>
                        </div>
                        {(sc.rawCourse || sc.rawStaff) && (
                          <span className="faint small">{[sc.rawCourse, sc.rawStaff].filter(Boolean).join(' · ')}</span>
                        )}
                      </div>
                    ))}
                  </div>
                </details>
              )}
            </div>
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

            {groupsToCreate.length > 0 && (
              <div className="exi-bulk-bar" style={{ flexDirection: 'column', alignItems: 'flex-start' }}>
                <strong>Groups to be created automatically on Confirm ({groupsToCreate.length}):</strong>
                <div className="exi-planned-groups">
                  {groupsToCreate.map((g) => (
                    <span key={g.key} className="exi-planned-chip">
                      <strong>{g.name}</strong>
                      <span>
                        {g.programName} · {levelLabel(g.level)}{g.departmentName ? ` · ${g.departmentName}` : ''}
                        {g.courses.length > 0 ? ` (${g.courses.join(', ')})` : ''}
                      </span>
                    </span>
                  ))}
                </div>
              </div>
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
                      <td>
                        <strong>{s.courseCode}</strong>
                        <br />
                        <span className="faint">{s.courseName}</span>
                        {s.audiences && s.audiences.length > 1 && (
                          <div className="exi-aud-line">Shared: {s.audiences.join(' · ')}</div>
                        )}
                      </td>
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
