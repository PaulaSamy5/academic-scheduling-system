import { useMemo, useState } from 'react'
import { BookOpen, Search, Star } from 'lucide-react'
import { Link } from 'react-router-dom'
import { LEVELS, NEWCOMERS_LEVEL, levelLabel, levelShortLabel, type Offering, type Program } from '../../api/types'
import { EmptyState } from '../../components/ui'

/** The draggable-course source: one Card per course offered this term (R-SES-02). */
export default function CourseCardList({ offerings, programs, selectedId, onSelect }: {
  offerings: Offering[]
  programs: Program[]
  selectedId: number | null
  onSelect: (offering: Offering) => void
}) {
  const [query, setQuery] = useState('')
  const [audience, setAudience] = useState('')

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    return offerings.filter((o) => {
      if (q && !`${o.courseCode} ${o.courseName}`.toLowerCase().includes(q)) return false
      if (!audience) return true
      const [programId, level] = audience.split(':').map(Number)
      return o.audiences.some((a) => (a.programId === programId || a.programId === null) && (level === -1 || a.level === level))
    })
  }, [offerings, query, audience])

  if (offerings.length === 0) {
    return (
      <EmptyState icon={<BookOpen />} title="No courses offered this term">
        Add courses on <Link to="/courses">Courses &amp; teaching</Link> to schedule them here.
      </EmptyState>
    )
  }

  return (
    <>
      <div className="row"><Search size={15} className="muted" /><input className="input" placeholder="Find a course" value={query} onChange={(e) => setQuery(e.target.value)} /></div>
      <select className="select" value={audience} onChange={(e) => setAudience(e.target.value)} aria-label="Filter by program and level">
        <option value="">All programs and levels</option>
        {programs.map((p) => (
          <optgroup key={p.id} label={p.name}>
            <option value={`${p.id}:-1`}>{p.name} — all levels</option>
            {[NEWCOMERS_LEVEL, ...LEVELS].map((l) => <option key={l} value={`${p.id}:${l}`}>{p.name} — {levelLabel(l)}</option>)}
          </optgroup>
        ))}
      </select>
      {filtered.map((o) => {
        const primary = o.staff.find((s) => s.isPrimaryDoctor)
        const c = o.scheduledSessions
        return (
          <button key={o.id} className={`course-card ${selectedId === o.id ? 'selected' : ''}`} onClick={() => onSelect(o)} style={{ textAlign: 'left' }}>
            <div className="row">
              <span className="course-code grow">{o.courseCode}</span>
              <span className="counts" title="Sessions already on the timetable">
                <span className="badge badge-type type-Lecture">L {c.lecture}</span>
                <span className="badge badge-type type-Tutorial">T {c.tutorial}</span>
                <span className="badge badge-type type-Lab">Lab {c.lab}</span>
              </span>
            </div>
            <span className="course-name">{o.courseName}</span>
            <span className="faint">
              {primary ? <><Star size={10} /> {primary.fullName}</> : 'No doctor assigned'}
              {o.audiences.length > 0 && ` · ${o.audiences.map((a) => `${a.programName ?? 'Common'}${a.level !== null ? ` ${levelShortLabel(a.level)}` : ''}`).join(', ')}`}
            </span>
          </button>
        )
      })}
      {filtered.length === 0 && <p className="faint">No course matches the filter.</p>}
    </>
  )
}
