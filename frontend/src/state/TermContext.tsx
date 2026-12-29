import { createContext, useContext, useEffect, useMemo, useState, type ReactNode } from 'react'
import { useYears } from '../api/hooks'
import type { AcademicYear, Term } from '../api/types'

interface TermContextValue {
  years: AcademicYear[]
  isLoading: boolean
  year: AcademicYear | undefined
  term: Term | undefined
  selectYear: (yearId: number) => void
  selectTerm: (termId: number) => void
  selectYearTerm: (yearId: number, termId: number | undefined) => void
}

const TermContext = createContext<TermContextValue | null>(null)
const STORAGE_KEY = 'scheduling.selection'

function readStored(): { yearId?: number; termId?: number } {
  try {
    return JSON.parse(localStorage.getItem(STORAGE_KEY) ?? '{}')
  } catch {
    return {}
  }
}

/** The academic year and term the user is working on, shared by every page and remembered per browser. */
export function TermProvider({ children }: { children: ReactNode }) {
  const { data: years = [], isLoading } = useYears()
  const [selection, setSelection] = useState(readStored)

  const year = years.find((y) => y.id === selection.yearId) ?? years[0]
  const term = year?.terms.find((t) => t.id === selection.termId) ?? year?.terms[0]

  useEffect(() => {
    // Until the years have loaded there is nothing real to remember; writing now would erase the saved choice.
    if (year?.id === undefined) return
    try {
      localStorage.setItem(STORAGE_KEY, JSON.stringify({ yearId: year?.id, termId: term?.id }))
    } catch {
      // Storage may be unavailable (private mode); the selection simply won't be remembered.
    }
  }, [year?.id, term?.id])

  const value = useMemo<TermContextValue>(
    () => ({
      years,
      isLoading,
      year,
      term,
      selectYear: (yearId) => setSelection({ yearId, termId: years.find((y) => y.id === yearId)?.terms[0]?.id }),
      selectTerm: (termId) => setSelection((s) => ({ ...s, termId })),
      selectYearTerm: (yearId, termId) => setSelection({ yearId, termId }),
    }),
    [years, isLoading, year, term],
  )

  return <TermContext.Provider value={value}>{children}</TermContext.Provider>
}

export function useTermSelection() {
  const value = useContext(TermContext)
  if (!value) throw new Error('useTermSelection must be used inside TermProvider')
  return value
}
