import { useEffect, useMemo, useState, type ReactNode } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Archive, Folder, GraduationCap, Layers, Network, Pencil, Plus, Trash, Users, X } from 'lucide-react'
import { api } from '../api/client'
import { keys, useApiMutation, useGroups, usePrograms, useSections } from '../api/hooks'
import { ALL_LEVELS, LEVELS, NEWCOMERS_LEVEL, levelLabel, levelShortLabel, type Group, type Program, type Section, type Specialization } from '../api/types'
import { EmptyState, ErrorNotice, Field, Modal, Segmented, SkeletonCards } from '../components/ui'
import { specializationsForDepartment } from '../api/specializationScope'
import { nextGroupName } from './groupNaming'
import { useTermSelection } from '../state/TermContext'

interface SectionSeed { programId: number; level: number }

export default function StructurePage() {
  const { years, year, term, selectYear } = useTermSelection()
  const isSpring = term?.type === 'Spring'
  const { data: programs = [] } = usePrograms()
  const { data: groups = [], isLoading: loadingGroups, error: errorGroups } = useGroups(year?.id, term?.id)
  const { data: sections = [], isLoading: loadingSections, error: errorSections } = useSections(year?.id, term?.id)

  const [groupDialog, setGroupDialog] = useState<Group | null>(null)
  const [sectionDialog, setSectionDialog] = useState<{ section?: Section; seed?: SectionSeed } | null>(null)
  const [yearDialog, setYearDialog] = useState(false)
  const [programDialog, setProgramDialog] = useState(false)
  const [deleteGroupTarget, setDeleteGroupTarget] = useState<Group | null>(null)
  const [deleteSectionTarget, setDeleteSectionTarget] = useState<Section | null>(null)
  const [deleteSpecializationTarget, setDeleteSpecializationTarget] = useState<Specialization | null>(null)

  const unassigned = groups.filter((g) => g.programId === null)
  const placed = groups.filter((g) => g.programId !== null)
  const visiblePrograms = programs.filter((p) => p.isActive || placed.some((g) => g.programId === p.id) || sections.some((s) => s.programId === p.id))

  const isLoading = loadingGroups || loadingSections
  const error = errorGroups ?? errorSections

  return (
    <div className="page">
      <div className="page-header">
        <div>
          <h1>Academic structure</h1>
          <p>Each academic year has its own groups and departments, organised by program, level and (inside a department) specialization.</p>
        </div>
        <button className="btn" onClick={() => setYearDialog(true)}><Plus size={16} /> New academic year</button>
      </div>

      {years.length === 0 ? (
        <div className="card"><EmptyState icon={<GraduationCap />} title="Start by creating an academic year">
          <button className="btn btn-primary" style={{ marginTop: 8 }} onClick={() => setYearDialog(true)}>Create academic year</button>
        </EmptyState></div>
      ) : (
        <>
          <YearBar />
          <div className="stack">
            <ErrorNotice error={error} />
            {isLoading ? <SkeletonCards count={3} label="Loading academic structure" /> : (
              <>
                {unassigned.length > 0 && (
                  <section className="card card-pad stack-sm" style={{ borderColor: 'var(--warn)' }}>
                    <h2 className="row"><Layers size={16} /> Unassigned groups</h2>
                    <p className="muted small">These groups have no program yet. They can still be scheduled; edit them to place them into a department.</p>
                    <div className="levels">
                      {unassigned.map((g) => (
                        <GroupPill key={g.id} group={g} onClick={() => setGroupDialog(g)} onDelete={() => setDeleteGroupTarget(g)} extra={<span className="faint">no program</span>} />
                      ))}
                    </div>
                  </section>
                )}
                {visiblePrograms.length === 0 ? (
                  <div className="card"><EmptyState icon={<Network />} title="No programs yet">Add the first one below.</EmptyState></div>
                ) : visiblePrograms.map((program) => (
                  <ProgramTree
                    key={program.id}
                    yearId={year!.id}
                    termId={term?.id}
                    isSpring={isSpring}
                    program={program}
                    groups={placed.filter((g) => g.programId === program.id)}
                    sections={sections.filter((s) => s.programId === program.id)}
                    onEditGroup={(g) => setGroupDialog(g)}
                    onDeleteGroup={(g) => setDeleteGroupTarget(g)}
                    onEditSection={(s) => setSectionDialog({ section: s })}
                    onDeleteSection={(s) => setDeleteSectionTarget(s)}
                    onAddSection={(seed) => setSectionDialog({ seed })}
                    onDeleteSpecialization={(s) => setDeleteSpecializationTarget(s)}
                  />
                ))}
                <button className="add-link" onClick={() => setProgramDialog(true)}>
                  <Plus size={14} /> Add program
                </button>
              </>
            )}
          </div>
        </>
      )}

      {yearDialog && <NewYearDialog onClose={() => setYearDialog(false)} onCreated={selectYear} />}
      {programDialog && <ProgramDialog onClose={() => setProgramDialog(false)} />}
      {sectionDialog && year && (
        <SectionDialog
          yearId={year.id}
          termId={term?.id}
          yearLabel={year.label}
          programs={programs}
          section={sectionDialog.section}
          seed={sectionDialog.seed}
          onClose={() => setSectionDialog(null)}
        />
      )}
      {groupDialog && year && (
        <GroupDialog
          yearId={year.id}
          termId={term?.id}
          isSpring={isSpring}
          yearLabel={year.label}
          programs={programs}
          sections={sections}
          group={groupDialog}
          onClose={() => setGroupDialog(null)}
        />
      )}
      {deleteGroupTarget && year && (
        <ConfirmDeleteGroupDialog group={deleteGroupTarget} yearId={year.id} onClose={() => setDeleteGroupTarget(null)} />
      )}
      {deleteSectionTarget && year && (
        <ConfirmDeleteSectionDialog
          section={deleteSectionTarget}
          copies={sections.filter((s) => s.programId === deleteSectionTarget.programId && s.name.toLowerCase() === deleteSectionTarget.name.toLowerCase())}
          yearId={year.id}
          onClose={() => setDeleteSectionTarget(null)} />
      )}
      {deleteSpecializationTarget && (
        <ConfirmDeleteSpecializationDialog specialization={deleteSpecializationTarget} onClose={() => setDeleteSpecializationTarget(null)} />
      )}
    </div>
  )
}

