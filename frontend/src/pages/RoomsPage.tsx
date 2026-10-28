import { useState } from 'react'
import { Check, DoorOpen, FlaskConical, LayoutGrid, Pencil, Plus, Presentation } from 'lucide-react'
import { api } from '../api/client'
import { keys, useApiMutation, useRooms } from '../api/hooks'
import { roomCategory, ROOM_CATEGORY_ORDER } from '../api/roomCategories'
import type { Room, RoomType } from '../api/types'
import { EmptyState, ErrorNotice, Modal, SkeletonRows, StatusToggle } from '../components/ui'
import './rooms-users.css'

const CATEGORY_ICONS = {
  Hall: Presentation,
  Room: LayoutGrid,
  Lab: FlaskConical,
} as const

export default function RoomsPage() {
  const { data: rooms = [], isLoading, error } = useRooms()
  const [editing, setEditing] = useState<Room | 'new' | null>(null)

  return (
    <div className="page">
      <div className="page-header">
        <div>
          <h1>Rooms</h1>
          <p>Physical rooms offered when placing a session. Online sessions don't use a room.</p>
        </div>
        <button className="btn btn-primary" onClick={() => setEditing('new')}><Plus size={16} /> Add room</button>
      </div>

      {rooms.length > 0 && (
        <div className="card stat-strip">
          <div className="stat-chip"><span className="stat-value">{rooms.length}</span><span className="stat-label">Total rooms</span></div>
          <div className="stat-divider" />
          <div className="stat-chip">
            <span className="stat-value">{rooms.filter((r) => roomCategory(r) === 'Hall').length}</span>
            <span className="stat-label">Halls (مدرجات)</span>
          </div>
          <div className="stat-chip">
            <span className="stat-value">{rooms.filter((r) => roomCategory(r) === 'Room').length}</span>
            <span className="stat-label">Classrooms (قاعات عادية)</span>
          </div>
          <div className="stat-chip">
            <span className="stat-value">{rooms.filter((r) => roomCategory(r) === 'Lab').length}</span>
            <span className="stat-label">Labs (معامل)</span>
          </div>
          <div className="stat-divider" />
          <div className="stat-chip"><span className="stat-value ok">{rooms.filter((r) => r.isActive).length}</span><span className="stat-label">Active</span></div>
          <div className="stat-chip"><span className="stat-value faint">{rooms.filter((r) => !r.isActive).length}</span><span className="stat-label">Inactive</span></div>
        </div>
      )}
      <ErrorNotice error={error} />
      {isLoading ? <SkeletonRows count={4} label="Loading rooms" /> : (
        <div className="stack">
          {ROOM_CATEGORY_ORDER.map((def) => {
            const list = rooms.filter((r) => roomCategory(r) === def.key)
            const activeCount = list.filter((r) => r.isActive).length
            const Icon = CATEGORY_ICONS[def.key]
            const typeKey = def.key.toLowerCase()
            return (
              <div key={def.key} className="rooms-section">
                <div className="rooms-section-header">
                  <span className={`rooms-section-icon ${typeKey}`}>
                    <Icon size={17} />
                  </span>
                  <div className="rooms-section-title-wrap">
                    <span className="rooms-section-title">{def.label}</span>
                    <span className="rooms-section-subtitle">{def.description}</span>
                  </div>
                  <span className="rooms-section-count">{activeCount} active</span>
                </div>
                {list.length === 0
                  ? <div style={{ padding: '20px' }}><EmptyState icon={<DoorOpen />} title={`No ${def.title.toLowerCase()}`} /></div>
                  : (
                    <div className="rooms-grid">
                      {list.map((room) => (
                        <button
                          key={room.id}
                          className={`room-chip type-${typeKey} ${room.isActive ? '' : 'inactive'}`}
                          onClick={() => setEditing(room)}
                          title={room.isActive ? `Edit room ${room.code}` : `${room.code} (Inactive) — click to edit`}
                        >
                          <span className="room-chip-dot" aria-hidden="true" />
                          <span className="room-chip-icon">
                            <Icon size={16} />
                          </span>
                          <span className="room-chip-code">{room.code}</span>
                          <span className={`room-chip-badge ${typeKey}`}>{def.badgeText}</span>
                          <span className="room-chip-edit"><Pencil size={10} /> Edit</span>
                        </button>
                      ))}
                    </div>
                  )
                }
              </div>
            )
          })}
        </div>
      )}
      {editing && <RoomDialog room={editing === 'new' ? null : editing} onClose={() => setEditing(null)} />}
    </div>
  )
}

