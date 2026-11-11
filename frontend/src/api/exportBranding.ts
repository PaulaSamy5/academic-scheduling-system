/**
 * The university and faculty identity an export carries (R-EXP-02): names and logos, read from what the admin saved. A logo that is
 * not set, or cannot be read, is simply left out of the file; it never stops an export.
 */
export interface LogoImage {
  format: 'PNG' | 'JPEG'
  bytes: Uint8Array
  /** Natural size in pixels, so a logo keeps its proportions wherever it is placed. */
  width: number
  height: number
}

export interface ExportBranding {
  universityName: string
  facultyName: string
  universityLogo: LogoImage | null
  facultyLogo: LogoImage | null
}

export interface BrandingInfo {
  universityName: string
  facultyName: string
  hasUniversityLogo: boolean
  hasFacultyLogo: boolean
  /** Changes whenever the admin saves anything, so a page can reload a logo only when it changed. */
  version: number
}

async function loadLogo(which: 'university' | 'faculty', version: number): Promise<LogoImage | null> {
  try {
    const response = await fetch(`/api/branding/${which}-logo?v=${version}`)
    if (!response.ok) return null
    const blob = await response.blob()
    const bytes = new Uint8Array(await blob.arrayBuffer())
    const bitmap = await createImageBitmap(blob)
    const image: LogoImage = { format: blob.type === 'image/jpeg' ? 'JPEG' : 'PNG', bytes, width: bitmap.width, height: bitmap.height }
    bitmap.close()
    return image
  } catch {
    return null
  }
}

/** Reads the saved names and logos. Never throws: with nothing saved (or no connection) the export just has no identity block. */
export async function loadExportBranding(): Promise<ExportBranding> {
  try {
    const response = await fetch('/api/branding')
    if (!response.ok) throw new Error('branding unavailable')
    const info = (await response.json()) as BrandingInfo
    const [universityLogo, facultyLogo] = await Promise.all([
      info.hasUniversityLogo ? loadLogo('university', info.version) : null,
      info.hasFacultyLogo ? loadLogo('faculty', info.version) : null,
    ])
    return { universityName: info.universityName, facultyName: info.facultyName, universityLogo, facultyLogo }
  } catch {
    return { universityName: '', facultyName: '', universityLogo: null, facultyLogo: null }
  }
}

/** Width and height that fit inside a box while keeping the logo's proportions. */
export function fitInside(logo: Pick<LogoImage, 'width' | 'height'>, maxWidth: number, maxHeight: number): { width: number; height: number } {
  const scale = Math.min(maxWidth / logo.width, maxHeight / logo.height)
  return { width: logo.width * scale, height: logo.height * scale }
}
