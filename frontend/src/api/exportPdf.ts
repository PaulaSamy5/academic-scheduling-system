import { jsPDF } from 'jspdf'
import { fitInside, type ExportBranding } from './exportBranding.ts'
import { PERIOD_TIMES, rowSlots, type ExportDay } from './timetableExport.ts'
import { PERIODS, type SessionType } from './types.ts'

export interface ExportDocument {
  title: string
  subtitle: string
  days: ExportDay[]
  branding: ExportBranding
  /** Shown in the footer, already formatted. */
  generatedOn: string
}

type Rgb = [number, number, number]

/** Soft, print-friendly fills (they stay readable on a black-and-white printer). */
const FILL: Record<SessionType, Rgb> = { Lecture: [219, 234, 254], Tutorial: [220, 252, 231], Lab: [254, 243, 199] }
const GRID: Rgb = [170, 176, 186]
const INK: Rgb = [24, 30, 42]
const FAINT: Rgb = [110, 118, 130]

const PAGE = { width: 297, height: 210, margin: 10 }
const DAY_COL = 20
const HEADER_ROW = 9
const MIN_ROW = 13
const PAD = 1.3
const LINE_HEIGHT = 1.18
const PT = 0.3528   // millimetres per point

/**
 * A landscape A4 PDF of the timetable (R-EXP-01): the saved logos and names on top, then the Day x Period grid. A day that does not fit
 * on the page moves to the next page, which repeats the period header. The font shrinks first, so a normal group still fits on one page.
 */