function RoomDialog({ room, onClose }: { room: Room | null; onClose: () => void }) {
  const [code, setCode] = useState(room?.code ?? '')
  const [type, setType] = useState<RoomType>(room?.type ?? 'Lecture')
  const [isActive, setIsActive] = useState(room?.isActive ?? true)
  const isLab = type === 'Lab'
  const previewCategory = roomCategory({ code, type })
  const DialogIcon = isLab ? FlaskConical : previewCategory === 'Hall' ? Presentation : LayoutGrid

  const save = useApiMutation(
    () => (room ? api.put(`/api/rooms/${room.id}`, { code, type, isActive }) : api.post('/api/rooms', { code, type })),
    [keys.rooms],
    undefined,
    { successMessage: room ? `Room ${code} updated` : `Room ${code} added` },
  )

  return (
    <Modal
      className={`modern-dialog ${isLab ? 'room-lab' : ''}`}
      title={
        <div className="dialog-head-wrap">
          <div className="dialog-icon-badge">
            {room ? <DialogIcon size={18} /> : <DoorOpen size={18} />}
          </div>
          <div className="dialog-head-titles">
            <h2 className="dialog-head-title">{room ? `Edit room ${room.code}` : 'Add room'}</h2>
            <p className="dialog-head-sub">Physical room offered when placing sessions</p>
          </div>
        </div>
      }
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!code.trim() || save.isPending} onClick={() => save.mutate(undefined, { onSuccess: onClose })}>
          {save.isPending ? 'Saving…' : 'Save room'}
        </button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <div className="dialog-field">
        <label className="dialog-label" htmlFor="room-code-input"><DoorOpen size={13} /> Room code</label>
        <input
          id="room-code-input"
          className="dialog-input code-input"
          value={code}
          onChange={(e) => setCode(e.target.value)}
          placeholder="e.g. 101, B04, LAB-2"
          autoFocus
        />
        {code.trim() && (
          <div className={`room-dialog-classification ${previewCategory.toLowerCase()}`}>
            {previewCategory === 'Hall' && (
              <span>🏛️ Classified as <strong>Lecture Hall (مدرج)</strong> — code ends with 01</span>
            )}
            {previewCategory === 'Room' && (
              <span>📋 Classified as <strong>Regular Classroom (قاعة عادية)</strong></span>
            )}
            {previewCategory === 'Lab' && (
              <span>🔬 Classified as <strong>Laboratory (معمل)</strong></span>
            )}
          </div>
        )}
        <span className="dialog-hint">Short name shown on timetable cards and conflict checker. Any code ending in 01 is classified as a lecture hall.</span>
      </div>

      <div className="dialog-field">
        <span className="dialog-label">Room type</span>
        <div className="dialog-cards-picker" role="radiogroup" aria-label="Room type">
          <button
            type="button"
            className={`dialog-card-option ${type === 'Lecture' ? 'selected' : ''}`}
            onClick={() => setType('Lecture')}
            role="radio"
            aria-checked={type === 'Lecture'}
          >
            <div className="dialog-card-top">
              <span className="dialog-card-title"><LayoutGrid size={14} /> Lecture room</span>
              <span className="dialog-card-radio">{type === 'Lecture' && <Check size={11} strokeWidth={3} />}</span>
            </div>
            <span className="dialog-card-desc">For shared lectures attended by cohorts and multiple groups. Ends in 01 for halls.</span>
          </button>
          <button
            type="button"
            className={`dialog-card-option ${type === 'Lab' ? 'selected' : ''}`}
            onClick={() => setType('Lab')}
            role="radio"
            aria-checked={type === 'Lab'}
          >
            <div className="dialog-card-top">
              <span className="dialog-card-title" style={{ color: type === 'Lab' ? 'var(--lab)' : undefined }}>
                <FlaskConical size={14} /> Lab
              </span>
              <span className="dialog-card-radio" style={type === 'Lab' ? { background: 'var(--lab)', borderColor: 'var(--lab)' } : {}}>
                {type === 'Lab' && <Check size={11} strokeWidth={3} />}
              </span>
            </div>
            <span className="dialog-card-desc">Equipped for computer or practical laboratory sessions.</span>
          </button>
        </div>
      </div>

      {room && (
        <div className="dialog-field">
          <span className="dialog-label">Availability status</span>
          <StatusToggle
            value={isActive}
            onChange={setIsActive}
            options={[
              { value: true, label: 'Active', color: 'active' },
              { value: false, label: 'Inactive', color: 'inactive' },
            ]}
            ariaLabel="Room status"
          />
          <span className="dialog-hint">Inactive rooms are no longer offered for new sessions. Existing sessions keep them.</span>
        </div>
      )}
    </Modal>
  )
}

