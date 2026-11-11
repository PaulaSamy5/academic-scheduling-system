/** Keyboard movement through a list of options, shared by the Timetable's Level and Group dropdowns. */

/** The option a navigation key lands on, or null when the key is not a navigation key. `current` is -1 when nothing is active. */
export function moveActive(key: string, current: number, count: number): number | null {
  if (count <= 0) return null
  switch (key) {
    case 'ArrowDown': return current < 0 ? 0 : Math.min(current + 1, count - 1)
    case 'ArrowUp': return current < 0 ? count - 1 : Math.max(current - 1, 0)
    case 'Home': return 0
    case 'End': return count - 1
    default: return null
  }
}

/** Type-ahead: the next option (after `current`, wrapping) whose label starts with what was typed; -1 when none does. */
export function typeAhead(labels: string[], typed: string, current: number): number {
  const q = typed.trim().toLowerCase()
  if (!q) return -1
  const n = labels.length
  // A letter typed once or repeated ("b", "bb") steps on to the next label starting with it; a longer word searches from the active one.
  const stepping = [...q].every((c) => c === q[0])
  const start = stepping ? current + 1 : Math.max(current, 0)
  const needle = stepping ? q[0] : q
  for (let i = 0; i < n; i++) {
    const idx = (Math.max(start, 0) + i) % n
    if (labels[idx].toLowerCase().startsWith(needle)) return idx
  }
  return -1
}
