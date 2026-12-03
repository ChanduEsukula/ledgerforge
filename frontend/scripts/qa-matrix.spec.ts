import { test, expect } from '@playwright/test'
import fs from 'node:fs'
import path from 'node:path'

const PASS = process.env.QA_PASS || 'pass1-baseline'
const MODE = process.env.QA_MODE || 'baseline' // 'baseline' | 'full-matrix' | 'interactions'
const OUT_ROOT = path.resolve(process.cwd(), '..', 'TestResults', 'premium-ui-qa', PASS)

const ALL_VIEWPORTS = [
  { name: '390x844', width: 390, height: 844 },
  { name: '430x932', width: 430, height: 932 },
  { name: '768x1024', width: 768, height: 1024 },
  { name: '1280x800', width: 1280, height: 800 },
  { name: '1440x900', width: 1440, height: 900 },
  { name: '1920x1080', width: 1920, height: 1080 },
  { name: '2560x1440', width: 2560, height: 1440 },
]

const BASELINE_VIEWPORTS = [
  { name: '390x844', width: 390, height: 844 },
  { name: '1440x900', width: 1440, height: 900 },
  { name: '1920x1080', width: 1920, height: 1080 },
]

const PUBLIC_ROUTES = [
  { key: 'home', hash: '#/home' },
  { key: 'architecture', hash: '#/architecture' },
  { key: 'faq', hash: '#/faq' },
]

const DASHBOARD_ROUTES = [
  { key: 'overview', hash: '#/dashboard/overview' },
  { key: 'accounts', hash: '#/dashboard/accounts' },
  { key: 'transfer', hash: '#/dashboard/transfer' },
  { key: 'risk', hash: '#/dashboard/risk' },
  { key: 'history', hash: '#/dashboard/history' },
  { key: 'spending', hash: '#/dashboard/spending' },
  { key: 'assistant', hash: '#/dashboard/assistant' },
  { key: 'fraud-intel', hash: '#/dashboard/fraud-intel' },
  { key: 'anomaly-detection', hash: '#/dashboard/anomaly-detection' },
  { key: 'model-perf', hash: '#/dashboard/model-perf' },
  { key: 'reliability', hash: '#/dashboard/reliability' },
  { key: 'failure-lab', hash: '#/dashboard/failure-lab' },
]

function ensureDir(dir: string) {
  fs.mkdirSync(dir, { recursive: true })
}

test('Capture visual QA screenshots and layout metrics', async ({ page }) => {
  const viewports = MODE === 'full-matrix' ? ALL_VIEWPORTS : BASELINE_VIEWPORTS
  const metrics: Array<{
    route: string
    viewport: string
    overflowX: boolean
    scrollWidth: number
    innerWidth: number
    scrollHeight: number
  }> = []

  await page.emulateMedia({ reducedMotion: 'reduce' })

  // 1. Public routes
  for (const vp of viewports) {
    await page.setViewportSize({ width: vp.width, height: vp.height })
    for (const r of PUBLIC_ROUTES) {
      await page.goto(`/${r.hash}`)
      await page.waitForTimeout(350)
      await page.evaluate(() => window.scrollTo(0, 0))
      const dir = path.join(OUT_ROOT, r.key)
      ensureDir(dir)
      await page.screenshot({ path: path.join(dir, `${vp.name}.png`), fullPage: true })
      const m = await page.evaluate(() => ({
        overflowX: document.documentElement.scrollWidth > window.innerWidth,
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
        scrollHeight: document.documentElement.scrollHeight,
      }))
      metrics.push({ route: r.key, viewport: vp.name, ...m })
    }
  }

  // 2. Launch a single real isolated demo session, then capture all 12 dashboard routes
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/#/home')
  await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first().click()
  await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('1,000')

  for (const vp of viewports) {
    await page.setViewportSize({ width: vp.width, height: vp.height })
    for (const r of DASHBOARD_ROUTES) {
      await page.evaluate((h) => {
        window.location.hash = h
      }, r.hash)
      await page.waitForTimeout(450)
      await page.evaluate(() => window.scrollTo(0, 0))
      const dir = path.join(OUT_ROOT, r.key)
      ensureDir(dir)
      await page.screenshot({ path: path.join(dir, `${vp.name}.png`), fullPage: true })
      const m = await page.evaluate(() => ({
        overflowX: document.documentElement.scrollWidth > window.innerWidth,
        scrollWidth: document.documentElement.scrollWidth,
        innerWidth: window.innerWidth,
        scrollHeight: document.documentElement.scrollHeight,
      }))
      metrics.push({ route: r.key, viewport: vp.name, ...m })
    }
  }

  ensureDir(OUT_ROOT)
  fs.writeFileSync(path.join(OUT_ROOT, 'layout-metrics.json'), JSON.stringify(metrics, null, 2))
  const overflows = metrics.filter((m) => m.overflowX)
  console.log(`Captured ${metrics.length} screenshots into ${OUT_ROOT}; overflows=${overflows.length}`)
  if (overflows.length > 0) {
    console.log('OVERFLOWS:', JSON.stringify(overflows))
  }
})
