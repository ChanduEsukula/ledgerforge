import { test, expect, type Page } from '@playwright/test'
import { openPayments } from './navigation'

async function launch(page: Page, hash = '') {
  await page.goto(`/${hash}`)
  await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first().click()
  await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('1,000')
}
const stage = (page: Page) => page.getByRole('region', { name: 'Payment transfer flow visualizer' })
const submit = (page: Page) => page.getByRole('button', { name: 'Submit simulated transfer', exact: true })

test('cinematic transfer stays pending until a real commit response, then exposes its statement reference', async ({ page }) => {
  await launch(page)
  await openPayments(page)
  let release!: () => void
  const gate = new Promise<void>(resolve => { release = resolve })
  await page.route('**/api/v1/transfers', async route => {
    const response = await route.fetch()
    expect(response.status()).toBe(201)
    await gate
    await route.fulfill({ response })
  })
  await page.getByLabel('Transfer amount').fill('17.25')
  await submit(page).click()
  try {
    await expect(stage(page)).toHaveAttribute('data-state', 'submitting')
    await expect(page.getByRole('button', { name: 'Processing simulated transfer…' })).toBeDisabled()
    await expect(page.getByRole('progressbar')).not.toHaveAttribute('aria-valuenow')
    await expect(stage(page)).not.toContainText('CONFIRMED')
    await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('1,000')
  } finally { release() }
  await expect(stage(page)).toHaveAttribute('data-state', 'completed')
  await expect(stage(page)).toContainText('Transaction reference')
  await expect(stage(page)).toContainText('DEBIT −17.25')
  await expect(stage(page)).toContainText('CREDIT +17.25')
  await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('982.75')
  await page.getByRole('button', { name: 'Inspect confirmed transaction' }).click()
  await expect(page).toHaveURL(/#\/dashboard\/history$/)
  await expect(page.getByRole('complementary', { name: 'Transaction detail panel' })).toBeVisible()
  await expect(page.locator('tbody tr')).toHaveCount(2)
})

test('workspace deep links require explicit launch and browser back/forward selects the matching view', async ({ page }) => {
  await launch(page, '#/dashboard/transfer')
  await expect(page.getByLabel('Transfer amount')).toBeVisible()
  await page.locator('.horizontal-nav-tabs').getByRole('button', { name: 'Activity', exact: true }).click()
  await expect(page).toHaveURL(/#\/dashboard\/history$/)
  await page.goBack()
  await expect(page.getByLabel('Transfer amount')).toBeVisible()
  await page.goForward()
  await expect(page.getByRole('heading', { name: 'Transaction history', exact: true })).toBeVisible()
  await page.reload()
  await expect(page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first()).toBeVisible()
  expect(await page.evaluate(() => localStorage.length + sessionStorage.length)).toBe(0)
})

test('320px science views and history remain readable without WebGL or continuous motion', async ({ page }) => {
  await page.setViewportSize({ width: 320, height: 640 })
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.addInitScript(() => {
    const original = HTMLCanvasElement.prototype.getContext
    HTMLCanvasElement.prototype.getContext = function (this: HTMLCanvasElement, ...args: Parameters<typeof original>) {
      if (String(args[0]).startsWith('webgl')) return null
      return original.apply(this, args)
    } as typeof original
  })
  await launch(page)
  const destinations = [
    ['Intelligence', 'Fraud Intelligence'], ['Intelligence', 'Anomaly Detection'],
    ['Intelligence', 'Model Performance'], ['Reliability', 'Reliability Center'],
    ['Reliability', 'Failure Simulation Lab'],
  ]
  for (const [menu, label] of destinations) {
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: new RegExp(`^${menu}`) }).click()
    await page.locator('.horizontal-nav-tabs').getByRole('button', { name: label, exact: true }).click()
    await expect(page.getByRole('heading', { name: label, exact: true }).first()).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  }
  await openPayments(page)
  await stage(page).scrollIntoViewIfNeeded()
  await expect(stage(page)).toHaveAttribute('data-static', 'true')
  await page.locator('.horizontal-nav-tabs').getByRole('button', { name: 'Activity', exact: true }).click()
  await expect(page.locator('tbody tr').first()).toContainText('Completed')
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
})


test('public browser back/forward restores each page scroll position', async ({ page }) => {
  await page.goto('/')
  await page.getByRole('button', { name: 'Read Engineering FAQ', exact: true }).click()
  await page.getByRole('heading', { name: 'Frequently Asked Questions', exact: true }).waitFor()
  await page.evaluate(() => window.scrollTo(0, 400))
  const faqScroll = await page.evaluate(() => window.scrollY)
  expect(faqScroll).toBeGreaterThan(0)
  await page.goBack()
  await page.getByRole('heading', { name: 'Move money. Explore reliability.' }).waitFor()
  await page.goForward()
  await page.getByRole('heading', { name: 'Frequently Asked Questions', exact: true }).waitFor()
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBe(faqScroll)
})
