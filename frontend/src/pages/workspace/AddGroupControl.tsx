import { useEffect, useMemo, useRef, useState } from 'react'
import { Check, GraduationCap, Info, Loader2, Plus } from 'lucide-react'
import { api } from '../../api/client'
import { keys, useApiMutation } from '../../api/hooks'
import { levelLabel, type Group, type Program, type Section } from '../../api/types'
import { autoGroupName } from '../groupNaming'

/**
 * One-click "Add group" for the Timetable. It posts to the very same endpoint, with the very same shape, as the Academic
 * Structure page, so every rule stays the backend's: a level is either divided into Departments (the group must sit in
 * one) or holds groups directly, and a name can't repeat in the same place.
 *
 * It creates the group straight away only when everything is already known from the page's context: the program, the
 * department (when the level has them) and the next name in the A, B, C … convention. When something can't be told safely
 * it creates nothing and opens a small inline popover asking only for that, never a modal and never a guess.
 */

interface Args {
  year: { id: number; label: string } | null
  termId?: number
  level: number | null
  groups: Group[]
  sections: Section[]
  programs: Program[]
  /** Programs that already appear at this level (from its groups and offerings); a single one is the page's program context. */
  levelProgramIds: number[]
  /** The program picked in the page's own filter, if any. */
  programHint: number | null
  /** The group being viewed (group view only): its department is the context for "another group like this". */
  currentGroup: Group | null
  /** False while the lists this decision rests on are still loading. */
  ready: boolean
  onCreated: (group: Group, info: { levelWasUndivided: boolean }) => void
  onFailed: (message: string) => void
}

interface Picks { programId: number | ''; sectionId: number | ''; name: string }

/** What the page's context settles by itself, plus what is still open. */
function resolve(a: Args, picks: Picks | null) {
  const active = a.programs.filter((p) => p.isActive)
  const level = a.level
  let programId: number | null = null
  if (picks && picks.programId !== '') programId = picks.programId
  else if (a.programHint !== null && active.some((p) => p.id === a.programHint)) programId = a.programHint
  else if (a.currentGroup?.programId != null && active.some((p) => p.id === a.currentGroup!.programId)) programId = a.currentGroup.programId
  else if (active.length === 1) programId = active[0].id
  else {
    const here = a.levelProgramIds.filter((id) => active.some((p) => p.id === id))
    if (here.length === 1) programId = here[0]
  }

  const departments = programId !== null && level !== null ? a.sections.filter((s) => s.programId === programId && s.level === level) : []
  let department: Section | null = null
  if (departments.length === 1) department = departments[0]
  else if (picks && picks.sectionId !== '') department = departments.find((d) => d.id === picks.sectionId) ?? null
  else if (a.currentGroup?.sectionId != null) department = departments.find((d) => d.id === a.currentGroup!.sectionId) ?? null

  const needsProgram = programId === null
  const needsDepartment = programId !== null && departments.length > 1 && department === null

  // The group's place: inside its department, or directly under the level when it has none. Same box the Structure page uses.
  const box = programId === null || level === null || needsDepartment
    ? []
    : department
      ? a.groups.filter((g) => g.sectionId === department!.id && g.specializationId === null)
      : a.groups.filter((g) => g.sectionId === null && g.programId === programId && g.level === level)
  const suggested = needsProgram || needsDepartment ? null : autoGroupName(box.map((g) => g.name))
  const typed = picks?.name.trim() ?? ''
  const name = typed !== '' ? typed : suggested
  return { programId, departments, department, needsProgram, needsDepartment, suggested, name, active }
}

export function useAddGroup(a: Args) {
  const [open, setOpen] = useState(false)
  const [picks, setPicks] = useState<Picks>({ programId: '', sectionId: '', name: '' })
  const [error, setError] = useState<string | null>(null)
  /** What the popover was opened to ask, so a field stays on screen (and changeable) once you have answered it. */
  const [asked, setAsked] = useState({ program: false, department: false })
  const [pending, setPending] = useState(false)
  const inFlight = useRef(false) // set synchronously, so a second click in the same tick can't start a second request

  const create = useApiMutation<{ body: object }, Group>(
    ({ body }) => api.post<Group>(`/api/academic-years/${a.year!.id}/groups`, body),
    [keys.groups(a.year?.id ?? 0)],
  )

  const resolved = useMemo(() => resolve(a, open ? picks : null), [a, open, picks])

  async function submit(r: ReturnType<typeof resolve>) {
    if (inFlight.current || !a.year || a.level === null || r.programId === null || r.name === null) return
    inFlight.current = true
    setPending(true)
    setError(null)
    const levelWasUndivided = a.groups.filter((g) => !g.isArchived && g.level === a.level).length === 0
    const body = r.department
      ? { name: r.name, sectionId: r.department.id, specializationId: null, studentCount: null, isArchived: false, termId: a.termId ?? null }
      : { name: r.name, programId: r.programId, level: a.level, specializationId: null, studentCount: null, isArchived: false, termId: a.termId ?? null }
    try {
      const group = await create.mutateAsync({ body })   // resolves after the group lists were refetched
      setOpen(false)
      a.onCreated(group, { levelWasUndivided })
    } catch (e) {
      const message = e instanceof Error ? e.message : 'The group could not be added.'
      setError(message)
      a.onFailed(message)
    } finally {
      inFlight.current = false
      setPending(false)
    }
  }

  /** The Add group button: create now if the context settles everything, otherwise ask for just what is missing. */
  function run() {
    if (!a.ready || inFlight.current || a.level === null) return
    if (open) { setOpen(false); return }
    const r = resolve(a, null)
    if (!r.needsProgram && !r.needsDepartment && r.name !== null) { void submit(r); return }
    setPicks({ programId: r.programId ?? '', sectionId: r.department?.id ?? '', name: r.suggested ?? '' })
    setAsked({ program: r.needsProgram, department: r.needsDepartment })
    setError(null)
    setOpen(true)
  }

  return { open, close: () => setOpen(false), run, pending, error, picks, setPicks, asked, resolved, submitPicked: () => submit(resolved), disabled: !a.ready || a.level === null }
}

