import { useState } from 'react'
import { ArrowRight, CalendarDays, Check, Leaf, LogOut, Plus, Sprout, Sun } from 'lucide-react'
import { api } from '../../api/client'
import { keys, useApiMutation } from '../../api/hooks'
import { TERM_TYPES, type AcademicYear, type Term, type TermType } from '../../api/types'
import NewYearDialog from '../../components/NewYearDialog'
import { EmptyState, ErrorNotice, Modal } from '../../components/ui'
import { useAuth } from '../../state/AuthContext'
import './term-picker.css'

export const TERM_META: Record<TermType, { icon: typeof Leaf; desc: string }> = {
  Fall: { icon: Leaf, desc: 'Up to 3 periods per session' },
  Spring: { icon: Sprout, desc: 'Includes optional Newcomers' },
  Summer: { icon: Sun, desc: 'Up to 7 periods per session' },
}

/** Shared step-1 (Academic Year + New Year) & step-2 (Term cards) fields used by both the full-screen page and the modal. */
function TermPickerFields({
  years,
  year,
  term,
  onSelectYear,
  onSelectTerm,
  onOpenNewYear,
  idPrefix,
}: {
  years: AcademicYear[]
  year: AcademicYear
  term: Term | undefined
  onSelectYear: (yearId: number) => void
  onSelectTerm: (termId: number) => void
  onOpenNewYear: () => void
  idPrefix: string
}) {
  const addTerm = useApiMutation(
    (type: TermType) => api.post<Term>(`/api/academic-years/${year.id}/terms`, { type }),
    [keys.years],
    (created) => onSelectTerm(created.id),
    { successMessage: (created) => `${created.label} created` },
  )

  const termByType = new Map(year.terms.map((t) => [t.type, t]))

  return (
    <div className="tp-fields">
      <ErrorNotice error={addTerm.error} />

      <div className="tp-section">
        <label className="tp-label" htmlFor={`${idPrefix}-year-select`}>
          <span className="tp-step-num" aria-hidden="true">1</span>
          Academic year
        </label>
        <div className="tp-year-row">
          <select
            id={`${idPrefix}-year-select`}
            className="select tp-year-select"
            value={year.id}
            onChange={(e) => onSelectYear(Number(e.target.value))}
          >
            {years.map((y) => (
              <option key={y.id} value={y.id}>{y.label}</option>
            ))}
          </select>
          <button
            type="button"
            id={`${idPrefix}-new-year-btn`}
            className="btn tp-new-year-btn"
            onClick={onOpenNewYear}
          >
            <Plus size={14} aria-hidden="true" />
            <span>New academic year</span>
          </button>
        </div>
      </div>

      <div className="tp-section">
        <span className="tp-label" id={`${idPrefix}-term-label`}>
          <span className="tp-step-num" aria-hidden="true">2</span>
          Term
        </span>
        <div className="tp-term-grid" role="radiogroup" aria-labelledby={`${idPrefix}-term-label`}>
          {TERM_TYPES.map((type) => {
            const found = termByType.get(type)
            const selected = !!found && found.id === term?.id
            const Icon = TERM_META[type].icon
            const creating = addTerm.isPending && addTerm.variables === type
            return (
              <button
                key={type}
                type="button"
                role={found ? 'radio' : 'button'}
                aria-checked={found ? selected : undefined}
                disabled={addTerm.isPending}
                className={`tp-term-card ${selected ? 'is-selected' : ''} ${!found ? 'is-missing' : ''}`}
                onClick={() => {
                  if (found) onSelectTerm(found.id)
                  else addTerm.mutate(type)
                }}
              >
                <div className="tp-term-top">
                  <span className="tp-term-icon" aria-hidden="true"><Icon size={17} /></span>
                  {selected && (
                    <span className="tp-term-check" aria-hidden="true"><Check size={12} strokeWidth={2.8} /></span>
                  )}
                  {!found && (
                    <span className="badge">{creating ? 'Creating…' : '+ Create'}</span>
                  )}
                </div>
                <span className="tp-term-name">{type}</span>
                <span className="tp-term-meta">
                  {found ? TERM_META[type].desc : 'Not created yet — click to create'}
                </span>
              </button>
            )
          })}
        </div>
      </div>
    </div>
  )
}

