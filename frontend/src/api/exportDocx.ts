import {
  AlignmentType, BorderStyle, Document, Footer, HeightRule, ImageRun, Packer, PageNumber, PageOrientation, Paragraph, ShadingType, Table,
  TableCell, TableLayoutType, TableRow, TextRun, VerticalAlign, WidthType,
} from 'docx'
import { fitInside, type LogoImage } from './exportBranding.ts'
import type { ExportDocument } from './exportPdf.ts'
import { PERIOD_TIMES, rowSlots, type ExportCell } from './timetableExport.ts'
import { PERIODS, type SessionType } from './types.ts'

const FILL: Record<SessionType, string> = { Lecture: 'DBEAFE', Tutorial: 'DCFCE7', Lab: 'FEF3C7' }
const HEAD_FILL = 'EEF1F5'
const INK = '181E2A'
const FAINT = '6E7682'
const GRID = 'AAB0BA'

// A4 landscape with 1 cm margins, in twips (1/20 pt): the grid takes the full printable width.
const MARGIN = 567
const PAGE_WIDTH = 16838
const USABLE = PAGE_WIDTH - 2 * MARGIN
const DAY_COL = 1300
const PERIOD_COL = Math.floor((USABLE - DAY_COL) / PERIODS.length)
const COLUMNS = [DAY_COL, ...PERIODS.map(() => PERIOD_COL)]

const line = { style: BorderStyle.SINGLE, size: 4, color: GRID }
const borders = { top: line, bottom: line, left: line, right: line }
const none = { style: BorderStyle.NONE, size: 0, color: 'FFFFFF' }
const noBorders = { top: none, bottom: none, left: none, right: none }

const text = (value: string, opts: { bold?: boolean; size?: number; color?: string } = {}) =>
  new TextRun({ text: value, bold: opts.bold, size: opts.size ?? 16, color: opts.color ?? INK, font: 'Calibri' })

const para = (runs: TextRun[], align: (typeof AlignmentType)[keyof typeof AlignmentType] = AlignmentType.LEFT, after = 0) =>
  new Paragraph({ children: runs, alignment: align, spacing: { before: 0, after } })

const imageType = (logo: LogoImage) => (logo.format === 'JPEG' ? 'jpg' : 'png') as 'jpg' | 'png'

function logoParagraph(logo: LogoImage | null, align: (typeof AlignmentType)[keyof typeof AlignmentType]): Paragraph {
  if (!logo) return para([], align)
  // Pixels at 96 dpi: a box of about 4 x 2 cm, whatever the proportions of the logo.
  const size = fitInside(logo, 150, 76)
  return new Paragraph({
    alignment: align,
    children: [new ImageRun({ type: imageType(logo), data: logo.bytes, transformation: { width: Math.round(size.width), height: Math.round(size.height) }, altText: { name: 'Logo', title: 'Logo', description: 'Logo' } })],
  })
}

function blockCell(cell: ExportCell, columnSpan: number): TableCell {
  return new TableCell({
    columnSpan,
    borders,
    verticalAlign: VerticalAlign.TOP,
    shading: { type: ShadingType.CLEAR, fill: FILL[cell.type], color: 'auto' },
    margins: { top: 50, bottom: 50, left: 70, right: 70 },
    children: cell.lines.map((l, i) => para([text(l, { bold: i === 0, size: i === 0 ? 17 : 15 })])),
  })
}

/**
 * A landscape A4 Word document of the timetable (R-EXP-01), laid out exactly like the PDF: the saved logos and names on top, then the
 * Day x Period grid, with sessions as cells as wide as their periods and overlapping sessions in extra rows of the same day.
 */
