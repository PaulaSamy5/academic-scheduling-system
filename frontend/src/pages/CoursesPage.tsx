import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useQuery, useQueryClient } from '@tanstack/react-query'
import { StopCircle, Trash2, BookOpen, CalendarDays, ChevronDown, ChevronRight, ChevronUp, Clock, Info, Download, FileSpreadsheet, Copy, Library, ListFilter, Pencil, Plus, Search, Star, Users, UploadCloud, X, XCircle, AlertTriangle, Check, CheckCircle2 } from 'lucide-react'
import { Link } from 'react-router-dom'
import { api, errorMessage } from '../api/client'
import { courseAvailability, describeAudience, type AudienceScope } from '../api/audienceRules'
import { keys, useApiMutation, useCourses, useOfferings, usePrograms, useSections, useYearStaff } from '../api/hooks'
import { COMPONENT_LABEL, NEWCOMERS_LEVEL, levelLabel, levelShortLabel, levelsForTerm, minutesFor, typesOffered, type Audience, type ComponentImpact, type Course, type CourseImportResult, type Offering, type Program, type Section, type SessionType, type Term, type TermType } from '../api/types'
import { specializationsForDepartment } from '../api/specializationScope'
import { EmptyState, ErrorNotice, Field, Modal, SkeletonCards, Spinner, StatusToggle } from '../components/ui'
import { ComponentBadges, ComponentPicker } from '../components/TeachingComponents'
import { useToast } from '../components/toast'
import { useTermSelection } from '../state/TermContext'
import { intParam, useUrlParams } from '../state/useUrlParams'
import SetupOfferingModal from './SetupOfferingModal'
import CourseDeleteDialog from './CourseDeleteDialog'
import CourseStaffDialog from './courseStaff/CourseStaffDialog'
import CopyAssignmentsDialog from './courseStaff/CopyAssignmentsDialog'
import StaffSummary from './courseStaff/StaffSummary'
import { ReuseStaffBanner } from './courseStaff/ReuseStaffDialog'
import './stop-offering.css'
import './courses.css'

export default function CoursesPage() {
  const { params, update } = useUrlParams()
  const tab: 'term' | 'catalogue' = params.get('view') === 'catalogue' ? 'catalogue' : 'term'
  const setTab = (next: 'term' | 'catalogue') => update({ view: next === 'catalogue' ? 'catalogue' : null })
  const { term } = useTermSelection()
  const { data: catalogue = [] } = useCourses()
  const { data: termOfferings = [] } = useOfferings(term?.id)

  const tabs: { value: 'term' | 'catalogue'; label: string; icon: ReactNode; count: number }[] = [
    { value: 'term', label: term ? `Offered in ${term.label}` : 'Offered this term', icon: <CalendarDays size={15} />, count: termOfferings.length },
    { value: 'catalogue', label: 'Course catalogue', icon: <Library size={15} />, count: catalogue.length },
  ]

  return (
    <div className="page cp-page">
      <header className="cp-header">
        <div className="cp-title">
          <span className="cp-title-icon" aria-hidden="true"><BookOpen size={20} /></span>
          <div>
            <h1>Courses &amp; teaching</h1>
            {/* The two tabs answer different questions, so the line under the title follows the one you are on. */}
            <p>
              {tab === 'term'
                ? (term ? `The courses running in ${term.label}: who takes each one and who teaches it.` : 'Choose which catalogue courses run this term, who takes them and who teaches them.')
                : 'Every course the faculty can offer, kept once and reused every term. Set each course\'s teaching components here.'}
            </p>
          </div>
        </div>
        <div className="cp-tabs" role="tablist" aria-label="Courses view">
          {tabs.map((t) => (
            <button key={t.value} role="tab" aria-selected={tab === t.value} className={`cp-tab ${tab === t.value ? 'on' : ''}`} onClick={() => setTab(t.value)}>
              {t.icon}
              <span>{t.label}</span>
              <span className="cp-tab-count">{t.count}</span>
            </button>
          ))}
        </div>
      </header>
      {tab === 'term' ? <TermOfferings /> : <Catalogue />}
    </div>
  )
}

// ── Offered this term: Level → Program/Common → Department → Specialization → Courses ──

/**
 * Each step is `undefined` until chosen. `null` means "the whole thing": Common (programId), the whole program
 * (sectionId) or the whole department (specializationId).
 */
interface Nav {
  level: number
  programId?: number | null
  sectionId?: number | null
  specializationId?: number | null
}

/** Course search that ignores case, spaces and punctuation, so "acc201" and "ACC-201" both find "ACC 201". */
const squash = (text: string) => text.toLowerCase().replace(/[^a-z0-9؀-ۿ]+/g, '')
function matchesCourse(code: string, name: string, query: string) {
  const q = query.trim().toLowerCase()
  if (!q) return true
  return `${code} ${name}`.toLowerCase().includes(q) || squash(`${code}${name}`).includes(squash(q))
}

/**
 * Filter of the catalogue by teaching components. Every course has a Lecture, so the options are about what is added to it:
 * Labs only = a Lab and no Tutorial; Tutorials only = a Tutorial and no Lab; Both = both. They never overlap. It reads each
 * course's own configured components, nothing else.
 */
type ComponentFilter = 'all' | 'labs' | 'tutorials' | 'both'
const COMPONENT_FILTERS: { value: ComponentFilter; label: string; title: string }[] = [
  { value: 'all', label: 'All', title: 'All courses' },
  { value: 'labs', label: 'Labs only', title: 'Labs only: Lecture + Lab, no Tutorial / Section' },
  { value: 'tutorials', label: 'Tutorials only', title: 'Tutorials / Sections only: Lecture + Tutorial / Section, no Lab' },
  { value: 'both', label: 'Both', title: 'Both Labs and Tutorials: Lecture + Tutorial / Section + Lab' },
]
function matchesComponentFilter(course: Course, filter: ComponentFilter) {
  if (filter === 'all') return true
  const types = typesOffered(course)
  const lab = types.includes('Lab')
  const tutorial = types.includes('Tutorial')
  return filter === 'labs' ? lab && !tutorial : filter === 'tutorials' ? tutorial && !lab : lab && tutorial
}

function offeringIdsMatching(offerings: Offering[], match: (a: Audience) => boolean) {
  const ids = new Set<number>()
  for (const o of offerings) if (o.audiences.some(match)) ids.add(o.id)
  return ids
}

/** How many active catalogue courses could still be added to the audience (not already added, not overlapping). */
function availableCount(offerings: Offering[], courses: Course[], candidate: AudienceScope & { specializationId: number | null }) {
  return courses.filter((c) => c.isActive && courseAvailability(offerings, c.id, candidate).state === 'available').length
}

/** Where the user is in the Level → Program/Common → Department → Specialization drill-down, kept in the URL so refresh keeps it. */
function navFromParams(params: URLSearchParams, programs: Program[], termType?: TermType): Nav | null {
  const level = intParam(params, 'level')
  if (level === null || !levelsForTerm(termType).includes(level)) return null
  const pick = (name: string): number | null | undefined => {
    if (params.get(name) === 'all') return null
    const id = intParam(params, name)
    return id === null ? undefined : id
  }
  let programId: number | null | undefined = params.get('program') === 'common' ? null : intParam(params, 'program') ?? undefined
  // Once programs have loaded, ignore a program that no longer exists rather than showing an empty page.
  if (typeof programId === 'number' && programs.length > 0 && !programs.some((p) => p.id === programId)) programId = undefined
  if (programId === undefined) return { level }
  if (programId === null) return { level, programId }
  const sectionId = pick('dept')
  if (sectionId === undefined) return { level, programId }
  const specializationId = pick('spec')
  return specializationId === undefined ? { level, programId, sectionId } : { level, programId, sectionId, specializationId }
}

