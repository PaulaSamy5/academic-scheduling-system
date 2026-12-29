/**
 * SessionDetailModal
 *
 * Centered modal that opens when the user clicks a session chip.
 * Has two modes:
 *   • VIEW  — shows all session details (time, room, groups, staff, issues)
 *   • EDIT  — inline editing: room selection + flexible staff assignment
 *             Any staff member in the system can be added to the offering and then assigned.
 *
 * Backend constraints respected:
 *   R-CF-06: OfferingStaffIds must reference OfferingStaff records (staff on the offering).
 *            To assign someone new, we first call POST /api/offerings/{id}/staff, then include them.
 *   Conflict validation: uses schedulingApi.check() live — same engine as the placement popup.
 *   Save: uses schedulingApi.update() which runs EvaluateOrThrowAsync server-side — no bypass.
 */

import { useEffect, useMemo, useRef, useState } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import {
  ArrowLeft,
  Ban,
  CalendarDays,
  Check,
  CircleAlert,
  Clock,
  DoorOpen,
  Globe,
  Loader2,
  MoveRight,
  Pencil,
  Search,
  Trash,
  TriangleAlert,
  UserPlus,
  UserRound,
  Users,
  X,
} from 'lucide-react'
import { ApiError } from '../../api/client'
import { keys, lectureSplitApi, offeringsApi, schedulingApi, useGroups, useLectureSplits, usePrograms, useSections, useStaff } from '../../api/hooks'
import { driftText } from '../../api/lectureSplit'
import { groupShortName } from '../../api/cardModel'
import { PlanChip } from './lecture-split/BatchEditor'
import AudiencePicker from '../../components/AudiencePicker'
import AvailabilityBadge from '../../components/AvailabilityBadge'
import type { AudienceContext } from '../../api/audienceSelection'
import { useToast } from '../../components/toast'
import { useTermSelection } from '../../state/TermContext'
import type {
  Group,
  SchedulingIssue,
  Session,
  StaffOption,
  StaffRole,
} from '../../api/types'
import { periodRange, roleLabel } from '../../api/types'
import { getRoomBadgeLabel, groupRoomsByCategory } from '../../api/roomCategories'
import { REVIEW_ROOM_LABEL, ROOM_TBA_LABEL, isRoomTba, needsRoomReview, pickRoom, pickTba, roomChoiceFrom, roomIdOf, roomReady, roomStatusOf, setReview } from '../../api/roomStatus'
import { compositionFromSession, toDraft } from './draft'
import './session-modal.css'

// ─── Helpers ─────────────────────────────────────────────────────────────────

const SHORT_TYPE = { Lecture: 'Lec', Tutorial: 'Tut', Lab: 'Lab' } as const

function typeColor(type: Session['type']) {
  return `var(--${type.toLowerCase()})`
}

/** "Group A · Business Technology · L1" → the leading part ("Group A") and the rest, so the letter can stand out. */
function splitGroupName(displayName: string): { lead: string; rest: string } {
  const [lead, ...rest] = displayName.split(' · ')
  return { lead, rest: rest.join(' · ') }
}

/** Up to two initials of a person's name, for the small avatar. */
function initialsOf(name: string): string {
  const words = name.trim().split(/\s+/).filter(Boolean)
  return (words.length === 0 ? '?' : words.length === 1 ? words[0].slice(0, 2) : words[0][0] + words[1][0]).toUpperCase()
}

function IssueRow({ issue }: { issue: SchedulingIssue }) {
  const isConflict = issue.severity === 'Conflict'
  return (
    <div className={`sdm-issue ${isConflict ? 'conflict' : 'warning'}`}>
      {isConflict ? <CircleAlert size={13} /> : <TriangleAlert size={13} />}
      <span>{issue.message}</span>
    </div>
  )
}

// ─── Main component ───────────────────────────────────────────────────────────