/** Blocked by the same two real relationships the backend checks: any Group tagged with it, or any child
 *  Specialization. Deactivating one (still possible via PUT, just with no UI entry point) is unaffected. */
function ConfirmDeleteSpecializationDialog({ specialization, onClose }: { specialization: Specialization; onClose: () => void }) {
  const remove = useApiMutation(() => api.del(`/api/specializations/${specialization.id}`), [keys.programs], undefined, {
    successMessage: `${specialization.name} deleted`,
  })
  return (
    <ConfirmDeleteDialog
      title={`Delete ${specialization.name}?`}
      message="This can't be undone."
      error={remove.error}
      isPending={remove.isPending}
      onConfirm={() => remove.mutate(undefined, { onSuccess: onClose })}
      onClose={onClose}
    />
  )
}

interface GroupImpact { sessionsDeleted: number; sessionsKept: number; lectureSplits?: number; terms: { termLabel: string; sessionsDeleted: number; sessionsKept: number }[] }

/** A group that is on the timetable can still be deleted from here, but only after seeing exactly what goes with it and ticking a box:
 *  sessions that only this group is in are deleted from the timetable, shared sessions just lose the group. The backend refuses unless
 *  the request says so explicitly, and does it all in one locked transaction. */
function ConfirmDeleteGroupDialog({ group, yearId, onClose }: { group: Group; yearId: number; onClose: () => void }) {
  const [understood, setUnderstood] = useState(false)
  // Always asked: a group can be in a lecture split (Lecture Splitting) without being on the timetable yet.
  const impact = useQuery({
    queryKey: ['group-impact', group.id],
    queryFn: () => api.get<GroupImpact>(`/api/groups/${group.id}/timetable-impact`),
    gcTime: 0,
  })
  const inSplit = (impact.data?.lectureSplits ?? 0) > 0
  const onTimetable = group.sessionCount > 0 || inSplit
  const remove = useApiMutation(
    () => api.del(`/api/groups/${group.id}${onTimetable ? '?removeFromTimetable=true' : ''}`),
    [keys.groups(yearId), keys.sections(yearId), ['timetable'], ['offerings'], ['lecture-splits'], ['lecture-split']],
    undefined,
    { successMessage: `${group.name} deleted` },
  )
  const plural = (n: number, one: string, many: string) => `${n} ${n === 1 ? one : many}`
  const ready = impact.isSuccess && (!onTimetable || understood)
  return (
    <Modal
      title={`Delete ${group.name}?`}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-danger" disabled={!ready || remove.isPending} onClick={() => remove.mutate(undefined, { onSuccess: onClose })}>
          {onTimetable ? 'Delete group and remove from timetable' : 'Delete'}
        </button>
      </>}
    >
      <ErrorNotice error={remove.error ?? impact.error} />
      {!onTimetable && <p>This can't be undone.</p>}
      {impact.isLoading && <p className="faint">Checking the timetable…</p>}
      {onTimetable && impact.data && (
        <>
          <div className="notice notice-warn">
            <span>
              {group.sessionCount > 0 ? 'This group is on the timetable. Deleting it removes it from there too.' : 'This group is part of a lecture split. Deleting it removes it from there too.'}
            </span>
          </div>
          <ul className="impact-list">
            {inSplit && <li><strong>{plural(impact.data.lectureSplits ?? 0, 'lecture split', 'lecture splits')}</strong> list this group. It is taken out of {(impact.data.lectureSplits ?? 0) === 1 ? 'it' : 'them'}; a lecture left with no groups is removed. If it is the only group of a lecture that already has sessions, the delete is refused until you edit that split in Lecture Splitting.</li>}
            {impact.data.sessionsDeleted > 0 && <li><strong>{plural(impact.data.sessionsDeleted, 'session', 'sessions')}</strong> that only this group is in will be <strong>deleted</strong> from the timetable (their cards go back to “To schedule”).</li>}
            {impact.data.sessionsKept > 0 && <li><strong>{plural(impact.data.sessionsKept, 'shared session', 'shared sessions')}</strong> stay on the timetable and just lose this group.</li>}
            {impact.data.terms.map((t) => (
              <li key={t.termLabel} className="faint">{t.termLabel}: {t.sessionsDeleted} deleted, {t.sessionsKept} kept</li>
            ))}
          </ul>
          <label className="check-row">
            <input type="checkbox" checked={understood} onChange={(e) => setUnderstood(e.target.checked)} />
            <span>I understand this can't be undone.</span>
          </label>
        </>
      )}
    </Modal>
  )
}

/** Deleting a Department also deletes whichever of its Groups aren't on the timetable (the backend does this in
 *  one transaction) — the message says so up front so it's never a silent side effect. */