function navToParams(nav: Nav | null): Record<string, string | number | null> {
  const enc = (v: number | null | undefined) => (v === undefined ? null : v === null ? 'all' : v)
  if (nav === null) return { level: null, program: null, dept: null, spec: null }
  return {
    level: nav.level,
    program: nav.programId === undefined ? null : nav.programId === null ? 'common' : nav.programId,
    dept: nav.programId ? enc(nav.sectionId) : null,
    spec: nav.programId && nav.sectionId ? enc(nav.specializationId) : null,
  }
}

function TermOfferings() {
  const { term } = useTermSelection()
  const { data: offerings = [], isLoading, error } = useOfferings(term?.id)
  const { data: courses = [] } = useCourses()
  const { data: programs = [] } = usePrograms()
  const { data: sections = [] } = useSections(term?.academicYearId, term?.id)
  // The drill-down position and the open "Set up" dialog live in the URL, so F5 / a shared link restores them.
  const { params, update } = useUrlParams()
  // When switching terms, close any "Set up" dialog from the previous term and leave Newcomers if the new term isn't Spring.
  const prevTermId = useRef<number | undefined>(term?.id)
  useEffect(() => {
    if (prevTermId.current !== undefined && term?.id !== undefined && prevTermId.current !== term.id) {
      const next: Record<string, string | number | null> = { setup: null }
      if (term.type !== 'Spring' && intParam(params, 'level') === NEWCOMERS_LEVEL) {
        next.level = null; next.program = null; next.dept = null; next.spec = null
      }
      update(next, { replace: true })
    }
    prevTermId.current = term?.id
  }, [term?.id, term?.type]) // eslint-disable-line react-hooks/exhaustive-deps
  const nav = navFromParams(params, programs, term?.type)
  const setNav = (next: Nav | null) => update(navToParams(next))
  const setupId = intParam(params, 'setup')
  const setSetupId = (id: number | null) => update({ setup: id })
  const [query, setQuery] = useState('')

  if (!term) {
    return (
      <div className="card">
        <EmptyState icon={<BookOpen />} title="No term selected">
          Create an academic year and a term under Academic structure first.
        </EmptyState>
      </div>
    )
  }

  // After choosing a program: pick a department if that level has any, then a specialization if the department has any.
  const departmentsHere = nav && typeof nav.programId === 'number'
    ? sections.filter((s) => s.programId === nav.programId && s.level === nav.level)
    : []
  const needsDepartment = !!nav && departmentsHere.length > 0 && nav.sectionId === undefined
  const chosenDepartment = nav && typeof nav.sectionId === 'number' ? sections.find((s) => s.id === nav.sectionId) : undefined
  const chosenProgram = nav && typeof nav.programId === 'number' ? programs.find((p) => p.id === nav.programId) : undefined
  const needsSpecialization = !!nav && !!chosenDepartment && nav.specializationId === undefined
    && specializationsForDepartment(chosenProgram?.specializations.filter((s) => s.isActive) ?? [], sections, chosenDepartment).length > 0

  const setupOffering = offerings.find((o) => o.id === setupId) ?? null
  // Inside an audience the grid has its own "Find a course to add…" box, so the term-wide search steps aside there.
  const inCourseGrid = !!nav && nav.programId !== undefined && !needsDepartment && !needsSpecialization
  const q = query.trim().toLowerCase()
  const searching = q.length > 0 && !inCourseGrid

  return (
    <div className="stack">
      <div className="row" style={{ flexWrap: 'wrap', gap: 10 }}>
        {!inCourseGrid && (
          <label className="cp-search" style={{ flex: '1 1 260px', maxWidth: 380 }}>
            <Search size={16} aria-hidden="true" />
            <input
              id="offering-search"
              aria-label="Search all courses offered this term"
              placeholder="Search all courses offered this term…"
              value={query}
              onChange={(e) => setQuery(e.target.value)}
            />
            {query && <button type="button" className="cp-search-clear" aria-label="Clear search" onClick={() => setQuery('')}><X size={14} /></button>}
          </label>
        )}
        {!searching && nav && (
          <CourseBrowserBreadcrumb nav={nav} programs={programs} sections={sections} onNavigate={setNav} />
        )}
        <span className="spacer" />
        <span className="faint" style={{ whiteSpace: 'nowrap', alignSelf: 'center' }}>
          {offerings.length} course{offerings.length !== 1 ? 's' : ''} this term
        </span>
      </div>

      <ErrorNotice error={error} />

      {/* Offered only when an earlier term had staff this term's offerings lack; nothing is copied until it is confirmed. */}
      <ReuseStaffBanner term={term} />

      {isLoading ? (
        <SkeletonCards count={6} label="Loading courses for this term" />
      ) : searching ? (
        <SearchResults offerings={offerings} query={q} onSetup={setSetupId} />
      ) : nav === null ? (
        <div className="stack">
          {offerings.length === 0 && (
            <div className="card">
              <EmptyState icon={<BookOpen />} title={`No courses offered in ${term.label} yet`}>
                This term has no courses assigned yet. Choose a level below to add courses for {term.label}.
              </EmptyState>
            </div>
          )}
          <LevelGrid term={term} offerings={offerings} onOpen={(level) => setNav({ level })} />
        </div>
      ) : nav.programId === undefined ? (
        <ContextGrid nav={nav} offerings={offerings} courses={courses} programs={programs} onOpen={(programId) => setNav({ ...nav, programId })} />
      ) : needsDepartment ? (
        <DepartmentGrid nav={nav} offerings={offerings} courses={courses} programs={programs} sections={sections} onOpen={(sectionId) => setNav({ ...nav, sectionId })} />
      ) : needsSpecialization ? (
        <SpecializationGrid nav={nav} offerings={offerings} courses={courses} programs={programs} sections={sections} onOpen={(specializationId) => setNav({ ...nav, specializationId })} />
      ) : (
        <CourseGrid
          term={term}
          nav={{ level: nav.level, programId: nav.programId, sectionId: nav.sectionId ?? null, specializationId: nav.specializationId ?? null }}
          offerings={offerings}
          courses={courses}
          programs={programs}
          sections={sections}
          onSetup={setSetupId}
        />
      )}

      {/* Set up modal — polished two-column redesign */}
      {setupOffering && (
        <SetupOfferingModal
          offering={setupOffering}
          term={term}
          onClose={() => setSetupId(null)}
        />
      )}
    </div>
  )
}

function CourseBrowserBreadcrumb({ nav, programs, sections, onNavigate }: { nav: Nav; programs: Program[]; sections: Section[]; onNavigate: (nav: Nav | null) => void }) {
  const program = nav.programId ? programs.find((p) => p.id === nav.programId) : null
  const department = nav.sectionId ? sections.find((s) => s.id === nav.sectionId) : undefined
  const specialization = program?.specializations.find((s) => s.id === nav.specializationId)

  const crumbs: { label: string; onClick?: () => void }[] = [
    { label: 'Courses & teaching', onClick: () => onNavigate(null) },
    { label: levelLabel(nav.level), onClick: () => onNavigate({ level: nav.level }) },
  ]
  if (nav.programId !== undefined) {
    crumbs.push({
      label: nav.programId === null ? 'Common' : program?.name ?? '…',
      onClick: nav.sectionId === undefined ? undefined : () => onNavigate({ level: nav.level, programId: nav.programId }),
    })
  }
  if (nav.programId && nav.sectionId !== undefined) {
    crumbs.push({
      label: nav.sectionId === null ? `Whole ${program?.name ?? 'program'}` : department?.name ?? '…',
      onClick: nav.specializationId === undefined ? undefined : () => onNavigate({ level: nav.level, programId: nav.programId, sectionId: nav.sectionId }),
    })
  }
  if (nav.sectionId && nav.specializationId !== undefined) {
    crumbs.push({ label: nav.specializationId === null ? `Whole ${department?.name ?? 'department'}` : specialization?.name ?? '…' })
  }

  return (
    <nav className="breadcrumb" aria-label="Breadcrumb">
      {crumbs.map((c, i) => (
        <span key={i} className="row" style={{ gap: 4 }}>
          {i > 0 && <ChevronRight size={13} className="faint" />}
          {c.onClick ? <button className="breadcrumb-link" onClick={c.onClick}>{c.label}</button> : <strong style={{ fontSize: 13 }}>{c.label}</strong>}
        </span>
      ))}
    </nav>
  )
}

