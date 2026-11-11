import { useEffect, useRef, useState, type DragEvent } from 'react'
import { CircleAlert, DoorOpen, Globe, TriangleAlert, UserRound, Users } from 'lucide-react'
import { PERIOD_TIMES } from '../../api/timetableExport'
import { DAYS, PERIODS, periodRange, type Session, type SlotAvailability, type TeachingDay } from '../../api/types'
import { REVIEW_ROOM_LABEL, isRoomTba, needsRoomReview, roomText } from '../../api/roomStatus'
import { groupShortName } from '../../api/cardModel'
import { createDragSession } from '../../api/dragSession'
import { setDragGhost } from './dragGhost'

export const DRAG_UCARD = 'application/x-scheduling-ucard'
export const DRAG_SESSION_CHIP = 'application/x-scheduling-chip'

const DAY_ABBR: Record<string, string> = {
  Saturday:  'Sat',
  Sunday:    'Sun',
  Monday:    'Mon',
  Tuesday:   'Tue',
  Wednesday: 'Wed',
  Thursday:  'Thu',
}

const shortType = { Lecture: 'Lec', Tutorial: 'Tut', Lab: 'Lab' } as const
const slotKey = (day: TeachingDay, period: number) => `${day}-${period}`
/** Max chips shown before "+N more" collapser in a non-merged cell. */
const MAX_CHIPS = 3

// ─── Component ───────────────────────────────────────────────────────────────