function ConfirmDeleteSectionDialog({ section, copies, yearId, onClose }: { section: Section; copies: Section[]; yearId: number; onClose: () => void }) {
  const remove = useApiMutation(() => api.del(`/api/sections/${section.id}`), [keys.sections(yearId), keys.groups(yearId)], undefined, {
    successMessage: `${section.name} deleted`,
  })
  // A department and its copies at other levels are linked, so deleting one deletes them all.
  const levels = [...new Set([section.level, ...copies.map((c) => c.level)])].sort((a, b) => a - b)
  const groupCount = copies.length > 0 ? copies.reduce((n, c) => n + c.groupCount, 0) : section.groupCount
  const message = [
    levels.length > 1 ? `This deletes “${section.name}” at every level it exists in (${levels.map((l) => levelLabel(l)).join(', ')}).` : null,
    groupCount > 0 ? `It also deletes ${groupCount} group(s) inside ${levels.length > 1 ? 'them' : 'it'} that aren't on the timetable.` : null,
    "This can't be undone.",
  ].filter(Boolean).join(' ')
  return (
    <ConfirmDeleteDialog
      title={`Delete ${section.name}?`}
      message={message}
      error={remove.error}
      isPending={remove.isPending}
      onConfirm={() => remove.mutate(undefined, { onSuccess: onClose })}
      onClose={onClose}
    />
  )
}

/** Only the Academic Year selector — it scopes Departments/Groups. Terms (Fall/Spring/Summer) have no effect on
 *  Academic Structure and are managed from Courses & Teaching / Timetable, where they're actually used. */
function YearBar() {
  const { years, year, selectYear } = useTermSelection()
  const others = years.filter((y) => y.id !== year?.id)
  const [fromYearId, setFromYearId] = useState<number | ''>('')
  const [result, setResult] = useState<{
    departmentsCreated: number; departmentsAlreadyThere: number; departmentsSkipped: string[]
    specializationsCreated: number; specializationsAlreadyThere: number
  } | null>(null)
  const copy = useApiMutation(
    (from: number) => api.post<NonNullable<typeof result>>(`/api/academic-years/${year!.id}/copy-structure`, { fromYearId: from }),
    [keys.sections(year?.id ?? 0), keys.programs],
  )
  if (!year) return null

  return (
    <div className="card card-pad stack-sm">
      <div className="row-wrap" style={{ gap: 12, alignItems: 'flex-end' }}>
        <Field label="Academic year">
          <select className="select" value={year.id} onChange={(e) => { selectYear(Number(e.target.value)); setResult(null) }} style={{ width: 160 }}>
            {years.map((y) => <option key={y.id} value={y.id}>{y.label}</option>)}
          </select>
        </Field>
        {others.length > 0 && (
          <>
            <Field label="Copy departments & specializations from" hint="Groups are not copied. Safe to repeat.">
              <select className="select" value={fromYearId} onChange={(e) => setFromYearId(e.target.value ? Number(e.target.value) : '')} style={{ width: 200 }}>
                <option value="">Choose a year…</option>
                {others.map((y) => <option key={y.id} value={y.id}>{y.label}</option>)}
              </select>
            </Field>
            <button
              className="btn"
              disabled={fromYearId === '' || copy.isPending}
              onClick={() => copy.mutate(fromYearId as number, { onSuccess: setResult })}
            >
              Copy into {year.label}
            </button>
          </>
        )}
      </div>
      <ErrorNotice error={copy.error} />
      {result && (
        <div className="small stack-sm">
          <span>
            Added {result.departmentsCreated} department(s) and {result.specializationsCreated} specialization(s);
            {' '}{result.departmentsAlreadyThere} department(s) and {result.specializationsAlreadyThere} specialization(s) were already here.
          </span>
          {result.departmentsSkipped.length > 0 && (
            <span className="muted">Skipped: {result.departmentsSkipped.join('; ')}</span>
          )}
        </div>
      )}
    </div>
  )
}

interface BranchCallbacks {
  onEditGroup: (g: Group) => void
  onDeleteGroup: (g: Group) => void
  onEditSection: (s: Section) => void
  onDeleteSection: (s: Section) => void
  onAddSection: (seed: SectionSeed) => void
  onDeleteSpecialization: (s: Specialization) => void
}

/** Full path label for a specialization, e.g. "Marketing / Digital Marketing", built by walking up Parent links. */
function specializationPath(all: Specialization[], id: number | null): string {
  const byId = new Map(all.map((s) => [s.id, s]))
  const path: string[] = []
  let current = id !== null ? byId.get(id) : undefined
  while (current) {
    path.unshift(current.name)
    current = current.parentSpecializationId !== null ? byId.get(current.parentSpecializationId) : undefined
  }
  return path.join(' / ')
}

/**
 * The only allowed shape: Program → Level → Department → (direct Groups and/or Specialization branches, each of
 * which holds Groups). A Level can never hold Groups or Specializations directly — only Departments — so there
 * is no "General" branch beside Departments and no separate specialization selector anywhere.
 */
