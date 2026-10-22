import { COMPONENT_LABEL, typesOffered, type Course, type CourseYearStaff, type SessionType } from '../../api/types'
import './course-staff.css'

const shortLabel = (t: SessionType) => (t === 'Tutorial' ? 'Tut' : t)

/**
 * A course's staff for the selected year in one compact cell: the primary Doctor (and how many more), then one small pill per
 * Tutorial / Section or Lab the course has, with how many TAs cover it. A component with nobody shows a dash, which is what needs
 * attention. Staff found in the year's existing offerings but not saved yet are shown too (the tooltip says so, and lists anyone those
 * records do not settle rather than guessing).
 */
export default function StaffSummary({ course, record }: { course: Course; record: CourseYearStaff | undefined }) {
  const staff = record?.staff ?? []
  const pending = record?.pending ?? []
  const needsPrimary = !!record?.primaryCandidates
  if (!record || (staff.length === 0 && pending.length === 0)) return <span className="cs-none">Not assigned</span>

  const doctors = staff.filter((s) => s.role === 'Doctor')
  // Several Doctors and none primary is valid: they are counted, not one picked to lead.
  const lead = doctors.find((d) => d.isPrimaryDoctor) ?? (doctors.length === 1 ? doctors[0] : undefined)
  const taTypes = typesOffered(course).filter((t) => t !== 'Lecture')
  const full = [
    ...staff.map((s) => `${s.fullName} — ${s.role === 'Doctor' ? (s.isPrimaryDoctor ? 'Primary Doctor' : 'Doctor') : `TA, ${s.components.map((c) => COMPONENT_LABEL[c]).join(' + ')}`}`),
    ...pending.map((p) => `${p.fullName} — needs review: ${p.reason}`),
    ...(needsPrimary ? [`Primary Doctor not settled: ${record.primaryReason ?? ''}`] : []),
    ...(record.source === 'recognized' ? [`Found on ${record.terms.join(', ')}; not saved as the year's staff yet.`] : []),
  ].join('\n')

  return (
    <span className="cs-summary-cell" title={full}>
      <span className="cs-lead">
        {lead
          ? <><b>Dr</b><span className="cs-lead-name">{lead.fullName}</span>{doctors.length > 1 && <span className="cs-more">+{doctors.length - 1}</span>}</>
          : doctors.length > 0
            ? <><b>Dr</b><span className="cs-lead-name">{doctors.length} Doctors</span></>
            : <span className="cs-none">No Doctor</span>}
      </span>
      {taTypes.length > 0 && (
        <span className="cs-pills">
          {taTypes.map((t) => {
            const n = staff.filter((s) => s.role === 'TeachingAssistant' && s.components.includes(t)).length
            return <span key={t} className={`cs-pill cs-pill-${t.toLowerCase()} ${n === 0 ? 'cs-pill-none' : ''}`}>{shortLabel(t)} {n === 0 ? '—' : n}</span>
          })}
        </span>
      )}
    </span>
  )
}