/** Full-screen post-login Academic Year & Term picker with ambient dark-theme background. */
export default function TermPickerScreen({
  years,
  year,
  term,
  isLoading = false,
  onSelectYear,
  onSelectTerm,
  onOpen,
}: {
  years: AcademicYear[]
  year: AcademicYear | undefined
  term: Term | undefined
  isLoading?: boolean
  onSelectYear: (yearId: number) => void
  onSelectTerm: (termId: number) => void
  onOpen: () => void
}) {
  const { signOut } = useAuth()
  const [newYearOpen, setNewYearOpen] = useState(false)

  if (isLoading) {
    return <div className="auth-boot" role="status" aria-label="Loading academic years" />
  }

  return (
    <div className="tp-shell">
      <div className="tp-bg-glow glow-1" aria-hidden="true" />
      <div className="tp-bg-glow glow-2" aria-hidden="true" />
      <div className="tp-bg-glow glow-3" aria-hidden="true" />
      <div className="tp-bg-grid" aria-hidden="true" />
      <div className="tp-bg-ring ring-1" aria-hidden="true" />
      <div className="tp-bg-ring ring-2" aria-hidden="true" />

      <section className="tp-card" aria-label="Choose academic year and term">
        <div className="tp-card-lightbar" aria-hidden="true" />

        <header className="tp-header">
          <div className="tp-header-main">
            <span className="tp-icon" aria-hidden="true"><CalendarDays size={22} /></span>
            <div>
              <h1 className="tp-title">Open timetable</h1>
              <p className="tp-subtitle">
                {years.length === 0 || !year
                  ? 'Start by creating your first academic year.'
                  : 'Choose the academic year and term you want to schedule.'}
              </p>
            </div>
          </div>
          <button type="button" className="tp-signout" onClick={() => void signOut()}>
            <LogOut size={13} aria-hidden="true" /> Sign out
          </button>
        </header>

        {years.length === 0 || !year ? (
          <EmptyState icon={<CalendarDays />} title="No academic year yet">
            Create an academic year to set up Fall, Spring, or Summer terms.
            <div className="tp-empty-actions">
              <button type="button" className="btn btn-primary" onClick={() => setNewYearOpen(true)}>
                <Plus size={15} /> New academic year
              </button>
            </div>
          </EmptyState>
        ) : (
          <>
            <TermPickerFields
              years={years}
              year={year}
              term={term}
              onSelectYear={onSelectYear}
              onSelectTerm={onSelectTerm}
              onOpenNewYear={() => setNewYearOpen(true)}
              idPrefix="tp"
            />

            <footer className="tp-footer">
              <span className="tp-summary">
                {term ? (
                  <>Selected: <strong>{term.label}</strong></>
                ) : (
                  'Create or choose a term above to continue.'
                )}
              </span>
              <button
                type="button"
                id="tp-open-btn"
                className="btn btn-primary tp-open-btn"
                disabled={!term}
                onClick={onOpen}
              >
                <span>Open timetable</span>
                <ArrowRight size={16} aria-hidden="true" />
              </button>
            </footer>
          </>
        )}
      </section>

      {newYearOpen && (
        <NewYearDialog
          onClose={() => setNewYearOpen(false)}
          onCreated={(yearId) => onSelectYear(yearId)}
        />
      )}
    </div>
  )
}

/** Modal opened from the sidebar's "Change year / term" button without leaving the current page. */
export function TermPickerModal({
  years,
  currentYear,
  currentTerm,
  onApply,
  onClose,
}: {
  years: AcademicYear[]
  currentYear: AcademicYear | undefined
  currentTerm: Term | undefined
  onApply: (yearId: number, termId: number) => void
  onClose: () => void
}) {
  const [draftYearId, setDraftYearId] = useState<number | undefined>(currentYear?.id)
  const [draftTermId, setDraftTermId] = useState<number | undefined>(currentTerm?.id)
  const [newYearOpen, setNewYearOpen] = useState(false)

  const selectedYear = years.find((y) => y.id === draftYearId) ?? years[0]
  const selectedTerm = selectedYear?.terms.find((t) => t.id === draftTermId) ?? selectedYear?.terms[0]

  const handleSelectYear = (yearId: number) => {
    setDraftYearId(yearId)
    setDraftTermId(years.find((y) => y.id === yearId)?.terms[0]?.id)
  }

  return (
    <>
      <Modal
        wide
        title="Change academic year / term"
        subtitle="Pick the academic year and term to work in."
        onClose={onClose}
        footer={
          <>
            <button type="button" className="btn" onClick={onClose}>Cancel</button>
            <button
              type="button"
              id="tpm-apply-btn"
              className="btn btn-primary"
              disabled={!selectedYear || !selectedTerm}
              onClick={() => {
                if (selectedYear && selectedTerm) {
                  onApply(selectedYear.id, selectedTerm.id)
                  onClose()
                }
              }}
            >
              Switch to {selectedTerm ? selectedTerm.type : 'term'}
            </button>
          </>
        }
      >
        {!selectedYear ? (
          <EmptyState icon={<CalendarDays />} title="No academic year yet">
            <div className="tp-empty-actions">
              <button type="button" className="btn btn-primary" onClick={() => setNewYearOpen(true)}>
                <Plus size={15} /> New academic year
              </button>
            </div>
          </EmptyState>
        ) : (
          <TermPickerFields
            years={years}
            year={selectedYear}
            term={selectedTerm}
            onSelectYear={handleSelectYear}
            onSelectTerm={(termId) => setDraftTermId(termId)}
            onOpenNewYear={() => setNewYearOpen(true)}
            idPrefix="tpm"
          />
        )}
      </Modal>
      {newYearOpen && (
        <NewYearDialog
          onClose={() => setNewYearOpen(false)}
          onCreated={(yearId) => handleSelectYear(yearId)}
        />
      )}
    </>
  )
}