function ProgramTree({ yearId, termId, isSpring, program, groups, sections, onEditGroup, onDeleteGroup, onEditSection, onDeleteSection, onAddSection, onDeleteSpecialization }: {
  yearId: number
  termId?: number
  isSpring: boolean
  program: Program
  groups: Group[]
  sections: Section[]
  onDeleteSpecialization: (s: Specialization) => void
} & BranchCallbacks) {
  const [confirmingDelete, setConfirmingDelete] = useState(false)
  // Optional Spring-only Newcomers card before Level 1: shown only in Spring, and hidden until requested or data exists there.
  const [newcomersOpen, setNewcomersOpen] = useState(false)
  useEffect(() => { setNewcomersOpen(false) }, [termId])
  const hasNewcomersData = isSpring && (groups.some((g) => g.level === NEWCOMERS_LEVEL) || sections.some((s) => s.level === NEWCOMERS_LEVEL))
  const showNewcomers = isSpring && (hasNewcomersData || newcomersOpen)
  const levelsToShow = showNewcomers ? ALL_LEVELS : LEVELS
  // The backend decides whether a delete is actually possible (nothing referencing the Program at all — not
  // even an inactive Specialization); the icon is always clickable and the confirm modal always opens first,
  // showing that reason inline if it's rejected, rather than guessing client-side.
  const remove = useApiMutation(() => api.del(`/api/programs/${program.id}`), [keys.programs], undefined, {
    successMessage: `${program.name} deleted`,
  })

  return (
    <section className="card tree-program">
      <header>
        <GraduationCap size={18} />
        <h2 className="grow">{program.name}</h2>
        {!program.isActive && <span className="badge">Inactive</span>}
        {isSpring && !showNewcomers && (
          <button
            type="button"
            className="btn btn-sm"
            onClick={() => setNewcomersOpen(true)}
            title="Optionally add a Spring-only Newcomers cohort before Level 1"
          >
            <Plus size={12} /> Add Newcomers (Spring)
          </button>
        )}
        <span className="faint">{groups.length} group(s), {sections.length} department(s)</span>
        <button className="icon-btn" aria-label={`Delete ${program.name}`} title={`Delete ${program.name}`} onClick={() => setConfirmingDelete(true)}>
          <Trash size={14} />
        </button>
      </header>
      {confirmingDelete && (
        <ConfirmDeleteDialog
          title={`Delete ${program.name}?`}
          message="Deleting a program is permanent and cannot be undone."
          error={remove.error}
          isPending={remove.isPending}
          onConfirm={() => remove.mutate(undefined, { onSuccess: () => setConfirmingDelete(false) })}
          onClose={() => setConfirmingDelete(false)}
        />
      )}
      <div className={`level-cards${showNewcomers ? ' has-newcomers' : ''}`}>
        {levelsToShow.map((level) => (
          <LevelCard
            key={level}
            yearId={yearId}
            termId={termId}
            program={program}
            level={level}
            sections={sections.filter((s) => s.level === level)}
            groups={groups}
            onEditGroup={onEditGroup}
            onDeleteGroup={onDeleteGroup}
            onEditSection={onEditSection}
            onDeleteSection={onDeleteSection}
            onAddSection={onAddSection}
            onDeleteSpecialization={onDeleteSpecialization}
            allSections={sections}
            onHideNewcomers={level === NEWCOMERS_LEVEL && !hasNewcomersData ? () => setNewcomersOpen(false) : undefined}
          />
        ))}
      </div>
    </section>
  )
}

/**
 * A Level is either Direct-Groups mode (Groups placed straight on it) or Department mode (one or more
 * Departments) — never both. An empty Level offers both starting choices side by side; whichever is chosen
 * first locks the Level into that mode (hiding the other), enforced server-side in GroupsController/
 * SectionsController. Choosing "Add group" skips any dialog and auto-names it (A, B, C, …).
 */
function LevelCard({ yearId, termId, program, level, sections, allSections, groups, onEditGroup, onDeleteGroup, onEditSection, onDeleteSection, onAddSection, onDeleteSpecialization, onHideNewcomers }: {
  yearId: number
  termId?: number
  program: Program
  level: number
  sections: Section[]
  /** Every department of this program in the year (all levels), to find which specializations belong to which. */
  allSections: Section[]
  groups: Group[]
  onHideNewcomers?: () => void
} & BranchCallbacks) {
  const isNewcomers = level === NEWCOMERS_LEVEL
  const directGroups = groups.filter((g) => g.level === level && g.sectionId === null)
  const isDepartmentMode = sections.length > 0
  const isDirectMode = !isDepartmentMode && directGroups.length > 0

  const addDirectGroup = useApiMutation(
    (name: string) => api.post(`/api/academic-years/${yearId}/groups`, { name, programId: program.id, level, specializationId: null, studentCount: null, isArchived: false, termId: termId ?? null }),
    [keys.groups(yearId)],
    undefined,
    { successMessage: (_, name) => `${name} added` },
  )

  return (
    <div className={`level-card${isNewcomers ? ' level-card-newcomers' : ''}`}>
      <div className="level-card-head">
        <h4>{levelLabel(level)}</h4>
        {isNewcomers && <span className="newcomers-badge">Spring only</span>}
        {onHideNewcomers && (
          <button
            type="button"
            className="icon-btn"
            style={{ width: 20, height: 20 }}
            aria-label="Hide Newcomers"
            title="Hide Newcomers"
            onClick={onHideNewcomers}
          >
            <X size={12} />
          </button>
        )}
      </div>
      {isDepartmentMode && sections.map((section) => (
        <SectionBlock
          key={section.id}
          yearId={yearId}
          termId={termId}
          section={section}
          program={program}
          allSections={allSections}
          groups={groups.filter((g) => g.sectionId === section.id)}
          onEditGroup={onEditGroup}
          onDeleteGroup={onDeleteGroup}
          onEditSection={onEditSection}
          onDeleteSection={onDeleteSection}
          onDeleteSpecialization={onDeleteSpecialization}
        />
      ))}
      {isDirectMode && (
        <div className="stack-sm">
          {directGroups.map((g) => <GroupPill key={g.id} group={g} onClick={() => onEditGroup(g)} onDelete={() => onDeleteGroup(g)} />)}
        </div>
      )}
      {!isDepartmentMode && !isDirectMode && (
        <p className="faint small" style={{ margin: 0, fontStyle: 'italic' }}>No departments or groups yet</p>
      )}
      <div className="row-wrap" style={{ gap: 8 }}>
        {!isDirectMode && (
          <button className="add-link" onClick={() => onAddSection({ programId: program.id, level })}><Plus size={12} /> Add department</button>
        )}
        {!isDepartmentMode && (
          <button className="add-link" disabled={addDirectGroup.isPending} onClick={() => addDirectGroup.mutate(nextGroupName(directGroups.map((g) => g.name)))}>
            <Plus size={12} /> Add group
          </button>
        )}
      </div>
      <ErrorNotice error={addDirectGroup.error} />
    </div>
  )
}

