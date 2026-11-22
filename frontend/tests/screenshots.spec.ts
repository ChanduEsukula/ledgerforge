import { test, expect, type Page } from '@playwright/test'
import { openPayments, openMore } from './navigation'

async function launch(page: Page) {
  await page.goto('/')
  await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first().click()
  await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('1,000')
}

// Capture artifacts for human inspection. These are NOT baseline visual assertions.
for (const [label, width, height] of [['desktop', 1440, 900], ['mobile', 390, 844]] as const) {
  test(`capture Lavender pages ${label}`, async ({ page }, info) => {
    await page.setViewportSize({ width, height })
    await page.emulateMedia({ reducedMotion: 'reduce' })
    await launch(page)
    await page.screenshot({ path: info.outputPath(`lavender-home-${label}.png`), fullPage: true })
    await openPayments(page)
    await expect(page.getByLabel('Transfer amount')).toBeVisible()
    await page.screenshot({ path: info.outputPath(`lavender-payments-${label}.png`), fullPage: true })
    await openPayments(page, true)
    await page.screenshot({ path: info.outputPath(`lavender-card-payment-${label}.png`), fullPage: true })
    await page.getByRole('button', { name: 'Money Assistant', exact: true }).click()
    await expect(page.getByLabel('Customer Money Assistant')).toBeVisible()
    await page.screenshot({ path: info.outputPath(`lavender-assistant-${label}.png`), fullPage: true })
    await openMore(page, 'Architecture')
    await expect(page.getByRole('heading', { name: /Correctness, from request/ })).toBeVisible()
    await page.screenshot({ path: info.outputPath(`lavender-architecture-${label}.png`), fullPage: true })
  })
}

test('capture interaction video (capture only, no visual baseline comparison)', async ({ browser }, info) => {
  const context = await browser.newContext({ baseURL: 'http://127.0.0.1:15173',
    recordVideo: { dir: info.outputPath('video'), size: { width: 1280, height: 720 } },
    viewport: { width: 1280, height: 720 } })
  const page = await context.newPage()
  try {
    await launch(page)
    await openPayments(page)
    await page.getByRole('button', { name: 'Money Assistant', exact: true }).click()
    await openMore(page, 'Architecture')
  } finally { await context.close() }
})
