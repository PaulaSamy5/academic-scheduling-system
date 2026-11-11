import { launch, login } from './lib.mjs'
import { failureCount, results } from './helpers.mjs'
import { run as stage1 } from './stage1.mjs'
import { run as stage2 } from './stage2.mjs'
import { run as stage3 } from './stage3.mjs'

const only = process.argv[2] ? process.argv[2].split(',') : ['1', '2', '3']
const { browser, page } = await launch()
page.on('pageerror', (e) => console.log('  [browser error]', e.message))
await login(page)
if (only.includes('1')) await stage1(page)
if (only.includes('2')) await stage2(page)
if (only.includes('3')) await stage3(page)
console.log(`\nUI end-to-end: ${results.filter((r) => r.ok).length} passed, ${failureCount()} failed`)
for (const r of results.filter((r) => !r.ok)) console.log(`  FAILED: ${r.name} — ${r.error}`)
await browser.close()
process.exit(failureCount() ? 1 : 0)
