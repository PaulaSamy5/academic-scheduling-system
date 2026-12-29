import { useEffect, useMemo, useRef, useState } from 'react'
import { Check, ChevronDown, ChevronRight, Lock, Search, Users, X } from 'lucide-react'
import {
  EMPTY_SELECTION, chooseDepartment, chooseLevel, chooseProgram, chooseSpecialization, clearFrom, departmentOptions, groupOptions, isSelectable,
  levelOptions, nextStep, pickerSteps, programOptions, resolve, specializationOptions, type AudienceContext, type AudienceData, type AudienceSelection,
} from '../api/audienceSelection'
import { groupChipLabel } from '../api/cardModel'
import { levelLabel, type Group } from '../api/types'
import './audience-picker.css'

const STEP_TITLE = { program: 'Choose a program', level: 'Choose a level', department: 'Choose a department', group: 'Choose groups' } as const

/**
 * Pick an audience one question at a time: Program, Level, Department, an optional Specialization, then the Groups.
 * Each question only offers what the academic structure holds at that point; changing an answer clears the ones below
 * it; a question the surrounding screen already answers is not asked (it shows as a locked step); a group that is already
 * chosen is shown but cannot be chosen twice. "single" picks one group and reports it; "multi" keeps adding.
 */
export default function AudiencePicker({ data, context = {}, selected, mode, onAdd, onAddAll, onRemove, autoFocus = false }: {
  data: AudienceData
  context?: AudienceContext
  /** Groups already chosen. They stay listed (disabled) in the group list and appear as removable chips in "multi" mode. */
  selected: Group[]
  mode: 'single' | 'multi'
  onAdd: (group: Group) => void
  /** "multi" only: adds every group the current choice shows that is not chosen yet (e.g. a whole Department or Specialization) in one go. */
  onAddAll?: (groups: Group[]) => void
  onRemove?: (group: Group) => void
  autoFocus?: boolean
}) {
  const [sel, setSel] = useState<AudienceSelection>(EMPTY_SELECTION)
  const [query, setQuery] = useState('')
  const eff = resolve(sel, context, data)
  const step = nextStep(data, sel, context)
  const steps = pickerSteps(data, sel, context)
  const selectedIds = useMemo(() => selected.map((g) => g.id), [selected])
  const department = eff.departmentId !== null ? data.sections.find((d) => d.id === eff.departmentId) ?? null : null
  const specs = useMemo(() => specializationOptions(data, department), [data, department])
  const groups = useMemo(() => groupOptions(data, sel, context), [data, sel, context])
  const shown = query.trim() ? groups.filter((g) => g.displayName.toLowerCase().includes(query.trim().toLowerCase())) : groups
  const firstRef = useRef<HTMLButtonElement>(null)
  useEffect(() => { if (autoFocus) firstRef.current?.focus() }, [autoFocus, step])

  const options =
    step === 'program' ? programOptions(data).map((p) => ({ key: p.id, label: p.name, onPick: () => setSel(chooseProgram(sel, p.id)) }))
    : step === 'level' ? levelOptions(data, eff.programId).map((l) => ({ key: l, label: levelLabel(l), onPick: () => setSel(chooseLevel(sel, l)) }))
    : step === 'department' ? departmentOptions(data, eff.programId, eff.level).map((d) => ({ key: d.id, label: d.name, onPick: () => setSel(chooseDepartment(sel, d.id)) }))
    : []

  return (
    <div className="ap">
      {mode === 'multi' && selected.length > 0 && (
        <div className="ap-selected" role="list" aria-label="Chosen groups">
          {selected.map((g) => (
            <span key={g.id} className="ap-chip is-selected" role="listitem" title={g.displayName}>
              <Users size={11} aria-hidden="true" />
              {g.displayName}
              {onRemove && <button type="button" className="ap-chip-x" aria-label={`Remove ${g.displayName}`} onClick={() => onRemove(g)}><X size={11} /></button>}
            </span>
          ))}
        </div>
      )}

      <ol className="ap-steps" aria-label="Audience steps">
        {steps.map((st, i) => {
          const clearable = (st.state === 'done') && st.key !== 'group'
          return (
            <li key={st.key} className={`ap-stepper is-${st.state}`} aria-current={st.state === 'current' ? 'step' : undefined}>
              <span className="ap-stepper-num" aria-hidden="true">{st.state === 'done' || st.state === 'locked' ? <Check size={11} strokeWidth={3} /> : i + 1}</span>
              <span className="ap-stepper-text">
                <span className="ap-stepper-label">{st.label}{st.optional && <em> · optional</em>}</span>
                {st.value && <span className="ap-stepper-value" title={st.value}>{st.value}</span>}
              </span>
              {st.state === 'locked' && <Lock size={10} className="ap-stepper-lock" aria-label="decided by this screen" />}
              {clearable && (
                <button type="button" className="ap-stepper-x" aria-label={`Change ${st.label}: ${st.value}`} title={`Change ${st.label.toLowerCase()} (clears the steps after it)`} onClick={() => setSel(clearFrom(sel, st.key as 'program' | 'level' | 'department' | 'specialization'))}><X size={11} /></button>
              )}
              {i < steps.length - 1 && <ChevronRight size={13} className="ap-stepper-sep" aria-hidden="true" />}
            </li>
          )
        })}
      </ol>

      {step !== 'group' && (
        <div className="ap-step">
          <div className="ap-step-title">{STEP_TITLE[step]}</div>
          {options.length === 0 && <p className="ap-empty">Nothing to choose here yet. Add it under Academic structure.</p>}
          <div className="ap-options" role="group" aria-label={STEP_TITLE[step]}>
            {options.map((o, i) => (
              <button key={o.key} type="button" ref={i === 0 ? firstRef : undefined} className="ap-option" onClick={o.onPick}>{o.label}<ChevronRight size={13} aria-hidden="true" /></button>
            ))}
          </div>
        </div>
      )}

      {step === 'group' && (
        <div className="ap-step">
          {specs.length > 0 && (
            <div className="ap-spec">
              <div className="ap-step-title">Specialization <span className="ap-optional">optional</span></div>
              <div className="ap-options" role="group" aria-label="Specialization">
                <button type="button" className={`ap-option ${eff.specializationId === null ? 'is-on' : ''}`} aria-pressed={eff.specializationId === null} onClick={() => setSel(chooseSpecialization(sel, null))}>Whole department</button>
                {specs.map((sp) => (
                  <button key={sp.id} type="button" className={`ap-option ${eff.specializationId === sp.id ? 'is-on' : ''}`} aria-pressed={eff.specializationId === sp.id} onClick={() => setSel(chooseSpecialization(sel, sp.id))}>{sp.name}</button>
                ))}
              </div>
            </div>
          )}
          <div className="ap-step-title">{mode === 'single' ? 'Choose a group' : 'Choose groups'} <span className="ap-count">{groups.length}</span></div>
          {groups.length > 10 && (
            <div className="ap-search"><Search size={13} aria-hidden="true" /><input placeholder="Search groups…" value={query} onChange={(e) => setQuery(e.target.value)} aria-label="Search groups" /></div>
          )}
          {mode === 'multi' && onAddAll && (() => {
            const free = shown.filter((g) => isSelectable(g.id, selectedIds))
            return free.length > 0 ? (
              <button type="button" className="ap-addall" onClick={() => onAddAll(free)}>
                <Users size={12} aria-hidden="true" /> Add {query.trim() ? 'these' : 'all'} {free.length} group{free.length === 1 ? '' : 's'}
              </button>
            ) : null
          })()}
          {groups.length === 0 && <p className="ap-empty">No groups here yet. Add them under Academic structure.</p>}
          <div className="ap-groups" role="group" aria-label="Groups">
            {shown.map((g, i) => {
              const free = isSelectable(g.id, selectedIds)
              return (
                <button
                  key={g.id} type="button" ref={i === 0 && step === 'group' ? firstRef : undefined}
                  className={`ap-group ${free ? '' : 'is-taken'}`} disabled={!free && mode === 'multi'} aria-pressed={!free}
                  title={free ? g.displayName : `${g.displayName} is already chosen`}
                  onClick={() => (free || mode === 'single') && onAdd(g)}
                >
                  <span className="ap-group-mark" aria-hidden="true">{free ? <Users size={12} /> : <Check size={12} strokeWidth={3} />}</span>
                  <span className="ap-group-name">{groupChipLabel(g.displayName)}</span>
                  {g.specializationName && g.specializationName !== g.name && <span className="ap-group-sub">{g.specializationName}</span>}
                  {!free && <span className="ap-group-sub">added</span>}
                </button>
              )
            })}
          </div>
          {query && shown.length === 0 && groups.length > 0 && <p className="ap-empty">No group matches “{query.trim()}”.</p>}
        </div>
      )}
    </div>
  )
}