/** A Department holds its own Groups and its own Specializations (each with Groups of its own). A Department exists
 *  as one card per Level, so its specializations show in every copy from their starting Level upwards. */
function SectionBlock({ yearId, termId, section, program, allSections, groups, onEditGroup, onDeleteGroup, onEditSection, onDeleteSection, onDeleteSpecialization }: {
  yearId: number
  termId?: number
  section: Section
  program: Program
  allSections: Section[]
  groups: Group[]
} & Pick<BranchCallbacks, 'onEditGroup' | 'onDeleteGroup' | 'onEditSection' | 'onDeleteSection' | 'onDeleteSpecialization'>) {
  const directGroups = groups.filter((g) => g.specializationId === null)
  const addGroup = useApiMutation(
    (name: string) => api.post(`/api/academic-years/${yearId}/groups`, { name, sectionId: section.id, specializationId: null, studentCount: null, isArchived: false, termId: termId ?? null }),
    [keys.groups(yearId)],
    undefined,
    { successMessage: (_, name) => `${name} added` },
  )

  const specializations = specializationsForDepartment(program.specializations, allSections, section)
  const topLevel = specializations.filter((s) => s.parentSpecializationId === null)

  return (
    <div className="section-card">
      <div className="section-head">
        <div className="section-title"><Folder size={14} className="accent" /><span>{section.name}</span></div>
        <button className="icon-btn" aria-label={`Edit department ${section.name}`} onClick={() => onEditSection(section)}><Pencil size={12} /></button>
        <button className="icon-btn" aria-label={`Delete department ${section.name}`} title={`Delete ${section.name}`} onClick={() => onDeleteSection(section)}><Trash size={12} /></button>
      </div>
      <div className="stack-sm">
        {directGroups.length === 0 ? (
          <p className="faint small" style={{ margin: 0, fontStyle: 'italic' }}>No groups yet</p>
        ) : (
          directGroups.map((g) => <GroupPill key={g.id} group={g} onClick={() => onEditGroup(g)} onDelete={() => onDeleteGroup(g)} />)
        )}
        <button className="add-link" disabled={addGroup.isPending} onClick={() => addGroup.mutate(nextGroupName(directGroups.map((g) => g.name)))}>
          <Plus size={11} /> Add group
        </button>
        <ErrorNotice error={addGroup.error} />
      </div>
      {topLevel.map((s) => (
        <SectionSpecializationBlock
          key={s.id}
          yearId={yearId}
          specialization={s}
          specializations={specializations}
          section={section}
          allSections={allSections}
          groups={groups}
          onEditGroup={onEditGroup}
          onDeleteGroup={onDeleteGroup}
          onDeleteSpecialization={onDeleteSpecialization}
        />
      ))}
      {section.level !== NEWCOMERS_LEVEL && <AddSpecialization section={section} />}
    </div>
  )
}

/** Name + starting level, shared by "add" and "edit". The starting level can't be below the Level the department
 *  copy it was created in begins at (a department only exists from there upwards). */
function SpecializationEditor({ initialName, initialLevel, firstLevel, submitLabel, pending, error, onSubmit, onCancel }: {
  initialName: string
  initialLevel: number
  firstLevel: number
  submitLabel: string
  pending: boolean
  error: unknown
  onSubmit: (name: string, minimumLevel: number) => void
  onCancel: () => void
}) {
  const [name, setName] = useState(initialName)
  const [minimumLevel, setMinimumLevel] = useState(initialLevel)
  const levels = LEVELS.filter((l) => l >= firstLevel)
  return (
    <div className="stack-sm">
      <div className="row small" style={{ gap: 4, flexWrap: 'wrap' }}>
        <input
          className="input"
          style={{ flex: '1 1 120px', minWidth: 100 }}
          autoFocus
          placeholder="Specialization name"
          aria-label="Specialization name"
          value={name}
          onChange={(e) => setName(e.target.value)}
        />
        <select className="select" style={{ width: 150 }} aria-label="Starting level" value={minimumLevel} onChange={(e) => setMinimumLevel(Number(e.target.value))}>
          {levels.map((l) => <option key={l} value={l}>{l === 4 ? 'Level 4 only' : `From Level ${l}`}</option>)}
        </select>
      </div>
      <div className="row small" style={{ gap: 4 }}>
        <button className="btn btn-sm btn-primary" disabled={!name.trim() || pending} onClick={() => onSubmit(name.trim(), minimumLevel)}>{submitLabel}</button>
        <button className="btn btn-sm" onClick={onCancel}>Cancel</button>
      </div>
      <ErrorNotice error={error} />
    </div>
  )
}

/** Adds a specialization to this Department. It then shows in this level's card and in the department's cards at
 *  every higher level from its starting level. */