export default function TimetableGridV2({
  sessions,
  slots,
  periodCount,
  preview,
  draggingSessionId,
  selectedSessionId = null,
  onCellDrop,
  onChipDragStart,
  onChipDragEnd,
  onChipClick,
  onCellRejected,
}: {
  sessions: Session[]
  slots: Map<string, SlotAvailability> | null
  periodCount: number
  /** What is being placed, for the drop preview (null when nothing is being dragged). */
  preview: { label: string } | null
  draggingSessionId: number | null
  /** The session whose details are open, outlined on the grid. */
  selectedSessionId?: number | null
  onCellDrop: (day: TeachingDay, startPeriod: number, source: 'ucard' | 'chip', sessionId?: number) => void
  onChipDragStart: (session: Session) => void
  onChipDragEnd: () => void
  onChipClick: (session: Session) => void
  /** A click on a period that cannot take the session being placed, with the reason in plain words. */
  onCellRejected?: (message: string) => void
}) {
  const [hover, setHover] = useState<{ day: TeachingDay; period: number } | null>(null)
  /** Key of the normal cell whose overflow "+N more" was clicked. */
  const [expandedCell, setExpandedCell] = useState<string | null>(null)

  const slotAt = (day: TeachingDay, period: number) => slots?.get(slotKey(day, period))

  // The drop highlight belongs to a drag that is running: when nothing is being placed any more (dropped, cancelled, Escape),
  // no hovered period or preview may be left behind.
  useEffect(() => { if (!slots) setHover(null) }, [slots])

  const canDrop = (day: TeachingDay, period: number) => {
    const slot = slotAt(day, period)
    return !!slot && slot.status !== 'Conflict'
  }

  /** Why this period cannot take the session being placed (only meaningful while placing, when `slots` is known). */
  const whyNot = (day: TeachingDay, period: number): string => {
    const last = PERIODS[PERIODS.length - 1]
    const slot = slotAt(day, period)
    if (!slot) {
      return `A ${periodCount}-period session (${periodCount * 50} min) cannot start at P${period}: it would run past P${last}. The latest start for it is P${last - periodCount + 1}.`
    }
    const reasons = slot.issues.filter((i) => i.severity === 'Conflict').map((i) => i.message)
    return `Cannot move it to ${day} P${period}${periodCount > 1 ? `–P${period + periodCount - 1}` : ''}: ${reasons.length ? reasons.join(' ') : 'it is not available.'}`
  }

  /** A click on a period while placing: place it there if allowed, otherwise say why not. */
  const clickPeriod = (day: TeachingDay, period: number) => {
    if (!slots) return
    if (canDrop(day, period)) onCellDrop(day, period, 'ucard')
    else onCellRejected?.(whyNot(day, period))
  }

  const onDragOver = (e: DragEvent, day: TeachingDay, period: number) => {
    const types = e.dataTransfer.types
    const isOurs = types.includes(DRAG_UCARD) || types.includes(DRAG_SESSION_CHIP)
    if (isOurs && canDrop(day, period)) {
      e.preventDefault()
      e.dataTransfer.dropEffect = types.includes(DRAG_SESSION_CHIP) ? 'move' : 'copy'
    }
    if (hover?.day !== day || hover.period !== period) setHover({ day, period })
  }

  const onDrop = (e: DragEvent, day: TeachingDay, period: number) => {
    e.preventDefault()
    setHover(null)
    const chipId = e.dataTransfer.getData(DRAG_SESSION_CHIP)
    if (chipId) {
      onCellDrop(day, period, 'chip', Number(chipId))
    } else if (e.dataTransfer.getData(DRAG_UCARD)) {
      onCellDrop(day, period, 'ucard')
    }
  }

  // ── Render ─────────────────────────────────────────────────────────────────

  return (
    <div
      className="tt-grid"
      onMouseLeave={() => setHover(null)}
      onDragLeave={(e) => { if (!e.currentTarget.contains(e.relatedTarget as Node | null)) setHover(null) }}
    >
      {/* Period header */}
      <div className="tt-grid-header">
        <div className="tt-grid-corner">Day</div>
        {PERIODS.map((p) => (
          <div key={p} className="tt-period-head">
            <span className="tt-period-num">P{p}</span>
            <span className="tt-period-time">{PERIOD_TIMES[p]}</span>
          </div>
        ))}
      </div>

      {/* Day rows */}
      <div className="tt-grid-body">
        {DAYS.map((day) => {
          const daySessions = sessions.filter((s) => s.day === day)
          return renderDayRow(day, daySessions)
        })}
      </div>
    </div>
  )

  // ---------------------------------------------------------------------------
  // Day row builder
  //
  // Strategy: iterate periods 1–7, tracking `skipUntil`.
  // When a SINGLE session starts at period P and has periodCount > 1:
  //   → emit ONE merged cell spanning `session.periodCount` columns
  //   → advance skipUntil to P + periodCount so inner periods are not emitted
  // Otherwise (no session, multiple sessions, or single-period session):
  //   → emit one normal cell; no column span needed
  // ---------------------------------------------------------------------------

  function renderDayRow(day: TeachingDay, daySessions: Session[]) {
    const cells: React.ReactNode[] = []
    let p = PERIODS[0] // 1
    const last = PERIODS[PERIODS.length - 1] // 7

    while (p <= last) {
      // Sessions that START at this period on this day
      const starting = daySessions.filter((s) => s.startPeriod === p)

      // Sessions that cover this period but start earlier (continuation from prior span that we didn't skip)
      // Needed for the "multiple overlapping sessions" edge case
      const coveringNotStarting = daySessions.filter(
        (s) => s.startPeriod < p && p < s.startPeriod + s.periodCount,
      )

      // Merge: exactly ONE session starts here, spans multiple periods, and no other session
      // starts or continues into this period from before.
      const canMerge =
        starting.length === 1 &&
        starting[0].periodCount > 1 &&
        coveringNotStarting.length === 0 &&
        p + starting[0].periodCount - 1 <= last

      if (canMerge) {
        const s = starting[0]
        const span = s.periodCount
        cells.push(renderMergedCell(day, p, span, s))
        p += span
      } else {
        // Normal single-period cell: all sessions covering this period
        const covering = daySessions.filter(
          (s) => p >= s.startPeriod && p < s.startPeriod + s.periodCount,
        )
        cells.push(renderNormalCell(day, p, covering))
        p += 1
      }
    }

    return (
      <div key={day} className="tt-grid-row">
        <div className="tt-day-label">
          <span className="tt-day-abbr">{DAY_ABBR[day]}</span>
          <span className="tt-day-full">{day}</span>
        </div>
        {cells}
        {preview && slots && hover?.day === day && <DropPreview period={hover.period} periodCount={periodCount} label={preview.label} slot={slotAt(day, hover.period)} />}
      </div>
    )
  }

  // ---------------------------------------------------------------------------
  // Merged cell: one session spanning multiple periods
  // The cell uses `grid-column: span N` so it fills exactly the right columns.
  // The chip inside is the full, draggable chip — no continuation stub.
  // ---------------------------------------------------------------------------

  function renderMergedCell(day: TeachingDay, startPeriod: number, span: number, s: Session) {
    const slot = slotAt(day, startPeriod)

    // While THIS session is the one being moved, every one of its periods is a target of its own. Otherwise the merged cell
    // only offered its first period, and the new start could never be a period the session already occupies.
    const moving = !!slots && draggingSessionId === s.id

    let dropClass = ''
    if (slots && !moving) {
      if (!slot) dropClass = 'drop-none'
      else if (slot.status === 'Available') dropClass = 'drop-available'
      else if (slot.status === 'Warning') dropClass = 'drop-warning'
      else dropClass = 'drop-conflict'
    }

    return (
      <div
        key={`merged-${startPeriod}`}
        className={`tt-cell tt-cell-merged ${moving ? 'moving' : ''} ${dropClass}`}
        style={{ gridColumn: `span ${span}` }}
        onMouseEnter={moving ? undefined : () => slots && setHover({ day, period: startPeriod })}
        onDragOver={moving ? undefined : (e) => onDragOver(e, day, startPeriod)}
        onDrop={moving ? undefined : (e) => onDrop(e, day, startPeriod)}
        onClick={moving ? undefined : (e) => {
          if (e.target === e.currentTarget) clickPeriod(day, startPeriod)
        }}
      >
        <SessionChip
          session={s}
          isDragging={draggingSessionId === s.id}
          isSelected={selectedSessionId === s.id}
          span={span}
          onDragStart={onChipDragStart}
          onDragEnd={onChipDragEnd}
          onClick={onChipClick}
        />
        {moving && (
          <div className="tt-subcells" style={{ gridTemplateColumns: `repeat(${span}, 1fr)` }}>
            {Array.from({ length: span }, (_, i) => renderSubCell(day, startPeriod + i))}
          </div>
        )}
        {!moving && slot && slot.status !== 'Available' && (
          <span className="tt-cell-status-badge">{slot.status === 'Conflict' ? 'busy' : 'check'}</span>
        )}
      </div>
    )
  }

  /** One period of the session being moved: it can be chosen as the new start like any other period. */
  function renderSubCell(day: TeachingDay, period: number) {
    const slot = slotAt(day, period)
    const dropClass = !slot ? 'drop-none' : slot.status === 'Available' ? 'drop-available' : slot.status === 'Warning' ? 'drop-warning' : 'drop-conflict'
    const reasons = slot?.issues.filter((i) => i.severity !== 'Info').map((i) => `• ${i.message}`).join('\n')
    return (
      <div
        key={`sub-${period}`}
        className={`tt-subcell ${dropClass}`}
        title={slot ? (slot.status === 'Available' ? `Start here: P${period}` : reasons) : undefined}
        onMouseEnter={() => setHover({ day, period })}
        onDragOver={(e) => onDragOver(e, day, period)}
        onDrop={(e) => onDrop(e, day, period)}
        onClick={() => clickPeriod(day, period)}
      />
    )
  }

  // ---------------------------------------------------------------------------
  // Normal cell: one period, zero or more sessions (no span)
  // ---------------------------------------------------------------------------

  function renderNormalCell(day: TeachingDay, period: number, covering: Session[]) {
    const slot = slotAt(day, period)

    let dropClass = ''
    if (slots) {
      if (!slot) dropClass = 'drop-none'
      else if (slot.status === 'Available') dropClass = 'drop-available'
      else if (slot.status === 'Warning') dropClass = 'drop-warning'
      else dropClass = 'drop-conflict'
    }

    const reasons = slot?.issues
      .filter((i) => i.severity !== 'Info')
      .map((i) => `• ${i.message}`)
      .join('\n')

    return (
      <div
        key={`cell-${period}`}
        className={`tt-cell ${dropClass}`}
        title={
          slot
            ? slot.status === 'Available'
              ? `Free — ${slot.freeRoomCount} room(s) available`
              : reasons
            : undefined
        }
        onMouseEnter={() => slots && setHover({ day, period })}
        onDragOver={(e) => onDragOver(e, day, period)}
        onDrop={(e) => onDrop(e, day, period)}
        onClick={(e) => {
          if (e.target === e.currentTarget) clickPeriod(day, period)
        }}
      >
        {(expandedCell === slotKey(day, period) ? covering : covering.slice(0, MAX_CHIPS)).map((s) => (
          <SessionChip
            key={s.id}
            session={s}
            isDragging={draggingSessionId === s.id}
            isSelected={selectedSessionId === s.id}
            span={1}
            onDragStart={onChipDragStart}
            onDragEnd={onChipDragEnd}
            onClick={onChipClick}
          />
        ))}
        {covering.length > MAX_CHIPS && expandedCell !== slotKey(day, period) && (
          <button
            className="tt-cell-more"
            onClick={(e) => { e.stopPropagation(); setExpandedCell(slotKey(day, period)) }}
          >
            +{covering.length - MAX_CHIPS} more
          </button>
        )}
        {slot && slot.status !== 'Available' && (
          <span className="tt-cell-status-badge">{slot.status === 'Conflict' ? 'busy' : 'check'}</span>
        )}
      </div>
    )
  }
}

