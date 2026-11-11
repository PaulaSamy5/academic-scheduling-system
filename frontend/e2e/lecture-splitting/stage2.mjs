import { shot, api, openTimetable } from './lib.mjs'
import { step, assert, eq, shotBoth, IDS, openDialog, closeDialog, batch, setRange, setCount, includedText, countText, card, scheduleFromCard, sessionsOf, planOf } from './helpers.mjs'

const groupIdByName = async (page, name, program = IDS.bt) => {
  const groups = (await api(page, 'GET', `/api/academic-years/${IDS.year}/groups`)).body
  return groups.find((g) => g.name === name && g.programId === program && g.level === 1).id
}
const draftOf = (s) => ({
  offeringId: s.offeringId, type: s.type, isOnline: s.isOnline, day: s.day, startPeriod: s.startPeriod, periodCount: s.periodCount,
  roomId: s.roomId, roomStatus: s.roomStatus, splitLabel: null, groups: s.groups.map((g) => ({ groupId: g.groupId, participation: 'Whole', partStudentCount: null })),
  offeringStaffIds: s.staff.map((x) => x.offeringStaffId),
})
const eco = async (page) => (await sessionsOf(page, 'ECO 101')).filter((s) => s.type === 'Lecture')
const byLabel = (list, label) => list.filter((s) => s.lectureBatch?.displayLabel === label)

