import { loadExportBranding } from './exportBranding.ts'
import { exportFileName, exportHeading, layoutTimetable } from './timetableExport.ts'
import type { Session } from './types.ts'

export type ExportFormat = 'pdf' | 'docx'

export interface TimetableExportRequest {
  format: ExportFormat
  termLabel: string
  /** What is shown, in words: "Business · Level 3 · Group 2". It becomes the title and the file name. */
  viewLabel: string
  /** The sessions on screen right now (the current level or group), exactly as the grid shows them. */
  sessions: readonly Session[]
  /** A view that mixes groups (a level) names the groups in each block; a single group does not need to. */
  showGroups: boolean
}

function download(blob: Blob, name: string) {
  const url = URL.createObjectURL(blob)
  const link = document.createElement('a')
  link.href = url
  link.download = name
  document.body.appendChild(link)
  link.click()
  link.remove()
  setTimeout(() => URL.revokeObjectURL(url), 10_000)
}

/**
 * Exports the timetable on screen as a PDF or Word file (R-EXP-01) and downloads it. The university and faculty names and logos the admin
 * saved are put on top (R-EXP-02). The PDF and Word builders are loaded only now, so they cost nothing until someone exports.
 */
export async function exportTimetable(request: TimetableExportRequest): Promise<string> {
  const branding = await loadExportBranding()
  const { title, subtitle } = exportHeading({ termLabel: request.termLabel, viewLabel: request.viewLabel })
  const document_ = {
    title,
    subtitle,
    days: layoutTimetable(request.sessions, request.showGroups),
    branding,
    generatedOn: new Date().toLocaleDateString('en-GB', { day: '2-digit', month: 'short', year: 'numeric' }),
  }

  const name = exportFileName(`${title} · ${request.termLabel}`, request.format)
  const blob = request.format === 'pdf'
    ? (await import('./exportPdf.ts')).buildPdf(document_)
    : await (await import('./exportDocx.ts')).buildDocx(document_)
  download(blob, name)
  return name
}
