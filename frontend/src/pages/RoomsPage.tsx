import { useState } from 'react'
import { DoorOpen, Pencil, Plus } from 'lucide-react'
import { api } from '../api/client'
import { keys, useApiMutation, useRooms } from '../api/hooks'
import type { Room, RoomType } from '../api/types'
import { EmptyState, ErrorNotice, Field, Modal, Segmented, Spinner } from '../components/ui'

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
      <ErrorNotice error={error} />
      {isLoading ? <Spinner /> : (
        <div className="stack">
          {(['Lecture', 'Lab'] as RoomType[]).map((type) => {
            const list = rooms.filter((r) => r.type === type)
            return (
              <section key={type} className="card card-pad stack-sm">
                <h2>{type} rooms <span className="faint">({list.filter((r) => r.isActive).length} active)</span></h2>
                {list.length === 0 ? <EmptyState icon={<DoorOpen />} title={`No ${type.toLowerCase()} rooms`} /> : (
                  <div className="row-wrap">
                    {list.map((room) => (
                      <button key={room.id} className="btn" style={room.isActive ? undefined : { opacity: 0.5, textDecoration: 'line-through' }}
                        onClick={() => setEditing(room)} title={room.isActive ? 'Edit room' : 'Inactive — click to edit'}>
                        {room.code} <Pencil size={12} />
                      </button>
                    ))}
                  </div>
                )}
              </section>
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
  const save = useApiMutation(
    () => (room ? api.put(`/api/rooms/${room.id}`, { code, type, isActive }) : api.post('/api/rooms', { code, type })),
    [keys.rooms],
  )

  return (
    <Modal
      title={room ? `Edit room ${room.code}` : 'Add room'}
      onClose={onClose}
      footer={<>
        <button className="btn" onClick={onClose}>Cancel</button>
        <button className="btn btn-primary" disabled={!code.trim() || save.isPending} onClick={() => save.mutate(undefined, { onSuccess: onClose })}>Save</button>
      </>}
    >
      <ErrorNotice error={save.error} />
      <Field label="Room code"><input className="input" value={code} onChange={(e) => setCode(e.target.value)} autoFocus /></Field>
      <Field label="Type">
        <Segmented options={[{ value: 'Lecture', label: 'Lecture room' }, { value: 'Lab', label: 'Lab' }]} value={type} onChange={setType} />
      </Field>
      {room && (
        <Field label="Status" hint="Inactive rooms are no longer offered for new sessions. Existing sessions keep them.">
          <Segmented options={[{ value: 'active', label: 'Active' }, { value: 'inactive', label: 'Inactive' }]}
            value={isActive ? 'active' : 'inactive'} onChange={(v) => setIsActive(v === 'active')} />
        </Field>
      )}
    </Modal>
  )
}