function LevelGrid({ term, offerings, onOpen }: { term: Term; offerings: Offering[]; onOpen: (level: number) => void }) {
  const levels = levelsForTerm(term.type)
  return (
    <div className="browse-grid">
      {levels.map((level) => {
        const ids = offeringIdsMatching(offerings, (a) => a.level === level)
        const programIds = new Set(
          offerings.flatMap((o) => o.audiences.filter((a) => a.level === level && a.programId !== null).map((a) => a.programId as number)),
        )
        return (
          <button key={level} className="browse-card" onClick={() => onOpen(level)}>
            <span className="browse-card-title">
              {levelLabel(level)}
              {level === NEWCOMERS_LEVEL && <span className="newcomers-badge" style={{ marginLeft: 8, verticalAlign: 'middle' }}>Spring only</span>}
            </span>
            <span className="browse-card-meta">
              {ids.size} course{ids.size !== 1 ? 's' : ''} · {programIds.size} program{programIds.size !== 1 ? 's' : ''}
            </span>
            <span className="browse-card-action">Open <ChevronRight size={14} /></span>
          </button>
        )
      })}
    </div>
  )
}

function ContextGrid({ nav, offerings, courses, programs, onOpen }: {
  nav: Nav
  offerings: Offering[]
  courses: Course[]
  programs: Program[]
  onOpen: (programId: number | null) => void
}) {
  const commonIds = offeringIdsMatching(offerings, (a) => a.level === nav.level && a.programId === null)
  const active = programs.filter((p) => p.isActive)

  if (active.length === 0 && commonIds.size === 0) {
    return (
      <div className="card">
        <EmptyState icon={<BookOpen />} title="No programs yet">
          Add a program under Academic structure, or offer a course common to every program at this level.
        </EmptyState>
      </div>
    )
  }

  return (
    <div className="browse-grid">
      <button className="browse-card browse-card-common" onClick={() => onOpen(null)}>
        <span className="browse-card-title">Common / General</span>
        <span className="browse-card-meta">
          {commonIds.size} offered · {availableCount(offerings, courses, { programId: null, level: nav.level, sectionId: null, specializationId: null })} available · every program at this level
        </span>
        <span className="browse-card-action">Open <ChevronRight size={14} /></span>
      </button>
      {active.map((p) => {
        const ids = offeringIdsMatching(offerings, (a) => a.level === nav.level && a.programId === p.id)
        return (
          <button key={p.id} className="browse-card" onClick={() => onOpen(p.id)}>
            <span className="browse-card-title">{p.name}</span>
            <span className="browse-card-meta">
              {ids.size} offered · {availableCount(offerings, courses, { programId: p.id, level: nav.level, sectionId: null, specializationId: null })} available
            </span>
            <span className="browse-card-action">Open <ChevronRight size={14} /></span>
          </button>
        )
      })}
    </div>
  )
}

function DepartmentGrid({ nav, offerings, courses, programs, sections, onOpen }: {
  nav: Nav
  offerings: Offering[]
  courses: Course[]
  programs: Program[]
  sections: Section[]
  onOpen: (sectionId: number | null) => void
}) {
  const program = programs.find((p) => p.id === nav.programId)
  if (!program) return null
  const departments = sections.filter((s) => s.programId === program.id && s.level === nav.level)
  const wholeIds = offeringIdsMatching(offerings, (a) => a.level === nav.level && a.programId === program.id && a.sectionId === null)

  return (
    <div className="browse-grid">
      <button className="browse-card browse-card-common" onClick={() => onOpen(null)}>
        <span className="browse-card-title">Whole {program.name}</span>
        <span className="browse-card-meta">
          {wholeIds.size} offered · {availableCount(offerings, courses, { programId: program.id, level: nav.level, sectionId: null, specializationId: null })} available · every department
        </span>
        <span className="browse-card-action">Open <ChevronRight size={14} /></span>
      </button>
      {departments.map((d) => {
        const ids = offeringIdsMatching(offerings, (a) => a.level === nav.level && a.programId === program.id && a.sectionId === d.id)
        return (
          <button key={d.id} className="browse-card" onClick={() => onOpen(d.id)}>
            <span className="browse-card-title">{d.name}</span>
            <span className="browse-card-meta">
              {ids.size} offered · {availableCount(offerings, courses, { programId: program.id, level: nav.level, sectionId: d.id, specializationId: null })} available
            </span>
            <span className="browse-card-action">Open <ChevronRight size={14} /></span>
          </button>
        )
      })}
    </div>
  )
}

function SpecializationGrid({ nav, offerings, courses, programs, sections, onOpen }: {
  nav: Nav
  offerings: Offering[]
  courses: Course[]
  programs: Program[]
  sections: Section[]
  onOpen: (specializationId: number | null) => void
}) {
  const program = programs.find((p) => p.id === nav.programId)
  const department = sections.find((s) => s.id === nav.sectionId)
  if (!program || !department) return null
  const specializations = specializationsForDepartment(program.specializations.filter((s) => s.isActive), sections, department)
  const wholeIds = offeringIdsMatching(offerings, (a) => a.level === nav.level && a.sectionId === department.id && a.specializationId === null)

  return (
    <div className="browse-grid">
      <button className="browse-card browse-card-common" onClick={() => onOpen(null)}>
        <span className="browse-card-title">Whole {department.name}</span>
        <span className="browse-card-meta">
          {wholeIds.size} offered · {availableCount(offerings, courses, { programId: program.id, level: nav.level, sectionId: department.id, specializationId: null })} available
        </span>
        <span className="browse-card-action">Open <ChevronRight size={14} /></span>
      </button>
      {specializations.map((s) => {
        const ids = offeringIdsMatching(offerings, (a) => a.level === nav.level && a.sectionId === department.id && a.specializationId === s.id)
        return (
          <button key={s.id} className="browse-card" onClick={() => onOpen(s.id)}>
            <span className="browse-card-title">{s.name}</span>
            <span className="browse-card-meta">
              {ids.size} offered · {availableCount(offerings, courses, { programId: program.id, level: nav.level, sectionId: department.id, specializationId: s.id })} available
            </span>
            <span className="browse-card-action">Open <ChevronRight size={14} /></span>
          </button>
        )
      })}
    </div>
  )
}

/** Same action as "Stop offering" in the Set up dialog: removes the course's offering for this term. The backend
 *  refuses while any of its sessions are on the timetable, and the reason is shown here. */
