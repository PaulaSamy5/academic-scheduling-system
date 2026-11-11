// Staff teaching-day availability as the UI shows it (R-STF-17, amended 2026-11-03).
import { describe, it } from 'node:test'
import assert from 'node:assert/strict'
import { availabilityToSave, availabilityView, formatDays, isOutsideDays, sortDays, toggleDay } from '../src/api/availability.ts'
import type { AvailabilityStatus, EmploymentType, TeachingDay } from '../src/api/types.ts'

const person = (employmentType: EmploymentType, availabilityStatus: AvailabilityStatus, availableDays: TeachingDay[]) => ({ employmentType, availabilityStatus, availableDays })

// The approved provisional days (from the Fall PDFs) for the 13 part-time doctors.
const PROVISIONAL: Record<string, TeachingDay[]> = {
  Ayat: ['Wednesday'], Azza: ['Wednesday', 'Thursday'], Dina: ['Thursday'], 'Eman Hassan': ['Thursday'],
  'Hossam Shehata': ['Sunday', 'Wednesday'], Maged: ['Thursday'], Nermen: ['Tuesday'], Osama: ['Tuesday'], Sara: ['Thursday'],
  Sayed: ['Saturday'], Tarek: ['Saturday', 'Sunday'], Wael: ['Monday'], Yasser: ['Thursday'],
}

describe('availabilityView', () => {
  it('shows each adjunct doctor as Provisional with their days, worded as not confirmed', () => {
    for (const [name, days] of Object.entries(PROVISIONAL)) {
      const v = availabilityView(person('PartTime', 'Provisional', days))
      assert.equal(v.label, 'Provisional', name)
      assert.equal(v.tone, 'provisional', name)
      assert.equal(v.needsSetup, false, name)
      assert.match(v.description, /not confirmed/, name)
      assert.doesNotMatch(v.description, /available only/, name)
    }
    assert.equal(availabilityView(person('PartTime', 'Provisional', ['Sunday', 'Wednesday'])).short, 'Sun, Wed')
  })

  it('flags the part-time TAs (Safaa, Sara Riad) as Not set and needing setup', () => {
    for (const ta of ['Safaa', 'Sara Riad']) {
      const v = availabilityView(person('PartTime', 'NotSet', []))
      assert.equal(v.label, 'Not set', ta)
      assert.equal(v.needsSetup, true, ta)
      assert.equal(v.tone, 'attention', ta)
      assert.equal(v.short, '', ta)
    }
  })

  it('treats full-time staff with no days as unrestricted, not as missing configuration', () => {
    const v = availabilityView(person('FullTime', 'NotSet', []))
    assert.equal(v.label, 'Not set')
    assert.equal(v.needsSetup, false)
    assert.equal(v.tone, 'none')
    assert.match(v.description, /not restricted/)
  })

  it('shows Confirmed days as exclusive', () => {
    const v = availabilityView(person('PartTime', 'Confirmed', ['Tuesday', 'Sunday']))
    assert.equal(v.label, 'Confirmed')
    assert.equal(v.short, 'Sun, Tue')
    assert.match(v.description, /available only on Sunday and Tuesday/)
  })

  it('never shows days without a status or a status without days', () => {
    assert.equal(availabilityView(person('PartTime', 'Confirmed', [])).label, 'Not set')
    assert.equal(availabilityView(person('PartTime', 'NotSet', ['Monday'])).label, 'Provisional')
  })
})

describe('isOutsideDays', () => {
  it('is true only when days are set and the day is not one of them', () => {
    const ayat = person('PartTime', 'Provisional', ['Wednesday'])
    assert.equal(isOutsideDays(ayat, 'Wednesday'), false)
    assert.equal(isOutsideDays(ayat, 'Thursday'), true)
    assert.equal(isOutsideDays(person('PartTime', 'NotSet', []), 'Thursday'), false)
    assert.equal(isOutsideDays(person('FullTime', 'NotSet', []), 'Saturday'), false)
  })
})

describe('editing days', () => {
  it('toggles a day and keeps week order', () => {
    assert.deepEqual(toggleDay(['Thursday'], 'Sunday'), ['Sunday', 'Thursday'])
    assert.deepEqual(toggleDay(['Sunday', 'Thursday'], 'Sunday'), ['Thursday'])
    assert.deepEqual(sortDays(['Thursday', 'Saturday', 'Thursday']), ['Saturday', 'Thursday'])
  })

  it('saves no days as Not set, and new days as Provisional unless Confirmed is chosen', () => {
    assert.deepEqual(availabilityToSave('Confirmed', []), { availabilityStatus: 'NotSet', availableDays: [] })
    assert.deepEqual(availabilityToSave('NotSet', ['Tuesday']), { availabilityStatus: 'Provisional', availableDays: ['Tuesday'] })
    assert.deepEqual(availabilityToSave('Confirmed', ['Thursday', 'Monday']), { availabilityStatus: 'Confirmed', availableDays: ['Monday', 'Thursday'] })
  })

  it('formats day lists for badges and sentences', () => {
    assert.equal(formatDays(['Saturday', 'Sunday']), 'Sat, Sun')
    assert.equal(formatDays(['Saturday', 'Sunday'], 'long'), 'Saturday and Sunday')
    assert.equal(formatDays(['Thursday', 'Saturday', 'Sunday'], 'long'), 'Saturday, Sunday and Thursday')
    assert.equal(formatDays([], 'long'), '')
  })
})
