import { shot, api, openTimetable } from './lib.mjs'
import { step, assert, eq, shotBoth, IDS, openDialog, closeDialog, batch, setRange, setCount, includedText, countText, card, scheduleFromCard, sessionsOf, planOf } from './helpers.mjs'

export async function run(page) {
await openTimetable(page)
console.log('Stage 1: create, reopen, cards, schedule')

await step(page, '15. A course without a plan keeps the existing cards (no lecture badge on ECO 101 yet)', async () => {
  const eco = page.locator('.tt-sidebar-body .ucard.type-Lecture', { hasText: 'ECO 101' })
  assert(await eco.count() === 1, 'one legacy ECO 101 lecture card')
  assert(await eco.locator('.ucard-batch-badge').count() === 0, 'no batch badge before a plan exists')
  await shot(page, '01-timetable-before-split')
})

await step(page, 'validation: nothing is decided for the user, errors are visible', async () => {
  await openDialog(page, 'ECO 101')
  await setCount(page, 3)
  eq(await page.locator('.ls-coverage-row strong').innerText(), '0 / 16 assigned', 'empty start')
  assert(await page.locator('.modal-foot .btn-primary').isDisabled(), 'save disabled with nothing assigned')
  await setRange(page, 0, 'A', 'F')
  eq(await includedText(page, 0), 'A–F', 'preview runs A–F')
  eq(await countText(page, 0), '6', 'six groups')
  // To before From: error, nothing swapped
  await setRange(page, 1, 'K', 'G')
  assert(await batch(page, 1).locator('.ls-problem').innerText().then((t) => /comes before/.test(t)), 'To-before-From message')
  eq(await countText(page, 1), '0', 'no groups selected for a bad range')
  // overlap: F–K overlaps Lecture 1 at F: clash shown, saving blocked, nothing moved
  await setRange(page, 1, 'F', 'K')
  assert(await batch(page, 1).locator('.ls-problem').innerText().then((t) => /also in Lecture 1/.test(t)), 'clash message')
  assert(await page.locator('.modal-foot .btn-primary').isDisabled(), 'save disabled while a group is in two lectures')
  eq(await includedText(page, 0), 'A–F', 'Lecture 1 untouched by the overlap')
  await shotBoth(page, '02a-dialog-validation-errors')
})

await step(page, '1. Divide ECO 101 into three lectures (A–F, G–K, L–P) and save', async () => {
  await setRange(page, 1, 'G', 'K')
  await setRange(page, 2, 'L', 'P')
  eq(await page.locator('.ls-coverage-row strong').innerText(), '16 / 16 assigned', 'all assigned')
  eq([await countText(page, 0), await countText(page, 1), await countText(page, 2)], ['6', '5', '5'], 'group counts')
  assert(await page.locator('.ls-coverage .ls-chip-ok').count() === 1, 'ready to save chip')
  await shotBoth(page, '02b-dialog-ready-to-save')
  await page.locator('.modal-foot .btn-primary').click()
  // existing imported/legacy session of ECO 101 spans all three lectures: the review shows it as not linkable, and nothing is linked
  await page.waitForSelector('.ls-review')
  const text = await page.locator('.ls-review').innerText()
  assert(/Existing sessions not linked/.test(text), 'review lists the existing session')
  assert(/Spans several lectures/.test(text), 'whole-audience session classified as spanning')
  assert(await page.locator('.ls-linkbox').count() === 0, 'no link control for a session that spans lectures')
  await shotBoth(page, '03-review-existing-sessions')
  await page.locator('.ls-review-actions .btn-primary').click()
  await page.waitForSelector('.ls-dialog', { state: 'detached' })   // saving closes the dialog
  const plan = await planOf(page)
  eq([plan.status, plan.batches.length, plan.version], ['Complete', 3, 1], 'saved plan')
  eq(plan.batches.map((b) => b.groupIds.length), [6, 5, 5], 'batch sizes')
  eq(plan.unlinkedSessions.length, 1, 'the existing session is still unlinked')
  const eco = await sessionsOf(page, 'ECO 101')
  assert(eco.every((s) => !s.lectureBatch), 'no existing ECO 101 session was linked')
})

await step(page, '2. Reopen the plan: the original distribution is preserved', async () => {
  await openDialog(page, 'ECO 101')
  eq([await includedText(page, 0), await includedText(page, 1), await includedText(page, 2)], ['A–F', 'G–K', 'L–P'], 'distribution preserved')
  assert(/Complete/.test(await page.locator('.ls-banner-ok').first().innerText()), 'status Complete')
  assert(await page.locator('.ls-unlinked').count() === 1, 'existing session listed as not linked')
  await shotBoth(page, '04-dialog-reopened-saved-plan')
  await closeDialog(page)
})

await step(page, '4a. Cards: three independent lecture cards replace the single lecture card', async () => {
  await page.waitForTimeout(400)
  const eco = page.locator('.tt-sidebar-body .ucard.type-Lecture', { hasText: 'ECO 101' })
  eq(await eco.count(), 3, 'three ECO 101 lecture cards')
  const badges = await eco.locator('.ucard-batch-badge').allInnerTexts()
  eq(badges, ['Lecture 1', 'Lecture 2', 'Lecture 3'], 'batch labels')
  assert(await eco.first().locator('.ucard-extra-badge').count() === 0, 'no extra-slot badge on an unscheduled lecture')
  await shotBoth(page, '05-to-schedule-lecture-cards')
})

await step(page, '3. Schedule each lecture independently (different days)', async () => {
  const days = ['Monday', 'Tuesday', 'Sunday']
  for (let i = 0; i < 3; i++) await scheduleFromCard(page, card(page, 'ECO 101', `Lecture ${i + 1}`), days[i])
  const lectures = (await sessionsOf(page, 'ECO 101')).filter((s) => s.lectureBatch)
  eq(lectures.map((s) => s.lectureBatch.displayLabel).sort(), ['Lecture 1', 'Lecture 2', 'Lecture 3'], 'one session per lecture')
  assert(lectures.every((s) => !s.lectureBatch.differsFromPlan), 'all match the plan')
  assert(lectures.every((s) => s.groups.length === 6 || s.groups.length === 5), 'planned groups by default')
  await page.waitForTimeout(500)
  eq(await page.locator('.tt-sidebar-body > .ucard.type-Lecture', { hasText: 'ECO 101' }).count(), 0, 'no unscheduled lecture cards remain')
})

await step(page, '4. A second weekly session for the same lecture (additional slot) stays linked to it', async () => {
  const details = page.locator('.tt-extras')
  assert(await details.count() === 1, 'additional weekly slots section')
  await details.locator('summary').click()
  eq(await details.locator('.ucard.type-Lecture').count(), 3, 'one additional-slot card per scheduled lecture')
  await shot(page, '06-additional-slot-cards')
  await scheduleFromCard(page, details.locator('.ucard', { hasText: 'Lecture 1' }), 'Thursday')
  const lec1 = (await sessionsOf(page, 'ECO 101')).filter((s) => s.lectureBatch?.displayLabel === 'Lecture 1')
  eq(lec1.length, 2, 'two sessions linked to Lecture 1')
  const plan = await planOf(page)
  eq(plan.batches.length, 3, 'still three batch definitions')
  eq(plan.version, 1, 'plan untouched by scheduling')
})

await shotBoth(page, '07-timetable-with-lectures')
}
