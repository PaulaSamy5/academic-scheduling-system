import { useEffect, useMemo, useRef, useState } from 'react'
import { useQueryClient } from '@tanstack/react-query'
import {
  AlertCircle,
  AlertTriangle,
  Ban,
  Briefcase,
  Check,
  CheckCircle2,
  Clock,
  Download,
  FileSpreadsheet,
  GraduationCap,
  Info,
  LoaderCircle,
  Mail,
  Pencil,
  RotateCcw,
  Search,
  Trash2,
  TriangleAlert,
  UploadCloud,
  User,
  UserPlus,
  UserRound,
  Users,
  X,
  XCircle,
} from 'lucide-react'
import { api, errorMessage } from '../api/client'
import { keys, useApiMutation, useStaff } from '../api/hooks'
import AvailabilityBadge from '../components/AvailabilityBadge'
import { DAY_SHORT, availabilityToSave, availabilityView, toggleDay } from '../api/availability'
import { DAYS, employmentTypeLabel, type AvailabilityStatus, type EmploymentType, type Staff, type TeachingDay, type StaffImportAction, type StaffImportCommitResult, type StaffImportCommitRow, type StaffImportPreviewResult, type StaffImportRow, type StaffRole } from '../api/types'
import { EmptyState, ErrorNotice, Modal, Segmented, SkeletonRows, Spinner } from '../components/ui'
import { useToast } from '../components/toast'
import { canSubmitEmail, findLocalDuplicateEmail, isSameAsCurrentEmail, validateEmailFormat, type EmailValidationStatus } from './staffEmailValidation'
import './staff-dialog.css'

/** Initials shown in the row avatar: first+last word for a full name, first two letters for a single word. */
function initials(name: string) {
  const parts = name.trim().split(/\s+/).filter(Boolean)
  if (parts.length === 0) return '?'
  if (parts.length === 1) return parts[0].slice(0, 2).toUpperCase()
  return (parts[0][0] + parts[parts.length - 1][0]).toUpperCase()
}

/** A stable, name-derived pick from the existing soft-color tokens, purely for visual distinction between rows. */
function avatarTone(name: string) {
  let hash = 0
  for (let i = 0; i < name.length; i++) hash = (hash * 31 + name.charCodeAt(i)) >>> 0
  return hash % 6
}

const ROLE_FILTERS: { value: '' | StaffRole; label: string }[] = [
  { value: '', label: 'All roles' },
  { value: 'Doctor', label: 'Doctor' },
  { value: 'TeachingAssistant', label: 'Teaching Assistant' },
]
const EMPLOYMENT_FILTERS: { value: '' | EmploymentType; label: string }[] = [
  { value: '', label: 'All employment types' },
  { value: 'FullTime', label: 'Full-time' },
  { value: 'PartTime', label: 'Part-time' },
]
const STATUS_FILTERS: { value: '' | 'active' | 'inactive'; label: string }[] = [
  { value: '', label: 'All statuses' },
  { value: 'active', label: 'Active' },
  { value: 'inactive', label: 'Inactive' },
]

