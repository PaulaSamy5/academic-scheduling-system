import { useMemo } from 'react'
import { AlertTriangle, Check, ListChecks, Minus, MoveRight, Plus, Trash2 } from 'lucide-react'
import { groupShortName } from '../../../api/cardModel'
import { asCustom, asRange, canUseRange, groupsLabel, rangeProblem, takeRemaining, toggleGroup, withRange, type DraftBatch } from '../../../api/lectureSplit'
import { periodRange } from '../../../api/types'
import type { SplitBatch, SplitGroup, SplitSession } from '../../../api/types'

/** "Monday · P3–P4 · Room 201" for a session line. */
export const sessionLine = (s: SplitSession) =>
  `${s.day} · ${periodRange(s.startPeriod, s.periodCount)} · ${s.isOnline ? 'Online' : s.roomCode ? `Room ${s.roomCode}` : 'Room TBA'}`

export function PlanChip({ differs }: { differs: boolean }) {
  return differs
    ? <span className="ls-chip ls-chip-warn" title="The groups that attend this session are not the planned groups of its lecture"><AlertTriangle size={11} aria-hidden="true" /> Differs from Plan</span>
    : <span className="ls-chip ls-chip-ok" title="The groups that attend this session are exactly the planned groups"><Check size={11} aria-hidden="true" /> Matches Plan</span>
}

const optionText = (g: SplitGroup, hasDepartments: boolean) =>
  [groupShortName(g.name), hasDepartments && g.sectionName ? g.sectionName : null, g.specializationName && g.specializationName !== g.name ? g.specializationName : null].filter(Boolean).join(' · ')

/** Groups bucketed under their department, in the order they arrive (which is the shared group order). */
function byDepartment(groups: SplitGroup[]): { department: string | null; groups: SplitGroup[] }[] {
  const out: { department: string | null; groups: SplitGroup[] }[] = []
  for (const g of groups) {
    const last = out[out.length - 1]
    if (last && last.department === g.sectionName) last.groups.push(g)
    else out.push({ department: g.sectionName, groups: [g] })
  }
  return out
}

/**
 * One lecture of the distribution being edited: its name, From/To (or a custom pick), a live preview of exactly which groups it
 * holds, and the sessions already linked to it. Nothing here picks groups for the user.
 */