export function buildPdf(input: ExportDocument): Blob {
  const doc = new jsPDF({ orientation: 'landscape', unit: 'mm', format: 'a4' })
  const gridWidth = PAGE.width - 2 * PAGE.margin
  const periodWidth = (gridWidth - DAY_COL) / PERIODS.length
  const bottom = PAGE.height - PAGE.margin - 5

  const textHeight = (lineCount: number, fontSize: number) => lineCount * fontSize * PT * LINE_HEIGHT

  // The wrapped lines of each block depend on its width and the font size, so measure with the real font.
  const wrapped = (lines: string[], width: number, fontSize: number) => {
    doc.setFontSize(fontSize)
    return lines.flatMap((line, i) => {
      doc.setFont('helvetica', i === 0 ? 'bold' : 'normal')
      return doc.splitTextToSize(line, width - 2 * PAD) as string[]
    })
  }

  const layout = (fontSize: number) => input.days.map((d) => ({
    day: d.day,
    rows: d.rows.map((row) => {
      const slots = rowSlots(row)
      const measured = slots.map((s) => (s.kind === 'cell' ? wrapped(s.cell.lines, s.cell.span * periodWidth, fontSize) : []))
      const height = Math.max(MIN_ROW, ...measured.map((m) => textHeight(m.length, fontSize) + 2 * PAD))
      return { slots, height }
    }),
  }))

  const identityHeight = 31
  const gridTop = PAGE.margin + identityHeight
  const total = (fontSize: number) => layout(fontSize).reduce((n, d) => n + d.rows.reduce((m, r) => m + r.height, 0), 0)
  const fontSize = [8, 7.5, 7, 6.5, 6].find((f) => gridTop + HEADER_ROW + total(f) <= bottom) ?? 6.5
  const days = layout(fontSize)

  const drawIdentity = () => {
    const { universityLogo, facultyLogo, universityName, facultyName } = input.branding
    const box = { width: 42, height: 20 }
    if (universityLogo) {
      const size = fitInside(universityLogo, box.width, box.height)
      doc.addImage(universityLogo.bytes, universityLogo.format, PAGE.margin, PAGE.margin + (box.height - size.height) / 2, size.width, size.height)
    }
    if (facultyLogo) {
      const size = fitInside(facultyLogo, box.width, box.height)
      doc.addImage(facultyLogo.bytes, facultyLogo.format, PAGE.width - PAGE.margin - size.width, PAGE.margin + (box.height - size.height) / 2, size.width, size.height)
    }

    const centre = PAGE.width / 2
    let y = PAGE.margin + 4.5
    doc.setTextColor(...INK)
    if (universityName) { doc.setFont('helvetica', 'bold'); doc.setFontSize(14); doc.text(universityName, centre, y, { align: 'center' }); y += 6 }
    if (facultyName) { doc.setFont('helvetica', 'normal'); doc.setFontSize(11.5); doc.text(facultyName, centre, y, { align: 'center' }); y += 6 }
    y = Math.max(y, PAGE.margin + 13) + 2.5
    doc.setFont('helvetica', 'bold'); doc.setFontSize(13); doc.text(input.title, centre, y, { align: 'center' })
    doc.setFont('helvetica', 'normal'); doc.setFontSize(9.5); doc.setTextColor(...FAINT); doc.text(input.subtitle, centre, y + 5, { align: 'center' })
  }

  const drawPeriodHeader = (y: number) => {
    doc.setDrawColor(...GRID); doc.setLineWidth(0.2)
    doc.setFillColor(238, 241, 245); doc.rect(PAGE.margin, y, DAY_COL, HEADER_ROW, 'FD')
    doc.setTextColor(...INK); doc.setFont('helvetica', 'bold'); doc.setFontSize(8.5)
    doc.text('Day', PAGE.margin + DAY_COL / 2, y + HEADER_ROW / 2 + 1, { align: 'center' })
    PERIODS.forEach((p, i) => {
      const x = PAGE.margin + DAY_COL + i * periodWidth
      doc.setFillColor(238, 241, 245); doc.rect(x, y, periodWidth, HEADER_ROW, 'FD')
      doc.setTextColor(...INK); doc.setFont('helvetica', 'bold'); doc.setFontSize(8.5)
      doc.text(`Period ${p}`, x + periodWidth / 2, y + 3.7, { align: 'center' })
      doc.setFont('helvetica', 'normal'); doc.setFontSize(7); doc.setTextColor(...FAINT)
      doc.text(PERIOD_TIMES[p], x + periodWidth / 2, y + 7.2, { align: 'center' })
    })
  }

  drawIdentity()
  drawPeriodHeader(gridTop)
  let y = gridTop + HEADER_ROW

  for (const d of days) {
    const block = d.rows.reduce((n, r) => n + r.height, 0)
    if (y + block > bottom && y > gridTop + HEADER_ROW) {
      doc.addPage()
      y = PAGE.margin
      drawPeriodHeader(y)
      y += HEADER_ROW
    }

    // The day's own cell spans every row it needs.
    doc.setDrawColor(...GRID); doc.setLineWidth(0.2)
    doc.setFillColor(238, 241, 245); doc.rect(PAGE.margin, y, DAY_COL, block, 'FD')
    doc.setTextColor(...INK); doc.setFont('helvetica', 'bold'); doc.setFontSize(9)
    doc.text(d.day, PAGE.margin + DAY_COL / 2, y + block / 2 + 1.2, { align: 'center' })

    let rowY = y
    for (const row of d.rows) {
      // The empty grid first, then the blocks over it.
      for (let i = 0; i < PERIODS.length; i++) {
        doc.setDrawColor(...GRID); doc.setFillColor(255, 255, 255)
        doc.rect(PAGE.margin + DAY_COL + i * periodWidth, rowY, periodWidth, row.height, 'FD')
      }

      let col = 0
      row.slots.forEach((slot) => {
        if (slot.kind === 'empty') { col += slot.span; return }
        const x = PAGE.margin + DAY_COL + col * periodWidth
        const width = slot.cell.span * periodWidth
        doc.setFillColor(...FILL[slot.cell.type]); doc.setDrawColor(...GRID)
        doc.rect(x, rowY, width, row.height, 'FD')
        doc.setTextColor(...INK)
        doc.setFontSize(fontSize)
        let ty = rowY + PAD + fontSize * PT * 0.85
        // Lines wrap per original line; the first (course code and type) is bold, the rest regular.
        slot.cell.lines.forEach((line, li) => {
          doc.setFont('helvetica', li === 0 ? 'bold' : 'normal')
          for (const part of doc.splitTextToSize(line, width - 2 * PAD) as string[]) {
            if (ty > rowY + row.height - 0.5) return
            doc.text(part, x + PAD, ty)
            ty += fontSize * PT * LINE_HEIGHT
          }
        })
        col += slot.cell.span
      })
      rowY += row.height
    }

    y += block
  }

  // Footer on every page: when it was made, and the page number.
  const pages = doc.getNumberOfPages()
  for (let p = 1; p <= pages; p++) {
    doc.setPage(p)
    doc.setFont('helvetica', 'normal'); doc.setFontSize(7.5); doc.setTextColor(...FAINT)
    doc.text(`Generated ${input.generatedOn}`, PAGE.margin, PAGE.height - PAGE.margin + 1)
    doc.text(`Page ${p} of ${pages}`, PAGE.width - PAGE.margin, PAGE.height - PAGE.margin + 1, { align: 'right' })
  }

  return doc.output('blob')
}
