import { useEffect, useMemo, useRef, useState, type ReactNode } from 'react'
import { useMutation, useQueryClient } from '@tanstack/react-query'
import { CheckCircle2, Download, FileSpreadsheet, Info, TriangleAlert } from 'lucide-react'
import { audienceImportApi, keys } from '../api/hooks'
import type {
  AudienceImportAudienceRow,
  AudienceImportCommitResult,
  AudienceImportPreview,
  AudienceImportResolution,
} from '../api/types'
import { ErrorNotice, Field, Modal } from '../components/ui'
import { useTermSelection } from '../state/TermContext'

/**
 * Bringing in the Course & Audience workbook, in three steps:
 *   1. choose the workbook and the term it is for
 *   2. review the report (nothing has been written) and point any unmatched rows at a real option
 *   3. confirm — only then is anything written, in one transaction
 *
 * Departments and specializations are never created: a row that can't be matched to the structure that exists is
 * reported, and is skipped unless you choose a real option for it. Importing the same workbook again changes nothing.
 */
export default function AudienceImportDialog({ initialTermId, onClose }: { initialTermId: number; onClose: () => void }) {
  const { years } = useTermSelection()
  const client = useQueryClient()
  const terms = years.flatMap((y) => y.terms)

  const [termId, setTermId] = useState(initialTermId)
  const [file, setFile] = useState<File | null>(null)
  const [preview, setPreview] = useState<AudienceImportPreview | null>(null)
  const [choices, setChoices] = useState<Record<number, string>>({})
  const [importAnyway, setImportAnyway] = useState<Set<number>>(new Set())
  const [result, setResult] = useState<AudienceImportCommitResult | null>(null)
  const [confirmingClear, setConfirmingClear] = useState(false)

  const resolutions = useMemo<AudienceImportResolution[]>(
    () => [
      ...Object.entries(choices).map(([row, choice]) => ({ row: Number(row), choice, sheet: 'audience' as const })),
      ...[...importAnyway].map((row) => ({ row, choice: 'import', sheet: 'catalog' as const })),
    ],
    [choices, importAnyway],
  )

  const previewMutation = useMutation({
    mutationFn: (r: AudienceImportResolution[]) => audienceImportApi.preview(termId, file!, r),
    onSuccess: setPreview,
  })
  const commit = useMutation({
    mutationFn: () => audienceImportApi.commit(termId, file!, resolutions),
    onSuccess: (r) => {
      setResult(r)
      void client.invalidateQueries({ queryKey: keys.offerings(termId) })
      void client.invalidateQueries({ queryKey: keys.courses })
    },
  })

  // Every pick can change the outcome (overlaps are checked against what the other rows add), so ask the server again.
  const first = useRef(true)
  useEffect(() => {
    if (first.current) { first.current = false; return }
    if (preview && file) previewMutation.mutate(resolutions)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [resolutions])

  const busy = previewMutation.isPending || commit.isPending
  const term = terms.find((t) => t.id === termId)
  const t = preview?.totals

  function choose(row: number, key: string) {
    setChoices((c) => {
      const next = { ...c }
      if (key === '') delete next[row]
      else next[row] = key
      return next
    })
  }

  const needsChoice = preview?.audiences.filter((a) => a.status === 'NeedsChoice' || a.chosenKey !== null) ?? []
  const suggestable = needsChoice.filter((a) => a.status === 'NeedsChoice' && a.suggested)
  const held = preview?.courses.filter((c) => c.status === 'Review') ?? []
  const problems = preview?.audiences.filter((a) => a.status === 'Conflict' || a.status === 'Error') ?? []
  const skipped = preview?.audiences.filter((a) => a.status === 'Skipped') ?? []
  const willAdd = preview?.audiences.filter((a) => a.status === 'WillAdd') ?? []
  const warnings = preview?.courses.filter((c) => c.message && c.status !== 'Review') ?? []
  const nothingToImport = !t || (t.audiencesToAdd === 0 && t.coursesNew === 0)

  const footer = result ? (
    <button className="btn btn-primary" onClick={onClose}>Done</button>
  ) : (
    <>
      <button className="btn" onClick={onClose} disabled={commit.isPending}>Cancel</button>
      {!preview ? (
        <button className="btn btn-primary" disabled={!file || busy} onClick={() => previewMutation.mutate(resolutions)}>
          {previewMutation.isPending ? 'Reading…' : 'Preview import'}
        </button>
      ) : (
        <button className="btn btn-primary" disabled={nothingToImport || busy} onClick={() => commit.mutate()}>
          {commit.isPending ? 'Importing…' : `Import ${t!.coursesNew} new course(s) and ${t!.audiencesToAdd} audience(s)`}
        </button>
      )}
    </>
  )

  return (
    <Modal title="Import courses & audiences from Excel" subtitle={term ? `Into ${term.label}` : undefined} onClose={onClose} busy={previewMutation.isPending || commit.isPending} footer={footer} wide>
      <ErrorNotice error={previewMutation.error ?? commit.error} />

      {result ? (
        <div className="stack-sm">
          <p className="row" style={{ gap: 6 }}><CheckCircle2 size={16} className="accent" /> <strong>Import finished.</strong></p>
          <ul className="small" style={{ margin: 0, paddingLeft: 18 }}>
            <li>{result.coursesCreated} course(s) created</li>
            <li>{result.offeringsCreated} course(s) newly offered this term</li>
            <li>{result.audiencesAdded} audience(s) added</li>
            <li>{result.audiencesAlreadyThere} audience(s) were already there</li>
            <li>{result.rowsNotImported} row(s) were not imported (needed a choice, conflicted, had errors or were skipped)</li>
          </ul>
          <p className="muted small">Running the same workbook again changes nothing. Open the import again to resolve the remaining rows.</p>
        </div>
      ) : !preview ? (
        <div className="stack-sm">
          <p className="muted small">
            Use the official template (sheets <strong>Course Catalog</strong> and <strong>Audience Mapping</strong>). Nothing is written until you confirm on the next screen.
          </p>
          <Field label="Term the audiences are for">
            <select className="select" value={termId} onChange={(e) => setTermId(Number(e.target.value))} aria-label="Term">
              {terms.map((x) => <option key={x.id} value={x.id}>{x.label}</option>)}
            </select>
          </Field>
          <Field label="Excel workbook (.xlsx)">
            <input className="input" type="file" accept=".xlsx" onChange={(e) => setFile(e.target.files?.[0] ?? null)} />
          </Field>
          <button className="btn btn-sm" style={{ width: 'fit-content' }} onClick={() => void audienceImportApi.downloadTemplate()}>
            <Download size={14} /> Download template
          </button>
        </div>
      ) : (
        <div className="stack-sm" style={{ opacity: previewMutation.isPending ? 0.6 : 1 }}>
          <div className="row small" style={{ gap: 6, flexWrap: 'wrap' }}>
            <FileSpreadsheet size={14} /> <strong>{preview.fileName}</strong> → {preview.termLabel}
          </div>
          <div className="row-wrap" style={{ gap: 6 }}>
            <Stat n={t!.coursesNew} label="new courses" tone="ok" />
            <Stat n={t!.coursesExisting} label="courses already there" />
            <Stat n={t!.audiencesToAdd} label="audiences to add" tone="ok" />
            <Stat n={t!.audiencesAlreadyThere} label="already there" />
            <Stat n={t!.needsChoice} label="need your choice" tone={t!.needsChoice ? 'warn' : undefined} />
            <Stat n={t!.conflicts} label="overlap" tone={t!.conflicts ? 'bad' : undefined} />
            <Stat n={t!.errors} label="errors" tone={t!.errors ? 'bad' : undefined} />
            <Stat n={t!.skipped} label="skipped" />
          </div>
          <p className="muted small row" style={{ gap: 6 }}>
            <Info size={13} /> {preview.teachingPatternNote}
          </p>

          {needsChoice.length > 0 && (
            <Section
              title={`Rows that don't match the academic structure (${needsChoice.filter((a) => a.status === 'NeedsChoice').length} open)`}
              tone="warn"
              open
              note="Nothing is created. Point each row at a department or specialization that already exists, or skip it. Rows left open are not imported."
              actions={(
                <div className="stack-sm">
                  <div className="row" style={{ gap: 6, flexWrap: 'wrap' }}>
                    {suggestable.length > 0 && (
                      <button
                        className="btn btn-sm"
                        onClick={() => setChoices((c) => ({ ...c, ...Object.fromEntries(suggestable.map((a) => [a.row, a.suggested!.key])) }))}
                      >
                        Accept all {suggestable.length} suggestions
                      </button>
                    )}
                    {Object.keys(choices).length > 0 && !confirmingClear && (
                      <button className="btn btn-sm btn-ghost" onClick={() => setConfirmingClear(true)}>
                        Clear all {Object.keys(choices).length} choices
                      </button>
                    )}
                  </div>
                  {confirmingClear && (
                    <div className="row small" style={{ gap: 8, flexWrap: 'wrap', padding: '8px 10px', borderRadius: 7, background: 'var(--warn-soft)', color: 'var(--warn)' }}>
                      <TriangleAlert size={14} />
                      <span style={{ flex: '1 1 220px' }}>
                        This removes every choice you made in this section ({Object.keys(choices).length}, including skips). Those rows go back
                        to open and are not imported until you choose again.
                      </span>
                      <button className="btn btn-sm" onClick={() => setConfirmingClear(false)}>Keep my choices</button>
                      <button className="btn btn-sm btn-primary" onClick={() => { setChoices({}); setConfirmingClear(false) }}>Clear all</button>
                    </div>
                  )}
                </div>
              )}
            >
              <table className="table small">
                <thead><tr><th>Row</th><th>Course</th><th>In the file</th><th>Why</th><th style={{ minWidth: 220 }}>Map to</th></tr></thead>
                <tbody>
                  {needsChoice.map((a) => <ChoiceRow key={a.row} a={a} value={choices[a.row] ?? ''} onChange={(k) => choose(a.row, k)} />)}
                </tbody>
              </table>
            </Section>
          )}

          {held.length > 0 && (
            <Section
              title={`Held back for review (${held.length} courses)`}
              tone="warn"
              open
              note="These new courses are flagged in the template as needing verification, so they are not created (and nothing is assigned to them) unless you tick import."
            >
              <table className="table small">
                <tbody>
                  {held.map((c) => (
                    <tr key={c.row}>
                      <td><strong>{c.code}</strong></td>
                      <td>{c.name}</td>
                      <td className="muted">{c.message}</td>
                      <td>
                        <label className="row" style={{ gap: 4 }}>
                          <input
                            type="checkbox"
                            checked={importAnyway.has(c.row)}
                            onChange={(e) => setImportAnyway((s) => { const n = new Set(s); if (e.target.checked) n.add(c.row); else n.delete(c.row); return n })}
                          />
                          Import
                        </label>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </Section>
          )}

          {problems.length > 0 && (
            <Section title={`Conflicts and errors (${problems.length})`} tone="bad" open note="These rows are skipped. Fix them in the workbook and import again.">
              <RowList rows={problems} />
            </Section>
          )}

          {warnings.length > 0 && (
            <Section title={`Course notes (${warnings.length})`} tone="info" note="Existing courses keep their catalogue names; flagged rows are shown for your information.">
              <ul className="small" style={{ margin: 0, paddingLeft: 18 }}>
                {warnings.map((c) => <li key={c.row}><strong>{c.code}</strong> — {c.message}</li>)}
              </ul>
            </Section>
          )}

          {willAdd.length > 0 && (
            <Section title={`Will be added (${willAdd.length})`} tone="ok">
              <RowList rows={willAdd} showResolved />
            </Section>
          )}

          {skipped.length > 0 && (
            <Section title={`Skipped (${skipped.length})`} tone="info">
              <RowList rows={skipped} />
            </Section>
          )}
        </div>
      )}
    </Modal>
  )
}

function Stat({ n, label, tone }: { n: number; label: string; tone?: 'ok' | 'warn' | 'bad' }) {
  const color = tone === 'ok' ? 'var(--ok)' : tone === 'warn' ? 'var(--warn)' : tone === 'bad' ? 'var(--bad)' : 'var(--text-muted)'
  return (
    <span className="badge" style={{ color }}>
      <strong>{n}</strong>&nbsp;{label}
    </span>
  )
}

function Section({ title, tone, open, note, actions, children }: {
  title: string
  tone: 'ok' | 'warn' | 'bad' | 'info'
  open?: boolean
  note?: string
  actions?: ReactNode
  children: ReactNode
}) {
  const color = tone === 'ok' ? 'var(--ok)' : tone === 'warn' ? 'var(--warn)' : tone === 'bad' ? 'var(--bad)' : 'var(--text-muted)'
  return (
    <details className="card card-pad" open={open}>
      <summary style={{ cursor: 'pointer', color, fontWeight: 600 }} className="row">
        {tone === 'warn' || tone === 'bad' ? <TriangleAlert size={14} /> : null} {title}
      </summary>
      <div className="stack-sm" style={{ marginTop: 8 }}>
        {note && <p className="muted small" style={{ margin: 0 }}>{note}</p>}
        {actions}
        <div style={{ maxHeight: 320, overflow: 'auto' }}>{children}</div>
      </div>
    </details>
  )
}

function RowList({ rows, showResolved }: { rows: AudienceImportAudienceRow[]; showResolved?: boolean }) {
  return (
    <table className="table small">
      <tbody>
        {rows.map((a) => (
          <tr key={a.row}>
            <td className="muted">Row {a.row}</td>
            <td><strong>{a.courseCode}</strong></td>
            <td>{showResolved ? a.resolved : a.asWritten}</td>
            <td className="muted">{showResolved ? '' : a.message}</td>
          </tr>
        ))}
      </tbody>
    </table>
  )
}

function ChoiceRow({ a, value, onChange }: { a: AudienceImportAudienceRow; value: string; onChange: (key: string) => void }) {
  const resolved = a.status !== 'NeedsChoice'
  return (
    <tr>
      <td className="muted">{a.row}</td>
      <td><strong>{a.courseCode}</strong></td>
      <td>{a.asWritten}</td>
      <td className="muted">
        {resolved ? <span>{a.status === 'WillAdd' ? `→ ${a.resolved}` : `${a.status}: ${a.message ?? ''}`}</span> : a.message}
      </td>
      <td>
        <select className="select" value={value} onChange={(e) => onChange(e.target.value)} aria-label={`Map row ${a.row}`}>
          <option value="">{a.suggested ? 'Choose… (not imported)' : 'Choose…'}</option>
          {a.suggested && <option value={a.suggested.key}>★ Suggested: {a.suggested.label}</option>}
          {a.choices.filter((c) => c.key !== a.suggested?.key).map((c) => <option key={c.key} value={c.key}>{c.label}</option>)}
        </select>
      </td>
    </tr>
  )
}
