/**
 * Client-side validation and helpers for staff member email addresses.
 */

// Standard HTML5 / RFC 5322-compatible email pattern
const EMAIL_REGEX = /^[a-zA-Z0-9.!#$%&'*+/=?^_`{|}~-]+@[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?(?:\.[a-zA-Z0-9](?:[a-zA-Z0-9-]{0,61}[a-zA-Z0-9])?)+$/

export type EmailValidationStatus =
  | 'empty'
  | 'invalid'
  | 'checking'
  | 'available'
  | 'duplicate'
  | 'error'

export interface EmailFormatResult {
  isValid: boolean
  error: string | null
}

/**
 * Validates the email syntax.
 * An empty string is considered valid because university email is optional for staff.
 */
export function validateEmailFormat(raw: string): EmailFormatResult {
  const email = raw.trim()
  if (!email) {
    return { isValid: true, error: null }
  }

  if (/\s/.test(email)) {
    return { isValid: false, error: 'Email address cannot contain spaces.' }
  }

  const atIndex = email.indexOf('@')
  if (atIndex === -1) {
    return { isValid: false, error: 'Email address is missing an "@" symbol.' }
  }

  if (email.indexOf('@', atIndex + 1) !== -1) {
    return { isValid: false, error: 'Email address cannot contain more than one "@" symbol.' }
  }

  const localPart = email.slice(0, atIndex)
  const domainPart = email.slice(atIndex + 1)

  if (!localPart) {
    return { isValid: false, error: 'Enter the username before the "@" symbol.' }
  }

  if (!domainPart) {
    return { isValid: false, error: 'Enter a domain after the "@" symbol (e.g. university.edu).' }
  }

  if (!domainPart.includes('.')) {
    return { isValid: false, error: 'Domain must include a dot and extension (e.g. university.edu).' }
  }

  if (domainPart.startsWith('.') || domainPart.endsWith('.') || domainPart.includes('..')) {
    return { isValid: false, error: 'Invalid domain formatting.' }
  }

  const tld = domainPart.split('.').pop() ?? ''
  if (tld.length < 2) {
    return { isValid: false, error: 'Domain extension is too short.' }
  }

  if (!EMAIL_REGEX.test(email)) {
    return { isValid: false, error: 'Please enter a valid email address (e.g. name@university.edu).' }
  }

  return { isValid: true, error: null }
}

/**
 * Normalizes email for comparison (trimmed and lowercase).
 */
export function normalizeEmail(email: string): string {
  return email.trim().toLowerCase()
}

/**
 * Checks whether the given email matches the staff member's own existing email.
 */
export function isSameAsCurrentEmail(email: string, currentEmail?: string | null): boolean {
  if (!currentEmail || !email) return false
  return normalizeEmail(email) === normalizeEmail(currentEmail)
}

/**
 * Checks whether an email is already used by another staff member in the given list.
 */
export function findLocalDuplicateEmail<T extends { id: number; fullName: string; email?: string | null }>(
  email: string,
  staffList: T[],
  currentMemberId?: number,
): T | undefined {
  const normalized = normalizeEmail(email)
  if (!normalized) return undefined
  return staffList.find(s => s.id !== currentMemberId && s.email && normalizeEmail(s.email) === normalized)
}

/**
 * Determines whether the email state permits form submission.
 */
export function canSubmitEmail(status: EmailValidationStatus): boolean {
  return status === 'empty' || status === 'available'
}
