import { useMemo, useState } from 'react'
import { CircleAlert, MoveRight, RotateCcw, TriangleAlert } from 'lucide-react'
import { IssueList } from '../../components/ui'
import { PERIOD_TIMES } from '../../api/timetableExport'
import {
  boardCells, changedKeys, dayState, fits, freeDaysOf, groupShort, groupsText, issuesByKey, placementMap, roomsFor, viewOptions, worstSeverity,
  type BoardCell, type BoardView, type GroupDays, type Placement, type PlannerRoom, type PlannerUnit, type PlannerValidation, type ViewKind,
} from '../../api/planner'
import { DAYS, PERIODS, type TeachingDay } from '../../api/types'
import { dayName, daysList, STRINGS, typeName, type Lang } from './i18n'

const LANE_HEIGHT = 58

/** Overlapping cards of one day take separate lanes, so a clash is visible instead of hidden under another card. */
function lanes(cards: BoardCell[]): Map<string, number> {
  const out = new Map<string, number>()
  const ends: number[] = []
  for (const c of [...cards].sort((a, b) => a.placement.startPeriod - b.placement.startPeriod || a.unit.key.localeCompare(b.unit.key))) {
    let lane = ends.findIndex((end) => end < c.placement.startPeriod)
    if (lane === -1) lane = ends.length
    ends[lane] = c.placement.startPeriod + c.unit.periodCount - 1
    out.set(c.unit.key, lane)
  }

  return out
}

/** Numbers, codes and times stay left-to-right inside Arabic text. */
const Ltr = ({ children }: { children: React.ReactNode }) => <bdi dir="ltr">{children}</bdi>

function Card({ lang, cell, rooms, selected, moved, severity, dragging, onSelect, onDragStart, onDragEnd }: {
  lang: Lang; cell: BoardCell; rooms: PlannerRoom[]; selected: boolean; moved: boolean; severity: 'Conflict' | 'Warning' | null; dragging: boolean
  onSelect: () => void; onDragStart: () => void; onDragEnd: () => void
}) {
  const s = STRINGS[lang]
  const { unit, placement } = cell
  const room = rooms.find((r) => r.id === placement.roomId)
  const groups = unit.groups.map((g) => groupShort(g.displayName))
  return (
    <button
      type="button" draggable
      className={`pl-card type-${unit.type} ${unit.periodCount === 1 ? 'is-narrow' : ''} ${selected ? 'is-selected' : ''} ${moved ? 'is-moved' : ''} ${severity ? `has-${severity.toLowerCase()}` : ''} ${dragging ? 'is-dragging' : ''}`}
      style={{ gridColumn: `${placement.startPeriod} / span ${unit.periodCount}` }}
      aria-label={`${unit.courseCode} ${typeName(lang, unit.type)}, ${dayName(lang, placement.day)} ${s.period} ${placement.startPeriod}`}
      aria-pressed={selected}
      onClick={onSelect}
      onDragStart={(e) => { e.dataTransfer.setData('text/plain', unit.key); e.dataTransfer.effectAllowed = 'move'; onDragStart() }}
      onDragEnd={onDragEnd}
    >
      <span className="pl-card-top">
        <strong><Ltr>{unit.courseCode}</Ltr></strong>
        <span className={`badge badge-type type-${unit.type}`}>{typeName(lang, unit.type)}</span>
        {severity === 'Conflict' && <CircleAlert size={13} className="pl-ico-bad" aria-hidden="true" />}
        {severity === 'Warning' && <TriangleAlert size={13} className="pl-ico-warn" aria-hidden="true" />}
        {moved && <span className="pl-moved">{s.edited}</span>}
      </span>
      <span className="pl-card-mid"><Ltr>{unit.batchLabel ? `${unit.batchLabel} · ` : ''}{groups.length === 0 ? '' : groups.slice(0, 4).join(', ') + (groups.length > 4 ? ` +${groups.length - 4}` : '')}</Ltr>{groups.length === 0 ? s.wholeLevel : ''}</span>
      <span className="pl-card-bot">{unit.staff.length === 0 ? s.teacherTba : <Ltr>{unit.staff.map((x) => x.name).join(', ')}</Ltr>}{room ? <> · <Ltr>{room.code}</Ltr></> : unit.isOnline ? ` · ${s.online}` : ''}</span>
    </button>
  )
}

