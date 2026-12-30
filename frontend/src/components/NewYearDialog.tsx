import { useState } from 'react'
import { api } from '../api/client'
import { keys, useApiMutation } from '../api/hooks'
import { ErrorNotice, Field, Modal } from './ui'

export default function NewYearDialog({ onClose, onCreated }: { onClose: () => void; onCreated: (yearId: number) => void }) {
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
