import { useState } from 'react'
import { Plus, Users, X } from 'lucide-react'
import AudiencePicker from '../../components/AudiencePicker'
import type { AudienceData } from '../../api/audienceSelection'
import { groupChipLabel } from '../../api/cardModel'
import type { Group } from '../../api/types'

/**
 * The Groups one teacher is responsible for (R-STF-19), shown under their row. A TA or a Doctor can have any number, and a whole
 * Department (or Specialization) can be added in one click (a Group another TA of the same component has is skipped). Sessions of those Groups start
 * with this person as their staff.
 */
export default function GroupLinkEditor({ data, chosen, single, who, notice, scopeNote, onPick, onPickMany, onRemove }: {
  data: AudienceData
  chosen: Group[]
  /** Pick one Group and close the picker (not used for teachers today: every teacher can have many). */
  single: boolean
  who: string
  /** Why the last choice was refused (e.g. another TA already has that Group). */
  notice?: string | null
  /** Says what the picker is limited to (the course's audience), or why it is not. */
  scopeNote?: string | null
  onPick: (group: Group) => void
  onPickMany: (groups: Group[]) => void
  onRemove: (group: Group) => void
}) {
  const [open, setOpen] = useState(false)
  return (
    <div className="cs-links">
      <div className="cs-links-line">
        <Users size={13} aria-hidden="true" />
        <span className="cs-links-label">{single ? 'Group' : 'Groups'}</span>
        {chosen.length === 0 && <span className="cs-none">{single ? 'No group yet' : 'No groups yet'}</span>}
        {chosen.map((g) => (
          <span key={g.id} className="cs-links-chip" title={g.displayName}>
            {groupChipLabel(g.displayName)}
            <button type="button" aria-label={`Remove ${g.displayName} from ${who}`} onClick={() => onRemove(g)}><X size={11} /></button>
          </span>
        ))}
        <button type="button" className="cs-links-add" aria-expanded={open} onClick={() => setOpen((v) => !v)}>
          {open ? 'Done' : <><Plus size={12} aria-hidden="true" /> {single ? (chosen.length ? 'Change' : 'Choose group') : 'Add groups'}</>}
        </button>
      </div>
      {notice && <p className="cs-links-notice" role="alert">{notice}</p>}
      {open && (
        <div className="cs-links-picker">
          {scopeNote && <p className="cs-links-scope">{scopeNote}</p>}
          <AudiencePicker
            data={data}
            context={{ autoSingleDepartment: true }}
            selected={chosen}
            mode={single ? 'single' : 'multi'}
            onAdd={(g) => { onPick(g); if (single) setOpen(false) }}
            onAddAll={single ? undefined : onPickMany}
            onRemove={onRemove}
          />
        </div>
      )}
    </div>
  )
}