export default function StaffPage() {
  const { data: staff = [], isLoading, error } = useStaff()
  const [query, setQuery] = useState('')
  const [roleFilter, setRoleFilter] = useState<'' | StaffRole>('')
  const [employmentFilter, setEmploymentFilter] = useState<'' | EmploymentType>('')
  const [statusFilter, setStatusFilter] = useState<'' | 'active' | 'inactive'>('')
  const [editing, setEditing] = useState<Staff | 'new' | null>(null)
  const [showImport, setShowImport] = useState(false)
  const [deleteTarget, setDeleteTarget] = useState<Staff | null>(null)

  const hasFilters = !!query.trim() || !!roleFilter || !!employmentFilter || !!statusFilter
  const clearFilters = () => { setQuery(''); setRoleFilter(''); setEmploymentFilter(''); setStatusFilter('') }

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    return staff.filter((s) =>
      (!q || s.fullName.toLowerCase().includes(q) || (s.email ?? '').toLowerCase().includes(q)) &&
      (!roleFilter || s.role === roleFilter) &&
      (!employmentFilter || s.employmentType === employmentFilter) &&
      (!statusFilter || (statusFilter === 'active' ? s.isActive : !s.isActive)),
    )
  }, [staff, query, roleFilter, employmentFilter, statusFilter])

  const stats = useMemo(() => ({
    total: staff.length,
    doctors: staff.filter((s) => s.role === 'Doctor').length,
    tas: staff.filter((s) => s.role === 'TeachingAssistant').length,
    fullTime: staff.filter((s) => s.employmentType === 'FullTime').length,
    partTime: staff.filter((s) => s.employmentType === 'PartTime').length,
    active: staff.filter((s) => s.isActive).length,
    inactive: staff.filter((s) => !s.isActive).length,
    daysNotSet: staff.filter((s) => s.isActive && availabilityView(s).needsSetup).length,
  }), [staff])

  const toggleActive = useApiMutation(
    (s: Staff) => api.put(`/api/staff/${s.id}`, { fullName: s.fullName, email: s.email, role: s.role, employmentType: s.employmentType, isActive: !s.isActive }),
    [keys.staff],
    undefined,
    { successMessage: (_, s) => `${s.fullName} ${s.isActive ? 'deactivated' : 'reactivated'}` },
  )

  return (
    <div className="page">
      <div className="page-header">
        <div>
          <h1>Staff</h1>
          <p>Doctors teach lectures; teaching assistants teach tutorials and labs.</p>
        </div>
        <div className="row">
          <button className="btn" onClick={() => setShowImport(true)}><FileSpreadsheet size={16} /> Import from Excel</button>
          <button className="btn btn-primary" onClick={() => setEditing('new')}><UserPlus size={16} /> Add staff member</button>
        </div>
      </div>

      {staff.length > 0 && (
        <div className="card stat-strip">
          <div className="stat-chip"><span className="stat-value">{stats.total}</span><span className="stat-label">Total</span></div>
          <div className="stat-divider" />
          <div className="stat-chip"><span className="stat-value">{stats.doctors}</span><span className="stat-label">Doctors</span></div>
          <div className="stat-chip"><span className="stat-value">{stats.tas}</span><span className="stat-label">TAs</span></div>
          <div className="stat-divider" />
          <div className="stat-chip"><span className="stat-value">{stats.fullTime}</span><span className="stat-label">Full-time</span></div>
          <div className="stat-chip"><span className="stat-value">{stats.partTime}</span><span className="stat-label">Part-time</span></div>
          <div className="stat-divider" />
          <div className="stat-chip"><span className="stat-value ok">{stats.active}</span><span className="stat-label">Active</span></div>
          <div className="stat-chip"><span className="stat-value faint">{stats.inactive}</span><span className="stat-label">Inactive</span></div>
          {stats.daysNotSet > 0 && (
            <>
              <div className="stat-divider" />
              <div className="stat-chip" title="Active part-time (adjunct) staff with no available days set yet">
                <span className="stat-value" style={{ color: 'var(--bad)' }}>{stats.daysNotSet}</span><span className="stat-label">Days not set</span>
              </div>
            </>
          )}
        </div>
      )}

      <div className="card card-pad staff-toolbar">
        <div className="row search-field">
          <Search size={15} className="muted" />
          <input className="input" placeholder="Search by name or email" value={query} onChange={(e) => setQuery(e.target.value)} />
        </div>
        <select className="select" value={roleFilter} onChange={(e) => setRoleFilter(e.target.value as '' | StaffRole)} aria-label="Filter by role">
          {ROLE_FILTERS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
        <select className="select" value={employmentFilter} onChange={(e) => setEmploymentFilter(e.target.value as '' | EmploymentType)} aria-label="Filter by employment type">
          {EMPLOYMENT_FILTERS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
        <select className="select" value={statusFilter} onChange={(e) => setStatusFilter(e.target.value as '' | 'active' | 'inactive')} aria-label="Filter by status">
          {STATUS_FILTERS.map((o) => <option key={o.value} value={o.value}>{o.label}</option>)}
        </select>
        {hasFilters && <button className="btn btn-ghost btn-sm" onClick={clearFilters}><X size={13} /> Clear</button>}
      </div>

      <ErrorNotice error={error} />

      {isLoading ? <SkeletonRows label="Loading staff" /> : filtered.length === 0 ? (
        <div className="card">
          <EmptyState icon={<Users />} title={staff.length ? 'No staff match these filters' : 'No staff yet'}>
            {staff.length ? (
              <>Try a different search term or <button className="btn btn-ghost btn-sm" style={{ display: 'inline-flex' }} onClick={clearFilters}>clear the filters</button>.</>
            ) : 'Add doctors and teaching assistants to assign them to courses.'}
          </EmptyState>
        </div>
      ) : (
        <div className="card table-scroll">
          <table className="table staff-table">
            <thead><tr><th>Staff</th><th>Role</th><th>Employment</th><th>Available days</th><th>Status</th><th>Sessions</th><th /></tr></thead>
            <tbody>
              {filtered.map((s) => (
                <tr key={s.id} className={s.isActive ? '' : 'inactive'}>
                  <td>
                    <div className="staff-identity">
                      <span className={`avatar-circle avatar-tone-${avatarTone(s.fullName)}`}>{initials(s.fullName)}</span>
                      <div>
                        <div className="staff-name">{s.fullName}</div>
                        <div className={`staff-email ${s.email ? '' : 'staff-email-missing'}`}>{s.email ?? 'No email on file'}</div>
                      </div>
                    </div>
                  </td>
                  <td><span className={`badge ${s.role === 'Doctor' ? 'badge-accent' : 'badge-info'}`}>{s.role === 'Doctor' ? 'Doctor' : 'Teaching Assistant'}</span></td>
                  <td><span className={`badge ${s.employmentType === 'PartTime' ? 'badge-online' : ''}`}>{employmentTypeLabel(s.employmentType)}</span></td>
                  <td><AvailabilityBadge staff={s} /></td>
                  <td>
                    {s.isActive ? <span className="badge badge-ok">Active</span> : (
                      <span className="row" style={{ gap: 6 }}>
                        <span className="badge">Inactive</span>
                        {s.sessionAssignments > 0 && <span className="badge badge-warn" title="Still assigned to sessions"><TriangleAlert size={11} /> {s.sessionAssignments}</span>}
                      </span>
                    )}
                  </td>
                  <td>{s.sessionAssignments > 0 ? <span className="badge badge-accent mono">{s.sessionAssignments}</span> : <span className="faint mono">—</span>}</td>
                  <td style={{ textAlign: 'right' }}>
                    <div className="stf-row-actions">
                      <button
                        className={`stf-action-btn ${s.isActive ? 'deactivate' : 'reactivate'}`}
                        disabled={toggleActive.isPending}
                        onClick={() => toggleActive.mutate(s)}
                        aria-label={s.isActive ? `Deactivate ${s.fullName}` : `Reactivate ${s.fullName}`}
                        title={s.isActive ? 'Deactivate' : 'Reactivate'}
                      >
                        {s.isActive ? <Ban size={14} strokeWidth={2} /> : <RotateCcw size={14} strokeWidth={2} />}
                      </button>
                      <button
                        className="stf-action-btn edit"
                        onClick={() => setEditing(s)}
                        aria-label={`Edit ${s.fullName}`}
                        title="Edit"
                      >
                        <Pencil size={14} strokeWidth={2} />
                      </button>
                      <button
                        className="stf-action-btn delete"
                        onClick={() => setDeleteTarget(s)}
                        aria-label={`Delete ${s.fullName}`}
                        title="Delete"
                      >
                        <Trash2 size={14} strokeWidth={2} />
                      </button>
                    </div>
                  </td>
                </tr>
              ))}
            </tbody>
          </table>
        </div>
      )}
      {editing && <StaffDialog member={editing === 'new' ? null : editing} existingStaff={staff} onClose={() => setEditing(null)} />}
      {showImport && <StaffImportModal onClose={() => setShowImport(false)} />}
      {deleteTarget && <ConfirmDeleteStaffDialog member={deleteTarget} onClose={() => setDeleteTarget(null)} />}
    </div>
  )
}

/** The real relationship (OfferingStaff — ever assigned to a Course Offering) is what the backend checks (R-STF-15);
 *  this just surfaces its answer rather than pre-guessing it client-side. */
function ConfirmDeleteStaffDialog({ member, onClose }: { member: Staff; onClose: () => void }) {
  const remove = useApiMutation(() => api.del(`/api/staff/${member.id}`), [keys.staff], undefined, {
    successMessage: `${member.fullName} deleted`,
  })
  return (
    <ConfirmDeleteDialog
      title={`Delete ${member.fullName}?`}
      message="This can't be undone. Staff with any course-offering history can't be deleted — deactivate them instead."
      error={remove.error}
      isPending={remove.isPending}
      onConfirm={() => remove.mutate(undefined, { onSuccess: onClose })}
      onClose={onClose}
    />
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

function StaffDialog({ member, existingStaff, onClose }: { member: Staff | null; existingStaff?: Staff[]; onClose: () => void }) {
  const [fullName, setFullName] = useState(member?.fullName ?? '')
  const [email, setEmail] = useState(member?.email ?? '')
  const [role, setRole] = useState<StaffRole>(member?.role ?? 'Doctor')
  const [employmentType, setEmploymentType] = useState<EmploymentType>(member?.employmentType ?? 'FullTime')
  const [isActive, setIsActive] = useState(member?.isActive ?? true)
  // R-STF-17: days chosen here; no days = Not set. New days start as Provisional until someone confirms them.
  const [availDays, setAvailDays] = useState<TeachingDay[]>(member?.availableDays ?? [])
  const [availStatus, setAvailStatus] = useState<AvailabilityStatus>(member?.availabilityStatus ?? 'NotSet')
  const availability = availabilityToSave(availStatus, availDays)

  const [emailStatus, setEmailStatus] = useState<EmailValidationStatus>(() => (member?.email ? 'available' : 'empty'))
  const [emailMessage, setEmailMessage] = useState<string | null>(null)
  const [emailRetryCount, setEmailRetryCount] = useState(0)
  const latestEmailReq = useRef(0)
  const activeController = useRef<AbortController | null>(null)

  useEffect(() => {
    const raw = email.trim()
    if (!raw) {
      if (activeController.current) {
        activeController.current.abort()
        activeController.current = null
      }
      setEmailStatus('empty')
      setEmailMessage(null)
      return
    }

    // 1. Client-side syntax validation
    const format = validateEmailFormat(raw)
    if (!format.isValid) {
      if (activeController.current) {
        activeController.current.abort()
        activeController.current = null
      }
      setEmailStatus('invalid')
      setEmailMessage(format.error)
      return
    }

    // 2. Editing staff member with their own unchanged email
    if (isSameAsCurrentEmail(raw, member?.email)) {
      if (activeController.current) {
        activeController.current.abort()
        activeController.current = null
      }
      setEmailStatus('available')
      setEmailMessage(null)
      return
    }

    // 3. Instant local check against loaded staff members
    const localDuplicate = findLocalDuplicateEmail(raw, existingStaff ?? [], member?.id)
    if (localDuplicate) {
      if (activeController.current) {
        activeController.current.abort()
        activeController.current = null
      }
      setEmailStatus('duplicate')
      setEmailMessage(`Another staff member (${localDuplicate.fullName}) already uses this email.`)
      return
    }

    // 4. Debounced server availability check
    setEmailStatus('checking')
    setEmailMessage('Checking availability…')

    const reqId = ++latestEmailReq.current
    if (activeController.current) {
      activeController.current.abort()
    }
    const controller = new AbortController()
    activeController.current = controller

    const timer = setTimeout(async () => {
      try {
        const params = new URLSearchParams({ email: raw })
        if (member?.id) params.set('excludeId', String(member.id))
        const res = await api.get<{ isAvailable: boolean; reason?: string | null }>(
          `/api/staff/check-email?${params.toString()}`,
          controller.signal,
        )

        // Ignore stale requests if a newer check started
        if (reqId !== latestEmailReq.current) return

        if (res?.isAvailable) {
          setEmailStatus('available')
          setEmailMessage('Email is available.')
        } else if (res?.isAvailable === false) {
          setEmailStatus('duplicate')
          setEmailMessage(res.reason || 'Another staff member already uses this email.')
        } else {
          setEmailStatus('available')
          setEmailMessage(null)
        }
      } catch (err: unknown) {
        if (err instanceof DOMException && err.name === 'AbortError') return
        if (reqId !== latestEmailReq.current) return

        // If the check-email endpoint fails (e.g. running server binary hasn't restarted yet or network hiccup),
        // fallback gracefully to available since client-side syntax and local duplicate checks passed.
        // Server-side ValidateAsync remains the authoritative final check upon form submission.
        setEmailStatus('available')
        setEmailMessage(null)
      }
    }, 300)

    return () => {
      clearTimeout(timer)
      controller.abort()
    }
  }, [email, member?.id, member?.email, existingStaff, emailRetryCount])

  const save = useApiMutation(
    () => {
      const body = { fullName: fullName.trim(), email: email.trim() || null, role, employmentType, isActive, ...availability }
      return member ? api.put(`/api/staff/${member.id}`, body) : api.post('/api/staff', body)
    },
    [keys.staff],
    undefined,
    { successMessage: member ? `${fullName.trim()} updated` : `${fullName.trim()} added` },
  )

  const canSave = Boolean(fullName.trim()) && canSubmitEmail(emailStatus) && !save.isPending

  const handleKeyDown = (e: React.KeyboardEvent) => {
    if (e.key === 'Enter' && canSave) {
      e.preventDefault()
      save.mutate(undefined, { onSuccess: onClose })
    }
  }

  const RoleIcon = role === 'Doctor' ? GraduationCap : UserRound
  const previewName = fullName.trim()
  const previewInitials = previewName ? initials(previewName) : (role === 'Doctor' ? 'DR' : 'TA')

  return (
    <Modal
      className="stf-modal"
      title={
        <span className="modal-title">
          <span className="stf-header-icon"><RoleIcon size={16} /></span>
          <span className="stf-header-title-text">{member ? `Edit ${member.fullName}` : 'Add staff member'}</span>
        </span>
      }
      subtitle={
        member
          ? 'Update credentials, teaching role, or availability.'
          : 'Enter staff details to assign to courses and timetable sessions.'
      }
      onClose={onClose}
      busy={save.isPending}
      footer={
        <>
          <div className="stf-footer-hint">
            <kbd>Esc</kbd> Cancel &nbsp;•&nbsp; <kbd>Enter</kbd> Save
          </div>
          <div className="stf-footer-actions">
            <button type="button" className="stf-btn stf-btn-cancel" onClick={onClose} disabled={save.isPending}>
              Cancel
            </button>
            <button
              type="button"
              className={`stf-btn stf-btn-save ${save.isPending ? 'is-loading' : ''}`}
              disabled={!canSave}
              onClick={() => save.mutate(undefined, { onSuccess: onClose })}
            >
              {save.isPending ? (
                <>
                  <LoaderCircle size={14} className="spin" />
                  <span>Saving…</span>
                </>
              ) : (
                <>
                  {member ? <Check size={15} /> : <UserPlus size={15} />}
                  <span>{member ? 'Save changes' : 'Add staff member'}</span>
                </>
              )}
            </button>
          </div>
        </>
      }
    >
      <ErrorNotice error={save.error} />

      {/* Live Profile Preview Banner */}
      <div className="stf-preview-card" aria-hidden="true">
        <div className="stf-preview-avatar-wrap">
          <span className={`stf-preview-avatar avatar-tone-${avatarTone(previewName || (role === 'Doctor' ? 'Doctor' : 'TA'))}`}>
            {previewInitials}
          </span>
          <span className={`stf-preview-status-dot ${!isActive ? 'inactive' : ''}`} title={isActive ? 'Active' : 'Inactive'} />
        </div>
        <div className="stf-preview-meta">
          <div className="stf-preview-text">
            <div className={`stf-preview-name ${!previewName ? 'placeholder' : ''}`}>
              {previewName || 'Staff member name'}
            </div>
            {email.trim() && <div className="stf-preview-email">{email.trim()}</div>}
          </div>
          <div className="stf-preview-tags">
            <span className={`stf-tag ${role === 'Doctor' ? 'stf-tag-doctor' : 'stf-tag-ta'}`}>
              <RoleIcon size={11} />
              {role === 'Doctor' ? 'Doctor' : 'Teaching Assistant'}
            </span>
            <span className="stf-tag stf-tag-type">
              {employmentType === 'FullTime' ? 'Full-time' : 'Part-time (منتدب)'}
            </span>
          </div>
        </div>
      </div>

      {/* Full Name */}
      <div className="stf-form-section">
        <label className="stf-label" htmlFor="stf-fullname">
          <span>Full name (English) <span style={{ color: 'var(--accent)' }}>*</span></span>
        </label>
        <div className="stf-input-container">
          <span className="stf-input-icon"><User size={16} /></span>
          <input
            id="stf-fullname"
            className="stf-input"
            placeholder="e.g. Dr. Ahmed Mostafa"
            value={fullName}
            onChange={(e) => setFullName(e.target.value)}
            onKeyDown={handleKeyDown}
            autoFocus
          />
        </div>
      </div>

      {/* University Email */}
      <div className="stf-form-section">
        <label className="stf-label" htmlFor="stf-email">
          <span>University email</span>
          <span className="stf-label-optional">Optional</span>
        </label>
        <div className="stf-input-container">
          <span className="stf-input-icon"><Mail size={16} /></span>
          <input
            id="stf-email"
            type="email"
            className={`stf-input ${
              emailStatus === 'invalid' || emailStatus === 'duplicate' || emailStatus === 'error'
                ? 'stf-input-error'
                : emailStatus === 'available' && email.trim() && !isSameAsCurrentEmail(email, member?.email)
                ? 'stf-input-success'
                : ''
            }`}
            placeholder="e.g. a.mostafa@university.edu"
            value={email}
            onChange={(e) => setEmail(e.target.value)}
            onKeyDown={handleKeyDown}
          />
          {emailStatus === 'checking' && (
            <span className="stf-input-status-icon spin" aria-label="Checking availability">
              <LoaderCircle size={13} />
            </span>
          )}
          {emailStatus === 'available' && email.trim() && !isSameAsCurrentEmail(email, member?.email) && (
            <span className="stf-input-status-icon success" aria-label="Email available">
              <CheckCircle2 size={13} />
            </span>
          )}
          {(emailStatus === 'invalid' || emailStatus === 'duplicate' || emailStatus === 'error') && (
            <span className="stf-input-status-icon error" aria-label="Email problem">
              <AlertCircle size={13} />
            </span>
          )}
        </div>
        {emailStatus === 'empty' ? (
          <div className="stf-email-hint">
            <Info size={12} />
            <span>Used to identify the person when known. Leave blank if they don't have one.</span>
          </div>
        ) : emailStatus === 'invalid' ? (
          <div className="stf-email-feedback error" role="alert">
            <AlertCircle size={12} />
            <span>{emailMessage}</span>
          </div>
        ) : emailStatus === 'checking' ? (
          <div className="stf-email-feedback checking" aria-live="polite">
            <LoaderCircle size={12} className="spin" />
            <span>{emailMessage}</span>
          </div>
        ) : emailStatus === 'duplicate' ? (
          <div className="stf-email-feedback error" role="alert">
            <AlertTriangle size={12} />
            <span>{emailMessage}</span>
          </div>
        ) : emailStatus === 'error' ? (
          <div className="stf-email-feedback error" role="alert">
            <AlertTriangle size={12} />
            <span>
              {emailMessage}{' '}
              <button
                type="button"
                className="stf-retry-btn"
                onClick={() => setEmailRetryCount((c) => c + 1)}
              >
                Retry
              </button>
            </span>
          </div>
        ) : emailMessage ? (
          <div className="stf-email-feedback success" aria-live="polite">
            <CheckCircle2 size={12} />
            <span>{emailMessage}</span>
          </div>
        ) : (
          <div className="stf-email-hint">
            <Info size={12} />
            <span>Used to identify the person when known. Leave blank if they don't have one.</span>
          </div>
        )}
      </div>

      {/* Academic Role Selection */}
      <div className="stf-form-section">
        <div className="stf-label">
          <span>Teaching role</span>
          {member && <span className="stf-label-optional">Applies to new course assignments</span>}
        </div>
        <div className="stf-cards-grid" role="radiogroup" aria-label="Teaching role">
          <button
            type="button"
            role="radio"
            aria-checked={role === 'Doctor'}
            className={`stf-choice-card ${role === 'Doctor' ? 'selected' : ''}`}
            onClick={() => setRole('Doctor')}
          >
            <div className="stf-card-header">
              <span className="stf-card-icon-pill">
                <GraduationCap size={18} />
              </span>
              <span className="stf-card-radio">
                <Check size={11} strokeWidth={3} />
              </span>
            </div>
            <span className="stf-card-title">Doctor</span>
            <span className="stf-card-desc">Course lecturer &amp; primary instructor</span>
            <span className="stf-card-badge">Lectures</span>
          </button>

          <button
            type="button"
            role="radio"
            aria-checked={role === 'TeachingAssistant'}
            className={`stf-choice-card ${role === 'TeachingAssistant' ? 'selected' : ''}`}
            onClick={() => setRole('TeachingAssistant')}
          >
            <div className="stf-card-header">
              <span className="stf-card-icon-pill">
                <UserRound size={18} />
              </span>
              <span className="stf-card-radio">
                <Check size={11} strokeWidth={3} />
              </span>
            </div>
            <span className="stf-card-title">Teaching Assistant</span>
            <span className="stf-card-desc">Tutorials, sections &amp; lab sessions</span>
            <span className="stf-card-badge">Sections &amp; Labs</span>
          </button>
        </div>
      </div>

      {/* Employment Type Selection */}
      <div className="stf-form-section">
        <div className="stf-label">
          <span>Employment type</span>
        </div>
        <div className="stf-cards-grid" role="radiogroup" aria-label="Employment type">
          <button
            type="button"
            role="radio"
            aria-checked={employmentType === 'FullTime'}
            className={`stf-choice-card ${employmentType === 'FullTime' ? 'selected' : ''}`}
            onClick={() => setEmploymentType('FullTime')}
          >
            <div className="stf-card-header">
              <span className="stf-card-icon-pill">
                <Briefcase size={17} />
              </span>
              <span className="stf-card-radio">
                <Check size={11} strokeWidth={3} />
              </span>
            </div>
            <span className="stf-card-title">Full-time</span>
            <span className="stf-card-desc">Permanent faculty member</span>
            <span className="stf-card-badge">Full appointment</span>
          </button>

          <button
            type="button"
            role="radio"
            aria-checked={employmentType === 'PartTime'}
            className={`stf-choice-card ${employmentType === 'PartTime' ? 'selected' : ''}`}
            onClick={() => setEmploymentType('PartTime')}
          >
            <div className="stf-card-header">
              <span className="stf-card-icon-pill">
                <Clock size={17} />
              </span>
              <span className="stf-card-radio">
                <Check size={11} strokeWidth={3} />
              </span>
            </div>
            <span className="stf-card-title">Part-time</span>
            <span className="stf-card-desc">Adjunct or seconded staff (منتدب)</span>
            <span className="stf-card-badge">Adjunct / منتدب</span>
          </button>
        </div>
      </div>

      {/* Available teaching days (R-STF-17) */}
      <div className="stf-form-section">
        <div className="stf-label" style={{ display: 'flex', alignItems: 'center', justifyContent: 'space-between', gap: 8 }}>
          <span>Available teaching days</span>
          <AvailabilityBadge staff={{ ...availability, employmentType }} />
        </div>
        <div className="avail-editor">
          <div className="avail-days-row" role="group" aria-label="Available teaching days">
            {DAYS.map((d) => (
              <button key={d} type="button" className="avail-day" aria-pressed={availDays.includes(d)} onClick={() => setAvailDays(toggleDay(availDays, d))}>
                <strong>{DAY_SHORT[d]}</strong>
                <small>{d}</small>
              </button>
            ))}
          </div>
          <div className="avail-status-row">
            <div className="avail-seg" role="radiogroup" aria-label="How certain these days are">
              {(['Provisional', 'Confirmed'] as const).map((st) => (
                <button key={st} type="button" role="radio" aria-checked={availability.availabilityStatus === st} disabled={availDays.length === 0} onClick={() => setAvailStatus(st)}>
                  {st}
                </button>
              ))}
            </div>
            {availDays.length > 0 && <button type="button" className="btn btn-ghost btn-sm" onClick={() => setAvailDays([])}>Clear days</button>}
          </div>
          <p className="avail-help">
            {availability.availabilityStatus === 'Provisional'
              ? <><strong>Provisional:</strong> days seen in the published timetable, not confirmed with the person. Sessions on other days are still allowed, with a warning.</>
              : availability.availabilityStatus === 'Confirmed'
              ? <><strong>Confirmed:</strong> agreed with the person. New sessions on other days are not allowed; existing sessions are kept and flagged.</>
              : employmentType === 'PartTime'
              ? <><strong>Not set.</strong> Part-time (adjunct) staff should have their days set. Until then their sessions are allowed but flagged.</>
              : <><strong>Not set.</strong> Full-time staff without days are not restricted. Select days only if this person has a known restriction.</>}
          </p>
        </div>
      </div>

      {/* Account Status (when editing existing member) */}
      {member && (
        <div className="stf-form-section">
          <div className="stf-label">
            <span>Status</span>
          </div>
          <div className="stf-cards-grid" role="radiogroup" aria-label="Status">
            <button
              type="button"
              role="radio"
              aria-checked={isActive}
              className={`stf-choice-card ${isActive ? 'selected' : ''}`}
              onClick={() => setIsActive(true)}
            >
              <div className="stf-card-header">
                <span className="stf-card-icon-pill">
                  <span className="stf-status-dot active" />
                </span>
                <span className="stf-card-radio">
                  <Check size={11} strokeWidth={3} />
                </span>
              </div>
              <span className="stf-card-title">Active</span>
              <span className="stf-card-desc">Eligible for new course &amp; session assignments</span>
            </button>

            <button
              type="button"
              role="radio"
              aria-checked={!isActive}
              className={`stf-choice-card ${!isActive ? 'selected' : ''}`}
              onClick={() => setIsActive(false)}
            >
              <div className="stf-card-header">
                <span className="stf-card-icon-pill">
                  <span className="stf-status-dot inactive" />
                </span>
                <span className="stf-card-radio">
                  <Check size={11} strokeWidth={3} />
                </span>
              </div>
              <span className="stf-card-title">Inactive</span>
              <span className="stf-card-desc">Restricted from new assignments</span>
            </button>
          </div>

          {member && !isActive && member.isActive && member.sessionAssignments > 0 && (
            <div className="stf-notice-warn">
              <TriangleAlert size={18} />
              <div>
                <strong>Assigned to {member.sessionAssignments} session{member.sessionAssignments !== 1 ? 's' : ''}</strong>
                <div>They will stay assigned and be flagged on the timetable with a warning indicator.</div>
              </div>
            </div>
          )}
        </div>
      )}
    </Modal>
  )
}


// ── Excel import ─────────────────────────────────────────────────────────

const rowLabel = (r: StaffImportRow) => (
  <>
    <strong>{r.fullName ?? r.email ?? `Row ${r.rowNumber}`}</strong>
    {r.email && <span className="muted">{r.email}</span>}
    {r.role && <span className={`badge ${r.role === 'Doctor' ? 'badge-accent' : ''}`}>{r.role === 'Doctor' ? 'Doctor' : 'Teaching Assistant'}</span>}
    {r.employmentType && <span className="badge">{employmentTypeLabel(r.employmentType)}</span>}
  </>
)

function StaffImportModal({ onClose }: { onClose: () => void }) {
  const queryClient = useQueryClient()
  const toast = useToast()
  const [file, setFile] = useState<File | null>(null)
  const [isDragActive, setIsDragActive] = useState(false)
  const [isBusy, setIsBusy] = useState(false)
  const [error, setError] = useState<string | null>(null)
  const [preview, setPreview] = useState<StaffImportPreviewResult | null>(null)
  const [decisions, setDecisions] = useState<Record<number, StaffImportAction>>({})
  const [result, setResult] = useState<StaffImportCommitResult | null>(null)

  const phase = result ? 'result' : preview ? 'preview' : 'select'

  const handleDownloadTemplate = async () => {
    try {
      await api.downloadBlob('/api/staff/import-template', 'Staff_Import_Template.xlsx')
    } catch (err) {
      setError(errorMessage(err))
    }
  }

  const handlePreview = async () => {
    if (!file || isBusy) return
    setIsBusy(true)
    setError(null)
    try {
      const res = await api.uploadFile<StaffImportPreviewResult>('/api/staff/import-preview', file)
      setPreview(res)
      const initial: Record<number, StaffImportAction> = {}
      for (const r of res.rows) if (r.status === 'Duplicate') initial[r.rowNumber] = 'Skip'
      setDecisions(initial)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setIsBusy(false)
    }
  }

  const handleBack = () => {
    setPreview(null)
    setDecisions({})
    setFile(null)
    setError(null)
  }

  const handleCommit = async () => {
    if (!preview || isBusy) return
    setIsBusy(true)
    setError(null)
    const rows: StaffImportCommitRow[] = preview.rows
      .filter((r) => r.status === 'New' || r.status === 'Duplicate')
      .map((r) => ({
        rowNumber: r.rowNumber,
        email: r.email,
        fullName: r.fullName!,
        role: r.role!,
        employmentType: r.employmentType!,
        isActive: r.isActive ?? true,
        action: r.status === 'New' ? 'Create' : (decisions[r.rowNumber] ?? 'Skip'),
      }))
    try {
      const res = await api.post<StaffImportCommitResult>('/api/staff/import-commit', { rows })
      setResult(res)
      queryClient.invalidateQueries({ queryKey: keys.staff })
      toast.success(`Import complete: ${res.createdCount} created, ${res.updatedCount} updated`)
    } catch (err) {
      setError(errorMessage(err))
    } finally {
      setIsBusy(false)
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

  const invalidRows = preview?.rows.filter((r) => r.status === 'Invalid' || r.status === 'DuplicateInFile') ?? []
  const newRows = preview?.rows.filter((r) => r.status === 'New') ?? []
  const duplicateRows = preview?.rows.filter((r) => r.status === 'Duplicate') ?? []
  const updateCount = duplicateRows.filter((r) => decisions[r.rowNumber] === 'Update').length

  return (
    <Modal
      title={phase === 'result' ? 'Import completed' : phase === 'preview' ? 'Review import' : 'Import staff from Excel'}
      subtitle={
        phase === 'result' ? 'Summary of created, updated, skipped, and invalid rows'
          : phase === 'preview' ? 'Nothing is saved yet. Review every row, decide what to do with duplicates, then import.'
            : 'Upload Doctors and Teaching Assistants at once using a clean Excel template.'
      }
      onClose={onClose}
      busy={isBusy}
      wide={phase !== 'select'}
      footer={
        phase === 'result' ? (
          <button className="btn btn-primary" onClick={onClose}>Done</button>
        ) : phase === 'preview' ? (
          <>
            <button className="btn" onClick={handleBack} disabled={isBusy}>Back</button>
            <button className="btn btn-primary" disabled={isBusy || (newRows.length === 0 && duplicateRows.length === 0)} onClick={handleCommit}>
              {isBusy ? <><Spinner /> Importing...</> : `Import ${newRows.length + updateCount} staff member(s)`}
            </button>
          </>
        ) : (
          <>
            <button className="btn" onClick={onClose} disabled={isBusy}>Cancel</button>
            <button className="btn btn-primary" disabled={!file || isBusy} onClick={handlePreview}>
              {isBusy ? <><Spinner /> Checking...</> : 'Preview import'}
            </button>
          </>
        )
      }
    >
      {error && <ErrorNotice error={error} />}

      {phase === 'select' && (
        <div className="stack" style={{ gap: 16 }}>
          <div className="row" style={{ justifyContent: 'space-between', alignItems: 'center', background: 'var(--surface-2)', padding: '10px 14px', borderRadius: 'var(--radius-sm)' }}>
            <div>
              <div style={{ fontWeight: 600, fontSize: 13 }}>Need the file layout?</div>
              <div className="small muted">Download a pre-formatted Excel template with the required columns.</div>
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
            onClick={() => document.getElementById('bulk-staff-file-input')?.click()}
          >
            <input id="bulk-staff-file-input" type="file" accept=".xlsx,.xls,.csv" onChange={handleFileChange} />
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
      )}

      {phase === 'preview' && preview && (
        <div className="stack" style={{ gap: 16 }}>
          <div className="import-summary-cards" style={{ gridTemplateColumns: 'repeat(3, 1fr)' }}>
            <div className="import-stat-card imported">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><CheckCircle2 size={16} /><span className="lbl">New</span></div>
              <div className="val">{preview.newCount}</div>
            </div>
            <div className="import-stat-card skipped">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><AlertTriangle size={16} /><span className="lbl">Duplicate emails</span></div>
              <div className="val">{preview.duplicateCount}</div>
            </div>
            <div className="import-stat-card error">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><XCircle size={16} /><span className="lbl">Invalid</span></div>
              <div className="val">{preview.invalidCount}</div>
            </div>
          </div>

          {newRows.length > 0 && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>✓ {newRows.length} new staff member{newRows.length === 1 ? '' : 's'}:</div>
              <div className="import-results-list">
                {newRows.map((r) => (
                  <div key={r.rowNumber} className="import-result-item">
                    <span className="badge badge-ok">Row {r.rowNumber}</span>
                    {rowLabel(r)}
                  </div>
                ))}
              </div>
            </div>
          )}

          {duplicateRows.length > 0 && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>
                ⚠ {duplicateRows.length} email{duplicateRows.length === 1 ? '' : 's'} already {duplicateRows.length === 1 ? 'exists' : 'exist'} — decide what to do with each:
              </div>
              <div className="stack" style={{ gap: 8 }}>
                {duplicateRows.map((r) => (
                  <div key={r.rowNumber} className="card card-pad" style={{ fontSize: 13 }}>
                    <div className="row" style={{ justifyContent: 'space-between', flexWrap: 'wrap', gap: 8 }}>
                      <span className="badge">Row {r.rowNumber}</span>
                      <Segmented
                        options={[{ value: 'Skip' as StaffImportAction, label: 'Skip' }, { value: 'Update' as StaffImportAction, label: 'Update existing' }]}
                        value={decisions[r.rowNumber] ?? 'Skip'}
                        onChange={(v) => setDecisions((d) => ({ ...d, [r.rowNumber]: v }))}
                      />
                    </div>
                    <div className="row" style={{ marginTop: 8, gap: 24, flexWrap: 'wrap' }}>
                      <div>
                        <div className="small muted">Existing record</div>
                        <strong>{r.existingFullName}</strong>
                        <div className="small muted">{r.email}</div>
                        <div className="small">{r.existingRole === 'Doctor' ? 'Doctor' : 'Teaching Assistant'} · {r.existingEmploymentType && employmentTypeLabel(r.existingEmploymentType)} · {r.existingIsActive ? 'Active' : 'Inactive'}</div>
                      </div>
                      <div>
                        <div className="small muted">In uploaded file</div>
                        <strong>{r.fullName}</strong>
                        <div className="small muted">{r.email}</div>
                        <div className="small">{r.role === 'Doctor' ? 'Doctor' : 'Teaching Assistant'} · {r.employmentType && employmentTypeLabel(r.employmentType)} · {r.isActive ? 'Active' : 'Inactive'}</div>
                      </div>
                    </div>
                  </div>
                ))}
              </div>
            </div>
          )}

          {invalidRows.length > 0 && (
            <div>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>✕ {invalidRows.length} row{invalidRows.length === 1 ? '' : 's'} will not be imported:</div>
              <div className="import-results-list">
                {invalidRows.map((r) => (
                  <div key={r.rowNumber} className="import-result-item" style={{ color: 'var(--danger, #ef4444)' }}>
                    <span className="badge" style={{ borderColor: 'currentColor', color: 'inherit' }}>Row {r.rowNumber}</span>
                    {(r.fullName || r.email) && <strong>{r.fullName ?? r.email} — </strong>}
                    <span>{r.message}</span>
                  </div>
                ))}
              </div>
            </div>
          )}
        </div>
      )}

      {phase === 'result' && result && (
        <div className="stack" style={{ gap: 16 }}>
          <div className="import-summary-cards" style={{ gridTemplateColumns: 'repeat(4, 1fr)' }}>
            <div className="import-stat-card imported">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><CheckCircle2 size={16} /><span className="lbl">Created</span></div>
              <div className="val">{result.createdCount}</div>
            </div>
            <div className="import-stat-card imported">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><CheckCircle2 size={16} /><span className="lbl">Updated</span></div>
              <div className="val">{result.updatedCount}</div>
            </div>
            <div className="import-stat-card skipped">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><AlertTriangle size={16} /><span className="lbl">Skipped</span></div>
              <div className="val">{result.skippedCount}</div>
            </div>
            <div className="import-stat-card error">
              <div className="row" style={{ alignItems: 'center', gap: 6 }}><XCircle size={16} /><span className="lbl">Errors</span></div>
              <div className="val">{result.errorCount}</div>
            </div>
          </div>

          {([
            ['created', 'Created', result.created] as const,
            ['updated', 'Updated', result.updated] as const,
            ['skipped', 'Skipped', result.skipped] as const,
            ['errors', 'Errors', result.errors] as const,
          ]).map(([key, label, items]) => items.length > 0 && (
            <div key={key}>
              <div style={{ fontWeight: 600, fontSize: 13, marginBottom: 6 }}>{label} ({items.length}):</div>
              <div className="import-results-list">
                {items.map((item) => (
                  <div key={item.rowNumber} className="import-result-item" style={key === 'errors' ? { color: 'var(--danger, #ef4444)' } : undefined}>
                    <span className="badge">Row {item.rowNumber}</span>
                    {item.fullName && <strong>{item.fullName}</strong>}
                    <span className="small muted">{item.message}</span>
                  </div>
                ))}
              </div>
            </div>
          ))}
        </div>
      )}
    </Modal>
  )
}
