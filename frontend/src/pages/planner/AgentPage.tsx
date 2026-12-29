import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Link } from 'react-router-dom'
import { CalendarCheck2, CircleAlert, FolderOpen, LoaderCircle, RotateCcw, Save, ShieldCheck, Sparkles, Wand2 } from 'lucide-react'
import { api } from '../../api/client'
import { usePrograms } from '../../api/hooks'
import {
  applySummary, changedKeys, emptyScope, moveTo, placementMap, viewOptions,
  type BoardView, type ChatDirective, type ChatPlan, type ChatResponse, type DraftPayload, type Message, type Placement, type PlanDraft, type PlanDraftSummary,
  type PlannerApplied, type PlannerScope, type PlannerValidation, type RequestNote, type Snapshot,
} from '../../api/planner'
import { EmptyState, ErrorNotice, Modal } from '../../components/ui'
import { useToast } from '../../components/toast'
import { useTermSelection } from '../../state/TermContext'
import { PERIOD_TIMES } from '../../api/timetableExport'
import type { TeachingDay } from '../../api/types'
import Board from './Board'
import ChatPanel from './ChatPanel'
import { dayName, levelName, STRINGS, useLang, type Lang } from './i18n'
import './planner.css'

type Dialog = 'apply' | 'save' | 'discard' | null

interface Pending { kind: string; data: Record<string, string> }

const Ltr = ({ children }: { children: React.ReactNode }) => <bdi dir="ltr">{children}</bdi>

/**
 * The timetable assistant: pick the term, press one button, and then ask for changes in plain Egyptian Arabic (or English). The assistant
 * builds a DRAFT from the college rules and the staff availability, changes it when asked, and explains what it did. Nothing changes on the
 * official timetable until the administrator reviews the exact changes and applies them.
 */