function StopOfferingDialog({ offering, term, onClose }: { offering: Offering; term: Term; onClose: () => void }) {
  const remove = useApiMutation(() => api.del(`/api/offerings/${offering.id}`), [keys.offerings(term.id)], undefined, {
    successMessage: `${offering.courseCode} stopped for ${term.label}`,
  })
  const { lecture, tutorial, lab } = offering.scheduledSessions
  const sessions = lecture + tutorial + lab
  const audiences = offering.audiences.map(describeAudience)
  const cancelRef = useRef<HTMLButtonElement>(null)

  useEffect(() => {
    cancelRef.current?.focus()
    const onKey = (e: KeyboardEvent) => { if (e.key === 'Escape' && !remove.isPending) onClose() }
    document.addEventListener('keydown', onKey)
    return () => document.removeEventListener('keydown', onKey)
  }, [onClose, remove.isPending])

  return (
    <div className="sod-overlay">
      <div className="sod-panel" role="alertdialog" aria-modal="true" aria-labelledby="sod-title">
        <div className="sod-head">
          <div className="sod-icon"><StopCircle size={22} /></div>
          <div style={{ minWidth: 0 }}>
            <h2 className="sod-title" id="sod-title">Stop offering <strong>{offering.courseCode}</strong>?</h2>
            <p className="sod-sub">{offering.courseName}<span className="sod-term">{term.label}</span></p>
          </div>
          <button className="sod-close" aria-label="Close" onClick={onClose} disabled={remove.isPending}><X size={15} /></button>
        </div>

        <div className="sod-body">
          <div>
            <div className="sod-label">This will remove</div>
            <div className="sod-stats">
              <div className={`sod-stat ${audiences.length ? 'has-impact' : ''}`}><b>{audiences.length}</b><span>audience{audiences.length !== 1 ? 's' : ''}</span></div>
              <div className={`sod-stat ${offering.staff.length ? 'has-impact' : ''}`}><b>{offering.staff.length}</b><span>staff assignment{offering.staff.length !== 1 ? 's' : ''}</span></div>
              <div className={`sod-stat ${sessions ? 'warn' : ''}`}><b>{sessions}</b><span>scheduled session{sessions !== 1 ? 's' : ''}</span></div>
            </div>
          </div>

          {audiences.length > 0 && (
            <div>
              <div className="sod-label">Currently offered to</div>
              <div className="sod-chips">
                {audiences.map((a, i) => <span key={i} className="sod-chip">{a}</span>)}
              </div>
            </div>
          )}

          {sessions > 0 ? (
            <div className="sod-warn">
              <AlertTriangle size={15} />
              <span>
                This course has sessions on the timetable, so stopping it will be <strong>refused</strong>. Remove those sessions first.
              </span>
            </div>
          ) : (
            <div className="sod-note">
              <Info size={15} />
              <span>
                It stops for <strong>every program and level</strong> it is offered to, not just the one you are browsing.
                The course stays in the catalogue and can be offered again later.
              </span>
            </div>
          )}

          {remove.error != null && (
            <div className="sod-error" role="alert"><AlertTriangle size={15} /><span>{errorMessage(remove.error)}</span></div>
          )}
        </div>

        <div className="sod-foot">
          <button ref={cancelRef} className="sod-btn" onClick={onClose} disabled={remove.isPending}>Cancel</button>
          <button
            className="sod-btn sod-btn-danger"
            disabled={remove.isPending}
            onClick={() => remove.mutate(undefined, { onSuccess: onClose })}
          >
            <StopCircle size={15} /> {remove.isPending ? 'Stopping…' : 'Stop offering'}
          </button>
        </div>
      </div>
    </div>
  )
}

function CourseGrid({ term, nav, offerings, courses, programs, sections, onSetup }: {
  term: Term
  nav: { level: number; programId: number | null; sectionId: number | null; specializationId: number | null }
  offerings: Offering[]
  courses: Course[]
  programs: Program[]
  sections: Section[]
  onSetup: (offeringId: number) => void
}) {
  const [query, setQuery] = useState('')
  const [stopping, setStopping] = useState<Offering | null>(null)
  const add = useApiMutation(
    (courseId: number) => api.post<Offering>(`/api/terms/${term.id}/offerings`, {
      courseId, programId: nav.programId, sectionId: nav.sectionId, specializationId: nav.specializationId, level: nav.level,
    }),
    [keys.offerings(term.id)],
    undefined,
    { successMessage: (o) => `${o.courseCode} offered for ${term.label}` },
  )

  const list = courses
    .filter((c) => c.isActive)
    .filter((c) => matchesCourse(c.code, c.name, query))

  // Three groups for the selected audience. Search narrows all of them; overlap rules decide which group a course is in.
  const entries = list.map((course) => ({
    course,
    existing: offerings.find((o) => o.courseId === course.id),
    availability: courseAvailability(offerings, course.id, {
      programId: nav.programId, level: nav.level, sectionId: nav.sectionId, specializationId: nav.specializationId,
    }),
  }))
  const offered = entries.filter((e) => e.availability.state === 'added')
  const addable = entries.filter((e) => e.availability.state === 'available')
  const unavailable = entries.filter((e) => e.availability.state === 'blocked')
  const searching = query.trim().length > 0

  const program = nav.programId ? programs.find((p) => p.id === nav.programId) : null
  const department = nav.sectionId !== null ? sections.find((s) => s.id === nav.sectionId) : undefined
  const specialization = program?.specializations.find((s) => s.id === nav.specializationId)
  const contextLabel = [
    nav.programId === null ? 'Common' : program?.name,
    nav.programId !== null && nav.sectionId === null ? 'whole program' : department?.name,
    nav.sectionId !== null && nav.specializationId === null ? 'whole department' : specialization?.name,
  ].filter(Boolean).join(' · ')

  return (
    <div className="stack">
      <div className="row">
        <label className="cp-search" style={{ flex: '1 1 260px', maxWidth: 380 }}>
          <Search size={16} aria-hidden="true" />
          <input aria-label="Find a course to add" placeholder="Find a course to add…" value={query} onChange={(e) => setQuery(e.target.value)} />
          {query && <button type="button" className="cp-search-clear" aria-label="Clear search" onClick={() => setQuery('')}><X size={14} /></button>}
        </label>
        <span className="spacer" />
        <span className="faint" style={{ whiteSpace: 'nowrap' }}>Adding to: {contextLabel}</span>
      </div>
      <ErrorNotice error={add.error} />
      {stopping && <StopOfferingDialog offering={stopping} term={term} onClose={() => setStopping(null)} />}
      {list.length === 0 ? (
        <div className="card">
          <EmptyState icon={<BookOpen />} title="No matching courses">Add courses on the Course catalogue tab.</EmptyState>
        </div>
      ) : (
        <>
          {(offered.length > 0 || !searching) && (
            <CourseSection
              tone="offered"
              icon={<CheckCircle2 size={16} />}
              title="Already offered"
              count={offered.length}
              hint={`Assigned to ${contextLabel}`}
              empty="Nothing is offered to this audience yet. Add a course from below."
            >
              {offered.map(({ course, existing }) => (
                <div key={course.id} className="offering-card offering-card-offered">
                  <div className="offering-card-top">
                    <span className="offering-code">{course.code}</span>
                    <span className="badge badge-ok"><Check size={11} /> Offered</span>
                  </div>
                  <p className="offering-name">{course.name}</p>
                  <ComponentBadges components={course.components} compact />
                  <div className="offering-card-actions">
                    <button className="btn btn-sm btn-danger" title={`Stop offering ${course.code} this term`} onClick={() => setStopping(existing!)}>
                      <XCircle size={12} /> Stop
                    </button>
                    <button className="btn btn-sm" onClick={() => onSetup(existing!.id)}>Set up</button>
                  </div>
                </div>
              ))}
            </CourseSection>
          )}

          {(addable.length > 0 || !searching) && (
            <CourseSection
              tone="available"
              icon={<Plus size={16} />}
              title="Available to add"
              count={addable.length}
              hint="Can be added to this audience"
              empty="Every active course is already offered here or can't be added."
            >
              {addable.map(({ course }) => (
                <div key={course.id} className="offering-card">
                  <div className="offering-card-top">
                    <span className="offering-code">{course.code}</span>
                  </div>
                  <p className="offering-name">{course.name}</p>
                  <ComponentBadges components={course.components} compact />
                  <div className="offering-card-actions">
                    <button className="btn btn-sm btn-primary" disabled={add.isPending} onClick={() => add.mutate(course.id)}>
                      <Plus size={12} /> Add
                    </button>
                  </div>
                </div>
              ))}
            </CourseSection>
          )}

          {unavailable.length > 0 && (
            <CourseSection
              tone="blocked"
              icon={<Info size={16} />}
              title="Can't be added here"
              count={unavailable.length}
              hint="Already assigned to an overlapping audience"
              empty=""
            >
              {unavailable.map(({ course, availability }) => {
                const reason = availability.state === 'blocked' ? availability.reason : ''
                return (
                  <div key={course.id} className="offering-card offering-card-unavailable" title={reason}>
                    <div className="offering-card-top">
                      <span className="offering-code">{course.code}</span>
                    </div>
                    <p className="offering-name">{course.name}</p>
                  <ComponentBadges components={course.components} compact />
                    <p className="offering-unavailable-note"><Info size={12} /> {reason}</p>
                    <div className="offering-card-actions">
                      <button className="btn btn-sm btn-primary" disabled title={reason}><Plus size={12} /> Add</button>
                    </div>
                  </div>
                )
              })}
            </CourseSection>
          )}
        </>
      )}
    </div>
  )
}

