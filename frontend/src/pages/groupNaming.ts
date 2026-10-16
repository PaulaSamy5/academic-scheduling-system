/**
 * Next single-letter name after the highest existing one in this exact list (A, B, C, …), scoped to whatever Groups
 * are already in the same box, so e.g. two different Departments can each have their own "A".
 * Shared by the Academic Structure page and the Timetable's "Add group" so both suggest names the same way.
 */
export function nextGroupName(existingNames: string[]): string {
  const letters = existingNames.map((n) => n.trim().toUpperCase()).filter((n) => /^[A-Z]$/.test(n))
  if (letters.length === 0) return 'A'
  const maxCode = Math.max(...letters.map((l) => l.charCodeAt(0)))
  return String.fromCharCode(maxCode + 1)
}

/**
 * The next name in the single-letter convention, or null when it can't be told safely: the box already uses names
 * outside the convention (so a letter would mix two styles), or the letters have run out after Z. Anything that
 * creates a group without asking (the Timetable's one-click Add group) must fall back to asking when this is null.
 */
export function autoGroupName(existingNames: string[]): string | null {
  const names = existingNames.map((n) => n.trim()).filter((n) => n !== '')
  if (names.some((n) => !/^[A-Za-z]$/.test(n))) return null
  const next = nextGroupName(names)
  return next <= 'Z' ? next : null
}