export default function SessionDetailModal({
  session,
  termId,
  onClose,
  onMove,
  onDeleted,
  lockedProgramId = null,
  lockedLevel = null,
}: {
  session: Session
  termId: number
  onClose: () => void
  onMove: () => void
  onDeleted: () => void
  /** What the timetable around this dialog already decides, so the audience picker does not ask for it again. */
  lockedProgramId?: number | null
  lockedLevel?: number | null
}) {
  const [mode, setMode] = useState<'view' | 'edit'>('view')

  // Keyboard users start inside the dialog (Tab then reaches its controls in reading order).
  const panelRef = useRef<HTMLDivElement>(null)
  useEffect(() => { panelRef.current?.focus() }, [])

  // Escape closes the details, but not while the session is being edited: that would throw the edits away without asking.
  useEffect(() => {
    const handler = (e: KeyboardEvent) => { if (e.key === 'Escape' && mode === 'view') onClose() }
    window.addEventListener('keydown', handler)
    return () => window.removeEventListener('keydown', handler)
  }, [onClose, mode])

  const hasConflict = session.issues.some((i) => i.severity === 'Conflict')
  const hasWarning = session.issues.some((i) => i.severity === 'Warning')
  const typeColor_ = typeColor(session.type)

  return (
    <div className="sdm-overlay">
      <div
        className="sdm-panel"
        ref={panelRef}
        tabIndex={-1}
        role="dialog"
        aria-modal="true"
        aria-label={`${session.courseCode} ${session.type} details`}
        style={{ '--session-color': typeColor_ } as React.CSSProperties}
      >
        {/* ── Header ─────────────────────────────────────────────────────── */}
        <div className="sdm-header">
          <div className="sdm-header-top">
            <div className="sdm-title-block">
              <div className="sdm-title-row">
                <span className="sdm-course-code">{session.courseCode}</span>
                <span
                  className="sdm-type-badge"
                  title={session.type}
                  style={{ background: `color-mix(in srgb, ${typeColor_} 16%, transparent)`, color: typeColor_, borderColor: `color-mix(in srgb, ${typeColor_} 32%, transparent)` }}
                >
                  {SHORT_TYPE[session.type]}
                </span>
                {session.isOnline && (
                  <span className="sdm-badge sdm-badge-online">
                    <Globe size={10} /> Online
                  </span>
                )}
                {hasConflict && <span className="sdm-badge sdm-badge-conflict"><CircleAlert size={10} /> Conflict</span>}
                {!hasConflict && hasWarning && <span className="sdm-badge sdm-badge-warn"><TriangleAlert size={10} /> Warning</span>}
              </div>
              <p className="sdm-course-name" title={session.courseName}>{session.courseName}</p>
              {mode === 'edit' && (
                <p className="sdm-mode-line"><Pencil size={12} /> Editing · {session.day} · {periodRange(session.startPeriod, session.periodCount)}</p>
              )}
            </div>
            <button className="sdm-close-btn" onClick={onClose} aria-label="Close">
              <X size={16} />
            </button>
          </div>
        </div>

        {/* ── Content ────────────────────────────────────────────────────── */}
        <div className="sdm-body">
          {mode === 'view' ? (
            <ViewPane
              session={session}
              onEditClick={() => setMode('edit')}
              onMoveClick={onMove}
              termId={termId}
              onDeleted={onDeleted}
            />
          ) : (
            <EditPane
              session={session}
              termId={termId}
              onCancel={() => setMode('view')}
              onSaved={onClose}
              lockedProgramId={lockedProgramId}
              lockedLevel={lockedLevel}
            />
          )}
        </div>
      </div>
    </div>
  )
}

// ─── View pane ────────────────────────────────────────────────────────────────

