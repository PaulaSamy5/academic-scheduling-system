import { shot, api, openTimetable } from './lib.mjs'
import { step, assert, eq, shotBoth, IDS, openDialog, closeDialog, batch, setRange, setCount, includedText, countText, card, scheduleFromCard, sessionsOf, planOf, batch as b } from './helpers.mjs'

const lectures = async (page, code) => (await sessionsOf(page, code)).filter((s) => s.type === 'Lecture')

export async function run(page) {
  console.log('Stage 3: imported sessions, needs attention, programs, legacy, responsive')
  await openTimetable(page)

  // Existing ("imported") COS 101 lectures: A–G (Sun), H–P (Thu), A–P (Thu). Add a partial one (H, I) the way an import would have saved it.
  const groups = (await api(page, 'GET', `/api/academic-years/${IDS.year}/groups`)).body.filter((g) => g.programId === IDS.bt && g.level === 1)
  const id = (n) => groups.find((g) => g.name === n).id
  const partial = await api(page, 'POST', `/api/terms/${IDS.term}/sessions`, {
    offeringId: IDS.cos, type: 'Lecture', isOnline: false, day: 'Saturday', startPeriod: 5, periodCount: 2, roomId: null, roomStatus: 'Tba', splitLabel: null,
    groups: [id('H'), id('I')].map((groupId) => ({ groupId, participation: 'Whole', partStudentCount: null })), offeringStaffIds: [],
  })
  eq(partial.status, 200, 'set up a partial-match imported session')
  const before = (await lectures(page, 'COS 101')).map((s) => ({ id: s.id, day: s.day, start: s.startPeriod, room: s.roomId, groups: s.groups.map((x) => x.groupId).sort() }))

  await step(page, '10-12. Imported sessions: classified, linked only when the user ticks them; spanning sessions cannot be linked', async () => {
    await page.reload(); await page.waitForSelector('.tt-sidebar-body')
    await openDialog(page, 'COS 101')
    await setRange(page, 0, 'A', 'G')
    await setRange(page, 1, 'H', 'P')
    await page.locator('.modal-foot .btn-primary').click()
    await page.waitForSelector('.ls-review')
    const rows = page.locator('.ls-review section:has(h4:has-text("not linked")) .ls-review-row')
    eq(await rows.count(), 4, 'four existing lecture sessions are listed')
    eq(await page.locator('.ls-linkbox').count(), 3, 'three can be linked (two exact, one partial); the spanning one cannot')
    assert(/Spans several lectures/.test(await page.locator('.ls-review').innerText()), 'the A–P session is reported as spanning')
    assert(/Differs from Plan/.test(await page.locator('.ls-linkbox em').first().innerText().catch(() => '') + await page.locator('.ls-review').innerText()), 'partial match warns it will differ')
    await shotBoth(page, '14-review-link-imported-sessions')
    // tick the exact A–G session (first linkbox in list order) and the partial H,I session; leave the exact H–P session unlinked
    const boxes = page.locator('.ls-linkbox')
    const labels = await boxes.allInnerTexts()
    for (let i = 0; i < labels.length; i++) {
      const rowText = await boxes.nth(i).locator('xpath=ancestor::li').innerText()
      if (/Attends: A, B, C, D, E, F, G(?!,)/.test(rowText) || /Attends: H, I(?!,)/.test(rowText)) await boxes.nth(i).locator('input').check()
    }
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    const now = await lectures(page, 'COS 101')
    const linked = now.filter((s) => s.lectureBatch)
    eq(linked.length, 2, 'exactly the two ticked sessions are linked')
    const exact = linked.find((s) => s.groups.length === 7)
    const part = linked.find((s) => s.groups.length === 2)
    eq([exact.lectureBatch.displayLabel, exact.lectureBatch.differsFromPlan], ['Lecture 1', false], 'A–G matches Lecture 1')
    eq([part.lectureBatch.displayLabel, part.lectureBatch.differsFromPlan], ['Lecture 2', true], 'H, I is part of Lecture 2 and shows Differs from Plan')
    eq(now.filter((s) => !s.lectureBatch).length, 2, 'the H–P session and the A–P session are still unlinked')
    const after = now.map((s) => ({ id: s.id, day: s.day, start: s.startPeriod, room: s.roomId, groups: s.groups.map((x) => x.groupId).sort() }))
    eq(after.filter((a) => before.some((x) => x.id === a.id)).sort((x, y) => x.id - y.id), before.sort((x, y) => x.id - y.id), 'no imported session changed (groups, day, period, room)')
  })

  await step(page, '10b. A remaining exact-match session is linked later, explicitly, from the saved plan', async () => {
    await openDialog(page, 'COS 101')
    await shotBoth(page, '15-dialog-linked-and-unlinked')
    const unlinked = page.locator('.ls-unlinked .ls-review-row')
    eq(await unlinked.count(), 2, 'two unlinked sessions are listed')
    eq(await page.locator('.ls-unlinked .btn:has-text("Link to")').count(), 1, 'only the exact H–P session offers a link')
    await page.locator('.ls-unlinked .btn:has-text("Link to")').click()
    assert(/Its groups are not changed/.test(await page.locator('.ls-inline-confirm').innerText()), 'confirmation text')
    await page.locator('.ls-inline-confirm .btn-primary').click()
    await page.waitForTimeout(900)
    eq((await lectures(page, 'COS 101')).filter((s) => s.lectureBatch).length, 3, 'now three linked')
    await closeDialog(page)
  })

  await step(page, '13. A new eligible group makes the plans Need Attention; nothing is assigned for the user', async () => {
    const created = await api(page, 'POST', `/api/academic-years/${IDS.year}/groups`, { name: 'Q', programId: IDS.bt, level: 1 })
    eq(created.status, 200, 'group Q created')
    await page.reload(); await page.waitForSelector('.tt-sidebar-body'); await page.waitForTimeout(700)
    assert(await page.locator('.tt-split-badge').count() === 1, 'the Lecture Splitting button shows a badge')
    assert(Number(await page.locator('.tt-split-badge').innerText()) >= 2, 'both COS 101 and ECO 101 need attention')
    const notices = await page.locator('.tt-split-notice').allInnerTexts()
    assert(notices.some((t) => /ECO 101/.test(t) && /Q/.test(t)), 'sidebar notice names the course and the group')
    await shotBoth(page, '16-needs-attention-sidebar')
    const plan = await planOf(page)
    eq(plan.status, 'NeedsAttention', 'ECO 101 plan needs attention')
    assert(!plan.batches.some((x) => x.groupIds.includes(created.body.id)), 'Q was not put in any lecture')
    // open from the notice
    await page.locator('.tt-split-notice', { hasText: 'ECO 101' }).locator('button').click()
    await page.waitForSelector('.ls-dialog .ls-banner-warn:has-text("Needs Attention")')
    assert(/Q/.test(await page.locator('.ls-cell.free').allInnerTexts().then((t) => t.join(' '))), 'the strip shows Q as not assigned')
    await shotBoth(page, '17-dialog-needs-attention')
    // fix it: pick Q into the lecture by hand
    await page.locator('.ls-batch').first().locator('button:has-text("Pick groups")').click()
    await page.locator('.ls-batch').first().locator('.ls-gchip', { hasText: /^Q$/ }).click()
    await page.locator('.modal-foot .btn-primary').click()
    // the lecture's linked session would now differ from its plan (Q is planned but not attending), so the confirmation step appears
    await page.waitForSelector('.ls-review')
    await shotBoth(page, '17b-review-after-adding-group')
    await page.locator('.ls-ack input').check()
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    eq((await planOf(page)).status, 'Complete', 'complete again after the user assigned Q')
  })

  await step(page, '14. Business and BT keep completely independent plans for the same shared course', async () => {
    const btBefore = await planOf(page)
    await page.goto(`/timetable?program=${IDS.business}&level=1`)
    await page.waitForSelector('.tt-sidebar-body'); await page.waitForTimeout(600)
    eq(await page.locator('.tt-sidebar-body .ucard.type-Lecture .ucard-batch-badge').count(), 0, 'the Business tab shows no lecture-split cards of BT')
    await openDialog(page, 'ECO 101')
    assert(/No split yet/.test(await page.locator('.ls-banner-info').innerText()), 'Business has no plan yet')
    eq(await page.locator('.ls-context .ls-chip').first().innerText(), '5 groups', 'only the five Business groups are offered')
    await setCount(page, 2)
    await setRange(page, 0, 'A', 'C')
    await setRange(page, 1, 'D', 'E')
    await shotBoth(page, '18-business-plan-independent')
    await page.locator('.modal-foot .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    await page.waitForTimeout(400)
    eq(await page.locator('.tt-sidebar-body .ucard.type-Lecture', { hasText: 'ECO 101' }).count(), 2, 'two Business lecture cards')
    await shotBoth(page, '19-business-tab-cards')
    const btAfter = await planOf(page)
    eq([btAfter.version, btAfter.batches.map((x) => x.groupIds.length)], [btBefore.version, btBefore.batches.map((x) => x.groupIds.length)], 'the BT plan did not change')
    const biz = await planOf(page, IDS.eco, IDS.business, 1)
    eq(biz.batches.length, 2, 'Business plan has two lectures')
    assert(biz.batches.every((x) => x.groupIds.every((gid) => biz.groups.some((g) => g.id === gid))), 'Business plan only holds Business groups')
    await page.goto(`/timetable?program=${IDS.bt}&level=1`); await page.waitForSelector('.tt-sidebar-body')
  })

  await step(page, '15b. A course without a plan still schedules exactly as before (HM 003, legacy card)', async () => {
    await page.waitForTimeout(500)
    const hm = page.locator('.tt-sidebar-body .ucard.type-Lecture', { hasText: 'HM 003' })
    eq(await hm.count(), 1, 'one legacy lecture card')
    eq(await hm.locator('.ucard-batch-badge').count(), 0, 'no lecture badge')
    await scheduleFromCard(page, hm, 'Saturday')
    const s = await lectures(page, 'HM 003')
    assert(s.length >= 1 && s.every((x) => !x.lectureBatch), 'the new session carries no batch')
  })

  await step(page, 'themes: the dialog follows the light and dark theme (opaque surfaces, readable text, status colours)', async () => {
    await page.setViewportSize({ width: 1440, height: 900 })
    await page.goto(`/timetable?program=${IDS.bt}&level=1`); await page.waitForSelector('.tt-sidebar-body'); await page.waitForTimeout(400)
    await openDialog(page, 'ECO 101')
    const read = () => page.evaluate(() => {
      const css = (el, p) => getComputedStyle(el)[p]
      const modal = document.querySelector('.ls-dialog')
      const banner = document.querySelector('.ls-banner-ok, .ls-banner-info, .ls-banner-warn')
      return { bg: css(modal, 'backgroundColor'), text: css(modal.querySelector('h2'), 'color'), banner: banner ? css(banner, 'backgroundColor') : null }
    })
    await page.emulateMedia({ colorScheme: 'light' }); await page.waitForTimeout(150)
    const light = await read()
    await page.emulateMedia({ colorScheme: 'dark' }); await page.waitForTimeout(150)
    const dark = await read()
    await page.emulateMedia({ colorScheme: 'light' })
    const lum = (c) => { const [r, g, b] = c.match(/\d+/g).map(Number); return 0.2126 * r + 0.7152 * g + 0.0722 * b }
    assert(!/rgba\(.*, 0\)/.test(light.bg) && !/rgba\(.*, 0\)/.test(dark.bg), 'the dialog surface is opaque in both themes')
    assert(lum(light.bg) > 200 && lum(dark.bg) < 80, 'light is light and dark is dark')
    assert(Math.abs(lum(light.text) - lum(light.bg)) > 120 && Math.abs(lum(dark.text) - lum(dark.bg)) > 120, 'text contrasts with its surface in both themes')
    assert(light.banner !== dark.banner, 'status banners change with the theme')
    await closeDialog(page)
  })

  await step(page, 'responsive: the dialog and the timetable work at tablet and phone width', async () => {
    for (const [name, w, h] of [['tablet', 820, 1100], ['phone', 390, 844]]) {
      await page.setViewportSize({ width: w, height: h })
      await page.goto(`/timetable?program=${IDS.bt}&level=1`); await page.waitForSelector('.tt-sidebar-body'); await page.waitForTimeout(500)
      await shot(page, `20-${name}-timetable-light`)
      await openDialog(page, 'ECO 101')
      const overflow = await page.evaluate(() => document.documentElement.scrollWidth > window.innerWidth + 1)
      assert(!overflow, `${name}: no horizontal page scroll`)
      await shotBoth(page, `21-${name}-dialog`)
      await closeDialog(page)
    }
    await page.setViewportSize({ width: 1440, height: 900 })
  })
}
