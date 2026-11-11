import { SHOTS, api, shot } from './lib.mjs'

export const results = []
let failures = 0

export async function step(page, name, fn) {
  try {
    await fn()
    results.push({ name, ok: true })
    console.log(`  PASS  ${name}`)
  } catch (e) {
    failures++
    results.push({ name, ok: false, error: String(e.message).split('\n')[0] })
    console.log(`  FAIL  ${name}\n        ${String(e.message).split('\n').slice(0, 3).join('\n        ')}`)
    try { await page.screenshot({ path: `${SHOTS}/_fail-${name.replace(/[^a-z0-9]+/gi, '-').slice(0, 50)}.png` }) } catch {}
    // leave any open dialog so the next step starts from the timetable
    await page.keyboard.press('Escape').catch(() => {})
  }
}
export const failureCount = () => failures

export function assert(cond, msg) { if (!cond) throw new Error(`Assertion failed: ${msg}`) }
export function eq(actual, expected, msg) {
  if (JSON.stringify(actual) !== JSON.stringify(expected)) throw new Error(`${msg}: expected ${JSON.stringify(expected)} but got ${JSON.stringify(actual)}`)
}

/** A screenshot in both themes of the same state. */
export async function shotBoth(page, name) {
  await page.emulateMedia({ colorScheme: 'light' }); await page.waitForTimeout(150); await shot(page, `${name}-light`)
  await page.emulateMedia({ colorScheme: 'dark' }); await page.waitForTimeout(150); await shot(page, `${name}-dark`)
  await page.emulateMedia({ colorScheme: 'light' }); await page.waitForTimeout(100)
}

export const IDS = { bt: 7, business: 1, year: 2, term: 3, eco: 40, cos: 32, hm: 36 }

// ── dialog ───────────────────────────────────────────────────────────────────────────────────────
export async function openDialog(page, courseCode) {
  await page.locator('#tt-split-btn').click()
  await page.waitForSelector('.ls-dialog')
  if (courseCode) {
    const value = await page.locator('select[aria-label="Course to split"] option', { hasText: courseCode }).first().getAttribute('value')
    await page.locator('select[aria-label="Course to split"]').selectOption(value)
  }
  await page.waitForSelector('.ls-batch, .ls-empty')
  await page.waitForTimeout(250)
}

export async function closeDialog(page) {
  await page.locator('.ls-dialog .modal-head button[aria-label="Close"]').click()
  await page.waitForSelector('.ls-dialog', { state: 'detached' })
}

export const batch = (page, i) => page.locator('.ls-batch').nth(i)

export async function setRange(page, i, from, to) {
  const selects = batch(page, i).locator('.ls-range select')
  await selects.nth(0).selectOption(await optionValue(selects.nth(0), from))
  await selects.nth(1).selectOption(await optionValue(selects.nth(1), to))
}

async function optionValue(select, text) {
  const options = await select.locator('option').evaluateAll((os) => os.map((o) => ({ v: o.value, t: o.textContent.trim() })))
  const found = options.find((o) => o.t === text || o.t.startsWith(`${text} `) || o.t.startsWith(`${text}  `))
  if (!found) throw new Error(`No option "${text}" in ${JSON.stringify(options.map((o) => o.t).slice(0, 20))}`)
  return found.v
}

export async function setCount(page, n) {
  const current = async () => Number(await page.locator('.ls-stepper output').innerText())
  while (await current() < n) await page.locator('button[aria-label="More lectures"]').click()
  while (await current() > n) await page.locator('button[aria-label="Fewer lectures"]').click()
}

export const includedText = (page, i) => batch(page, i).locator('.ls-summary').innerText()
export const countText = (page, i) => batch(page, i).locator('.ls-count').innerText()

// ── timetable ────────────────────────────────────────────────────────────────────────────────────
export const card = (page, code, label) => page.locator('.ucard.type-Lecture', { hasText: code }).filter({ hasText: label })

export async function scheduleFromCard(page, cardLocator, day) {
  await cardLocator.first().click()
  await page.waitForSelector('.cdp-panel')
  await page.locator('.cdp-panel .cdp-btn-primary').click()
  await placeOnDay(page, day)
}

/** After a placement was started (Schedule button / drag): click a free period on that day, pick the first free room, place. */
export async function placeOnDay(page, day) {
  const row = page.locator('.tt-day-label', { hasText: day }).first().locator('xpath=..')
  await page.waitForSelector('.tt-cell.drop-available', { timeout: 15000 })
  await row.locator('.tt-cell.drop-available:not(:has(.tt-chip))').first().click()
  await page.waitForSelector('.modal:has-text("Place session"), .modal:has-text("Groups attending")')
  await page.waitForSelector('.room-btn', { timeout: 15000 })
  await page.locator('.room-btn').first().click()
  await page.waitForFunction(() => { const b = [...document.querySelectorAll('.modal-foot .btn-primary')][0]; return b && !b.disabled }, null, { timeout: 15000 })
  await page.locator('.modal-foot .btn-primary').click()
  await page.waitForSelector('.modal', { state: 'detached' })
  await page.waitForTimeout(400)
}

export const sessionsOf = async (page, code) => {
  const r = await api(page, 'GET', `/api/terms/${IDS.term}/timetable`)
  return r.body.sessions.filter((s) => s.courseCode === code)
}
export const planOf = async (page, offeringId = IDS.eco, program = IDS.bt, level = 1) =>
  (await api(page, 'GET', `/api/terms/${IDS.term}/offerings/${offeringId}/lecture-split?programId=${program}&level=${level}`)).body

export const toast = (page) => page.locator('.toast, [role=status]').last()