function ViewPane({
  session,
  onEditClick,
  onMoveClick,
  termId,
  onDeleted,
}: {
  session: Session
  onEditClick: () => void
  onMoveClick: () => void
  termId: number
  onDeleted: () => void
}) {
  const client = useQueryClient()
  const toast = useToast()
  const { data: allStaff = [] } = useStaff()
  const { year, term } = useTermSelection()
  const { data: yearGroups = [] } = useGroups(year?.id, term?.id)
  const { data: splitPlans = [] } = useLectureSplits(termId)
  const [unlinkConfirm, setUnlinkConfirm] = useState(false)
  const [unlinking, setUnlinking] = useState(false)
  const [confirming, setConfirming] = useState(false)
  const [removing, setRemoving] = useState(false)
  const [error, setError] = useState<unknown>(null)
  const removeInFlight = useRef(false)   // set synchronously, so two quick clicks can only ever send one request
  const keepRef = useRef<HTMLButtonElement>(null)

  const groupName = (id: number) => groupShortName(yearGroups.find((g) => g.id === id)?.name ?? `#${id}`)
  const batch = session.lectureBatch ?? null
  // A lecture of a course that has a lecture split, but that belongs to none of its lectures (imported, or scheduled before the split).
  const unlinkedInSplit = !batch && session.type === 'Lecture' && splitPlans.some((p) => p.offeringId === session.offeringId)

  async function handleUnlink() {
    setUnlinking(true)
    setError(null)
    try {
      await lectureSplitApi.setSessionBatch(session.id, null)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.lectureSplits(termId) }),
        client.invalidateQueries({ queryKey: ['lecture-split'] }),
      ])
      toast.success('Session taken out of the lecture split. Its groups were not changed.')
      setUnlinkConfirm(false)
    } catch (e) {
      setError(e)
    } finally {
      setUnlinking(false)
    }
  }

  async function handleDelete() {
    if (removeInFlight.current) return
    removeInFlight.current = true
    setRemoving(true)
    setError(null)
    try {
      await schedulingApi.remove(session.id)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: ['week', termId] }),
      ])
      toast.success(`${session.courseCode} removed from the timetable`)
      onDeleted()
    } catch (e) {
      setError(e)
      removeInFlight.current = false
      setRemoving(false)
    }
  }

  // While the confirmation is showing, focus starts on the safe choice, and Escape dismisses just the confirmation (a
  // second Escape closes the dialog). Capture phase, so it runs before the dialog's own Escape handler.
  useEffect(() => {
    if (!confirming) return
    keepRef.current?.focus()
    const onKey = (e: KeyboardEvent) => {
      if (e.key !== 'Escape' || removeInFlight.current) return
      e.stopPropagation()
      setConfirming(false)
    }
    window.addEventListener('keydown', onKey, true)
    return () => window.removeEventListener('keydown', onKey, true)
  }, [confirming])

  const hasConflict = session.issues.some((i) => i.severity === 'Conflict')

  return (
    <div className="sdm-view">
      {/* Time & location */}
      <section className="sdm-section">
        <div className="sdm-section-label"><Clock size={12} /> When &amp; where</div>
        <div className="sdm-facts">
          <div className="sdm-fact">
            <span className="sdm-fact-icon" aria-hidden="true"><CalendarDays size={16} /></span>
            <span className="sdm-fact-text">
              <strong>{session.day}</strong>
              <small>{periodRange(session.startPeriod, session.periodCount)} · {session.periodCount * 50} min</small>
            </span>
          </div>
          <div className="sdm-fact">
            <span className="sdm-fact-icon" aria-hidden="true">{session.isOnline ? <Globe size={16} /> : <DoorOpen size={16} />}</span>
            <span className="sdm-fact-text">
              {session.isOnline ? (
                <>
                  <strong>Online</strong>
                  <small>No room needed</small>
                </>
              ) : (
                <>
                  <strong>{isRoomTba(session) ? ROOM_TBA_LABEL : `Room ${session.roomCode ?? '—'}`}</strong>
                  <small>{isRoomTba(session) ? 'No room assigned yet' : session.roomCode ? 'In person' : 'No room chosen'}</small>
                  {needsRoomReview(session) && (
                    <span className="sdm-badge sdm-badge-warn" title="This room is provisional and not confirmed yet">{REVIEW_ROOM_LABEL}</span>
                  )}
                </>
              )}
            </span>
          </div>
        </div>
      </section>

      {/* Groups */}
      <section className="sdm-section">
        <div className="sdm-section-label">
          <Users size={12} /> Groups
          {session.groups.length > 0 && <span className="sdm-count">{session.groups.length}</span>}
        </div>
        {session.groups.length === 0 && (
          <p className="sdm-note">
            Whole-level session: checked as one cohort, not against individual groups. Use <strong>Assign groups</strong> once groups exist (this same session is updated).
          </p>
        )}
        {batch && (
          <div className="sdm-lecture" aria-label="Lecture split">
            <div className="sdm-lecture-head">
              <strong>{batch.displayLabel}</strong>
              <PlanChip differs={batch.differsFromPlan} />
            </div>
            <p className="sdm-note">
              Planned groups for this lecture: {batch.plannedGroupIds.map(groupName).join(', ')}.
              {batch.differsFromPlan
                ? <> This session differs: {driftText(batch.addedGroupIds, batch.removedGroupIds, groupName)}. The plan itself is unchanged.</>
                : <> The groups below are exactly the planned groups.</>}
            </p>
            {unlinkConfirm ? (
              <div className="sdm-lecture-confirm">
                <span>Take this session out of {batch.displayLabel}? Its groups, time, room and staff stay as they are.</span>
                <button className="sdm-btn" disabled={unlinking} onClick={() => setUnlinkConfirm(false)}>Keep it linked</button>
                <button className="sdm-btn sdm-btn-danger" disabled={unlinking} onClick={handleUnlink}>{unlinking ? 'Working…' : 'Take it out'}</button>
              </div>
            ) : (
              <button className="sdm-link" onClick={() => setUnlinkConfirm(true)}>Take out of this lecture split…</button>
            )}
          </div>
        )}
        {unlinkedInSplit && (
          <p className="sdm-note">Not linked to a lecture of this course’s split. It stays as it is; open Lecture Splitting if it should count as one of the lectures.</p>
        )}
        {session.groups.length > 0 && (
          <div className="sdm-chips">
            {session.groups.map((g) => {
              // "A · Business Technology · L1": the group's letter leads, the rest is secondary.
              const { lead, rest } = splitGroupName(g.displayName)
              return (
                <span key={g.groupId} className="sdm-chip" title={g.displayName}>
                  <span className="sdm-chip-lead">{lead}</span>
                  {rest && <span className="sdm-chip-rest">{rest}</span>}
                  {g.participation === 'Part' && (
                    <span className="sdm-chip-note">
                      {session.splitLabel ?? 'Split'}
                      {g.partStudentCount ? ` · ${g.partStudentCount}` : ''}
                    </span>
                  )}
                </span>
              )
            })}
          </div>
        )}
      </section>

      {/* Staff */}
      <section className="sdm-section">
        <div className="sdm-section-label"><UserRound size={12} /> Teaching staff</div>
        {session.isStaffPending ? (
          <div className="sdm-staff-row sdm-staff-pending">
            <span className="sdm-avatar" aria-hidden="true"><UserRound size={14} /></span>
            <span className="sdm-staff-name">Not assigned yet</span>
            <span className="sdm-badge sdm-badge-warn">TBA</span>
          </div>
        ) : (
          <div className="sdm-staff-list">
            {session.staff.map((s) => (
              <div key={s.offeringStaffId} className="sdm-staff-row">
                <span className="sdm-avatar" aria-hidden="true">{initialsOf(s.fullName)}</span>
                <span className="sdm-staff-name" title={s.fullName}>{s.fullName}</span>
                {!s.isActive && <span className="sdm-badge sdm-badge-warn">Inactive</span>}
                {(() => { const m = allStaff.find((x) => x.id === s.staffId); return m ? <AvailabilityBadge staff={m} compact /> : null })()}
                <span className="sdm-role">{roleLabel(s.role)}</span>
              </div>
            ))}
          </div>
        )}
      </section>

      {/* Issues */}
      {session.issues.length > 0 && (
        <section className="sdm-section">
          <div className="sdm-section-label" style={{ color: hasConflict ? 'var(--bad)' : 'var(--warn)' }}>
            {hasConflict ? <CircleAlert size={12} /> : <TriangleAlert size={12} />} Issues
          </div>
          <div className="sdm-issues">
            {session.issues.map((iss, i) => <IssueRow key={i} issue={iss} />)}
          </div>
        </section>
      )}

      {/* Error */}
      {!!error && (
        <div className="sdm-issue conflict">
          <CircleAlert size={13} />
          <span>{error instanceof Error ? error.message : 'Something went wrong.'}</span>
        </div>
      )}

      {/* Actions */}
      <div className="sdm-actions">
        {session.groups.length === 0 && (
          <button className="sdm-btn sdm-btn-primary" onClick={onEditClick}>
            <Users size={14} /> Assign groups
          </button>
        )}
        <button className={`sdm-btn ${session.groups.length === 0 ? '' : 'sdm-btn-primary'}`} onClick={onEditClick}>
          <Pencil size={14} /> Edit session
        </button>
        <button className="sdm-btn" onClick={onMoveClick}>
          <MoveRight size={14} /> Move to another slot
        </button>
        {confirming ? (
          <div className="sdm-confirm" role="alertdialog" aria-labelledby="sdm-confirm-title" aria-describedby="sdm-confirm-desc">
            <span className="sdm-confirm-icon" aria-hidden="true"><Trash size={16} /></span>
            <div className="sdm-confirm-text">
              <strong id="sdm-confirm-title">Remove this session from the timetable?</strong>
              <p id="sdm-confirm-desc">
                {session.courseCode} {session.type} on {session.day}, {periodRange(session.startPeriod, session.periodCount)} will be deleted.
                The course and its groups are not affected, so it goes back to the unscheduled list.
              </p>
            </div>
            <div className="sdm-confirm-actions">
              <button ref={keepRef} className="sdm-btn" onClick={() => setConfirming(false)} disabled={removing}>
                <ArrowLeft size={14} /> Keep session
              </button>
              <button className="sdm-btn sdm-btn-remove" onClick={handleDelete} disabled={removing} aria-busy={removing}>
                {removing ? <Loader2 size={14} className="sdm-spin" /> : <Trash size={14} />} {removing ? 'Removing…' : 'Remove session'}
              </button>
            </div>
          </div>
        ) : (
          <button className="sdm-btn sdm-btn-danger" onClick={() => setConfirming(true)}>
            <Trash size={14} /> Remove from timetable
          </button>
        )}
      </div>
    </div>
  )
}