/** One titled group of course cards: "Already offered" is highlighted, the others stay quieter. */
function CourseSection({ tone, icon, title, count, hint, empty, children }: {
  tone: 'offered' | 'available' | 'blocked'
  icon: ReactNode
  title: string
  count: number
  hint: string
  empty: string
  children: ReactNode
}) {
  return (
    <section className={`course-section course-section-${tone}`} aria-label={title}>
      <header className="course-section-head">
        <span className="course-section-icon">{icon}</span>
        <h3>{title}</h3>
        <span className="course-section-count">{count}</span>
        <span className="course-section-hint">{hint}</span>
      </header>
      {count === 0 ? <p className="course-section-empty">{empty}</p> : <div className="offering-grid">{children}</div>}
    </section>
  )
}

function SearchResults({ offerings, query, onSetup }: { offerings: Offering[]; query: string; onSetup: (id: number) => void }) {
  const filtered = offerings.filter((o) => matchesCourse(o.courseCode, o.courseName, query))
  if (offerings.length === 0) {
    return (
      <div className="card">
        <EmptyState icon={<BookOpen />} title="No courses offered yet">
          Browse by Level to pick courses from the catalogue and schedule them this term.
        </EmptyState>
      </div>
    )
  }
  if (filtered.length === 0) return <p className="faint">No offered course matches the search.</p>
  return (
    <div className="offering-grid">
      {filtered.map((o) => <OfferingCard key={o.id} offering={o} onSetup={() => onSetup(o.id)} />)}
    </div>
  )
}

// ── Offering card ─────────────────────────────────────────────────────────

function OfferingCard({ offering, onSetup }: { offering: Offering; onSetup: () => void }) {
  const primary = offering.staff.find((s) => s.isPrimaryDoctor)
  const { lecture, tutorial, lab } = offering.scheduledSessions
  const total = lecture + tutorial + lab

  const progressLabel = () => {
    const parts: string[] = []
    if (lecture > 0) parts.push(`${lecture} lecture${lecture !== 1 ? 's' : ''}`)
    if (tutorial > 0) parts.push(`${tutorial} tutorial${tutorial !== 1 ? 's' : ''}`)
    if (lab > 0) parts.push(`${lab} lab${lab !== 1 ? 's' : ''}`)
    return parts.join(' · ')
  }

  return (
    <div className="offering-card">
      {/* Code + progress */}
      <div className="offering-card-top">
        <span className="offering-code">{offering.courseCode}</span>
        <span className={`progress-pill ${total === 0 ? 'progress-pill-none' : 'progress-pill-active'}`}>
          {total === 0 ? 'Not started' : progressLabel()}
        </span>
      </div>

      {/* Name */}
      <p className="offering-name">{offering.courseName}</p>
      <ComponentBadges components={offering.components} compact />

      {/* Audience */}
      {offering.audiences.length > 0 && (
        <div className="offering-audiences">
          {offering.audiences.map((a) => (
            <span key={a.id} className="badge">
              {a.programName ?? 'Common'}
              {a.specializationName ? ` · ${a.specializationName}` : ''}
              {a.level !== null ? ` · ${levelShortLabel(a.level)}` : ''}
            </span>
          ))}
        </div>
      )}

      {/* Primary doctor */}
      <div className="offering-doctor">
        {primary ? (
          <>
            <Star size={11} style={{ color: 'var(--warn)', flexShrink: 0 }} />
            <span>{primary.fullName}</span>
            {!primary.isActive && <span className="badge badge-warn">Inactive</span>}
          </>
        ) : (
          <span className="faint">No doctor assigned</span>
        )}
      </div>

      {/* Actions */}
      <div className="offering-card-actions">
        <button id={`setup-offering-${offering.id}`} className="btn btn-sm" onClick={onSetup}>
          Set up
        </button>
        <Link
          id={`schedule-offering-${offering.id}`}
          to="/timetable"
          className="btn btn-sm btn-primary"
        >
          Schedule
        </Link>
      </div>
    </div>
  )
}


// ── Catalogue ────────────────────────────────────────────────────────────