export async function buildDocx(input: ExportDocument): Promise<Blob> {
  const { universityLogo, facultyLogo, universityName, facultyName } = input.branding

  const identity = new Table({
    width: { size: USABLE, type: WidthType.DXA },
    columnWidths: [2400, USABLE - 4800, 2400],
    layout: TableLayoutType.FIXED,
    borders: { ...noBorders, insideHorizontal: none, insideVertical: none },
    rows: [new TableRow({
      children: [
        new TableCell({ borders: noBorders, verticalAlign: VerticalAlign.CENTER, children: [logoParagraph(universityLogo, AlignmentType.LEFT)] }),
        new TableCell({
          borders: noBorders, verticalAlign: VerticalAlign.CENTER,
          children: [
            ...(universityName ? [para([text(universityName, { bold: true, size: 28 })], AlignmentType.CENTER)] : []),
            ...(facultyName ? [para([text(facultyName, { size: 23 })], AlignmentType.CENTER, 60)] : []),
            para([text(input.title, { bold: true, size: 26 })], AlignmentType.CENTER),
            para([text(input.subtitle, { size: 19, color: FAINT })], AlignmentType.CENTER),
          ],
        }),
        new TableCell({ borders: noBorders, verticalAlign: VerticalAlign.CENTER, children: [logoParagraph(facultyLogo, AlignmentType.RIGHT)] }),
      ],
    })],
  })

  const headCell = (children: Paragraph[]) => new TableCell({
    borders, verticalAlign: VerticalAlign.CENTER, shading: { type: ShadingType.CLEAR, fill: HEAD_FILL, color: 'auto' }, children,
  })
  const header = new TableRow({
    tableHeader: true,
    children: [
      headCell([para([text('Day', { bold: true, size: 18 })], AlignmentType.CENTER)]),
      ...PERIODS.map((p) => headCell([
        para([text(`Period ${p}`, { bold: true, size: 18 })], AlignmentType.CENTER),
        para([text(PERIOD_TIMES[p], { size: 14, color: FAINT })], AlignmentType.CENTER),
      ])),
    ],
  })

  const body = input.days.flatMap((d) => d.rows.map((row, rowIndex) => new TableRow({
    cantSplit: true,
    height: { value: 900, rule: HeightRule.ATLEAST },
    children: [
      // Only the first row of a day carries the day's cell; it spans the day's rows and Word merges the rest.
      ...(rowIndex === 0
        ? [new TableCell({
          rowSpan: d.rows.length, borders, verticalAlign: VerticalAlign.CENTER,
          shading: { type: ShadingType.CLEAR, fill: HEAD_FILL, color: 'auto' },
          children: [para([text(d.day, { bold: true, size: 19 })], AlignmentType.CENTER)],
        })]
        : []),
      ...rowSlots(row).map((slot) => (slot.kind === 'cell'
        ? blockCell(slot.cell, slot.cell.span)
        : new TableCell({ columnSpan: slot.span, borders, children: [para([])] }))),
    ],
  })))

  const grid = new Table({
    width: { size: USABLE, type: WidthType.DXA },
    columnWidths: COLUMNS,
    layout: TableLayoutType.FIXED,
    rows: [header, ...body],
  })

  const doc = new Document({
    creator: 'Course Scheduling',
    title: input.title,
    sections: [{
      properties: { page: { size: { orientation: PageOrientation.LANDSCAPE }, margin: { top: MARGIN, bottom: MARGIN, left: MARGIN, right: MARGIN } } },
      footers: {
        default: new Footer({
          children: [new Paragraph({
            alignment: AlignmentType.RIGHT,
            children: [text(`Generated ${input.generatedOn}   ·   Page `, { size: 14, color: FAINT }), new TextRun({ children: [PageNumber.CURRENT], size: 14, color: FAINT }), text(' of ', { size: 14, color: FAINT }), new TextRun({ children: [PageNumber.TOTAL_PAGES], size: 14, color: FAINT })],
          })],
        }),
      },
      children: [identity, para([], AlignmentType.LEFT, 120), grid],
    }],
  })
  return Packer.toBlob(doc)
}