// ─── Drop preview ─────────────────────────────────────────────────────────────

/**
 * One block that snaps to exactly the cells a drop would fill. The row is a grid of an 80px day column plus seven equal
 * period columns, so the block's left edge and width come straight from those columns (never from pointer coordinates),
 * and it stays correct however the page scrolls or resizes. It ignores the pointer, so it never changes what is dropped on.
 */
function DropPreview({ period, periodCount, label, slot }: { period: number; periodCount: number; label: string; slot: SlotAvailability | undefined }) {
  const last = PERIODS[PERIODS.length - 1]
  const end = period + periodCount - 1
  const fits = end <= last
  const visibleSpan = Math.min(periodCount, last - period + 1)
  const tone = !fits || !slot || slot.status === 'Conflict' ? 'bad' : slot.status === 'Warning' ? 'warn' : 'ok'
  const reason = slot?.issues.find((i) => i.severity === 'Conflict') ?? slot?.issues.find((i) => i.severity === 'Warning')
  const detail = !fits
    ? `Runs past P${last}`
    : tone === 'bad' ? reason?.message ?? 'Not available'
    : tone === 'warn' ? reason?.message ?? 'Free, check the note'
    : slot && slot.freeRoomCount > 0 ? `${slot.freeRoomCount} room${slot.freeRoomCount !== 1 ? 's' : ''} free` : 'Free'
  return (
    <div
      className={`tt-drop-preview ${tone}`}
      style={{
        left: `calc(var(--tt-day-col) + (100% - var(--tt-day-col)) * ${(period - 1) / PERIODS.length})`,
        width: `calc((100% - var(--tt-day-col)) * ${visibleSpan / PERIODS.length})`,
      }}
      aria-hidden
    >
      <span className="tt-drop-preview-title">{label}</span>
      <span className="tt-drop-preview-sub">P{period}{periodCount > 1 ? `–P${end}` : ''} · {periodCount * 50} min</span>
      <span className="tt-drop-preview-detail" title={detail}>{detail}</span>
    </div>
  )
}

