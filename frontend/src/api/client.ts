import type { SchedulingIssue } from './types'

/** An error returned by the API as ProblemDetails. `issues` is set when a placement was rejected by the conflict engine. */
export class ApiError extends Error {
  readonly status: number
  readonly issues: SchedulingIssue[]
  /** The raw `details` of the problem when it is not a list of scheduling issues (e.g. a lecture split refusal: code, issues, current hash). */
  readonly details: unknown

  constructor(status: number, message: string, issues: SchedulingIssue[] = [], details?: unknown) {
    super(message)
    this.status = status
    this.issues = issues
    this.details = details
  }
}

/** Fired when the server answers 401 to anything but the sign-in itself: the session ended, so the app shows the sign-in page. */
export const AUTH_EXPIRED_EVENT = 'auth:expired'

function sessionOver(status: number, url: string) {
  if (status === 401 && !url.startsWith('/api/auth/login')) window.dispatchEvent(new Event(AUTH_EXPIRED_EVENT))
}

async function request<T>(method: string, url: string, body?: unknown, signal?: AbortSignal): Promise<T> {
  let response: Response
  try {
    response = await fetch(url, {
      method,
      headers: body === undefined ? undefined : { 'Content-Type': 'application/json' },
      body: body === undefined ? undefined : JSON.stringify(body),
      signal,
    })
  } catch (err: unknown) {
    if (err instanceof DOMException && err.name === 'AbortError') {
      throw err
    }
    throw new ApiError(0, 'Cannot reach the server. Check that the API is running.')
  }

  sessionOver(response.status, url)
  if (response.status === 204) {
    return undefined as T
  }

  const text = await response.text()
  const data = text ? JSON.parse(text) : undefined
  if (!response.ok) {
    const issues = Array.isArray(data?.details) ? (data.details as SchedulingIssue[]) : []
    const validation = data?.errors ? Object.values(data.errors as Record<string, string[]>).flat().join(' ') : ''
    throw new ApiError(response.status, data?.title && !validation ? data.title : validation || data?.title || `Request failed (${response.status}).`, issues, Array.isArray(data?.details) ? undefined : data?.details)
  }

  return data as T
}

export const api = {
  get: <T>(url: string, signal?: AbortSignal) => request<T>('GET', url, undefined, signal),
  post: <T>(url: string, body?: unknown) => request<T>('POST', url, body ?? {}),
  put: <T>(url: string, body?: unknown) => request<T>('PUT', url, body ?? {}),
  del: <T = void>(url: string) => request<T>('DELETE', url),
  uploadFile: async <T>(url: string, file: File): Promise<T> => {
    const formData = new FormData()
    formData.append('file', file)
    let response: Response
    try {
      response = await fetch(url, {
        method: 'POST',
        body: formData,
      })
    } catch {
      throw new ApiError(0, 'Cannot reach the server. Check that the API is running.')
    }
    sessionOver(response.status, url)
    const text = await response.text()
    const data = text ? JSON.parse(text) : undefined
    if (!response.ok) {
      throw new ApiError(response.status, data?.title || `Upload failed (${response.status}).`)
    }
    return data as T
  },
  /** Multipart post of a file plus extra form fields, used by the timetable import. */
  postForm: async <T>(url: string, file: File, fields: Record<string, string> = {}): Promise<T> => {
    const formData = new FormData()
    formData.append('file', file)
    for (const [key, value] of Object.entries(fields)) {
      formData.append(key, value)
    }

    let response: Response
    try {
      response = await fetch(url, { method: 'POST', body: formData })
    } catch {
      throw new ApiError(0, 'Cannot reach the server. Check that the API is running.')
    }

    sessionOver(response.status, url)
    const text = await response.text()
    const data = text ? JSON.parse(text) : undefined
    if (!response.ok) {
      throw new ApiError(response.status, data?.title || `Upload failed (${response.status}).`)
    }

    return data as T
  },
  downloadBlob: async (url: string, filename: string) => {
    let response: Response
    try {
      response = await fetch(url)
    } catch {
      throw new ApiError(0, 'Cannot reach the server.')
    }
    sessionOver(response.status, url)
    if (!response.ok) throw new ApiError(response.status, 'Download failed.')
    const blob = await response.blob()
    const urlObj = URL.createObjectURL(blob)
    const a = document.createElement('a')
    a.href = urlObj
    a.download = filename
    document.body.appendChild(a)
    a.click()
    a.remove()
    URL.revokeObjectURL(urlObj)
  },
}

export const errorMessage = (error: unknown) => (error instanceof Error ? error.message : 'Something went wrong.')