/**
 * The proposed timetable as a weekly board: by group or by teacher, with the group's holidays and a teacher's free days shown. Cards can be
 * dragged (or moved from the panel); every change is checked by the server straight away. Nothing here touches the official timetable.
 */
export default function Board({ lang, units, rooms, groupDays, reference, working, validation, validating, view, onView, selectedKey, onSelect, onMove, onRoom, onReset }: {
  lang: Lang
  units: PlannerUnit[]
  rooms: PlannerRoom[]
  groupDays: GroupDays[]
  reference: Placement[]
  working: Placement[]
  validation: PlannerValidation | null
  validating: boolean
  view: BoardView
  onView: (v: BoardView) => void
  selectedKey: string | null
  onSelect: (key: string | null) => void
  onMove: (key: string, day: TeachingDay, start: number) => void
  onRoom: (key: string, roomId: number | null) => void
  onReset: (key: string) => void
}) {
  const s = STRINGS[lang]
  const [dragKey, setDragKey] = useState<string | null>(null)
  const [overSlot, setOverSlot] = useState<string | null>(null)
  const [programId, setProgramId] = useState<number | 'all'>('all')
  const [level, setLevel] = useState<number | 'all'>('all')

  const groupOptions = useMemo(() => viewOptions('group', units), [units])
  const teacherOptions = useMemo(() => viewOptions('teacher', units), [units])
  const programs = useMemo(() => {
    const m = new Map<number, string>()
    for (const g of groupOptions) if (g.programId != null) m.set(g.programId, g.label.split(' · ')[1] ?? String(g.programId))
    return [...m]
  }, [groupOptions])
  const levels = useMemo(() => [...new Set(groupOptions.filter((g) => programId === 'all' || g.programId === programId).map((g) => g.level).filter((l): l is number => l != null))].sort(), [groupOptions, programId])
  const shownGroups = groupOptions.filter((g) => (programId === 'all' || g.programId === programId) && (level === 'all' || g.level === level))

  const cells = useMemo(() => boardCells(units, working, view), [units, working, view])
  const edited = useMemo(() => new Set(changedKeys(reference, working)), [reference, working])
  const issues = useMemo(() => issuesByKey(validation), [validation])
  const byKey = useMemo(() => new Map(units.map((u) => [u.key, u])), [units])
  const dragged = dragKey ? byKey.get(dragKey) : undefined
  const selected = selectedKey ? byKey.get(selectedKey) : undefined
  const selectedPlacement = selectedKey ? placementMap(working).get(selectedKey) : undefined
  const selectedReference = selectedKey ? placementMap(reference).get(selectedKey) : undefined
  const info = view.kind === 'group' && view.id !== null ? groupDays.find((g) => g.groupId === view.id) : undefined
  const free = view.kind === 'teacher' && view.id !== null ? freeDaysOf(units, working, view.id) : []

  const byDay = (day: TeachingDay) => PERIODS.flatMap((p) => cells.get(`${day}|${p}`) ?? [])
  const drop = (day: TeachingDay, start: number) => {
    setOverSlot(null)
    const key = dragKey
    setDragKey(null)
    if (key && byKey.get(key) && fits(byKey.get(key)!, start)) onMove(key, day, start)
  }

  const pickKind = (kind: ViewKind) => onView({ kind, id: (kind === 'group' ? shownGroups[0]?.id : teacherOptions[0]?.id) ?? null })

  return (
    <div className="pl-board">
      <div className="pl-board-bar">
        <div className="seg" role="radiogroup" aria-label={s.board}>
          {(['group', 'teacher'] as ViewKind[]).map((k) => (
            <button key={k} type="button" role="radio" aria-checked={view.kind === k} className={view.kind === k ? 'on' : ''} onClick={() => pickKind(k)}>{k === 'group' ? s.byGroup : s.byTeacher}</button>
          ))}
        </div>
        {view.kind === 'group' ? (
          <>
            {programs.length > 1 && (
              <select className="select" aria-label={s.program} value={programId} onChange={(e) => { const v = e.target.value === 'all' ? 'all' : Number(e.target.value); setProgramId(v); setLevel('all'); onView({ kind: 'group', id: groupOptions.find((g) => v === 'all' || g.programId === v)?.id ?? null }) }}>
                <option value="all">{s.allPrograms}</option>
                {programs.map(([id, name]) => <option key={id} value={id}>{name}</option>)}
              </select>
            )}
            <select className="select" aria-label={s.level} value={level} onChange={(e) => { const v = e.target.value === 'all' ? 'all' : Number(e.target.value); setLevel(v); onView({ kind: 'group', id: groupOptions.find((g) => (programId === 'all' || g.programId === programId) && (v === 'all' || g.level === v))?.id ?? null }) }}>
              <option value="all">{s.allLevels}</option>
              {levels.map((l) => <option key={l} value={l}>{lang === 'ar' ? `سنة ${['', 'أولى', 'تانية', 'تالتة', 'رابعة'][l]}` : `Level ${l}`}</option>)}
            </select>
            <select className="select pl-grow" aria-label={s.group} value={view.id ?? ''} onChange={(e) => onView({ kind: 'group', id: e.target.value === '' ? null : Number(e.target.value) })}>
              <option value="">{s.allGroups}</option>
              {shownGroups.map((g) => <option key={g.id} value={g.id}>{g.label}</option>)}
            </select>
          </>
        ) : (
          <select className="select pl-grow" aria-label={s.teacher} value={view.id ?? ''} onChange={(e) => onView({ kind: 'teacher', id: e.target.value === '' ? null : Number(e.target.value) })}>
            <option value="">{s.allTeachers}</option>
            {teacherOptions.map((t) => <option key={t.id} value={t.id}>{t.label}</option>)}
          </select>
        )}
      </div>

      {info && (
        <p className="pl-week" aria-live="polite">
          <strong>{s.weekOf(groupShort(info.name))}</strong>
          <span>{s.studyDays}: {daysList(lang, info.workingDays)}</span>
          <span className="pl-pill is-weekend">{s.weeklyHoliday}: {dayName(lang, info.weekend)}</span>
          {info.extraOff && <span className="pl-pill is-extra">{s.extraHoliday}: {dayName(lang, info.extraOff)}</span>}
        </p>
      )}
      {view.kind === 'teacher' && view.id !== null && (
        <p className="pl-week" aria-live="polite">
          <strong>{teacherOptions.find((t) => t.id === view.id)?.label}</strong>
          <span className="pl-pill is-free">{s.freeDays}: {free.length === 0 ? s.noFreeDays : daysList(lang, free)}</span>
        </p>
      )}

      <div className="pl-board-main">
        <div className="pl-grid" role="grid" aria-label={s.board}>
          <div className="pl-grid-head" role="row">
            <span />
            {PERIODS.map((p) => <span key={p} role="columnheader"><strong>{p}</strong><small><Ltr>{PERIOD_TIMES[p]}</Ltr></small></span>)}
          </div>
          {DAYS.map((day) => {
            const cards = byDay(day)
            const laneOf = lanes(cards)
            const laneCount = Math.max(1, ...[...laneOf.values()].map((l) => l + 1))
            const state = dayState(info, day)
            const freeDay = view.kind === 'teacher' && view.id !== null && free.includes(day)
            return (
              <div key={day} className={`pl-day ${state !== 'working' ? `is-${state}` : ''} ${freeDay ? 'is-free' : ''}`} role="row">
                <span className="pl-day-name" role="rowheader">
                  {dayName(lang, day)}
                  {state !== 'working' && <small>{state === 'extra' ? s.extra : s.holiday}</small>}
                  {freeDay && <small>{s.freeDay}</small>}
                </span>
                <div className="pl-day-body" style={{ gridTemplateColumns: 'repeat(7, minmax(0, 1fr))', gridTemplateRows: `repeat(${laneCount}, ${LANE_HEIGHT}px)` }}>
                  {PERIODS.map((p) => {
                    const id = `${day}|${p}`
                    const ok = dragged ? fits(dragged, p) : true
                    return (
                      <div
                        key={p} role="gridcell" aria-label={`${dayName(lang, day)} ${s.period} ${p}`}
                        className={`pl-slot ${dragged ? (ok && state === 'working' ? 'can-drop' : 'no-drop') : ''} ${overSlot === id && ok ? 'is-over' : ''}`}
                        style={{ gridColumn: p, gridRow: `1 / span ${laneCount}` }}
                        onDragOver={(e) => { if (dragKey && ok) { e.preventDefault(); setOverSlot(id) } }}
                        onDragLeave={() => setOverSlot((x) => (x === id ? null : x))}
                        onDrop={(e) => { e.preventDefault(); drop(day, p) }}
                      />
                    )
                  })}
                  {cards.map((c) => (
                    <div
                      key={c.unit.key} className="pl-lane" style={{ gridColumn: `${c.placement.startPeriod} / span ${c.unit.periodCount}`, gridRow: (laneOf.get(c.unit.key) ?? 0) + 1 }}
                      onDragOver={(e) => { if (dragKey && dragKey !== c.unit.key && dragged && fits(dragged, c.placement.startPeriod)) e.preventDefault() }}
                      onDrop={(e) => { e.preventDefault(); drop(day, c.placement.startPeriod) }}
                    >
                      <Card
                        lang={lang} cell={c} rooms={rooms} selected={selectedKey === c.unit.key} moved={edited.has(c.unit.key)} severity={worstSeverity(issues.get(c.unit.key))} dragging={dragKey === c.unit.key}
                        onSelect={() => onSelect(selectedKey === c.unit.key ? null : c.unit.key)} onDragStart={() => setDragKey(c.unit.key)} onDragEnd={() => { setDragKey(null); setOverSlot(null) }}
                      />
                    </div>
                  ))}
                </div>
              </div>
            )
          })}
        </div>

        <aside className="card card-pad pl-panel" aria-label={s.details}>
          {!selected || !selectedPlacement ? (
            <p className="pl-none">{s.nothingSelected}</p>
          ) : (
            <>
              <h3><Ltr>{selected.courseCode}</Ltr> <span className={`badge badge-type type-${selected.type}`}>{typeName(lang, selected.type)}</span></h3>
              <p className="pl-panel-sub"><Ltr>{selected.courseName}</Ltr>{selected.batchLabel ? <> · <Ltr>{selected.batchLabel}</Ltr></> : null}</p>
              <dl className="pl-facts">
                <dt>{s.group}</dt><dd><Ltr>{groupsText(selected, s.wholeLevel)}</Ltr></dd>
                <dt>{s.teacher}</dt><dd>{selected.staff.length === 0 ? s.teacherTba : <Ltr>{selected.staff.map((x) => x.name).join(', ')}</Ltr>}</dd>
              </dl>
              <div className="pl-move">
                <label>{s.day}
                  <select className="select" value={selectedPlacement.day} onChange={(e) => onMove(selected.key, e.target.value as TeachingDay, selectedPlacement.startPeriod)}>
                    {DAYS.map((d) => <option key={d} value={d}>{dayName(lang, d)}</option>)}
                  </select>
                </label>
                <label>{s.startsAt}
                  <select className="select" value={selectedPlacement.startPeriod} onChange={(e) => onMove(selected.key, selectedPlacement.day, Number(e.target.value))}>
                    {PERIODS.filter((p) => fits(selected, p)).map((p) => <option key={p} value={p}>{p} · {PERIOD_TIMES[p]}</option>)}
                  </select>
                </label>
                {!selected.isOnline && (
                  <label>{s.room}
                    <select className="select" value={selectedPlacement.roomId ?? ''} onChange={(e) => onRoom(selected.key, e.target.value === '' ? null : Number(e.target.value))}>
                      <option value="">{s.chooseRoom}</option>
                      {roomsFor(selected, rooms).map((r) => <option key={r.id} value={r.id}>{r.code}</option>)}
                    </select>
                  </label>
                )}
              </div>
              {edited.has(selected.key) && selectedReference && (
                <div className="pl-was">
                  <span><MoveRight size={13} /> {s.suggested}: {dayName(lang, selectedReference.day)} {s.period} {selectedReference.startPeriod}</span>
                  <button type="button" className="btn btn-sm" onClick={() => onReset(selected.key)}><RotateCcw size={13} /> {s.putBack}</button>
                </div>
              )}
              <div className="pl-issues" aria-live="polite">
                {validating && <p className="pl-none">{s.checking}</p>}
                <IssueList issues={issues.get(selected.key) ?? []} emptyText={validation ? s.noIssues : undefined} />
              </div>
            </>
          )}
        </aside>
      </div>
    </div>
  )
}
