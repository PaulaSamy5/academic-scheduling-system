import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import {
  validateEmailFormat,
  normalizeEmail,
  isSameAsCurrentEmail,
  findLocalDuplicateEmail,
  canSubmitEmail,
  type EmailValidationStatus,
} from '../src/pages/staffEmailValidation.ts'

describe('Staff email format validation', () => {
  it('treats empty or whitespace-only email as valid because it is optional', () => {
    assert.equal(validateEmailFormat('').isValid, true)
    assert.equal(validateEmailFormat('').error, null)
    assert.equal(validateEmailFormat('   ').isValid, true)
    assert.equal(validateEmailFormat('   ').error, null)
  })

  it('rejects emails with spaces', () => {
    const res = validateEmailFormat('ahmed @university.edu')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /spaces/i)
  })

  it('rejects emails missing the @ symbol', () => {
    const res = validateEmailFormat('ahmed.university.edu')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /@/i)
  })

  it('rejects emails with multiple @ symbols', () => {
    const res = validateEmailFormat('ahmed@faculty@university.edu')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /more than one/i)
  })

  it('rejects emails missing username before @', () => {
    const res = validateEmailFormat('@university.edu')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /before the "@"/i)
  })

  it('rejects emails missing domain after @', () => {
    const res = validateEmailFormat('ahmed@')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /after the "@"/i)
  })

  it('rejects emails with domain lacking dot or TLD', () => {
    const res = validateEmailFormat('ahmed@university')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /dot/i)
  })

  it('rejects emails with invalid domain dot formatting', () => {
    assert.equal(validateEmailFormat('ahmed@.university.edu').isValid, false)
    assert.equal(validateEmailFormat('ahmed@university.edu.').isValid, false)
    assert.equal(validateEmailFormat('ahmed@university..edu').isValid, false)
  })

  it('rejects emails with too short TLD', () => {
    const res = validateEmailFormat('ahmed@university.e')
    assert.equal(res.isValid, false)
    assert.match(res.error ?? '', /short/i)
  })

  it('accepts valid university emails', () => {
    const emails = [
      'dr.ahmed@eru.edu.eg',
      'mona.said@university.edu',
      'user+tag@domain.co.uk',
      'first.last123@sub.domain.org',
    ]
    for (const email of emails) {
      const res = validateEmailFormat(email)
      assert.equal(res.isValid, true, `Expected ${email} to be valid`)
      assert.equal(res.error, null)
    }
  })
})

describe('Email normalization and comparison', () => {
  it('normalizes case and surrounding whitespace', () => {
    assert.equal(normalizeEmail('  Ahmed.Mostafa@ERU.EDU.EG  '), 'ahmed.mostafa@eru.edu.eg')
  })

  it('identifies when an entered email belongs to the current staff member being edited', () => {
    const current = 'dr.ahmed@eru.edu.eg'
    assert.equal(isSameAsCurrentEmail('dr.ahmed@eru.edu.eg', current), true)
    assert.equal(isSameAsCurrentEmail('  DR.AHMED@ERU.EDU.EG  ', current), true)
    assert.equal(isSameAsCurrentEmail('different@eru.edu.eg', current), false)
    assert.equal(isSameAsCurrentEmail('dr.ahmed@eru.edu.eg', null), false)
    assert.equal(isSameAsCurrentEmail('', current), false)
  })

  it('detects duplicate emails in local staff list while ignoring self', () => {
    const list = [
      { id: 1, fullName: 'Dr. Ahmed', email: 'ahmed@eru.edu.eg' },
      { id: 2, fullName: 'Mona Said', email: 'mona@eru.edu.eg' },
      { id: 3, fullName: 'No Email', email: null },
    ]

    // Finds duplicate in another member
    const dup = findLocalDuplicateEmail('Ahmed@eru.edu.eg', list, 2)
    assert.ok(dup)
    assert.equal(dup?.fullName, 'Dr. Ahmed')

    // Ignores if it is the member themselves
    const selfDup = findLocalDuplicateEmail('ahmed@eru.edu.eg', list, 1)
    assert.equal(selfDup, undefined)

    // Not found
    const newEmail = findLocalDuplicateEmail('unique@eru.edu.eg', list, undefined)
    assert.equal(newEmail, undefined)
  })
})

describe('Form submission permission by email status', () => {
  it('allows submit when email is empty (optional) or verified available', () => {
    assert.equal(canSubmitEmail('empty'), true)
    assert.equal(canSubmitEmail('available'), true)
  })

  it('disables submit when email is invalid, checking, duplicate, or errored', () => {
    const blockedStatuses: EmailValidationStatus[] = ['invalid', 'checking', 'duplicate', 'error']
    for (const status of blockedStatuses) {
      assert.equal(canSubmitEmail(status), false, `Expected ${status} to block submission`)
    }
  })
})