function Catalogue() {
  const { data: courses = [], isLoading, error } = useCourses()
  // Staff are kept per academic year (R-STF-18): the table shows, and the dialogs edit, the year selected in the sidebar.
  const { year, years, term } = useTermSelection()
  const { data: yearStaff = [] } = useYearStaff(year?.id)
  const staffByCourse = useMemo(() => new Map(yearStaff.map((y) => [y.courseId, y])), [yearStaff])
  const [assigning, setAssigning] = useState<Course | null>(null)
  const [copying, setCopying] = useState(false)
  const [query, setQuery] = useState('')
  const [componentFilter, setComponentFilter] = useState<ComponentFilter>('all')
  const [durationFilter, setDurationFilter] = useState<'all' | number>('all')
  const [editing, setEditing] = useState<Course | 'new' | null>(null)
  const [showImport, setShowImport] = useState(false)
  const [deleting, setDeleting] = useState<Course | null>(null)

  const durationOptions = useMemo(() => {
    const periods = new Set<number>()
    for (const c of courses) {
      if (typeof c.lecturePeriods === 'number') periods.add(c.lecturePeriods)
    }
    if (periods.size <= 1) {
      periods.add(2)
      periods.add(3)
    }
    return Array.from(periods)
      .sort((a, b) => a - b)
      .map((p) => {
        const count = courses.filter((c) => (c.lecturePeriods ?? 2) === p).length
        return {
          periods: p,
          minutes: minutesFor(p),
          label: `${minutesFor(p)} min`,
          title: `${p} period${p > 1 ? 's' : ''} · ${minutesFor(p)} minutes (${count} course${count !== 1 ? 's' : ''})`,
          count,
        }
      })
  }, [courses])

  // Search and the filters work together: a course has to pass all active filters.
  const filtered = useMemo(
    () =>
      courses.filter(
        (c) =>
          matchesCourse(c.code, c.name, query) &&
          matchesComponentFilter(c, componentFilter) &&
          (durationFilter === 'all' || (c.lecturePeriods ?? 2) === durationFilter),
      ),
    [courses, query, componentFilter, durationFilter],
  )
  const searching = query.trim().length > 0
  const filtering = componentFilter !== 'all' || durationFilter !== 'all'

  return (
    <div className="stack">
      <div className="cp-toolbar">
        <label className="cp-search">
          <Search size={16} aria-hidden="true" />
          <input aria-label="Search courses" placeholder="Search by code or name" value={query} onChange={(e) => setQuery(e.target.value)} />
          {query && <button type="button" className="cp-search-clear" aria-label="Clear search" onClick={() => setQuery('')}><X size={14} /></button>}
        </label>
        <div className="cp-filter" role="group" aria-label="Filter by teaching components">
          <ListFilter size={15} aria-hidden="true" />
          {COMPONENT_FILTERS.map((f) => (
            <button
              key={f.value}
              type="button"
              className={componentFilter === f.value ? 'on' : ''}
              aria-pressed={componentFilter === f.value}
              aria-label={f.title}
              title={f.title}
              onClick={() => setComponentFilter(f.value)}
            >
              {f.label}
            </button>
          ))}
        </div>
        <div className="cp-filter cp-filter-duration" role="group" aria-label="Filter by lecture length">
          <Clock size={14} aria-hidden="true" />
          <button
            type="button"
            className={durationFilter === 'all' ? 'on' : ''}
            aria-pressed={durationFilter === 'all'}
            aria-label="All lecture durations"
            title="All lecture durations"
            onClick={() => setDurationFilter('all')}
          >
            All times
          </button>
          {durationOptions.map((opt) => (
            <button
              key={opt.periods}
              type="button"
              className={durationFilter === opt.periods ? 'on' : ''}
              aria-pressed={durationFilter === opt.periods}
              aria-label={opt.title}
              title={opt.title}
              onClick={() => setDurationFilter(opt.periods)}
            >
              {opt.label}
            </button>
          ))}
        </div>
        <span className="cp-count" aria-live="polite">
          {isLoading ? '' : searching || filtering ? `${filtered.length} of ${courses.length} courses` : `${courses.length} course${courses.length === 1 ? '' : 's'}`}
        </span>
        <span className="spacer" />
        <div className="cp-actions">
          {years.length > 1 && (
            <button
              type="button"
              className="cp-btn cp-btn-secondary"
              onClick={() => setCopying(true)}
              title="Copy every course's Doctors and TAs from one academic year to another"
            >
              <Copy size={15} />
              <span>Copy staff</span>
            </button>
          )}
          <button
            type="button"
            className="cp-btn cp-btn-secondary"
            onClick={() => setShowImport(true)}
          >
            <FileSpreadsheet size={15} />
            <span>Bulk import</span>
          </button>
          <button
            type="button"
            className="cp-btn cp-btn-primary"
            onClick={() => setEditing('new')}
          >
            <Plus size={16} strokeWidth={2.4} />
            <span>Add course</span>
          </button>
        </div>
      </div>
      <ErrorNotice error={error} />
      {isLoading ? <CatalogueSkeleton /> : filtered.length === 0 ? (
        <div className="cp-card">
          {courses.length === 0 ? (
            <EmptyState icon={<Library />} title="The catalogue is empty">
              Courses are added once and reused every semester. Add the first one, or import a spreadsheet.
              <div className="cp-empty-actions">
                <button className="btn btn-primary" onClick={() => setEditing('new')}><Plus size={16} /> Add course</button>
                <button className="btn" onClick={() => setShowImport(true)}><FileSpreadsheet size={16} /> Bulk import</button>
              </div>
            </EmptyState>
          ) : (
            <EmptyState icon={<Search />} title={searching ? `No course matches \u201c${query.trim()}\u201d${filtering ? ` with active filters` : ''}` : `No course matches the selected filters`}>
              {searching ? 'Try a code like ACC 201, or part of the name.' : 'Change or reset the filters to see courses.'}
              <div className="cp-empty-actions">
                {searching && <button className="btn" onClick={() => setQuery('')}>Clear search</button>}
                {componentFilter !== 'all' && <button className="btn" onClick={() => setComponentFilter('all')}>Show all components</button>}
                {durationFilter !== 'all' && <button className="btn" onClick={() => setDurationFilter('all')}>Show all durations</button>}
              </div>
            </EmptyState>
          )}
        </div>
      ) : (
        <div className="cp-card">
          <div className="cp-scroll">
            <table className="cp-table">
              <thead>
                <tr>
                  <th className="cp-col-course">Course</th>
                  <th className="cp-col-comp">Teaching components</th>
                  <th className="cp-col-staff">Teaching staff{year && <small className="cp-th-year">{year.label}</small>}</th>
                  <th className="cp-col-length">
                    <span className="cp-th-header-inner">
                      <Clock size={12} className="cp-th-icon" aria-hidden="true" />
                      <span>Lecture</span>
                    </span>
                  </th>
                  <th className="cp-col-status">Status</th>
                  <th className="cp-col-actions"><span className="cp-sr">Actions</span></th>
                </tr>
              </thead>
              <tbody>
                {filtered.map((c) => (
                  <tr key={c.id} className={c.isActive ? '' : 'inactive'}>
                    <td>
                      <div className="cp-course">
                        <span className="cp-code">
                          {c.code}
                          {!c.isActive && <span className="cp-status cp-status-off cp-inline-status">Inactive</span>}
                        </span>
                        <span className="cp-name" title={c.name}>{c.name}</span>
                      </div>
                    </td>
                    <td className="cp-col-comp"><ComponentBadges components={c.components} /></td>
                    <td className="cp-col-staff"><StaffSummary course={c} record={staffByCourse.get(c.id)} /></td>
                    <td className="cp-col-length">
                      <div
                        className="cp-lecture-badge"
                        title={`${c.lecturePeriods ?? 2} period${(c.lecturePeriods ?? 2) !== 1 ? 's' : ''} · ${minutesFor(c.lecturePeriods ?? 2)} minutes`}
                      >
                        <Clock size={12} className="cp-lecture-badge-icon" aria-hidden="true" />
                        <span className="cp-lecture-badge-min">{minutesFor(c.lecturePeriods ?? 2)} min</span>
                        <span className="cp-lecture-badge-periods">{c.lecturePeriods ?? 2}p</span>
                      </div>
                    </td>
                    <td className="cp-col-status">
                      {c.isActive ? <span className="cp-status cp-status-on">Active</span> : <span className="cp-status cp-status-off">Inactive</span>}
                    </td>
                    <td className="cp-col-actions">
                      <button className="cp-icon-btn" aria-label={`Assign staff for ${c.code}`} data-tip={`Assign staff${year ? ` · ${year.label}` : ''}`} onClick={() => setAssigning(c)}><Users size={15} /></button>
                      <button className="cp-icon-btn" aria-label={`Edit ${c.code}`} data-tip="Edit or deactivate" onClick={() => setEditing(c)}><Pencil size={15} /></button>
                      <button className="cp-icon-btn cp-icon-btn-danger" aria-label={`Delete ${c.code}`} data-tip="Delete permanently" onClick={() => setDeleting(c)}><Trash2 size={15} /></button>
                    </td>
                  </tr>
                ))}
              </tbody>
            </table>
          </div>
        </div>
      )}
      {deleting && <CourseDeleteDialog course={deleting} onClose={() => setDeleting(null)} />}
      {assigning && year && <CourseStaffDialog course={assigning} year={{ id: year.id, label: year.label }} term={term?.academicYearId === year.id ? term : undefined} record={staffByCourse.get(assigning.id)} onClose={() => setAssigning(null)} />}
      {copying && <CopyAssignmentsDialog years={years} defaultTargetId={year?.id} onClose={() => setCopying(false)} />}
      {editing && <CourseDialog course={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
      {showImport && <BulkImportModal onClose={() => setShowImport(false)} />}
    </div>
  )
}

/** Placeholder rows with the shape of the table, shown while the catalogue loads. */
function CatalogueSkeleton() {
  return (
    <div className="cp-card" role="status" aria-label="Loading courses">
      <div className="cp-skel-head" />
      {Array.from({ length: 8 }, (_, i) => (
        <div key={i} className="cp-skel-row">
          <span className="cp-skel" style={{ width: 70 + (i % 3) * 10 }} />
          <span className="cp-skel" style={{ width: `${30 + ((i * 7) % 25)}%` }} />
          <span className="cp-skel" style={{ width: 150 }} />
        </div>
      ))}
    </div>
  )
}

function LectureLengthPicker({
  value,
  onChange,
}: {
  value: number
  onChange: (n: number) => void
}) {
  const [showExtended, setShowExtended] = useState(value > 4)
  const primaryOptions = [
    { periods: 1, label: '1 Period', tag: null },
    { periods: 2, label: '2 Periods', tag: 'Standard' },
    { periods: 3, label: '3 Periods', tag: null },
    { periods: 4, label: '4 Periods', tag: null },
  ]
  const extendedOptions = [5, 6, 7]

  return (
    <div className="ll-picker" role="radiogroup" aria-label="Length of one lecture">
      <div className="ll-cards-grid">
        {primaryOptions.map((opt) => {
          const isSelected = value === opt.periods
          return (
            <button
              key={opt.periods}
              type="button"
              role="radio"
              aria-checked={isSelected}
              className={`ll-card ${isSelected ? 'on' : ''}`}
              onClick={() => onChange(opt.periods)}
            >
              <div className="ll-card-head">
                <span className="ll-card-title">{opt.label}</span>
                <span className="ll-card-radio">
                  {isSelected && <Check size={10} strokeWidth={3} />}
                </span>
              </div>
              <div className="ll-card-time">
                <Clock size={11} />
                <span>{opt.periods * 50} min</span>
              </div>
              <div className="ll-card-blocks" aria-hidden="true">
                {[1, 2, 3, 4].map((b) => (
                  <span
                    key={b}
                    className={`ll-block ${b <= opt.periods ? 'filled' : ''}`}
                  />
                ))}
              </div>
              {opt.tag && <span className="ll-card-tag">{opt.tag}</span>}
            </button>
          )
        })}
      </div>

      <div className="ll-extended-wrap">
        <button
          type="button"
          className="ll-extended-toggle"
          onClick={() => setShowExtended((prev) => !prev)}
        >
          {showExtended ? <ChevronUp size={13} /> : <ChevronDown size={13} />}
          <span>{showExtended ? 'Hide extended lengths' : 'More period options (5–7 periods)'}</span>
        </button>

        {showExtended && (
          <div className="ll-extended-chips">
            {extendedOptions.map((n) => {
              const isSelected = value === n
              return (
                <button
                  key={n}
                  type="button"
                  className={`ll-chip ${isSelected ? 'on' : ''}`}
                  onClick={() => onChange(n)}
                >
                  {n} periods · {n * 50} min
                </button>
              )
            })}
          </div>
        )}
      </div>

      <div className="ll-hint">
        <Info size={12} />
        <span>50 minutes per period. Labs are always 100 min (2 periods) and tutorials 50 min (1 period).</span>
      </div>
    </div>
  )
}

function CourseDialog({ course, onClose }: { course: Course | null; onClose: () => void }) {
  const [code, setCode] = useState(course?.code ?? '')
  const [name, setName] = useState(course?.name ?? '')
  const [isActive, setIsActive] = useState(course?.isActive ?? true)
  const [lecturePeriods, setLecturePeriods] = useState(course?.lecturePeriods ?? 2)
  // R-CRS-08: Lecture is always there. A new course starts with the Lecture only; the rest is chosen on purpose.
  const [components, setComponents] = useState<SessionType[]>(course ? typesOffered(course) : ['Lecture'])
  const [acknowledged, setAcknowledged] = useState(false)

  const before = course ? typesOffered(course) : []
  const chosen = typesOffered({ components: ['Lecture', ...components] })
  const removed = before.filter((t) => !chosen.includes(t))
  const added = course ? chosen.filter((t) => !before.includes(t)) : []
  const removedKey = removed.join(',')
  useEffect(() => { setAcknowledged(false) }, [removedKey])

  // Switching a component off is checked against the saved sessions first; nothing is deleted either way.
  const impact = useQuery({
    queryKey: ['course-components-impact', course?.id, chosen.join(',')],
    queryFn: () => api.get<ComponentImpact>(`/api/courses/${course!.id}/components-impact?${new URLSearchParams(chosen.map((t) => ['components', t] as [string, string]))}`),
    enabled: !!course && removed.length > 0,
  })
  const needsAck = removed.length > 0 && !!impact.data?.needsAcknowledgement
  const impactReady = removed.length === 0 || impact.isSuccess

  const save = useApiMutation(
    () => (course
      ? api.put(`/api/courses/${course.id}`, { code, name, isActive, lecturePeriods, components: chosen, acknowledgeExistingSessions: needsAck && acknowledged ? true : undefined })
      : api.post('/api/courses', { code, name, lecturePeriods, components: chosen })),
    [keys.courses, ['offerings'], ['timetable'], ['week'], ['check']],
    undefined,
    { successMessage: course ? `${code} updated` : `${code} added` },
  )
  const canSave = !!code.trim() && !!name.trim() && !save.isPending && impactReady && (!needsAck || acknowledged)

  return (
    <Modal
      className="cd-modal"
      title={
        <span className="cd-title">
          <span className="cd-title-icon" aria-hidden="true"><BookOpen size={18} /></span>
          <span className="cd-title-text">{course ? <>Edit <strong>{course.code}</strong></> : 'Add course'}</span>
        </span>
      }
      subtitle={course ? course.name : 'A catalogue course is added once and reused every term.'}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!canSave} onClick={() => save.mutate(undefined, { onSuccess: onClose })}>
          <Check size={15} aria-hidden="true" /> {save.isPending ? 'Saving…' : 'Save'}
        </button>
      </>}
    >
      <ErrorNotice error={save.error} />

      <section className="cd-section" aria-label="Course">
        <h3 className="cd-section-label">Course</h3>
        <div className="form-grid">
          <Field label="Course code" hint={`Like "COS 203". Spacing and letter case are fixed automatically.`}>
            <input className="input" autoFocus value={code} onChange={(e) => setCode(e.target.value)} />
          </Field>
          <Field label="Course name (English)"><input className="input" value={name} onChange={(e) => setName(e.target.value)} /></Field>
        </div>
      </section>

      <section className="cd-section" aria-label="Teaching components">
        <h3 className="cd-section-label">Teaching components</h3>
        <p className="cd-section-hint">What this course is taught as. Only these get cards in the timetable's To schedule list, in every term it is offered.</p>
        <ComponentPicker value={chosen} onChange={setComponents} lecturePeriods={lecturePeriods} />

      {added.length > 0 && (
        <div className="cp-note cp-note-info" role="status">
          <Info size={15} />
          <span>{added.map((t) => COMPONENT_LABEL[t]).join(' and ')} cards will appear in To schedule for every term this course is offered.</span>
        </div>
      )}
      {removed.length > 0 && impact.isLoading && <div className="cp-note cp-note-info" role="status"><Spinner /> <span>Checking the timetable for existing {removed.map((t) => COMPONENT_LABEL[t]).join(' / ')} sessions…</span></div>}
      {removed.length > 0 && impact.isError && <ErrorNotice error={impact.error} />}
      {removed.length > 0 && impact.data && !impact.data.needsAcknowledgement && (
        <div className="cp-note cp-note-info" role="status">
          <Info size={15} />
          <span>No {removed.map((t) => COMPONENT_LABEL[t]).join(' / ')} sessions are scheduled yet, so nothing on any timetable is affected. Their cards stop appearing in To schedule.</span>
        </div>
      )}
      {needsAck && impact.data && (
        <div className="cp-note cp-note-warn" role="alert">
          <AlertTriangle size={15} />
          <div>
            <strong>{impact.data.totalSessions} scheduled session{impact.data.totalSessions === 1 ? ' uses' : 's use'} what you are switching off</strong>
            <ul>
              {impact.data.items.map((i) => <li key={`${i.type}-${i.termId}`}>{i.sessions} {COMPONENT_LABEL[i.type]} session{i.sessions === 1 ? '' : 's'} in {i.termLabel}</li>)}
            </ul>
            <p>They stay on the timetable exactly as they are: nothing is deleted or moved. No new sessions of that type can be scheduled for this course, and no card is offered for it.</p>
            <label className="cp-ack">
              <input type="checkbox" checked={acknowledged} onChange={(e) => setAcknowledged(e.target.checked)} />
              <span>I understand, switch it off</span>
            </label>
          </div>
        </div>
      )}

      </section>

      <section className="cd-section" aria-label="Lecture length">
        <h3 className="cd-section-label">Lecture length</h3>
        <LectureLengthPicker value={lecturePeriods} onChange={setLecturePeriods} />
      </section>

      {course && (
        <section className="cd-section" aria-label="Status">
          <h3 className="cd-section-label">Status</h3>
          <div className="cd-status">
            <StatusToggle
              value={isActive}
              onChange={setIsActive}
              options={[
                { value: true, label: 'Active', color: 'active' },
                { value: false, label: 'Inactive', color: 'inactive' },
              ]}
              ariaLabel="Course status"
            />
            <span className="cd-section-hint">Inactive courses can't be offered in new terms. Past timetables keep them.</span>
          </div>
        </section>
      )}
    </Modal>
  )
}

