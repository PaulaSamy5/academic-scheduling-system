import { useState } from 'react'
import { BookOpen, Clock, DoorOpen, FlaskConical, GripVertical, Presentation, UserRound, Users } from 'lucide-react'
import { audienceLines, groupChips, roomDisplay, staffDisplay } from '../../api/cardModel'
import { durationLabel } from '../../api/types'
import { DRAG_UCARD, hideNativeDragImage } from './TimetableGridV2'
import type { Audience, SessionType } from '../../api/types'

export interface UnscheduledItem {
  /** Unique key within this list (offeringId + type + index within repeats). */
  key: string
  offeringId: number
  courseCode: string
  courseName: string
  type: SessionType
  periodCount: number
  /** The groups this session is for. */
  groups: { id: number; displayName: string }[]
  /** Who the course is for (program, level, department), shown as short lines above the group chips. */
  audience?: Pick<Audience, 'programName' | 'level' | 'sectionName' | 'specializationName'>[]
  /** Staff for this session (doctor for lecture, TA for lab/tutorial). */
  staffNames: string[]
  /** The OfferingStaff ids behind staffNames, used when the card is scheduled. */
  staffIds: number[]
  /** Where the staff come from: the offering's default, a choice made for this session only, or nobody yet. */
  staffSource: 'offering' | 'session' | 'none'
  isOnline: boolean
  /**
   * True when all groups are already covered by at least one session of this type and this card represents an
   * additional time slot (multi-cohort / multi-section scheduling). The scheduler should deselect already-covered
   * groups before placing.
   */
  isExtraSlot?: boolean
}

const TYPE_ICON = { Lecture: Presentation, Tutorial: BookOpen, Lab: FlaskConical } as const

/**
 * A session waiting to be dragged onto the timetable.
 *  1. Header: course code and name, with the session type as a clear badge.
 *  2. Facts: duration, instructor (a distinct TBA state), room (chosen when it is placed).
 *  3. Audience: short program / level / department lines, then the groups as compact chips ("+N more" expands).
 * Behaviour (drag data, click to compose, keyboard) is unchanged.
 */
export function UnscheduledCard({
  item,
  isDragging,
  onDragStart,
  onDragEnd,
  onClick,
  hideGroups = false,
}: {
  item: UnscheduledItem
  isDragging: boolean
  onDragStart: (item: UnscheduledItem) => void
  onDragEnd: () => void
  onClick: (item: UnscheduledItem) => void
  /** The Group timetable is already about one group, so repeating its name on every card is noise. */
  hideGroups?: boolean
}) {
  const typeVar = `var(--${item.type.toLowerCase()})`
  const TypeIcon = TYPE_ICON[item.type]
  const [expanded, setExpanded] = useState(false)
  const chips = groupChips(item.groups, { limit: 3, expanded })
  const audience = audienceLines(item.audience ?? [])
  const staff = staffDisplay(item.staffNames, item.staffSource)
  const room = roomDisplay({ placed: false, isOnline: item.isOnline })

  return (
    <div
      className={`ucard type-${item.type} ${isDragging ? 'dragging' : ''}`}
      style={{ ['--type' as string]: typeVar }}
      draggable
      onDragStart={(e) => {
        e.dataTransfer.setData(DRAG_UCARD, item.key)
        e.dataTransfer.effectAllowed = 'copy'
        hideNativeDragImage(e)
        setTimeout(() => onDragStart(item), 0)
      }}
      onDragEnd={() => onDragEnd()}
      onClick={() => onClick(item)}
      title={`Click for details, or drag onto a period to schedule this ${item.type}`}
      role="button"
      tabIndex={0}
      onKeyDown={(e) => e.key === 'Enter' && onClick(item)}
    >
      <span className="ucard-drag-hint" aria-hidden="true"><GripVertical size={14} /></span>

      <header className="ucard-head">
        <span className="ucard-icon" aria-hidden="true"><TypeIcon size={16} /></span>
        <div className="ucard-title">
          <div className="ucard-line">
            <span className="ucard-code" title={item.courseCode}>{item.courseCode}</span>
            <span className="ucard-badges">
              <span className="ucard-type-badge">{item.type}</span>
              {item.isExtraSlot && (
                <span className="ucard-extra-badge" title="All groups already have a lecture — add another time slot for a different cohort">+ slot</span>
              )}
            </span>
          </div>
          <span className="ucard-name" title={item.courseName}>{item.courseName}</span>
        </div>
      </header>

      <dl className="ucard-facts">
        <div className="ucard-fact">
          <dt><Clock size={12} aria-hidden="true" /><span className="sr-only">Duration</span></dt>
          <dd>{durationLabel(item.periodCount)}</dd>
        </div>
        <div className={`ucard-fact ${staff.tba ? 'is-tba' : ''}`}>
          <dt><UserRound size={12} aria-hidden="true" /><span className="sr-only">Instructor</span></dt>
          <dd>
            {staff.tba ? <span className="ucard-tba">TBA</span> : null}
            <span className="ucard-fact-text">{staff.tba ? 'Instructor to be assigned' : staff.text}</span>
            {staff.note && <em className="ucard-source">{staff.note}</em>}
          </dd>
        </div>
        <div className="ucard-fact is-muted">
          <dt><DoorOpen size={12} aria-hidden="true" /><span className="sr-only">Room</span></dt>
          <dd><span className="ucard-fact-text">{room.text}</span></dd>
        </div>
      </dl>

      {!hideGroups && (
        <section className="ucard-audience" aria-label="Audience">
          {audience.lines.length > 0 && (
            <ul className="ucard-aud-lines">
              {audience.lines.map((l) => <li key={l} title={l}>{l}</li>)}
              {audience.hidden > 0 && <li className="ucard-aud-more">+{audience.hidden} more audience{audience.hidden === 1 ? '' : 's'}</li>}
            </ul>
          )}
          {item.groups.length === 0 ? (
            <span className="ucard-whole"><i className="status-dot" /> Whole level · groups can be added later</span>
          ) : (
            <div className="ucard-chips">
              <Users size={12} className="ucard-chips-icon" aria-hidden="true" />
              {chips.shown.map((c) => <span key={c.id} className="ucard-chip" title={c.title}>{c.label}</span>)}
              {(chips.hidden > 0 || expanded) && chips.total > 3 && (
                <button
                  type="button"
                  className="ucard-chip ucard-chip-more"
                  aria-expanded={expanded}
                  onClick={(e) => { e.stopPropagation(); setExpanded((v) => !v) }}
                  onKeyDown={(e) => e.stopPropagation()}
                >
                  {expanded ? 'Show less' : `+${chips.hidden} more`}
                </button>
              )}
            </div>
          )}
        </section>
      )}
    </div>
  )
}