function AddSpecialization({ section }: { section: Section }) {
  const [open, setOpen] = useState(false)
  const create = useApiMutation(
    (v: { name: string; minimumLevel: number }) => api.post(`/api/sections/${section.id}/specializations`, v),
    [keys.programs],
    undefined,
    { successMessage: (_, v) => `${v.name} added` },
  )
  if (!open) {
    return <button className="add-link" onClick={() => setOpen(true)}><Plus size={12} /> Add specialization</button>
  }
  return (
    <SpecializationEditor
      initialName=""
      initialLevel={section.level}
      firstLevel={section.level}
      submitLabel="Add"
      pending={create.isPending}
      error={create.error}
      onSubmit={(name, minimumLevel) => create.mutate({ name, minimumLevel }, { onSuccess: () => setOpen(false) })}
      onCancel={() => { setOpen(false); create.reset() }}
    />
  )
}

/** One specialization's Groups inside a Department, with its children nested beneath — recursive, so a grandchild
 *  branch (if ever used) works the same way one level deeper. */
function SectionSpecializationBlock({ yearId, specialization, specializations, section, allSections, groups, onEditGroup, onDeleteGroup, onDeleteSpecialization }: {
  yearId: number
  specialization: Specialization
  specializations: Specialization[]
  section: Section
  allSections: Section[]
  groups: Group[]
} & Pick<BranchCallbacks, 'onEditGroup' | 'onDeleteGroup' | 'onDeleteSpecialization'>) {
  const [editing, setEditing] = useState(false)
  const ownGroups = groups.filter((g) => g.specializationId === specialization.id)
  const children = specializations.filter((s) => s.parentSpecializationId === specialization.id)
  const owner = allSections.find((x) => x.id === specialization.sectionId)
  const addGroup = useApiMutation(
    (name: string) => api.post(`/api/academic-years/${yearId}/groups`, { name, sectionId: section.id, specializationId: specialization.id, studentCount: null, isArchived: false }),
    [keys.groups(yearId)],
    undefined,
    { successMessage: (_, name) => `${name} added` },
  )
  const save = useApiMutation(
    (v: { name: string; minimumLevel: number }) => api.put(`/api/specializations/${specialization.id}`, {
      ...v, isActive: specialization.isActive, parentSpecializationId: specialization.parentSpecializationId,
    }),
    [keys.programs],
    undefined,
    { successMessage: (_, v) => `${v.name} updated` },
  )

  return (
    <div className="specialization-panel">
      {editing ? (
        <SpecializationEditor
          initialName={specialization.name}
          initialLevel={specialization.minimumLevel}
          firstLevel={owner?.level ?? 1}
          submitLabel="Save"
          pending={save.isPending}
          error={save.error}
          onSubmit={(name, minimumLevel) => save.mutate({ name, minimumLevel }, { onSuccess: () => setEditing(false) })}
          onCancel={() => { setEditing(false); save.reset() }}
        />
      ) : (
        <div className="row small" style={{ gap: 6, alignItems: 'center' }}>
          <div className="specialization-panel-title grow">{specialization.name}</div>
          <span className="badge" title={`Available from Level ${specialization.minimumLevel} upwards`}>
            {specialization.minimumLevel === 4 ? 'Level 4 only' : `From Level ${specialization.minimumLevel}`}
          </span>
          <button className="icon-btn" aria-label={`Edit ${specialization.name}`} onClick={() => setEditing(true)}><Pencil size={12} /></button>
          <button className="icon-btn" aria-label={`Delete ${specialization.name}`} title={`Delete ${specialization.name}`} onClick={() => onDeleteSpecialization(specialization)}><Trash size={12} /></button>
        </div>
      )}
      <div className="stack-sm">
        {ownGroups.length === 0 ? (
          <p className="faint small" style={{ margin: 0, fontStyle: 'italic' }}>No groups yet</p>
        ) : (
          ownGroups.map((g) => <GroupPill key={g.id} group={g} onClick={() => onEditGroup(g)} onDelete={() => onDeleteGroup(g)} />)
        )}
        <button className="add-link" disabled={addGroup.isPending} onClick={() => addGroup.mutate(nextGroupName(ownGroups.map((g) => g.name)))}>
          <Plus size={11} /> Add group
        </button>
        <ErrorNotice error={addGroup.error} />
      </div>
      {children.map((c) => (
        <SectionSpecializationBlock
          key={c.id}
          yearId={yearId}
          specialization={c}
          specializations={specializations}
          section={section}
          allSections={allSections}
          groups={groups}
          onEditGroup={onEditGroup}
          onDeleteGroup={onDeleteGroup}
          onDeleteSpecialization={onDeleteSpecialization}
        />
      ))}
    </div>
  )
}

function GroupPill({ group, onClick, onDelete, extra }: { group: Group; onClick: () => void; onDelete: () => void; extra?: ReactNode }) {
  return (
    <div className={`group-pill ${group.isArchived ? 'archived' : ''}`}>
      <button className="row grow" style={{ background: 'none', border: 'none', padding: 0, cursor: 'pointer', textAlign: 'left' }} onClick={onClick} title="Edit group">
        <Users size={14} className="muted" />
        <span className="grow"><strong>{group.name}</strong>{extra && <><br />{extra}</>}</span>
        {group.studentCount !== null && <span className="faint mono">{group.studentCount}</span>}
        {group.isArchived && <Archive size={12} />}
      </button>
      <button className="icon-btn" aria-label={`Delete ${group.name}`} title={`Delete ${group.name}`} onClick={onDelete}>
        <Trash size={12} />
      </button>
    </div>
  )
}

/** Shared confirm-delete modal: always shown before any delete, regardless of whether the backend will actually
 *  allow it. If it's rejected, the reason (a clean sentence from BusinessRuleException, never a raw error) shows
 *  right here and the modal stays open so the user can read it, instead of a silent failure or a toast. */