// ─── Edit pane ────────────────────────────────────────────────────────────────

function EditPane({
  session,
  termId,
  onCancel,
  onSaved,
  lockedProgramId,
  lockedLevel,
}: {
  session: Session
  termId: number
  onCancel: () => void
  onSaved: () => void
  lockedProgramId: number | null
  lockedLevel: number | null
}) {
  const client = useQueryClient()
  const toast = useToast()
  const composition = useMemo(() => compositionFromSession(session), [session])
  const { year, term } = useTermSelection()
  const { data: yearGroups = [] } = useGroups(year?.id, term?.id)
  // Groups attending. Existing entries keep their Whole/Part setting; added ones attend whole. This edits the SAME session.
  const [groupInputs, setGroupInputs] = useState(composition.groups)
  const { data: programs = [] } = usePrograms()
  const { data: sections = [] } = useSections(year?.id, term?.id)
  const toggleGroup = (id: number) =>
    setGroupInputs((prev) => (prev.some((g) => g.groupId === id)
      ? prev.filter((g) => g.groupId !== id)
      : [...prev, { groupId: id, participation: 'Whole' as const, partStudentCount: null }]))
  const audienceData = useMemo(() => ({ programs, sections, groups: yearGroups }), [programs, sections, yearGroups])
  const chosenGroups = groupInputs.map((x) => yearGroups.find((g) => g.id === x.groupId)).filter((g): g is Group => !!g)
  // What is already decided: the groups chosen so far (if they share a program / level), otherwise the timetable around this dialog.
  const audienceContext = useMemo<AudienceContext>(() => {
    const programIds = new Set(chosenGroups.map((g) => g.programId)), levels = new Set(chosenGroups.map((g) => g.level))
    const only = <T,>(s: Set<T | null>): T | null => (s.size === 1 && [...s][0] !== null ? ([...s][0] as T) : null)
    // Groups already chosen decide it (and when they span several programs or levels, nothing is locked); with none yet, the timetable does.
    return chosenGroups.length > 0
      ? { lockedProgramId: only(programIds), lockedLevel: only(levels) }
      : { lockedProgramId, lockedLevel }
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [groupInputs, yearGroups, lockedProgramId, lockedLevel])

  // Room state — initialised from session
  const [room, setRoom] = useState(() => roomChoiceFrom(session))
  const roomId = roomIdOf(room)
  // Selected offering-staff IDs (these are OfferingStaff.Id, not StaffMember.Id)
  const [staffIds, setStaffIds] = useState<number[]>(
    session.staff.map((s) => s.offeringStaffId)
  )
  const [saving, setSaving] = useState(false)
  const [saveError, setSaveError] = useState<unknown>(null)
  const [rejected, setRejected] = useState<SchedulingIssue[]>([])
  const [addingStaff, setAddingStaff] = useState(false)

  // (offering is fetched via check endpoint - no direct access needed here)

  // Build the draft at the *current* slot (no day/period change here — move is a separate action)
  const draft = toDraft({ ...composition, groups: groupInputs }, { day: session.day, startPeriod: session.startPeriod }, roomId, staffIds, roomStatusOf(room))

  // Live check
  const check = useQuery({
    queryKey: ['check', termId, session.id, draft],
    queryFn: () => schedulingApi.check(termId, draft, session.id),
    placeholderData: (prev) => prev,
  })

  const staffOptions: StaffOption[] = (check.data?.staffOptions ?? []).filter((s) => s.canTeachType)
  const rooms = check.data?.availableRooms ?? []
  const chosenRoomFree = roomId === null || rooms.some((r) => r.id === roomId)

  // Lecture Splitting: a session of a lecture may attend with different groups than planned. Changing who attends an existing
  // session is confirmed explicitly; the plan itself is never touched, and every rule is re-checked by the server.
  const lectureBatch = session.lectureBatch ?? null
  const savedGroupIds = new Set(session.groups.map((g) => g.groupId))
  const groupsChanged = groupInputs.length !== savedGroupIds.size || groupInputs.some((g) => !savedGroupIds.has(g.groupId))
  const [confirmGroups, setConfirmGroups] = useState(false)
  const needsGroupConfirm = !!lectureBatch && groupsChanged
  const planned = new Set(lectureBatch?.plannedGroupIds ?? [])
  const nowAdded = groupInputs.map((g) => g.groupId).filter((id) => !planned.has(id))
  const nowMissing = (lectureBatch?.plannedGroupIds ?? []).filter((id) => !groupInputs.some((g) => g.groupId === id))
  const plannedName = (id: number) => groupShortName(yearGroups.find((g) => g.id === id)?.name ?? `#${id}`)
  const canSave =
    !!check.data &&
    check.data.isAllowed &&
    roomReady(room, session.isOnline, chosenRoomFree) &&
    !check.isFetching &&
    !saving &&
    (!needsGroupConfirm || confirmGroups)

  async function handleSave() {
    setSaving(true)
    setSaveError(null)
    setRejected([])
    try {
      await schedulingApi.update(session.id, draft)
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.timetable(termId) }),
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: keys.staff }),
        client.invalidateQueries({ queryKey: ['week', termId] }),
        client.invalidateQueries({ queryKey: ['check', termId] }),
      ])
      toast.success(`${session.courseCode} session saved`)
      onSaved()
    } catch (error) {
      if (error instanceof ApiError && error.issues.length) setRejected(error.issues)
      else setSaveError(error)
      await check.refetch()
    } finally {
      setSaving(false)
    }
  }

  // Toggling an offering-staff member on/off
  function toggleStaff(offeringStaffId: number) {
    setStaffIds((prev) =>
      prev.includes(offeringStaffId)
        ? prev.filter((x) => x !== offeringStaffId)
        : [...prev, offeringStaffId]
    )
  }

  return (
    <div className="sdm-edit">
      {/* Groups: assign (or change) who attends. Clashes for the chosen groups show in the validation list as you pick. */}
      <section className="sdm-section">
        <div className="sdm-section-label">
          <Users size={12} /> Groups attending
          {yearGroups.length > 0 && <span className="sdm-count" aria-live="polite">{groupInputs.length} selected</span>}
        </div>
        {groupInputs.length === 0 && (
          <p className="sdm-note">
            No groups yet: this is a whole-level session. Pick the groups that attend; this same session is updated (nothing is duplicated).
          </p>
        )}
        {lectureBatch && (
          <div className="sdm-lecture" aria-label="Lecture split">
            <div className="sdm-lecture-head">
              <strong>{lectureBatch.displayLabel}</strong>
              <PlanChip differs={nowAdded.length > 0 || nowMissing.length > 0} />
              <button type="button" className="sdm-link" onClick={() => setGroupInputs(lectureBatch.plannedGroupIds.map((groupId) => ({ groupId, participation: 'Whole' as const, partStudentCount: null })))}>
                Use the planned groups
              </button>
            </div>
            <p className="sdm-note">
              Planned: {lectureBatch.plannedGroupIds.map(plannedName).join(', ')}.
              {(nowAdded.length > 0 || nowMissing.length > 0) && <> With your choice: {driftText(nowAdded, nowMissing, plannedName)}.</>}
              {' '}This only changes who attends this session; the plan and its other sessions stay as they are, and the session stays linked.
            </p>
          </div>
        )}
        {yearGroups.length === 0 ? (
          <p className="sdm-note">There are no groups in this academic year yet. Add them under Academic structure.</p>
        ) : (
          <AudiencePicker
            data={audienceData}
            context={audienceContext}
            selected={chosenGroups}
            mode="multi"
            onAdd={(g) => toggleGroup(g.id)}
            onRemove={(g) => toggleGroup(g.id)}
          />
        )}
      </section>

      {/* Room */}
      {!session.isOnline && (
        <section className="sdm-section">
          <div className="sdm-section-label"><DoorOpen size={12} /> Room</div>
          <div className="sdm-staff-toggles">
            <button
              type="button"
              className={`sdm-staff-toggle ${room.tba ? 'on' : ''}`}
              aria-pressed={room.tba}
              onClick={() => setRoom(room.tba ? { roomId: null, tba: false, review: false } : pickTba())}
            >
              <span className="sdm-staff-toggle-name">{ROOM_TBA_LABEL}</span>
              <span className="sdm-staff-toggle-role">decide later</span>
              {room.tba && <Check size={11} className="sdm-staff-toggle-check" />}
            </button>
          </div>
          {room.tba ? (
            <p className="sdm-muted">Room TBA: this session is saved without a room and reserves none. Pick a room here any time.</p>
          ) : !check.data ? (
            <p className="sdm-muted">Checking available rooms…</p>
          ) : rooms.length === 0 ? (
            <div className="sdm-issue conflict"><Ban size={13} /><span>No rooms free at this time. You can leave the room TBA.</span></div>
          ) : (
            <>
              {groupRoomsByCategory(rooms).map(({ key, label, rooms: list }) => {
                return (
                  <div key={key} className="sdm-room-group" role="group" aria-label={`${label}, ${list.length} available`}>
                    <span className="sdm-room-group-label">{label} <span className="room-count">{list.length}</span></span>
                    <div className="sdm-room-grid">
                      {list.map((r) => (
                        <button
                          key={r.id}
                          className={`sdm-room-btn ${roomId === r.id ? 'selected' : ''}`}
                          onClick={() => setRoom(pickRoom(room, r.id, true))}
                        >
                          {r.code}
                          <small>{getRoomBadgeLabel(r)}</small>
                        </button>
                      ))}
                    </div>
                  </div>
                )
              })}
              {roomId !== null && !chosenRoomFree && (
                <div className="sdm-issue warning">
                  <TriangleAlert size={13} /><span>Previously selected room is no longer free.</span>
                </div>
              )}
            </>
          )}
          {roomId !== null && !room.tba && (
            <label className="sdm-check-row">
              <input type="checkbox" checked={room.review} onChange={(e) => setRoom(setReview(room, e.target.checked))} />
              <span>Provisional room: keep the “{REVIEW_ROOM_LABEL}” marker until I confirm it</span>
            </label>
          )}
          {room.review && roomId !== null && (
            <div className="sdm-issue warning"><TriangleAlert size={13} /><span>{REVIEW_ROOM_LABEL}: this room is not confirmed yet. Untick the box above to confirm it.</span></div>
          )}
        </section>
      )}

      {/* Staff */}
      <section className="sdm-section">
        <div className="sdm-section-label"><UserRound size={12} /> Teaching staff</div>

        {staffOptions.length === 0 && !addingStaff ? (
          <p className="sdm-muted">No staff assigned to this course — saved as TBA.</p>
        ) : (
          <div className="sdm-staff-toggles">
            {staffOptions.map((s) => {
              const on = staffIds.includes(s.offeringStaffId)
              const blocked = !on && (s.isBusy || !s.isActive)
              return (
                <button
                  key={s.offeringStaffId}
                  className={`sdm-staff-toggle ${on ? 'on' : ''} ${blocked ? 'blocked' : ''}`}
                  disabled={blocked}
                  title={s.isBusy ? 'Already teaching at this time' : !s.isActive ? 'Inactive' : undefined}
                  onClick={() => toggleStaff(s.offeringStaffId)}
                >
                  <span className="sdm-staff-toggle-name">{s.fullName}</span>
                  <span className="sdm-staff-toggle-role">
                    {s.isBusy ? '⚠ busy' : !s.isActive ? 'inactive' : roleLabel(s.role)}
                  </span>
                  <AvailabilityBadge staff={s} compact />
                  {on && <Check size={11} className="sdm-staff-toggle-check" />}
                </button>
              )
            })}
          </div>
        )}

        {/* Add any staff member to offering */}
        {addingStaff ? (
          <AddStaffToOffering
            offeringId={session.offeringId}
            termId={termId}
            currentOfferingStaffIds={staffOptions.map((s) => s.staffId)}
            sessionType={session.type}
            onAdded={(newOfferingStaffId) => {
              // Auto-select the newly added staff member
              setStaffIds((prev) => [...prev, newOfferingStaffId])
              setAddingStaff(false)
            }}
            onCancel={() => setAddingStaff(false)}
          />
        ) : (
          <button className="sdm-add-staff-btn" onClick={() => setAddingStaff(true)}>
            <UserPlus size={13} /> Add another staff member to this course
          </button>
        )}

        <div className="sdm-staff-toggles" style={{ marginTop: 4 }}>
          <button type="button" className={`sdm-staff-toggle ${staffIds.length === 0 ? 'on' : ''}`} aria-pressed={staffIds.length === 0} onClick={() => setStaffIds([])}>
            <span className="sdm-staff-toggle-name">Staff TBA</span>
            <span className="sdm-staff-toggle-role">decide later</span>
            {staffIds.length === 0 && <Check size={11} className="sdm-staff-toggle-check" />}
          </button>
        </div>
        <p className="sdm-muted" style={{ marginTop: 4 }}>Staff TBA saves the session with no teaching staff.</p>
      </section>

      {/* Live conflict check */}
      <section className="sdm-section">
        <div className="sdm-section-label"><CircleAlert size={12} /> Validation</div>
        {check.isFetching && <p className="sdm-muted">Checking…</p>}
        {check.data && (
          <div className="sdm-issues">
            {check.data.issues.filter((i) => !(i.code === 'RoomRequired' && roomId === null)).length === 0 ? (
              <div className="sdm-issue ok"><Check size={13} /><span>No conflicts. Ready to save.</span></div>
            ) : (
              check.data.issues
                .filter((i) => !(i.code === 'RoomRequired' && roomId === null))
                .map((iss, i) => <IssueRow key={i} issue={iss} />)
            )}
          </div>
        )}
        {!session.isOnline && !room.tba && roomId === null && check.data?.isAllowed && rooms.length > 0 && (
          <div className="sdm-issue warning">
            <DoorOpen size={13} /><span>Select a room to continue.</span>
          </div>
        )}
      </section>

      {/* Backend rejection errors */}
      {(!!saveError || rejected.length > 0) && (
        <div className="sdm-issues">
          {!!saveError && (
            <div className="sdm-issue conflict">
              <CircleAlert size={13} />
              <span>{saveError instanceof Error ? saveError.message : 'Something went wrong.'}</span>
            </div>
          )}
          {rejected.map((iss, i) => <IssueRow key={i} issue={iss} />)}
        </div>
      )}

      {needsGroupConfirm && (
        <label className="sdm-check-row sdm-confirm-groups">
          <input type="checkbox" checked={confirmGroups} onChange={(e) => setConfirmGroups(e.target.checked)} />
          <span>Yes, change the groups attending this existing session. It stays linked to {lectureBatch!.displayLabel}.</span>
        </label>
      )}

      {/* Footer */}
      <div className="sdm-edit-footer">
        <button className="sdm-btn" onClick={onCancel}>Cancel</button>
        <button className="sdm-btn sdm-btn-primary" disabled={!canSave} onClick={handleSave}>
          <Check size={14} /> {saving ? 'Saving…' : 'Save changes'}
        </button>
      </div>
    </div>
  )
}

