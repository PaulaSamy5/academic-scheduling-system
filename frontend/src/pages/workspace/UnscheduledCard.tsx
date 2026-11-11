import { useEffect, useRef, useState } from 'react'
import { BookOpen, Clock, DoorOpen, FlaskConical, GripVertical, Presentation, UserRound, Users } from 'lucide-react'
import { audienceLines, groupChips, roomDisplay, staffDisplay } from '../../api/cardModel'
import { durationLabel } from '../../api/types'
import { createDragSession } from '../../api/dragSession'
import { DRAG_UCARD } from './TimetableGridV2'
import { setDragGhost } from './dragGhost'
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
  /** Lecture Splitting: set when this card is one lecture of a split plan ("Lecture 2 of 3"). */
  batch?: { batchId: number; position: number; total: number; label: string; plannedGroupIds: number[]; planStatus: 'NotCreated' | 'Complete' | 'NeedsAttention' }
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

  // One drag at a time. `dragend` closes it (after a drop, a release outside the grid, or Escape); so does this card being
  // removed from the list mid-drag, because a removed element is never sent `dragend`. Either way the page is told once.
  const drag = useRef(createDragSession()).current
  const endDrag = useRef(onDragEnd)
  endDrag.current = onDragEnd
  useEffect(() => () => { if (drag.end()) endDrag.current() }, [drag])

  return (
    <div
      className={`ucard type-${item.type} ${isDragging ? 'dragging' : ''}`}
      style={{ ['--type' as string]: typeVar }}
      draggable
      onDragStart={(e) => {
        drag.begin()
        e.dataTransfer.setData(DRAG_UCARD, item.key)
        e.dataTransfer.effectAllowed = 'copy'
        setDragGhost(e, { code: item.courseCode, type: item.type, detail: durationLabel(item.periodCount) })
        // Deferred so the browser does not cancel the drag when state changes; skipped if the drag already ended.
        setTimeout(() => drag.ifLive(() => onDragStart(item)), 0)
      }}
      onDragEnd={() => { if (drag.end()) onDragEnd() }}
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
              {item.batch && (
                <span className="ucard-batch-badge" title={`${item.batch.label}: lecture ${item.batch.position} of ${item.batch.total} in this course's lecture split`}>
                  {item.batch.label}
                </span>
              )}
              {item.isExtraSlot && item.batch && (
                <span className="ucard-extra-badge" title="This lecture is already scheduled. This card adds another weekly session for the same lecture.">+ weekly slot</span>
              )}
              {item.isExtraSlot && !item.batch && (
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
          {item.batch?.planStatus === 'NeedsAttention' && (
            <span className="ucard-attention" title="The lecture split of this course needs attention. Open Lecture Splitting to review it."><i className="status-dot" /> Split needs attention</span>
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