function ConfirmDeleteDialog({ title, message, error, isPending, onConfirm, onClose }: {
  title: string
  message: string
  error: unknown
  isPending: boolean
  onConfirm: () => void
  onClose: () => void
}) {
  return (
    <Modal title={title} onClose={onClose} footer={<>
      <button className="btn" onClick={onClose}>Cancel</button>
      <button className="btn btn-danger" disabled={isPending} onClick={onConfirm}>Delete</button>
    </>}>
      <ErrorNotice error={error} />
      <p>{message}</p>
    </Modal>
  )
}

function NewYearDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (yearId: number) => void }) {
  const [startYear, setStartYear] = useState(new Date().getFullYear())
  const create = useApiMutation(() => api.post<{ id: number }>('/api/academic-years', { startYear }), [keys.years], undefined, {
    successMessage: `Academic year ${startYear}/${startYear + 1} created`,
  })
  return (
    <Modal title="New academic year" onClose={onClose} footer={<>
      <button className="btn" onClick={onClose}>Cancel</button>
      <button className="btn btn-primary" disabled={create.isPending} onClick={() => create.mutate(undefined, { onSuccess: (y) => { onCreated(y.id); onClose() } })}>Create {startYear}/{startYear + 1}</button>
    </>}>
      <ErrorNotice error={create.error} />
      <Field label="Starting year" hint={`Creates academic year ${startYear}/${startYear + 1}.`}>
        <input className="input" type="number" value={startYear} onChange={(e) => setStartYear(Number(e.target.value))} />
      </Field>
    </Modal>
  )
}

function ProgramDialog({ onClose }: { onClose: () => void }) {
  const [name, setName] = useState('')
  const create = useApiMutation(() => api.post('/api/programs', { name }), [keys.programs], undefined, {
    successMessage: `${name} added`,
  })

  return (
    <Modal title="Add Program" onClose={onClose} footer={<>
      <button className="btn" onClick={onClose}>Cancel</button>
      <button className="btn btn-primary" disabled={!name.trim() || create.isPending} onClick={() => create.mutate(undefined, { onSuccess: onClose })}>Create</button>
    </>}>
      <ErrorNotice error={create.error} />
      <Field label="Program name" hint="For example “Business” or “Business Technology”.">
        <input className="input" autoFocus value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Business Technology" />
      </Field>
    </Modal>
  )
}

function SectionDialog({ yearId, termId, yearLabel, programs, section, seed, onClose }: {
  yearId: number
  termId?: number
  yearLabel: string
  programs: Program[]
  section?: Section
  seed?: SectionSeed
  onClose: () => void
}) {
  const [name, setName] = useState(section?.name ?? '')
  const programId = section?.programId ?? seed?.programId ?? 0
  const level = section?.level ?? seed?.level ?? 1

  const program = programs.find((p) => p.id === programId)

  const body = { name, programId, level, termId: termId ?? null }
  const [created, setCreated] = useState<Section | null>(null)
  const save = useApiMutation(
    () => (section ? api.put<Section>(`/api/sections/${section.id}`, body) : api.post<Section>(`/api/academic-years/${yearId}/sections`, body)),
    [keys.sections(yearId)],
    undefined,
    { successMessage: section ? `${name} updated` : `${name} added` },
  )
  // Close straight away, unless some higher Level couldn't receive its linked copy — then say so first.
  const onSaved = (saved: Section) => ((saved.skippedLevels?.length ?? 0) > 0 ? setCreated(saved) : onClose())

  const path = [program?.name, levelLabel(level)].filter(Boolean).join(' → ')

  return (
    <Modal
      title={section ? `Edit Department: ${section.name}` : 'Add Department'}
      subtitle={`${yearLabel} → ${path}`}
      onClose={onClose}
      footer={<>
        {created ? (
          <button className="btn btn-primary" onClick={onClose}>Done</button>
        ) : (<>
          <button className="btn" onClick={onClose}>Cancel</button>
          <button className="btn btn-primary" disabled={!name.trim() || save.isPending} onClick={() => save.mutate(undefined, { onSuccess: onSaved })}>Save</button>
        </>)}
      </>}
    >
      <ErrorNotice error={save.error} />
      {created ? (
        <div className="stack-sm">
          <p>
            <strong>{created.name}</strong> was created at {levelLabel(created.level)}
            {(created.alsoCreatedAtLevels?.length ?? 0) > 0 && <> and at {created.alsoCreatedAtLevels!.map((l) => levelLabel(l)).join(', ')}</>}.
          </p>
          <p className="muted small">
            It was <strong>not</strong> added at {created.skippedLevels!.map((l) => levelLabel(l)).join(', ')} because that level already holds groups directly.
            Move or edit those groups, then add the department there.
          </p>
        </div>
      ) : (
        <Field
          label="Department name"
          hint={section
            ? section.level === NEWCOMERS_LEVEL
              ? 'Spring only — stays in Newcomers.'
              : 'Renaming also renames this department at the other levels it exists in.'
            : level === NEWCOMERS_LEVEL
              ? 'Spring only — created in Newcomers only and not copied to Levels 1–4.'
              : level < 4
                ? `Created at Level ${level} and every higher level. Renaming it later renames all of them.`
                : 'For example “Department A” or “Department B”.'}
        >
          <input className="input" autoFocus value={name} onChange={(e) => setName(e.target.value)} placeholder="e.g. Department A" />
        </Field>
      )}
    </Modal>
  )
}

/** Editing is the only thing this dialog does now — every creation path (quick-add inside a Department/Level,
 *  "Add program") is a one-click action elsewhere that never opens a dialog. */