export default function BatchEditor({
  index, draft, saved, groups, eligibleIds, owners, duplicates, unassigned, canRemove, disabled, onChange, onRemove,
}: {
  index: number
  draft: DraftBatch
  /** The saved lecture this draft came from, for its linked sessions. */
  saved: SplitBatch | undefined
  /** Eligible groups and (flagged) planned members that stopped being eligible, in the shared group order. */
  groups: SplitGroup[]
  eligibleIds: number[]
  /** Which lectures (0-based) hold each group right now, to mark groups used elsewhere. */
  owners: Map<number, number[]>
  duplicates: Map<number, number[]>
  /** Eligible groups that are in no lecture yet, for the "add the remaining groups here" shortcut. */
  unassigned: number[]
  canRemove: boolean
  disabled: boolean
  onChange: (next: DraftBatch) => void
  onRemove: () => void
}) {
  const eligible = useMemo(() => groups.filter((g) => g.isEligible), [groups])
  const hasDepartments = groups.some((g) => g.sectionName)
  const byId = useMemo(() => new Map(groups.map((g) => [g.id, g])), [groups])
  const problem = rangeProblem(draft, eligibleIds)
  const number = index + 1
  const title = draft.label.trim() || `Lecture ${number}`
  const members = draft.groupIds.map((id) => byId.get(id)).filter((g): g is SplitGroup => !!g)
  const students = members.every((g) => g.studentCount !== null) && members.length > 0 ? members.reduce((n, g) => n + (g.studentCount ?? 0), 0) : null
  const clashes = draft.groupIds.filter((id) => duplicates.has(id))
  const orderedGroups = groups.map((g) => ({ id: g.id, name: g.name }))
  const rangeUsable = canUseRange(draft, eligibleIds)

  const groupOption = (g: SplitGroup) => {
    const elsewhere = (owners.get(g.id) ?? []).filter((i) => i !== index)
    return (
      <option key={g.id} value={g.id}>
        {optionText(g, hasDepartments)}{elsewhere.length ? `  (in Lecture ${elsewhere[0] + 1})` : ''}
      </option>
    )
  }

  const select = (label: string, value: number | null, onPick: (id: number | null) => void) => (
    <label className="ls-field">
      <span>{label}</span>
      <select className="select" value={value ?? ''} disabled={disabled} onChange={(e) => onPick(e.target.value === '' ? null : Number(e.target.value))}>
        <option value="">Choose a group…</option>
        {hasDepartments
          ? byDepartment(eligible).map((d) => <optgroup key={d.department ?? '—'} label={d.department ?? 'No department'}>{d.groups.map(groupOption)}</optgroup>)
          : eligible.map(groupOption)}
      </select>
    </label>
  )

  const summary = members.length === 0 ? null : groupsLabel(orderedGroups, draft.groupIds)
  const modeSwitch = (
    <div className="ls-seg" role="group" aria-label={`How to choose the groups of lecture ${number}`}>
      <button type="button" aria-pressed={draft.mode === 'range'} disabled={disabled || (draft.mode === 'custom' && !rangeUsable)}
        title={draft.mode === 'custom' && !rangeUsable ? 'These groups are not one consecutive range, so they stay a custom pick' : 'Choose a From and a To group'}
        onClick={() => draft.mode === 'custom' && onChange(asRange(draft, eligibleIds))}>
        <MoveRight size={12} aria-hidden="true" /> From / To
      </button>
      <button type="button" aria-pressed={draft.mode === 'custom'} disabled={disabled} title="Choose the groups one by one"
        onClick={() => draft.mode === 'range' && onChange(asCustom(draft))}>
        <ListChecks size={12} aria-hidden="true" /> Pick groups
      </button>
    </div>
  )
  const remainingButton = unassigned.length > 0 && (
    <button type="button" className="ls-remaining" disabled={disabled} onClick={() => onChange(takeRemaining(draft, unassigned, eligibleIds))}
      title={`Put every group that is in no lecture yet into this lecture (${groupsLabel(orderedGroups, unassigned)}). Nothing is taken from another lecture.`}>
      <Plus size={12} aria-hidden="true" /> Add remaining <span className="ls-remaining-list">({groupsLabel(orderedGroups, unassigned)})</span>
    </button>
  )

  return (
    <section className={`ls-batch ${clashes.length ? 'has-clash' : ''}`} data-hue={index % 6} aria-label={title}>
      <header className="ls-batch-head">
        <span className="ls-batch-num" aria-hidden="true">{number}</span>
        <strong className="ls-batch-name">{title}</strong>
        <span className={`ls-summary ${summary ? '' : 'is-empty'}`} aria-label={`Included in lecture ${number}`}
          title={members.map((g) => g.displayName).join('\n') || undefined}>
          {summary ?? (draft.mode === 'range' ? 'choose From and To' : 'pick groups')}
        </span>
        <input
          className="input ls-label-input"
          value={draft.label}
          maxLength={50}
          disabled={disabled}
          placeholder="Name (optional)"
          aria-label={`Name of lecture ${number}`}
          onChange={(e) => onChange({ ...draft, label: e.target.value })}
        />
        <span className="ls-count" aria-live="polite" title={students !== null ? `about ${students} students` : undefined}>{members.length}</span>
        <button type="button" className="icon-btn" disabled={!canRemove || disabled} onClick={onRemove} aria-label={`Remove lecture ${number}`} title={canRemove ? 'Remove this lecture' : 'A split needs at least one lecture'}>
          <Trash2 size={15} />
        </button>
      </header>

      {draft.mode === 'range' ? (
        <div className="ls-range">
          {select('From', draft.from, (id) => onChange(withRange(draft, eligibleIds, id, draft.to)))}
          <MoveRight size={14} className="ls-range-arrow" aria-hidden="true" />
          {select('To', draft.to, (id) => onChange(withRange(draft, eligibleIds, draft.from, id)))}
          {modeSwitch}
          {remainingButton}
        </div>
      ) : (
        <div className="ls-pick">
          {byDepartment(groups).map((d) => (
            <div key={d.department ?? '—'} className="ls-pick-dept">
              {hasDepartments && <div className="ls-pick-dept-name">{d.department ?? 'No department'}</div>}
              <div className="ls-pick-grid" role="group" aria-label={`Groups of lecture ${number}${d.department ? `, ${d.department}` : ''}`}>
                {d.groups.map((g) => {
                  const on = draft.groupIds.includes(g.id)
                  const elsewhere = (owners.get(g.id) ?? []).filter((i) => i !== index)
                  return (
                    <button
                      key={g.id}
                      type="button"
                      className={`ls-gchip ${on ? 'on' : ''} ${elsewhere.length ? 'elsewhere' : ''} ${!g.isEligible ? 'ineligible' : ''} ${duplicates.has(g.id) && on ? 'clash' : ''}`}
                      aria-pressed={on}
                      disabled={disabled || (!g.isEligible && !on)}
                      title={[g.displayName, elsewhere.length ? `Also in Lecture ${elsewhere[0] + 1}` : '', !g.isEligible ? (g.isArchived ? 'Archived: no longer eligible' : 'No longer eligible') : ''].filter(Boolean).join(' · ')}
                      onClick={() => onChange(toggleGroup(draft, g.id, groups.map((x) => x.id)))}
                    >
                      {on && <Check size={10} aria-hidden="true" />}
                      <span>{groupShortName(g.name)}</span>
                      {g.specializationName && g.specializationName !== g.name && <em>{g.specializationName}</em>}
                      {elsewhere.length > 0 && <sup>L{elsewhere[0] + 1}</sup>}
                    </button>
                  )
                })}
              </div>
            </div>
          ))}
          <div className="ls-pick-actions">
            {modeSwitch}
            {remainingButton}
          </div>
        </div>
      )}

      {problem === 'toBeforeFrom' && (
        <p className="ls-problem" role="alert"><AlertTriangle size={13} aria-hidden="true" /> “To” comes before “From”. Choose a later “To”.</p>
      )}

      {clashes.length > 0 && (
        <p className="ls-problem" role="alert">
          <AlertTriangle size={13} aria-hidden="true" />
          {clashes.map((id) => `${groupShortName(byId.get(id)?.name ?? `#${id}`)} is also in Lecture ${duplicates.get(id)!.filter((n) => n !== number).join(', ')}`).join('; ')}. Remove it from one of them.
        </p>
      )}
      {draft.groupIds.some((id) => byId.get(id)?.isEligible === false) && (
        <p className="ls-problem" role="alert"><Minus size={13} aria-hidden="true" /> {draft.groupIds.filter((id) => byId.get(id)?.isEligible === false).map((id) => groupShortName(byId.get(id)?.name ?? `#${id}`)).join(', ')} is no longer eligible. Remove it before saving.</p>
      )}

      {saved && saved.sessions.length > 0 && (
        <ul className="ls-sessions" aria-label={`Sessions of ${title}`}>
          {saved.sessions.map((s) => (
            <li key={s.sessionId}>
              <span>{sessionLine(s)}</span>
              <PlanChip differs={s.differsFromPlan} />
              {s.differsFromPlan && (
                <small className="ls-muted">
                  {[s.addedGroupIds.length ? `also attending ${s.addedGroupIds.map((id) => groupShortName(byId.get(id)?.name ?? `#${id}`)).join(', ')}` : '',
                    s.removedGroupIds.length ? `not attending ${s.removedGroupIds.map((id) => groupShortName(byId.get(id)?.name ?? `#${id}`)).join(', ')}` : ''].filter(Boolean).join(' · ')}
                </small>
              )}
            </li>
          ))}
        </ul>
      )}
    </section>
  )
}