/**
 * A button that shows the current group and opens the picker below it to change it (single choice). Level and program
 * are fixed by the timetable around it, so only the questions that remain are asked.
 */
export function AudiencePopover({ data, context, current, onPick, label = 'Group' }: {
  data: AudienceData
  context: AudienceContext
  current: Group | null
  onPick: (group: Group) => void
  label?: string
}) {
  const [open, setOpen] = useState(false)
  const wrap = useRef<HTMLDivElement>(null)
  useEffect(() => {
    if (!open) return
    const away = (e: MouseEvent) => { if (wrap.current && !wrap.current.contains(e.target as Node)) setOpen(false) }
    const esc = (e: KeyboardEvent) => { if (e.key === 'Escape') setOpen(false) }
    document.addEventListener('mousedown', away); document.addEventListener('keydown', esc)
    return () => { document.removeEventListener('mousedown', away); document.removeEventListener('keydown', esc) }
  }, [open])
  return (
    <div className="ap-pop" ref={wrap}>
      <button type="button" className="ap-pop-btn" aria-haspopup="dialog" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
        <Users size={13} aria-hidden="true" />
        <span className="ap-pop-label">{label}</span>
        <strong>{current ? groupChipLabel(current.displayName) : 'Choose…'}</strong>
        {current?.specializationName && <span className="ap-pop-sub">{current.specializationName}</span>}
        <ChevronDown size={13} aria-hidden="true" />
      </button>
      {open && (
        <div className="ap-pop-panel" role="dialog" aria-label="Choose a group">
          <AudiencePicker data={data} context={context} selected={current ? [current] : []} mode="single" autoFocus onAdd={(g) => { onPick(g); setOpen(false) }} />
        </div>
      )}
    </div>
  )
}
