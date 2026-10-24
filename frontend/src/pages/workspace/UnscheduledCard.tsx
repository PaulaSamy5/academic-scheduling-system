import { BookOpen, Clock, FlaskConical, GripVertical, Presentation, UserRound, Users } from 'lucide-react'
import { DRAG_UCARD, hideNativeDragImage } from './TimetableGridV2'
import type { SessionType } from '../../api/types'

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
 * A card waiting to be dragged onto the timetable. The course code and a coloured type tile/pill come first so the
 * kind of session is recognisable at a glance; duration, staff and groups follow in aligned icon rows. Behaviour (drag
 * data, click to compose, keyboard) is unchanged.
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
  const groupNames = item.groups.map((g) => g.displayName)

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
      <span className="ucard-drag-hint">
        <GripVertical size={14} />
      </span>

      <div className="ucard-top">
        <span className="ucard-icon" aria-hidden><TypeIcon size={15} /></span>
        <div className="ucard-title">
          <span className="ucard-code">{item.courseCode}</span>
          <span className="ucard-name" title={item.courseName}>{item.courseName}</span>
        </div>
        <span className="ucard-type-badge">{item.type}</span>
        {item.isExtraSlot && (
          <span className="ucard-extra-badge" title="All groups already have a lecture — add another time slot for a different cohort">
            +slot
          </span>
        )}
      </div>

      {/* Details: duration · staff · groups */}
      <div className="ucard-rows">
        <span className="ucard-row">
          <Clock size={12} />
          <span>{item.periodCount * 50} min · {item.periodCount} period{item.periodCount !== 1 ? 's' : ''}</span>
        </span>
        <span className={`ucard-row ${item.staffNames.length === 0 ? 'is-pending' : ''}`}>
          <UserRound size={12} />
          <span>
            {item.staffNames.length > 0 ? item.staffNames.join(', ') : 'Staff to be assigned'}
            {item.staffSource === 'session' && <em className="ucard-source"> · this session</em>}
          </span>
        </span>
        {!hideGroups && (
        <span className={`ucard-row ucard-groups ${item.groups.length === 0 ? 'is-pending' : ''}`} title={groupNames.join(', ')}>
          <Users size={12} />
          {item.groups.length === 0 ? (
            <span><i className="status-dot" /> Whole level · groups later</span>
          ) : item.groups.length === 1 ? (
            <span>{groupNames[0]}</span>
          ) : (
            <span>{item.groups.length} groups: {groupNames.join(', ')}</span>
          )}
        </span>
        )}
      </div>
    </div>
  )
}