export async function run(page) {
  console.log('Stage 2: adjust, edit, confirm, stale, remove')
  await openTimetable(page)

  await step(page, '5. Change the actual groups of a scheduled session: the session stays linked, the plan is unchanged', async () => {
    const before = await planOf(page)
    const mon = (await eco(page)).find((s) => s.lectureBatch?.displayLabel === 'Lecture 1' && s.day === 'Monday')
    await page.locator('.tt-chip', { hasText: 'ECO 101' }).filter({ hasText: 'L1' }).first().click()
    await page.waitForSelector('.sdm-view, .sdm-edit')
    assert(await page.locator('.sdm-lecture').innerText().then((t) => /Lecture 1/.test(t) && /Matches Plan/.test(t)), 'view shows Lecture 1 · Matches Plan')
    await shotBoth(page, '08-session-matches-plan')
    await page.locator('button:has-text("Edit session")').click()
    await page.waitForSelector('.sdm-edit')
    // drop group F from who attends
    await page.locator('.ap-chip-x[aria-label^="Remove F "]').click()
    assert(await page.locator('.sdm-confirm-groups').count() === 1, 'explicit confirmation is asked for a linked session')
    assert(await page.locator('.sdm-edit-footer .sdm-btn-primary').isDisabled(), 'save is disabled until confirmed')
    assert(/Differs from Plan/.test(await page.locator('.sdm-lecture').innerText()), 'edit pane already says Differs from Plan')
    await shotBoth(page, '09-edit-session-confirm-group-change')
    await page.locator('.sdm-confirm-groups input').check()
    await page.locator('.sdm-edit-footer .sdm-btn-primary').click()
    await page.waitForTimeout(900)
    const after = (await eco(page)).find((s) => s.id === mon.id)
    eq(after.groups.length, 5, 'session now has five groups')
    eq(after.lectureBatch.differsFromPlan, true, 'differs from plan')
    eq(after.lectureBatch.removedGroupIds.length, 1, 'one planned group not attending')
    eq(after.lectureBatch.displayLabel, 'Lecture 1', 'still linked to Lecture 1')
    const plan = await planOf(page)
    eq([plan.version, plan.batches[0].groupIds.length], [before.version, 6], 'plan unchanged (version and Lecture 1 still has six groups)')
    await page.keyboard.press('Escape')
    await page.waitForTimeout(300)
    assert(await page.locator('.tt-lec-tag.is-diff').count() >= 1, 'the timetable chip is marked as differing')
  })

  // the next steps look at lectures 2 and 3: open the timetable of a group in them
  const g = await groupIdByName(page, 'G')
  await page.goto(`/timetable?program=${IDS.bt}&level=1&group=${g}`)
  await page.waitForSelector('.tt-sidebar-body')
  await page.waitForTimeout(500)

  await step(page, '6+7. Edit the plan: the preview shows what changes, and a session that would differ needs explicit confirmation', async () => {
    const before = (await eco(page)).map((s) => ({ id: s.id, day: s.day, start: s.startPeriod, room: s.roomId, groups: s.groups.map((x) => x.groupId).sort() }))
    await openDialog(page, 'ECO 101')
    await setRange(page, 1, 'G', 'J')        // Lecture 2: G–J
    await setRange(page, 2, 'K', 'P')        // Lecture 3: K–P
    await page.locator('.modal-foot .btn-primary').click()
    await page.waitForSelector('.ls-review')
    const text = await page.locator('.ls-review').innerText()
    assert(/Sessions that will differ from the plan/.test(text), 'differing sessions section')
    assert(/not affected/.test(text), 'unaffected sessions are summarised')
    eq(await page.locator('.ls-review-row.kind-NowDiffersFromPlan').count(), 2, 'Lecture 2 and Lecture 3 sessions would differ')
    assert(await page.locator('.ls-review-actions .btn-primary').isDisabled(), 'confirm is disabled until acknowledged')
    await shotBoth(page, '10-review-sessions-would-differ')
    await page.locator('.ls-ack input').check()
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    const plan = await planOf(page)
    eq(plan.version, 2, 'plan version moved on')
    eq(plan.batches.map((b) => b.groupIds.length), [6, 4, 6], 'new distribution saved')
    const after = (await eco(page)).map((s) => ({ id: s.id, day: s.day, start: s.startPeriod, room: s.roomId, groups: s.groups.map((x) => x.groupId).sort() }))
    eq(after, before, 'no session changed in any field (groups, day, period, room)')
    const lec2 = byLabel(await eco(page), 'Lecture 2')[0]
    eq(lec2.lectureBatch.differsFromPlan, true, 'Lecture 2 session now differs from its plan')
    await openDialog(page, 'ECO 101')
    await shotBoth(page, '11-dialog-batch-sessions-differ')
    await closeDialog(page)
  })

  await step(page, '8. A stale confirmation is rejected and the fresh impact is shown', async () => {
    await openDialog(page, 'ECO 101')
    await setRange(page, 1, 'G', 'H')        // Lecture 2: G–H
    await setRange(page, 2, 'I', 'P')        // Lecture 3: I–P
    await page.locator('.modal-foot .btn-primary').click()
    await page.waitForSelector('.ls-review')
    await page.locator('.ls-ack input').check()
    // someone changes a session after this preview was taken
    const lec2 = byLabel(await eco(page), 'Lecture 2')[0]
    const smaller = { ...draftOf(lec2), groups: draftOf(lec2).groups.filter((x) => x.groupId !== lec2.groups[lec2.groups.length - 1].groupId) }
    const r = await api(page, 'PUT', `/api/sessions/${lec2.id}`, smaller)
    eq(r.status, 200, 'the other edit was saved')
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-banner-warn:has-text("changed since you looked")')
    assert(await page.locator('.ls-ack input').isChecked() === false, 'the old confirmation no longer counts')
    assert(await page.locator('.ls-review-actions .btn-primary').isDisabled(), 'confirm needs a fresh acknowledgement')
    eq((await planOf(page)).version, 2, 'nothing was saved by the stale attempt')
    await shotBoth(page, '12-review-stale-confirmation')
    await page.locator('.ls-ack input').check()
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    eq((await planOf(page)).version, 3, 'saved after reviewing the fresh impact')
  })

  await step(page, '9. Removing a lecture: every session of it needs an explicit decision (keep unlinked, or delete)', async () => {
    const lec3Before = byLabel(await eco(page), 'Lecture 3')[0]
    await openDialog(page, 'ECO 101')
    // remove Lecture 3 and let Lecture 2 take its groups: G–P
    await page.locator('button[aria-label="Remove lecture 3"]').click()
    await setRange(page, 1, 'G', 'P')
    await page.locator('.modal-foot .btn-primary').click()
    await page.waitForSelector('.ls-review')
    eq(await page.locator('.ls-decision').count(), 1, 'one session of the removed lecture needs a decision')
    assert(await page.locator('.ls-review-actions .btn-primary').isDisabled(), 'confirm is disabled without a decision')
    await shotBoth(page, '13-review-removed-lecture-decision')
    await page.locator('.ls-ack input').check()
    assert(await page.locator('.ls-review-actions .btn-primary').isDisabled(), 'still disabled: the decision is missing')
    await page.locator('.ls-decision label:has-text("Keep the session") input').check()
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    const kept = (await eco(page)).find((s) => s.id === lec3Before.id)
    assert(kept, 'the session still exists')
    eq(kept.lectureBatch ?? null, null, 'it is no longer linked')
    eq([kept.day, kept.startPeriod, kept.roomId, kept.groups.map((x) => x.groupId).sort()], [lec3Before.day, lec3Before.startPeriod, lec3Before.roomId, lec3Before.groups.map((x) => x.groupId).sort()], 'its time, room and groups are exactly as before')
    eq((await planOf(page)).batches.length, 2, 'two lectures remain')
  })

  await step(page, '9b. Removing a lecture with two sessions: delete one, keep one', async () => {
    const lec1 = byLabel(await eco(page), 'Lecture 1')
    eq(lec1.length, 2, 'Lecture 1 has two weekly sessions')
    const [a, b] = lec1.sort((x, y) => x.day.localeCompare(y.day))
    await openDialog(page, 'ECO 101')
    await page.locator('button[aria-label="Remove lecture 1"]').click()
    await setRange(page, 0, 'A', 'P')        // the remaining lecture takes every group
    await page.locator('.modal-foot .btn-primary').click()
    await page.waitForSelector('.ls-review')
    eq(await page.locator('.ls-decision').count(), 2, 'both weekly sessions need a decision')
    await page.locator('.ls-ack input').check()
    await page.locator('.ls-decision').nth(0).locator('label.danger input').check()
    await page.locator('.ls-decision').nth(1).locator('label:has-text("Keep the session") input').check()
    await page.locator('.ls-review-actions .btn-primary').click()
    await page.waitForSelector('.ls-dialog', { state: 'detached' })
    const left = await eco(page)
    const ids = left.map((s) => s.id)
    assert(!ids.includes(a.id) !== !ids.includes(b.id), 'exactly one of the two sessions was deleted')
    eq((await planOf(page)).batches.length, 1, 'one lecture remains')
  })
}
