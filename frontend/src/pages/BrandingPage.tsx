import { useEffect, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import { Check, ImagePlus, Trash2 } from 'lucide-react'
import { api } from '../api/client'
import { useApiMutation } from '../api/hooks'
import type { BrandingInfo } from '../api/exportBranding'
import { ErrorNotice } from '../components/ui'
import './branding.css'

const KEY = ['branding'] as const
const MAX_BYTES = 2 * 1024 * 1024

type Which = 'university' | 'faculty'

/** One logo: a preview, a button to choose a PNG or JPEG, and a button to remove it. The change is saved as soon as a file is chosen. */
function LogoCard({ which, title, has, version }: { which: Which; title: string; has: boolean; version: number }) {
  const input = useRef<HTMLInputElement>(null)
  const [problem, setProblem] = useState<string | null>(null)
  const upload = useApiMutation((file: File) => api.uploadFile<BrandingInfo>(`/api/branding/${which}-logo`, file), [KEY], undefined, { successMessage: `${title} saved` })
  const remove = useApiMutation(() => api.del<BrandingInfo>(`/api/branding/${which}-logo`), [KEY], undefined, { successMessage: `${title} removed` })

  const choose = (file: File | undefined) => {
    setProblem(null)
    if (!file) return
    // The server checks the real content; this only saves a pointless upload.
    if (!/^image\/(png|jpeg)$/.test(file.type)) { setProblem('Choose a PNG or JPEG image.'); return }
    if (file.size > MAX_BYTES) { setProblem('The image is over 2 MB. Choose a smaller one.'); return }
    upload.mutate(file)
  }

  return (
    <div className="card card-pad brand-logo">
      <h3>{title}</h3>
      <div className="brand-preview" aria-label={`${title} preview`}>
        {has ? <img src={`/api/branding/${which}-logo?v=${version}`} alt={title} /> : <span>No logo yet</span>}
      </div>
      <input ref={input} type="file" accept="image/png,image/jpeg" hidden onChange={(e) => { choose(e.target.files?.[0]); e.target.value = '' }} />
      <div className="brand-actions">
        <button type="button" className="btn" disabled={upload.isPending} onClick={() => input.current?.click()}>
          <ImagePlus size={15} /> {upload.isPending ? 'Uploading…' : has ? 'Replace' : 'Choose image'}
        </button>
        {has && <button type="button" className="btn btn-danger" disabled={remove.isPending} onClick={() => remove.mutate(undefined)}><Trash2 size={15} /> Remove</button>}
      </div>
      {problem && <p className="brand-problem" role="alert">{problem}</p>}
      <ErrorNotice error={upload.error ?? remove.error} />
    </div>
  )
}

/**
 * The university and faculty identity that every exported timetable carries (R-EXP-02). An admin sets the two names and the two logos
 * once here; PDF and Word exports pick them up, so nobody has to upload anything when exporting.
 */
export default function BrandingPage() {
  const branding = useQuery({ queryKey: KEY, queryFn: () => api.get<BrandingInfo>('/api/branding') })
  const info = branding.data
  const [university, setUniversity] = useState('')
  const [faculty, setFaculty] = useState('')
  useEffect(() => { if (info) { setUniversity(info.universityName); setFaculty(info.facultyName) } }, [info?.universityName, info?.facultyName]) // eslint-disable-line react-hooks/exhaustive-deps

  const save = useApiMutation(() => api.put<BrandingInfo>('/api/branding', { universityName: university, facultyName: faculty }), [KEY], undefined, { successMessage: 'Names saved' })
  const dirty = !!info && (university.trim() !== info.universityName || faculty.trim() !== info.facultyName)

  return (
    <div className="page">
      <div className="page-header">
        <div>
          <h1>Export identity</h1>
          <p>The university and faculty names and logos printed at the top of every timetable exported as PDF or Word. Set them once; nobody uploads anything when exporting.</p>
        </div>
      </div>

      <div className="card card-pad brand-names">
        <label className="field"><span>University name</span><input className="input" value={university} maxLength={200} onChange={(e) => setUniversity(e.target.value)} placeholder="e.g. Egyptian Russian University" /></label>
        <label className="field"><span>Faculty name</span><input className="input" value={faculty} maxLength={200} onChange={(e) => setFaculty(e.target.value)} placeholder="e.g. Faculty of Business" /></label>
        <div className="brand-actions">
          <button type="button" className="btn btn-primary" disabled={!dirty || save.isPending} onClick={() => save.mutate(undefined)}><Check size={15} /> {save.isPending ? 'Saving…' : 'Save names'}</button>
        </div>
        <ErrorNotice error={save.error} />
      </div>

      <div className="brand-logos">
        <LogoCard which="university" title="University logo" has={!!info?.hasUniversityLogo} version={info?.version ?? 0} />
        <LogoCard which="faculty" title="Faculty logo" has={!!info?.hasFacultyLogo} version={info?.version ?? 0} />
      </div>
      <p className="brand-hint">Logos are PNG or JPEG, up to 2 MB. The university logo is printed on the left of the header and the faculty logo on the right.</p>
    </div>
  )
}