function GroupDialog({ yearId, termId, isSpring, yearLabel, programs, sections, group, onClose }: {
  yearId: number
  termId?: number
  isSpring: boolean
  yearLabel: string
  programs: Program[]
  sections: Section[]
  group: Group
  onClose: () => void
}) {
  const initialSection = sections.find((s) => s.id === group.sectionId)

  const [name, setName] = useState(group.name)
  const [programId, setProgramId] = useState<number | null>(initialSection?.programId ?? null)
  const [level, setLevel] = useState<number | null>(initialSection?.level ?? null)
  const [sectionId, setSectionId] = useState<number | null>(group.sectionId)
  const [specializationId, setSpecializationId] = useState<number | null>(group.specializationId)
  const [studentCount, setStudentCount] = useState<string>(group.studentCount?.toString() ?? '')
  const [isArchived, setIsArchived] = useState(group.isArchived)

  const program = programs.find((p) => p.id === programId)
  // Only the chosen department's own specializations that have started by its Level (plus the group's current one).
  const specializations = useMemo(() => {
    const offered = specializationsForDepartment(
      program?.specializations.filter((s) => s.isActive) ?? [], sections, sections.find((s) => s.id === sectionId),
    )
    const current = program?.specializations.find((s) => s.id === specializationId)
    return current && !offered.some((s) => s.id === current.id) ? [...offered, current] : offered
  }, [program, sections, sectionId, specializationId])

  // A Group can only reach a Program/Level through a Section — there is no direct placement any more.
  const availableSections = useMemo(
    () => sections.filter((s) => s.programId === programId && s.level === level),
    [sections, programId, level],
  )

  const body = {
    name,
    sectionId,
    specializationId: sectionId ? specializationId : null,
    studentCount: studentCount.trim() ? Number(studentCount) : null,
    isArchived,
    termId: termId ?? null,
  }

  const save = useApiMutation(
    () => api.put(`/api/groups/${group.id}`, body),
    [keys.groups(yearId), keys.sections(yearId)],
    undefined,
    { successMessage: `${name} updated` },
  )

  const sectionName = availableSections.find((s) => s.id === sectionId)?.name ?? group.sectionName
  const path = [
    program?.name,
    level !== null ? levelLabel(level) : null,
    sectionName ? `Department: ${sectionName}` : null,
    specializationId !== null ? specializationPath(program!.specializations, specializationId) : null,
  ].filter(Boolean).join(' → ')

  return (
    <Modal
      title={`Edit ${group.name}`}
      subtitle={`${yearLabel}${path ? ` → ${path}` : ' → Unassigned'}`}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!name.trim() || (!!programId && !sectionId) || save.isPending} onClick={() => save.mutate(undefined, { onSuccess: onClose })}>Save</button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <Field label="Group name" hint="For example “Group A”. The same name can exist in other programs and years.">
        <input className="input" autoFocus value={name} onChange={(e) => setName(e.target.value)} />
      </Field>
      <div className="form-grid">
        <Field label="Program (optional)">
          <select className="select" value={programId ?? ''} onChange={(e) => { setProgramId(e.target.value ? Number(e.target.value) : null); setLevel(null); setSectionId(null); setSpecializationId(null) }}>
            <option value="">Not set</option>
            {programs.filter((p) => p.isActive || p.id === programId).map((p) => <option key={p.id} value={p.id}>{p.name}</option>)}
          </select>
        </Field>
        <Field label="Level" hint={!programId ? 'Choose a program first' : level === NEWCOMERS_LEVEL ? 'Spring term only' : undefined}>
          <Segmented
            disabled={!programId}
            options={[{ value: -1, label: '—' }, ...(isSpring ? ALL_LEVELS : LEVELS).map((l) => ({ value: l, label: l === NEWCOMERS_LEVEL ? 'NC' : levelShortLabel(l) }))]}
            value={level ?? -1}
            onChange={(v) => { setLevel(v === -1 ? null : v); setSectionId(null); setSpecializationId(null) }}
          />
        </Field>
        <Field label="Department" hint={programId && level !== null && availableSections.length === 0 ? 'No departments yet at this Level — create one first' : 'A Department is required to place a group'}>
          <select
            className="select"
            value={sectionId ?? ''}
            disabled={!programId || level === null || availableSections.length === 0}
            onChange={(e) => { setSectionId(e.target.value ? Number(e.target.value) : null); setSpecializationId(null) }}
          >
            <option value="">Choose a department…</option>
            {availableSections.map((s) => <option key={s.id} value={s.id}>{s.name}</option>)}
          </select>
        </Field>
        <Field label="Specialization (optional)">
          <select className="select" value={specializationId ?? ''} disabled={!sectionId || specializations.length === 0}
            onChange={(e) => setSpecializationId(e.target.value ? Number(e.target.value) : null)}>
            <option value="">None</option>
            {specializations.map((s) => <option key={s.id} value={s.id}>{specializationPath(program!.specializations, s.id)}</option>)}
          </select>
        </Field>
        <Field label="Student count (optional)" hint="Only needed to check lab/section splits.">
          <input className="input" type="number" min={1} value={studentCount} onChange={(e) => setStudentCount(e.target.value)} />
        </Field>
      </div>
      <Field label="Status" hint="Archived groups are hidden from new scheduling; their past sessions are kept.">
        <Segmented options={[{ value: 'active', label: 'Active' }, { value: 'archived', label: 'Archived' }]}
          value={isArchived ? 'archived' : 'active'} onChange={(v) => setIsArchived(v === 'archived')} />
      </Field>
      {group.sessionCount > 0 && <p className="faint">On the timetable in {group.sessionCount} session(s), so it can be archived but not deleted.</p>}
    </Modal>
  )
}