// ─── Add staff to offering ────────────────────────────────────────────────────

/**
 * Lets the user pick ANY active staff member from the system list and add them to the
 * offering. On success, returns the new OfferingStaff.Id so the caller can auto-select it.
 *
 * Backend: POST /api/offerings/{id}/staff  →  returns updated Offering with the new staff row.
 * This satisfies R-CF-06: the staff is now on the offering and can be put in a SessionDraft.
 */
function AddStaffToOffering({
  offeringId,
  termId,
  currentOfferingStaffIds,
  sessionType,
  onAdded,
  onCancel,
}: {
  offeringId: number
  termId: number
  currentOfferingStaffIds: number[]     // StaffMember IDs already on the offering
  sessionType: Session['type']
  onAdded: (newOfferingStaffId: number) => void
  onCancel: () => void
}) {
  const client = useQueryClient()
  const { data: allStaff = [] } = useStaff()
  const [search, setSearch] = useState('')
  const [selectedId, setSelectedId] = useState<number | null>(null)
  const [error, setError] = useState<string | null>(null)
  const [busy, setBusy] = useState(false)
  const inputRef = useRef<HTMLInputElement>(null)

  useEffect(() => { inputRef.current?.focus() }, [])

  // Filter to active staff not already on the offering, matching the search
  const eligible = useMemo(() => {
    const q = search.toLowerCase()
    const typeFilter = (role: StaffRole) =>
      sessionType === 'Lecture' ? role === 'Doctor' : true
    return allStaff.filter(
      (s) =>
        s.isActive &&
        !currentOfferingStaffIds.includes(s.id) &&
        typeFilter(s.role) &&
        (s.fullName.toLowerCase().includes(q) || (s.email ?? '').toLowerCase().includes(q))
    )
  }, [allStaff, currentOfferingStaffIds, search, sessionType])

  async function handleAdd() {
    if (!selectedId) return
    setBusy(true)
    setError(null)
    try {
      const updatedOffering = await offeringsApi.addStaff(offeringId, selectedId)
      // Invalidate offerings + staff so parent check re-fires with new staffOptions
      await Promise.all([
        client.invalidateQueries({ queryKey: keys.offerings(termId) }),
        client.invalidateQueries({ queryKey: ['check'] }),
      ])
      // Find the newly added OfferingStaff.Id from the response
      const added = updatedOffering.staff.find(
        (s) => s.staffId === selectedId && !currentOfferingStaffIds.includes(s.staffId)
      )
      if (added) onAdded(added.id)
      else onCancel()   // rare edge case
    } catch (e) {
      setError(e instanceof Error ? e.message : 'Could not add staff member.')
    } finally {
      setBusy(false)
    }
  }

  return (
    <div className="sdm-add-staff-panel">
      <div className="sdm-add-staff-search">
        <Search size={13} />
        <input
          ref={inputRef}
          className="sdm-add-staff-input"
          placeholder="Search by name or email…"
          value={search}
          onChange={(e) => { setSearch(e.target.value); setSelectedId(null) }}
        />
      </div>

      <div className="sdm-add-staff-list">
        {eligible.length === 0 ? (
          <p className="sdm-muted" style={{ padding: '8px 0' }}>
            {search ? 'No matches.' : 'All eligible staff are already on this course.'}
          </p>
        ) : (
          eligible.slice(0, 8).map((s) => (
            <button
              key={s.id}
              className={`sdm-add-staff-item ${selectedId === s.id ? 'selected' : ''}`}
              onClick={() => setSelectedId(s.id)}
            >
              <span className="sdm-staff-name">{s.fullName}</span>
              <span className="sdm-staff-toggle-role">{roleLabel(s.role)}</span>
            </button>
          ))
        )}
        {eligible.length > 8 && (
          <p className="sdm-muted" style={{ fontSize: 11 }}>+{eligible.length - 8} more — refine your search</p>
        )}
      </div>

      {error && <div className="sdm-issue conflict"><CircleAlert size={13} /><span>{error}</span></div>}

      <div className="sdm-add-staff-footer">
        <button className="sdm-btn sdm-btn-sm" onClick={onCancel}>Cancel</button>
        <button
          className="sdm-btn sdm-btn-sm sdm-btn-primary"
          disabled={!selectedId || busy}
          onClick={handleAdd}
        >
          <UserPlus size={12} /> {busy ? 'Adding…' : 'Add to course'}
        </button>
      </div>
    </div>
  )
}