export default function AgentPage() {
  const { term, year } = useTermSelection()
  const termId = term?.id
  const [lang, setLang] = useLang()
  const s = STRINGS[lang]
  const rtl = lang === 'ar'
  const client = useQueryClient()
  const toast = useToast()
  const { data: programs = [] } = usePrograms()
  const drafts = useQuery({ queryKey: ['planner-drafts', termId], queryFn: () => api.get<PlanDraftSummary[]>(`/api/terms/${termId}/planner/drafts`), enabled: !!termId })

  const [scope, setScope] = useState<PlannerScope>(emptyScope)
  const [messages, setMessages] = useState<Message[]>([])
  const [plan, setPlan] = useState<ChatPlan | null>(null)
  const [working, setWorking] = useState<Placement[]>([])
  const [directives, setDirectives] = useState<ChatDirective[]>([])
  const [requests, setRequests] = useState<RequestNote[]>([])
  const [history, setHistory] = useState<Snapshot[]>([])
  const [pending, setPending] = useState<Pending | null>(null)
  const [validation, setValidation] = useState<PlannerValidation | null>(null)
  const [validating, setValidating] = useState(false)
  const [view, setView] = useState<BoardView>({ kind: 'group', id: null })
  const [selectedKey, setSelectedKey] = useState<string | null>(null)
  const [dialog, setDialog] = useState<Dialog>(null)
  const [draft, setDraft] = useState<{ id: number; name: string } | null>(null)
  const [draftName, setDraftName] = useState('')
  const [understood, setUnderstood] = useState(false)
  const nextId = useRef(1)
  const add = useCallback((m: Omit<Message, 'id'>) => setMessages((list) => [...list, { ...m, id: nextId.current++ }]), [])

  const activePrograms = programs.filter((p) => p.isActive)
  const edited = useMemo(() => changedKeys(plan?.placements ?? [], working), [plan, working])

  // ── the conversation ───────────────────────────────────────────────────────
  const talk = useMutation({
    mutationFn: (body: Record<string, unknown>) => api.post<ChatResponse>(`/api/terms/${termId}/planner/chat`, body),
    onSuccess: (r) => {
      if ((r.outcome === 'generated' || r.outcome === 'applied') && r.plan) {
        if (r.outcome === 'applied') setHistory((h) => [...h, { plan, working, directives, requests }])
        else setHistory([])
        setPlan(r.plan)
        setWorking(r.plan.placements)
        setDirectives(r.directives)
        setRequests(r.requests)
        setValidation(null)
        setSelectedKey(null)
        if (r.outcome === 'generated' || view.id === null) {
          const first = viewOptions('group', r.plan.units)[0]
          setView({ kind: 'group', id: first?.id ?? null })
        }
      } else if (r.outcome === 'undo') {
        const last = history[history.length - 1]
        if (last) {
          setHistory((h) => h.slice(0, -1))
          setPlan(last.plan); setWorking(last.working); setDirectives(last.directives); setRequests(last.requests); setValidation(null)
        } else {
          setDirectives(r.directives); setRequests(r.requests)
        }
      } else {
        setDirectives(r.directives)
        setRequests(r.requests)
      }

      setPending(r.question ? { kind: r.question.kind, data: r.question.data } : null)
      add({ role: 'agent', text: r.reply, notes: r.notes, changes: r.outcome === 'applied' ? r.changes : undefined, question: r.question, outcome: r.outcome })
    },
    onError: () => add({ role: 'agent', text: s.errorGeneric }),
  })

  const body = (extra: Record<string, unknown>) => ({ language: lang, scope, directives, working, ...extra })

  const generate = () => {
    setMessages([])
    setHistory([])
    setPending(null)
    talk.mutate({ language: lang, scope, directives: [], working: [], initial: true })
  }

  const send = (text: string, opts?: { choice?: string; label?: string }) => {
    add({ role: 'user', text: opts?.label ?? text })
    talk.mutate(body({
      message: text, pending, choice: opts?.choice,
      context: { selectedGroupId: view.kind === 'group' ? view.id : null, selectedStaffId: view.kind === 'teacher' ? view.id : null },
    }))
  }

  const undo = () => { add({ role: 'user', text: s.undo }); talk.mutate(body({ message: lang === 'ar' ? 'الغي آخر طلب' : 'undo the last request', pending: null })) }

  const removeRequest = (id: string) => {
    const rest = directives.filter((d) => d.id !== id)
    add({ role: 'user', text: `${s.removeRequest}: ${requests.find((r) => r.id === id)?.text ?? ''}` })
    talk.mutate({ language: lang, scope, directives: rest, working: [], initial: true })
  }

  // ── checking the draft after every edit ────────────────────────────────────
  const ticket = useRef(0)
  const runValidate = useCallback(async (placements: Placement[]): Promise<PlannerValidation | null> => {
    if (!termId) return null
    const mine = ++ticket.current
    setValidating(true)
    try {
      const v = await api.post<PlannerValidation>(`/api/terms/${termId}/planner/validate`, { scope, placements, directives })
      if (mine === ticket.current) setValidation(v)
      return v
    } catch { return null } finally { if (mine === ticket.current) setValidating(false) }
  }, [termId, scope, directives])

  useEffect(() => {
    if (!plan || working.length === 0) return
    const id = window.setTimeout(() => { void runValidate(working) }, 350)
    return () => window.clearTimeout(id)
  }, [working, plan, runValidate])

  // ── editing by hand (draft only) ───────────────────────────────────────────
  const move = (key: string, day: TeachingDay, start: number) => setWorking((w) => moveTo(w, key, day, start))
  const room = (key: string, roomId: number | null) => setWorking((w) => w.map((p) => (p.key === key ? { ...p, roomId } : p)))
  const putBack = (key: string) => { const was = placementMap(plan?.placements ?? []).get(key); if (was) setWorking((w) => w.map((p) => (p.key === key ? was : p))) }

  // ── save, open, apply, discard ─────────────────────────────────────────────
  const save = useMutation({
    mutationFn: () => {
      const payload: DraftPayload = { scope, plan: plan!, working, directives, requests, history, messages: messages.slice(-60) }
      const req = { name: draftName.trim(), payload }
      return draft ? api.put<PlanDraft>(`/api/terms/${termId}/planner/drafts/${draft.id}`, req) : api.post<PlanDraft>(`/api/terms/${termId}/planner/drafts`, req)
    },
    onSuccess: (d) => { setDraft({ id: d.id, name: d.name }); setDialog(null); toast.success(s.savedDraft); void client.invalidateQueries({ queryKey: ['planner-drafts'] }) },
  })

  const openDraft = useMutation({
    mutationFn: (id: number) => api.get<PlanDraft>(`/api/planner/drafts/${id}`),
    onSuccess: (d) => {
      const p = d.payload
      setScope(p.scope); setPlan(p.plan); setWorking(p.working); setDirectives(p.directives); setRequests(p.requests); setHistory(p.history ?? [])
      setMessages(p.messages ?? []); nextId.current = (p.messages ?? []).reduce((n, m) => Math.max(n, m.id), 0) + 1
      setValidation(null); setSelectedKey(null); setPending(null); setDraft({ id: d.id, name: d.name }); setDraftName(d.name)
      setView({ kind: 'group', id: viewOptions('group', p.plan.units)[0]?.id ?? null })
    },
  })

  const apply = useMutation({
    mutationFn: () => api.post<PlannerApplied>(`/api/terms/${termId}/planner/apply`, { scope, placements: working, confirm: true, directives }),
    onSuccess: async (r) => {
      await Promise.all([client.invalidateQueries({ queryKey: ['timetable'] }), client.invalidateQueries({ queryKey: ['offerings'] })])
      toast.success(s.applied(r.created, r.updated))
      reset()
    },
  })

  const reset = () => {
    setPlan(null); setWorking([]); setDirectives([]); setRequests([]); setHistory([]); setMessages([]); setPending(null); setValidation(null)
    setSelectedKey(null); setDraft(null); setDialog(null); setUnderstood(false)
  }

  const summary = useMemo(() => (plan ? applySummary(plan.units, working) : { created: [], moved: [] }), [plan, working])
  const canApply = !!validation && validation.isValid && !validating && working.length > 0

  if (!termId) return <EmptyState icon={<Sparkles size={22} />} title={s.term}>{lang === 'ar' ? 'اختار السنة الدراسية والترم من فوق الأول.' : 'Pick the academic year and term first.'}</EmptyState>

  const programButtons = (
    <div className="pl-chips" role="group" aria-label={s.programs}>
      <button type="button" className={`pl-chip ${scope.programIds.length === 0 ? 'on' : ''}`} onClick={() => setScope({ ...scope, programIds: [] })}>{s.allPrograms}</button>
      {activePrograms.map((p) => (
        <button key={p.id} type="button" className={`pl-chip ${scope.programIds.includes(p.id) ? 'on' : ''}`} aria-pressed={scope.programIds.includes(p.id)}
          onClick={() => setScope({ ...scope, programIds: scope.programIds.includes(p.id) ? scope.programIds.filter((x) => x !== p.id) : [...scope.programIds, p.id] })}>{p.name}</button>
      ))}
    </div>
  )

  return (
    <div className="page pl-page" dir={rtl ? 'rtl' : 'ltr'} lang={rtl ? 'ar-EG' : 'en'} data-lang={lang}>
      <div className="page-header">
        <div>
          <h1><Sparkles size={22} aria-hidden="true" /> {s.title}</h1>
          <p>{s.subtitle}</p>
        </div>
        <div className="pl-head-actions">
          <span className="badge badge-info">{term?.label ?? year?.label}</span>
          <div className="seg" role="radiogroup" aria-label={s.language}>
            <button type="button" role="radio" aria-checked={lang === 'ar'} className={lang === 'ar' ? 'on' : ''} onClick={() => setLang('ar')}>عربي</button>
            <button type="button" role="radio" aria-checked={lang === 'en'} className={lang === 'en' ? 'on' : ''} onClick={() => setLang('en')}>EN</button>
          </div>
          <label className="pl-drafts">
            <FolderOpen size={15} aria-hidden="true" />
            <select className="select" aria-label={s.openDraft} value="" disabled={(drafts.data ?? []).length === 0 || openDraft.isPending} onChange={(e) => { if (e.target.value) openDraft.mutate(Number(e.target.value)) }}>
              <option value="">{(drafts.data ?? []).length === 0 ? s.noDrafts : `${s.openDraft} (${drafts.data!.length})`}</option>
              {(drafts.data ?? []).map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
            </select>
          </label>
        </div>
      </div>

      <ErrorNotice error={openDraft.error} />

      {!plan ? (
        <section className="card pl-welcome" aria-label={s.welcomeTitle}>
          <div className="pl-welcome-icon" aria-hidden="true"><Sparkles size={26} /></div>
          <h2>{s.welcomeTitle}</h2>
          {s.welcomeBody.map((line) => <p key={line}>{line}</p>)}
          <div className="pl-scope">
            <span>{s.scope}</span>
            <div className="pl-scope-row"><strong>{s.programs}</strong>{programButtons}</div>
            <div className="pl-scope-row">
              <strong>{s.levels}</strong>
              <div className="pl-chips" role="group" aria-label={s.levels}>
                <button type="button" className={`pl-chip ${scope.levels.length === 0 ? 'on' : ''}`} onClick={() => setScope({ ...scope, levels: [] })}>{s.allLevels}</button>
                {(term.type === 'Spring' ? [0, 1, 2, 3, 4] : [1, 2, 3, 4]).map((l) => (
                  <button key={l} type="button" className={`pl-chip ${scope.levels.includes(l) ? 'on' : ''}`} aria-pressed={scope.levels.includes(l)}
                    onClick={() => setScope({ ...scope, levels: scope.levels.includes(l) ? scope.levels.filter((x) => x !== l) : [...scope.levels, l] })}>{levelName(lang, l)}</button>
                ))}
              </div>
            </div>
          </div>
          <button type="button" className="btn btn-primary pl-generate" onClick={generate} disabled={talk.isPending}>
            {talk.isPending ? <LoaderCircle size={18} className="spin" /> : <Wand2 size={18} />} {talk.isPending ? s.generating : s.generate}
          </button>
          {talk.isPending && <p className="pl-none" role="status">{s.generatingHint}</p>}
          {!talk.isPending && messages.length > 0 && messages[messages.length - 1].role === 'agent' && <div className="notice notice-warn" role="status"><CircleAlert size={16} /><span>{messages[messages.length - 1].text}</span></div>}
        </section>
      ) : (
        <div className="pl-work">
          <section className="card card-pad pl-main" aria-label={s.board}>
            <header className="pl-main-head">
              <div>
                <h3>{s.board}</h3>
                <p>{s.dragHint}</p>
              </div>
              <div className="pl-main-status">
              {edited.length > 0 && <span className="badge badge-warn">{s.editedCount(edited.length)}</span>}
              <div className={`pl-status ${validating ? 'checking' : validation ? (validation.isValid ? 'ok' : 'bad') : ''}`} role="status" aria-live="polite">
                {validating ? <><LoaderCircle size={15} className="spin" /> {s.checking}</> : !validation ? s.notChecked : validation.isValid
                  ? <><ShieldCheck size={15} /> {s.valid} · {s.warnings(validation.warnings)}</>
                  : <><CircleAlert size={15} /> {s.conflicts(validation.conflicts)} · {s.warnings(validation.warnings)}</>}
              </div>
              </div>
            </header>

            {(plan.unscheduled.length > 0 || (validation?.planIssues.length ?? 0) > 0) && (
              <div className="notice notice-warn" role="status">
                <CircleAlert size={16} />
                <span>
                  {plan.unscheduled.length > 0 && <strong>{s.unplaced(plan.unscheduled.length)}: <Ltr>{plan.unscheduled.slice(0, 3).map((u) => u.title).join('، ')}</Ltr></strong>}
                  {validation?.planIssues.map((i) => <span key={i} className="pl-block"><Ltr>{i}</Ltr></span>)}
                </span>
              </div>
            )}

            <Board
              lang={lang} units={plan.units} rooms={plan.rooms} groupDays={plan.groupDays} reference={plan.placements} working={working}
              validation={validation} validating={validating} view={view} onView={(v) => { setView(v); setSelectedKey(null) }}
              selectedKey={selectedKey} onSelect={setSelectedKey} onMove={move} onRoom={room} onReset={putBack}
            />

            <div className="pl-actionbar" role="toolbar">
              <button type="button" className="btn btn-primary" onClick={() => { setUnderstood(false); setDialog('apply'); void runValidate(working) }}><CalendarCheck2 size={15} /> {s.review}</button>
              <button type="button" className="btn" onClick={() => { setDraftName(draft?.name ?? (lang === 'ar' ? `مسودة ${new Date().toLocaleDateString('ar-EG')}` : `Draft ${new Date().toLocaleDateString()}`)); setDialog('save') }}><Save size={15} /> {s.saveDraft}</button>
              <span className="pl-spacer" />
              <button type="button" className="btn btn-ghost" onClick={() => setDialog('discard')}><RotateCcw size={15} /> {s.discard}</button>
            </div>
          </section>

          <ChatPanel
            lang={lang} messages={messages} busy={talk.isPending} requests={requests} canUndo={history.length > 0}
            onSend={(t) => send(t)} onChoose={(label, value) => send(label, { label, choice: value })} onUndo={undo} onRemoveRequest={removeRequest}
          />
        </div>
      )}

      {dialog === 'save' && (
        <Modal title={s.saveDraft} subtitle={s.savedDraft} onClose={() => setDialog(null)} busy={save.isPending}
          footer={<><button type="button" className="btn" onClick={() => setDialog(null)}>{s.cancel}</button><button type="button" className="btn btn-primary" disabled={draftName.trim().length === 0 || save.isPending} onClick={() => save.mutate()}>{save.isPending ? s.saving : s.save}</button></>}>
          <label className="field"><span>{s.draftName}</span><input className="input" dir="auto" autoFocus maxLength={120} value={draftName} onChange={(e) => setDraftName(e.target.value)} /></label>
          <ErrorNotice error={save.error} />
        </Modal>
      )}

      {dialog === 'discard' && (
        <Modal title={s.discardTitle} subtitle={s.discardBody} onClose={() => setDialog(null)}
          footer={<><button type="button" className="btn" onClick={() => setDialog(null)}>{s.keep}</button><button type="button" className="btn btn-danger" onClick={reset}>{s.discard}</button></>}>
          <p>{s.discardBody}</p>
        </Modal>
      )}

      {dialog === 'apply' && plan && (
        <ApplyDialog
          lang={lang} plan={plan} summary={summary} validation={validation} validating={validating} canApply={canApply} understood={understood} setUnderstood={setUnderstood}
          applying={apply.isPending} error={apply.error} onApply={() => apply.mutate()} onClose={() => setDialog(null)}
        />
      )}
    </div>
  )
}

/** Exactly what will change on the official timetable, before anything does. */
function ApplyDialog({ lang, plan, summary, validation, validating, canApply, understood, setUnderstood, applying, error, onApply, onClose }: {
  lang: Lang; plan: ChatPlan; summary: ReturnType<typeof applySummary>; validation: PlannerValidation | null; validating: boolean; canApply: boolean
  understood: boolean; setUnderstood: (v: boolean) => void; applying: boolean; error: unknown; onApply: () => void; onClose: () => void
}) {
  const s = STRINGS[lang]
  const nothing = summary.created.length === 0 && summary.moved.length === 0
  const at = (p: Placement) => <>{dayName(lang, p.day)} <Ltr>{PERIOD_TIMES[p.startPeriod]?.split(' – ')[0]}</Ltr></>
  return (
    <Modal title={s.applyTitle} subtitle={s.applySubtitle} onClose={onClose} busy={applying} wide
      footer={<><button type="button" className="btn" onClick={onClose} disabled={applying}>{s.cancel}</button><button type="button" className="btn btn-primary" disabled={!canApply || !understood || applying || nothing} onClick={onApply}>{applying ? s.applying : s.apply}</button></>}>
      <div className="pl-apply">
        {nothing ? <p>{s.nothingChanges}</p> : (
          <>
            <p><strong>{s.willCreate(summary.created.length)}</strong>{summary.moved.length > 0 && <> · <strong>{s.willMove(summary.moved.length)}</strong></>}</p>
            <ul className="pl-apply-list" aria-label={s.applyTitle}>
              {summary.created.map((u) => <li key={u.key}><Ltr>{u.courseCode} {u.type}</Ltr> <em>{s.newSession}</em> → {at(plan.placements.find((p) => p.key === u.key)!)}</li>)}
              {summary.moved.map((m) => <li key={m.unit.key}><Ltr>{m.unit.courseCode} {m.unit.type}</Ltr>: {at(m.from)} → {at(m.to)}</li>)}
            </ul>
          </>
        )}
        {validating && <p className="pl-none">{s.checking}</p>}
        {validation?.isValid && <div className="notice notice-ok"><ShieldCheck size={16} /><span>{s.checkedOk}</span></div>}
        {validation && !validation.isValid && <div className="notice notice-bad"><CircleAlert size={16} /><span>{s.cannotApply(validation.conflicts)}</span></div>}
        <label className="pl-keep"><input type="checkbox" checked={understood} onChange={(e) => setUnderstood(e.target.checked)} /> {s.understood}</label>
        <ErrorNotice error={error} />
        <p className="pl-none">{s.after} <Link to="/timetable">{lang === 'ar' ? 'الجدول' : 'Timetable'}</Link></p>
      </div>
    </Modal>
  )
}
