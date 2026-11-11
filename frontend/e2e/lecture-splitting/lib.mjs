import { chromium } from 'playwright-core'
import { mkdirSync } from 'node:fs'
import { join } from 'node:path'

// Where the review instance runs (see review-env.sh) and where screenshots go.
export const BASE = process.env.LS_BASE || 'http://localhost:5189'
export const SHOTS = process.env.SHOTS || join(process.cwd(), 'e2e-screenshots')
mkdirSync(SHOTS, { recursive: true })

const EDGE = process.env.BROWSER_EXE || 'C:/Program Files (x86)/Microsoft/Edge/Application/msedge.exe'

export async function launch({ scheme = 'light', width = 1440, height = 900 } = {}) {
  const browser = await chromium.launch({ executablePath: EDGE, headless: true })
  const context = await browser.newContext({ viewport: { width, height }, colorScheme: scheme, baseURL: BASE })
  // The review database is a copy of the dev data: Fall 2026/2027 (year 2, term 3).
  await context.addInitScript(() => { try { localStorage.setItem('scheduling.selection', JSON.stringify({ yearId: 2, termId: 3 })) } catch {} })
  const page = await context.newPage()
  page.setDefaultTimeout(15000)
  return { browser, context, page }
}

/** Signs in with the well-known local dev admin (Development builds only: POST /api/dev-tools/seed-admin), through the real sign-in page. */
export async function login(page) {
  const seed = await (await fetch(`${BASE}/api/dev-tools/seed-admin`, { method: 'POST' })).json()
  await page.goto('/')
  await page.waitForSelector('input[inputmode=email], .tt-page', { timeout: 20000 })
  if (await page.locator('.tt-page').count() === 0) {
    await page.locator('input[inputmode=email]').fill(seed.email)
    await page.locator('input[type=password], input.login-input-pw').first().fill(seed.password)
    await page.keyboard.press('Enter')
    await page.waitForSelector('.tt-page', { timeout: 20000 })
  }
}

export async function openTimetable(page, { program = 7, level = 1 } = {}) {
  await page.goto(`/timetable?program=${program}&level=${level}`)
  await page.waitForSelector('.tt-sidebar-body')
  await page.waitForTimeout(600)
}

export const shot = async (page, name) => { await page.screenshot({ path: `${SHOTS}/${name}.png` }); console.log('shot', name) }

// Same-origin API helper inside the signed-in page (for setting up / checking state, never for the steps under test).
export const api = (page, method, url, body) => page.evaluate(async ({ method, url, body }) => {
  const r = await fetch(url, { method, headers: body ? { 'Content-Type': 'application/json' } : undefined, body: body ? JSON.stringify(body) : undefined })
  const text = await r.text()
  return { status: r.status, body: text ? JSON.parse(text) : null }
}, { method, url, body })