export type AddGroupControl = ReturnType<typeof useAddGroup>

/** The small inline form, anchored under the Add group button. Only asks for what the page's context couldn't settle. */
export function AddGroupPopover({ ctl, year, level }: { ctl: AddGroupControl; year: string; level: number | null }) {
  const ref = useRef<HTMLDivElement>(null)
  const { open, close, pending } = ctl
  useEffect(() => {
    if (!open) return
    const onDown = (e: MouseEvent) => {
      // Clicks on the button itself are handled by the button (it toggles); everything else outside closes the popover.
      if (ref.current && !ref.current.contains(e.target as Node) && !(e.target as Element).closest?.('.tt-addgroup-wrap')) close()
    }
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !pending) close() }
    document.addEventListener('mousedown', onDown)
    document.addEventListener('keydown', onKey)
    return () => { document.removeEventListener('mousedown', onDown); document.removeEventListener('keydown', onKey) }
  }, [open, close, pending])
  if (!open) return null

  const { resolved: r, picks, setPicks } = ctl
  const nameOk = r.name !== null && r.name.length > 0
  const canSave = !r.needsProgram && !r.needsDepartment && nameOk && !pending
  const why = r.needsProgram ? 'Which program is this group for?'
    : r.needsDepartment ? `${level !== null ? levelLabel(level) : 'This level'} of ${r.active.find((p) => p.id === r.programId)?.name} is divided into departments. Which one?`
    : r.suggested === null ? 'The next name can’t be worked out automatically. Please type one.'
    : null

  return (
    <div className="tt-pop" ref={ref} role="dialog" aria-label="Add group">
      <div className="tt-pop-context">
        <GraduationCap size={14} />
        <span className="agd-chip">{year}</span>
        {r.programId !== null && <span className="agd-chip">{r.active.find((p) => p.id === r.programId)?.name}</span>}
        <span className="agd-chip">{level !== null ? levelLabel(level) : '—'}</span>
      </div>
      {why && <p className="tt-pop-why"><Info size={13} /> {why}</p>}

      {(r.needsProgram || ctl.asked.program) && (
        <label className="tt-pop-field">
          <span>Program</span>
          <select className="tt-pop-input" aria-label="Program" value={picks.programId}
            onChange={(e) => setPicks({ ...picks, programId: e.target.value ? Number(e.target.value) : '', sectionId: '' })}>
            <option value="">Choose a program…</option>
            {r.active.map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </label>
      )}
      {r.programId !== null && r.departments.length > 1 && (r.needsDepartment || ctl.asked.department || ctl.asked.program) && (
        <label className="tt-pop-field">
          <span>Department</span>
          <select className="tt-pop-input" aria-label="Department" value={picks.sectionId}
            onChange={(e) => setPicks({ ...picks, sectionId: e.target.value ? Number(e.target.value) : '' })}>
            <option value="">Choose a department…</option>
            {r.departments.map((d) => <option key={d.id} value={d.id}>{d.name}</option>)}
          </select>
        </label>
      )}
      <label className="tt-pop-field">
        <span>Group name</span>
        <input className="tt-pop-input" aria-label="Group name" value={picks.name} placeholder={r.suggested ?? 'e.g. A'}
          onChange={(e) => setPicks({ ...picks, name: e.target.value })}
          onKeyDown={(e) => { if (e.key === 'Enter' && canSave) void ctl.submitPicked() }} />
      </label>

      {ctl.error && <p className="tt-pop-error" role="alert">{ctl.error}</p>}
      <div className="tt-pop-actions">
        <button className="btn btn-sm" onClick={close} disabled={pending}>Cancel</button>
        <button className="btn btn-sm btn-primary" disabled={!canSave} onClick={() => void ctl.submitPicked()}>
          {pending ? <Loader2 size={13} className="tt-spin" /> : <Check size={13} />} {pending ? 'Adding…' : 'Add group'}
        </button>
      </div>
    </div>
  )
}

/** The button itself. */
export function AddGroupButton({ ctl, label }: { ctl: AddGroupControl; label: string }) {
  return (
    <button
      type="button"
      className="tt-addgroup"
      onClick={ctl.run}
      disabled={ctl.disabled || ctl.pending}
      aria-busy={ctl.pending}
      aria-haspopup="dialog"
      aria-expanded={ctl.open}
      title={label}
    >
      {ctl.pending ? <Loader2 size={14} className="tt-spin" /> : <Plus size={14} />} <span>{ctl.pending ? 'Adding…' : 'Add group'}</span>
    </button>
  )
}
