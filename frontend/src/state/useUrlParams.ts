import { useCallback } from 'react'
import { useSearchParams } from 'react-router-dom'

/**
 * View state (selected tab, level, program, group …) kept in the URL query string rather than in memory, so a
 * refresh, a bookmark or a pasted link lands on exactly the same view. Unrelated parameters are left alone.
 *
 * `update` takes several parameters at once (a `null` value removes one), because separate calls made in the same
 * event would each start from the same snapshot and overwrite one another. By default a change adds a history entry,
 * so Back steps out of a sub-view; pass `replace` for automatic corrections that shouldn't.
 */
export function useUrlParams() {
  const [params, setParams] = useSearchParams()

  const update = useCallback(
    (patch: Record<string, string | number | null>, options?: { replace?: boolean }) => {
      // Built from the URL as it is RIGHT NOW, not from the copy captured at render time: an effect or a callback that
      // runs a moment later with an older copy would otherwise silently undo a parameter set in between (for example the
      // view switched by "Add group" being wiped by the fall-back-to-first-group effect).
      const current = new URLSearchParams(window.location.search)
      const next = new URLSearchParams(current)
      for (const [key, value] of Object.entries(patch)) {
        if (value === null) next.delete(key)
        else next.set(key, String(value))
      }
      if (next.toString() !== current.toString()) setParams(next, { replace: options?.replace })
    },
    [setParams],
  )

  return { params, update }
}

/** A positive-integer query parameter, or null when it is missing or malformed. */
export function intParam(params: URLSearchParams, name: string): number | null {
  const raw = params.get(name)
  if (raw === null || !/^\d+$/.test(raw)) return null
  return Number(raw)
}
