import { NavLink, Navigate, Route, Routes, useLocation, useNavigate } from 'react-router-dom'
import { useEffect, useState } from 'react'
import { BookOpen, CalendarCog, CalendarDays, DoorOpen, FileImage, Network, School, Sparkles, UserCog, Users } from 'lucide-react'
import { useTermSelection } from './state/TermContext'
import { isPickerDismissed, setPickerDismissed, useAuth } from './state/AuthContext'
import AccountMenu from './components/AccountMenu'
import UsersPage from './pages/UsersPage'
import BrandingPage from './pages/BrandingPage'
import AgentPage from './pages/planner/AgentPage'
import WorkspacePageV2 from './pages/workspace/WorkspacePageV2'
import TermPickerScreen, { TERM_META, TermPickerModal } from './pages/workspace/TermPickerScreen'
import StructurePage from './pages/StructurePage'
import CoursesPage from './pages/CoursesPage'
import StaffPage from './pages/StaffPage'
import RoomsPage from './pages/RoomsPage'

function TermPicker() {
  const { years, year, term, selectYearTerm } = useTermSelection()
  const [modalOpen, setModalOpen] = useState(false)

  if (years.length === 0) {
    return <p className="nav-hint">No academic year yet. Create one under Academic structure.</p>
  }

  const TermIcon = term ? TERM_META[term.type].icon : null

  return (
    <div className="tp-sidebar-card" aria-label="Selected academic year and term">
      <div className="tp-sidebar-meta">
        <span className="tp-sidebar-eyebrow">Active term</span>
        <div className="tp-sidebar-row">
          <span className="tp-sidebar-year">{year?.label ?? '—'}</span>
          {term && TermIcon && (
            <span className="tp-sidebar-term">
              <TermIcon size={11} aria-hidden="true" />
              {term.type}
            </span>
          )}
        </div>
      </div>
      <button
        type="button"
        id="sidebar-change-term-btn"
        className="btn btn-sm"
        style={{ justifyContent: 'center' }}
        onClick={() => setModalOpen(true)}
      >
        <CalendarCog size={13} aria-hidden="true" /> Change year / term
      </button>
      {modalOpen && (
        <TermPickerModal
          years={years}
          currentYear={year}
          currentTerm={term}
          onApply={(yearId, termId) => selectYearTerm(yearId, termId)}
          onClose={() => setModalOpen(false)}
        />
      )}
    </div>
  )
}

const SCROLL_KEY = 'app.scroll'

function readScrollMap(): Record<string, number> {
  try { return JSON.parse(sessionStorage.getItem(SCROLL_KEY) ?? '{}') } catch { return {} }
}
function writeScrollMap(map: Record<string, number>) {
  try { sessionStorage.setItem(SCROLL_KEY, JSON.stringify(map)) } catch { /* ignore */ }
}

/**
 * Saves and restores the scroll position of the `.main` content area.
 * Persists to sessionStorage so position survives both in-app navigation
 * and full page refreshes (F5 / browser reload).
 */
function ScrollRestorer() {
  const { pathname } = useLocation()

  useEffect(() => {
    const main = document.querySelector<HTMLElement>('.main')
    if (!main) return

    // Restore saved position for this route on mount / route change.
    const saved = readScrollMap()[pathname] ?? 0
    // requestAnimationFrame lets the page paint its content first so the
    // element actually has scrollable height before we set scrollTop.
    const raf = requestAnimationFrame(() => { main.scrollTop = saved })

    // Persist scroll position continuously while the user scrolls.
    const onScroll = () => {
      const map = readScrollMap()
      map[pathname] = main.scrollTop
      writeScrollMap(map)
    }
    main.addEventListener('scroll', onScroll, { passive: true })

    return () => {
      cancelAnimationFrame(raf)
      main.removeEventListener('scroll', onScroll)
      // Also save immediately on route leave in case scroll fired between frames.
      const map = readScrollMap()
      map[pathname] = main.scrollTop
      writeScrollMap(map)
    }
  }, [pathname])

  return null
}

export default function App() {
  const { user } = useAuth()
  const navigate = useNavigate()
  const { years, year, term, isLoading, selectYear, selectTerm } = useTermSelection()
  const [pickerOpen, setPickerOpen] = useState(() => !isPickerDismissed())

  if (pickerOpen) {
    return (
      <TermPickerScreen
        years={years}
        year={year}
        term={term}
        isLoading={isLoading}
        onSelectYear={selectYear}
        onSelectTerm={selectTerm}
        onOpen={() => {
          setPickerDismissed(true)
          setPickerOpen(false)
          navigate('/timetable')
        }}
      />
    )
  }

  return (
    <div className="shell">
      <aside className="sidebar">
        <div className="brand"><CalendarDays size={20} /> Course Scheduling</div>
        <TermPicker />
        <nav className="nav">
          <NavLink to="/timetable"><CalendarDays size={17} /> Timetable</NavLink>
          <NavLink to="/planner"><Sparkles size={17} /> AI Assistant</NavLink>
          <NavLink to="/courses"><BookOpen size={17} /> Courses &amp; teaching</NavLink>
          <NavLink to="/structure"><Network size={17} /> Academic structure</NavLink>
          <NavLink to="/staff"><Users size={17} /> Staff</NavLink>
          <NavLink to="/rooms"><DoorOpen size={17} /> Rooms</NavLink>
          {user.isAdmin && <NavLink to="/users"><UserCog size={17} /> Users</NavLink>}
          {user.isAdmin && <NavLink to="/export-identity"><FileImage size={17} /> Export identity</NavLink>}
        </nav>
        <div className="spacer" />
        <AccountMenu />
        <p className="nav-hint"><School size={12} /> Set up once per term: groups → courses &amp; staff → timetable.</p>
      </aside>
      <main className="main">
        <ScrollRestorer />
        <Routes>
          <Route path="/" element={<Navigate to="/timetable" replace />} />
          <Route path="/timetable" element={<WorkspacePageV2 />} />
          <Route path="/planner" element={<AgentPage />} />
          <Route path="/courses" element={<CoursesPage />} />
          <Route path="/structure" element={<StructurePage />} />
          <Route path="/staff" element={<StaffPage />} />
          <Route path="/rooms" element={<RoomsPage />} />
          {user.isAdmin && <Route path="/users" element={<UsersPage />} />}
          {user.isAdmin && <Route path="/export-identity" element={<BrandingPage />} />}
          <Route path="*" element={<Navigate to="/timetable" replace />} />
        </Routes>
      </main>
    </div>
  )
}