// ─── Session chip ─────────────────────────────────────────────────────────────

function SessionChip({
  session: s,
  isDragging,
  isSelected,
  span,
  onDragStart,
  onDragEnd,
  onClick,
}: {
  session: Session
  isDragging: boolean
  isSelected: boolean
  /** Number of periods this chip spans (1 = normal, >1 = merged). */
  span: number
  onDragStart: (s: Session) => void
  onDragEnd: () => void
  onClick: (s: Session) => void
}) {
  const hasConflict = s.issues.some((i) => i.severity === 'Conflict')
  const hasWarning = s.issues.some((i) => i.severity === 'Warning')
  // What the warning is about (including staff availability, R-CF-12..14), so the mark is not a mystery.
  const issueText = s.issues.filter((i) => i.severity !== 'Info').map((i) => `• ${i.message}`).join('\n')

  // One drag at a time: dragend closes it, and so does this chip being removed mid-drag (a removed element never gets dragend).
  const drag = useRef(createDragSession()).current
  const endDrag = useRef(onDragEnd)
  endDrag.current = onDragEnd
  useEffect(() => () => { if (drag.end()) endDrag.current() }, [drag])
  const groups = s.groups.map((g) => (g.participation === 'Part' ? `${g.name}(p)` : g.name)).join(', ')
  // On the chip itself: the first two groups by their short name ("A", not "Group A"), then "+N"; the full list is in the tooltip.
  const short = (g: Session['groups'][number]) => (g.participation === 'Part' ? `${groupShortName(g.name)}(p)` : groupShortName(g.name))
  // A one-period chip is narrow, so it names one group and counts the rest; wider chips name two.
  const keep = span > 1 ? 2 : 1
  const groupsShort = s.groups.length <= keep ? s.groups.map(short).join(', ') : `${s.groups.slice(0, keep).map(short).join(', ')} +${s.groups.length - keep}`

  return (
    <button
      className={[
        'tt-chip',
        `type-${s.type}`,
        s.isOnline ? 'online' : '',
        isDragging ? 'dragging' : '',
        isSelected ? 'selected' : '',
        hasConflict ? 'has-conflict' : hasWarning ? 'has-warning' : '',
        span > 1 ? 'tt-chip-wide' : '',
        s.groups.length > 1 ? 'tt-chip-shared' : '',
      ]
        .filter(Boolean)
        .join(' ')}
      style={{ ['--type' as string]: `var(--${s.type.toLowerCase()})` }}
      draggable
      onDragStart={(e) => {
        drag.begin()
        e.dataTransfer.setData(DRAG_SESSION_CHIP, String(s.id))
        e.dataTransfer.effectAllowed = 'move'
        setDragGhost(e, { code: s.courseCode, type: s.type, detail: `${s.day} · ${periodRange(s.startPeriod, s.periodCount)}` })
        // Defer so Chromium does not cancel the drag when state updates; skipped if the drag has already ended.
        setTimeout(() => drag.ifLive(() => onDragStart(s)), 0)
      }}
      onDragEnd={() => { if (drag.end()) onDragEnd() }}
      onClick={() => onClick(s)}
      aria-pressed={isSelected}
      title={`${s.courseCode} ${s.type} — ${s.courseName}${s.lectureBatch ? `\n${s.lectureBatch.displayLabel} · ${s.lectureBatch.differsFromPlan ? 'Differs from Plan' : 'Matches Plan'}` : ''}\nGroups: ${groups}${issueText ? `\n${issueText}` : ''}\nDrag to move, click for details`}
    >
      {/* Top row: course code, coloured type pill, then status marks (shared / online / warning) */}
      <div className="tt-chip-top">
        <span className="tt-chip-code">{s.courseCode}</span>
        <span className="tt-type-pill">{shortType[s.type]}</span>
        {span > 1 && <span className="tt-chip-span">×{span}p</span>}
        {s.lectureBatch && (
          <span className={`tt-lec-tag ${s.lectureBatch.differsFromPlan ? 'is-diff' : ''}`}
            title={`${s.lectureBatch.displayLabel}: ${s.lectureBatch.differsFromPlan ? 'Differs from Plan' : 'Matches Plan'}`}>
            L{s.lectureBatch.position}
          </span>
        )}
        <span className="tt-chip-marks">
          {s.groups.length > 1 && span > 1 && (
            <span className="tt-shared-tag" title={`Shared by ${s.groups.length} groups`}>
              <Users size={9} /> {s.groups.length}
            </span>
          )}
          {s.isOnline && <Globe size={11} aria-label="Online" />}
          {hasConflict ? (
            <span className="tt-chip-flag is-bad" title={issueText}><CircleAlert size={11} aria-label="Conflict" /></span>
          ) : hasWarning ? (
            <span className="tt-chip-flag is-warn" title={issueText}><TriangleAlert size={11} aria-label="Warning" /></span>
          ) : null}
        </span>
      </div>
      {span > 1 && <span className="tt-chip-title" title={s.courseName}>{s.courseName}</span>}

      {/* Details: room · groups, then staff */}
      <div className="tt-chip-details">
        <span className="tt-chip-line tt-chip-sub" title={s.groups.length === 0 ? 'Whole level: no groups assigned. Open it and choose Assign groups once groups exist.' : groups}>
          <DoorOpen size={11} />
          <span className={`tt-chip-room ${isRoomTba(s) ? 'is-pending' : ''}`}>{roomText(s)}</span>
          <span className="tt-chip-sep">·</span>
          {s.groups.length === 0 ? (
            <span className="tt-chip-pending"><i className="status-dot" /> Whole level</span>
          ) : (
            <span className="tt-chip-groups" title={groups}>{groupsShort}</span>
          )}
        </span>
        <span className={`tt-chip-line tt-chip-staff ${s.isStaffPending ? 'is-pending' : ''}`} title={s.isStaffPending ? 'Instructor TBA' : s.staff.map((x) => x.fullName).join(', ')}>
          <UserRound size={11} />
          <span>{s.isStaffPending ? 'Staff TBA' : s.staff.map((x) => x.fullName).join(', ')}</span>
        </span>
        {needsRoomReview(s) && (
          <span className="tt-chip-line tt-chip-review" title={`${REVIEW_ROOM_LABEL}: room ${s.roomCode ?? ''} is provisional and not confirmed yet`}>
            <TriangleAlert size={11} />
            <span>{REVIEW_ROOM_LABEL}</span>
          </span>
        )}
      </div>
    </button>
  )
}