function BulkImportModal({ onClose }: { onClose: () => void }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const [file, setFile] = useState<File | null>(null)
  const [isDragActive, setIsDragActive] = useState(false)
  const [isUploading, setIsUploading] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [result, setResult] = useState<CourseImportResult | null>(null)

  const handleDownloadTemplate = async () => {
    try {
      await api.downloadBlob('/api/courses/import-template', 'Course_Import_Template.xlsx')
    } catch (err) {
      setError(errorMessage(err))
    }
  }

  const handleUpload = async () => {
    if (!file || isUploading) return
    setIsUploading(true)
    setError(null)
    try {
      const res = await api.uploadFile<CourseImportResult>('/api/courses/import', file)
      setResult(res)
      queryClient.invalidateQueries({ queryKey: keys.courses })
      toast.success(`Import complete: ${res.importedCount} imported, ${res.skippedCount} skipped`)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setIsUploading(false)
    }
  }

  const handleFileChange = (e: React.ChangeEvent<HTMLInputElement>) => {
    if (e.target.files && e.target.files.length > 0) {
      setFile(e.target.files[0])
      setError(null)
    }
  }

  const handleDrop = (e: React.DragEvent) => {
    e.preventDefault()
    setIsDragActive(false)
    if (e.dataTransfer.files && e.dataTransfer.files.length > 0) {
      const f = e.dataTransfer.files[0]
      if (f.name.endsWith('.xlsx') || f.name.endsWith('.xls') || f.name.endsWith('.csv')) {
        setFile(f)
        setError(null)
      } else {
        setError('Please select an Excel (.xlsx) file.')
      }
    }
  }

  return (
    <Modal
      title={result ? 'Import completed' : 'Bulk import courses'}
      subtitle={result ? 'Summary of imported, skipped, and invalid course rows' : 'Upload courses at once using a clean Excel template.'}
      onClose={onClose}
      busy={isUploading}
      wide={!!result}
      footer={
        result ? (
          <button className="btn btn-primary" onClick={onClose}>Done</button>
        ) : (
          <>
            <button className="btn" onClick={onClose} disabled={isUploading}>Cancel</button>
            <button className="btn btn-primary" disabled={!file || isUploading} onClick={handleUpload}>
              {isUploading ? <><Spinner /> Importing...</> : 'Import courses'}
            </button>
          </>
        )
      }
    >
      {error && <ErrorNotice error={error} />}

      {!result ? (
        <div className="stack" style={{ gap: 16 }}>
          <div className="row" style={{ justifyContent: 'space-between', alignItems: 'center', background: 'var(--surface-2)', padding: '10px 14px', borderRadius: 'var(--radius-sm)' }}>
            <div>
              <div style={{ fontWeight: 600, fontSize: 13 }}>Need the file layout?</div>
              <div className="small muted">
                Download a pre-formatted Excel template. The optional <strong>Teaching Components</strong> column (for example <em>Lecture + Lab</em>) sets what each course is taught as; leave it blank for Lecture only.
              </div>
            </div>
            <button className="btn" onClick={handleDownloadTemplate} type="button">
              <Download size={15} /> Download template
            </button>
          </div>

          <div
            className={`upload-dropzone ${isDragActive ? 'drag-active' : ''}`}
            onDragOver={(e) => { e.preventDefault(); setIsDragActive(true) }}
            onDragLeave={() => setIsDragActive(false)}
            onDrop={handleDrop}
            onClick={() => document.getElementById('bulk-course-file-input')?.click()}
          >
            <input
              id="bulk-course-file-input"
              type="file"
              accept=".xlsx,.xls,.csv"
              onChange={handleFileChange}
            />
            <UploadCloud size={32} className="muted" />
            <div>
              <div style={{ fontWeight: 600, fontSize: 14 }}>Drag &amp; drop Excel file (.xlsx)</div>
              <div className="small muted" style={{ marginTop: 2 }}>or click to browse from computer</div>
            </div>
          </div>

          {file && (
            <div className="selected-file-banner">
              <div className="row" style={{ gap: 8, alignItems: 'center' }}>
                <FileSpreadsheet size={18} className="accent" />
                <div>
                  <strong>{file.name}</strong>
                  <span className="small muted" style={{ marginLeft: 8 }}>({(file.size / 1024).toFixed(1)} KB)</span>
                </div>
              </div>
              <button className="icon-btn" onClick={() => setFile(null)} aria-label="Remove selected file"><X size={16} /></button>
            </div>
          )}
        </div>
      ) : (
        <div className="stack" style={{ gap: 16 }}>
          <div className="import-summary-cards">
            <div className="import-stat-card imported">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}>
                <CheckCircle2 size={16} />
                <span className="lbl">Imported</span>
              </div>
              <div className="val">{result.importedCount}</div>
            </div>
            <div className="import-stat-card skipped">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}>
                <AlertTriangle size={16} />
                <span className="lbl">Skipped (Duplicates)</span>
              </div>
              <div className="val">{result.skippedCount}</div>
            </div>
            <div className="import-stat-card error">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}>
                <XCircle size={16} />
                <span className="lbl">Errors (Invalid)</span>
              </div>
              <div className="val">{result.errorCount}</div>
            </div>
          </div>

          {result.importedCount > 0 && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>
                ✓ {result.importedCount} new course{result.importedCount === 1 ? '' : 's'} added to catalogue:
              </div>
              <div className="import-results-list">
                {result.imported.map((item, idx) => (
                  <div key={idx} className="import-result-item">
                    <span className="badge badge-ok">Row {item.rowNumber}</span>
                    <strong>{item.code}</strong>
                    <span className="muted">{item.name}</span>
                  </div>
                ))}
              </div>
            </div>
          )}

          {result.skippedCount > 0 && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>
                ⚠ {result.skippedCount} course{result.skippedCount === 1 ? '' : 's'} skipped:
              </div>
              <div className="import-results-list">
                {result.skipped.map((item, idx) => (
                  <div key={idx} className="import-result-item">
                    <span className="badge">Row {item.rowNumber}</span>
                    <strong>{item.code}</strong>
                    <span className="muted">{item.name}</span>
                    <span className="small muted" style={{ marginLeft: 'auto', fontStyle: 'italic' }}>({item.message})</span>
                  </div>
                ))}
              </div>
            </div>
          )}

          {result.errorCount > 0 && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>
                ✕ {result.errorCount} row{result.errorCount === 1 ? '' : 's'} failed validation:
              </div>
              <div className="import-results-list">
                {result.errors.map((item, idx) => (
                  <div key={idx} className="import-result-item" style={{ color: 'var(--danger, #ef4444)' }}>
                    <span className="badge" style={{ borderColor: 'currentColor', color: 'inherit' }}>Row {item.rowNumber}</span>
                    {item.code && <strong>{item.code} — </strong>}
                    <span>{item.message}</span>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      )}
    </Modal>
  )
}

