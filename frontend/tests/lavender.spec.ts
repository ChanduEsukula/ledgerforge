import { test, expect } from '@playwright/test'
import { openPayments, openMore } from './navigation'

async function home(page: import('@playwright/test').Page) {
  await page.goto('/')
  await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first().click()
  await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('1,000')
}

for (const width of [320, 390, 768, 1024, 1440]) {
  test(`header controls are in bounds and actionable at ${width}px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 1000 })
    await home(page)
    const nav = page.getByRole('navigation', { name: 'Primary navigation' })
    for (const item of [nav.getByRole('button', { name: 'Home', exact: true }),
      nav.getByRole('button', { name: 'Accounts', exact: true }),
      nav.getByRole('button', { name: 'Money Assistant', exact: true }),
      nav.getByRole('button', { name: 'Start Fresh', exact: true }),
      nav.locator('.session-timer'), nav.locator('summary').filter({ hasText: /^Payments/ }),
      nav.locator('summary').filter({ hasText: /^More/ })]) {
      await expect(item).toBeVisible()
      const rect = await item.boundingBox()
      expect(rect).not.toBeNull()
      expect(rect!.x).toBeGreaterThanOrEqual(0)
      expect(rect!.x + rect!.width).toBeLessThanOrEqual(width + 1)
      // A visible element can still be clipped/covered; verify its actual hit target.
      expect(await item.evaluate(el => { const r = el.getBoundingClientRect(); const hit = document.elementFromPoint(r.x+r.width/2,r.y+r.height/2); return !!hit && (el === hit || el.contains(hit)) })).toBe(true)
    }
    await openPayments(page)
    await expect(page.getByLabel('Transfer amount')).toBeVisible()
    await openMore(page, 'Spending & Budgets')
    await expect(page.getByLabel('Spending and budgets')).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    await openPayments(page, true)
    await expect(page.getByLabel('Simulated card amount')).toBeVisible()
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  })
}

test('Home composition and keyboard menus keep every destination reachable', async ({ page }) => {
  await home(page)
  await expect(page.getByLabel('Transfer amount')).toHaveCount(0)
  await expect(page.getByLabel('Deposit amount')).toHaveCount(0)
  await expect(page.getByLabel('Contextual Money Assistant')).toBeVisible()
  await page.getByRole('button', { name: 'Select Demo Savings', exact: true }).click()
  await expect(page.getByLabel('Contextual Money Assistant')).toContainText('Demo Savings')
  const more = page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^More/ })
  await more.focus()
  await page.keyboard.press('Enter')
  await page.keyboard.press('Tab')
  await expect(page.getByRole('button', { name: 'Spending & Budgets', exact: true })).toBeFocused()
  await page.keyboard.press('Escape')
  await expect(more).toBeFocused()
  await expect(page.getByRole('button', { name: 'Spending & Budgets', exact: true })).toBeHidden()
  await more.press('Enter')
  await expect(page.getByRole('link', { name: 'GitHub ↗', exact: true })).toBeVisible()
  await page.getByRole('button', { name: 'FAQ', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Frequently Asked Questions', exact: true })).toBeVisible()
  const faq = page.getByRole('button', { name: /Is the application currently deployed to Azure/ })
  await faq.focus()
  await page.keyboard.press('Enter')
  await expect(page.getByRole('region', { name: /Is the application currently deployed to Azure/ })).toContainText('No.')
  await page.getByRole('button', { name: 'Architecture', exact: true }).click()
  const node = page.getByRole('button', { name: /PostgreSQL Database: Ledger/ })
  await node.focus()
  await page.keyboard.press('Enter')
  await expect(node).toHaveAttribute('aria-pressed', 'true')
})

test('decorative motion can be paused; reduced motion removes continuous animation', async ({ page }) => {
  await home(page)
  const orb = page.locator('.decorative-orb').first()
  await expect(page.getByRole('button', { name: /Pause motion/ })).toBeVisible()
  await page.getByRole('button', { name: /Pause motion/ }).click()
  expect(await orb.evaluate(el => getComputedStyle(el).animationName)).toBe('none')
  await page.getByRole('button', { name: /Resume motion/ }).click()
  expect(await orb.evaluate(el => getComputedStyle(el).animationName)).not.toBe('none')
  await page.emulateMedia({ reducedMotion: 'reduce' })
  expect(await orb.evaluate(el => parseFloat(getComputedStyle(el).animationDuration))).toBeLessThanOrEqual(.00001)
})

test('new card intent clears prior success; indeterminate progress and unavailable advisory remain truthful', async ({ page }, info) => {
  await home(page)
  await openPayments(page, true)
  await page.getByRole('button', { name: 'Routine Local POS (Low Risk)', exact: true }).click()
  const submit = page.getByRole('button', { name: 'Submit simulated card transaction', exact: true })
  await submit.click()
  await expect(page.getByLabel('Confirmed payment receipt')).toBeVisible()
  await page.getByRole('button', { name: 'Late-Night Remote Debit (Medium Risk)', exact: true }).click()
  await expect(page.getByLabel('Confirmed payment receipt')).toHaveCount(0)
  const graphic = page.getByRole('region', { name: 'Payment transfer flow visualizer', exact: true })
  await expect(graphic).not.toContainText('Server-confirmed commit')
  let release!: () => void
  const gate = new Promise<void>(resolve => { release = resolve })
  await page.route('**/api/v1/risk/simulated-card-transactions', async route => {
    // Real payment commit; only advisory response is changed as a labeled presentation fixture.
    const response = await route.fetch()
    const result = await response.json()
    await gate
    await route.fulfill({ response, json: { ...result, riskAssessment: { ...result.riskAssessment,
      status: 'failed_open', riskScore: null, rawLogOdds: null, evaluatedAt: null, featureContributions: [],
      explanationSummary: 'Advisory assessment unavailable; the payment completed and was not reversed.',
      riskCategory: 'Unavailable', advisoryDecision: 'UnavailableFailOpen' } } })
  })
  await submit.click()
  try {
    await expect(graphic.getByRole('progressbar')).toBeVisible()
    await expect(graphic.getByRole('progressbar')).not.toHaveAttribute('aria-valuenow')
    await expect(page.getByLabel('Confirmed payment receipt')).toHaveCount(0)
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: info.outputPath('payment-indeterminate.png'), fullPage: true })
  } finally { release() }
  await expect(graphic).toContainText('Payment completed · Advisory unavailable')
  await expect(page.getByLabel('Confirmed payment receipt')).toContainText('Payment Status: Completed')
  await expect(page.getByLabel('Confirmed payment receipt')).toContainText('Unavailable')
  await page.evaluate(() => window.scrollTo(0, 0))
  await page.screenshot({ path: info.outputPath('payment-completed-advisory-unavailable.png'), fullPage: true })
})

test('a deposit success cannot turn a new transfer into confirmed success', async ({ page }) => {
  await home(page)
  await openPayments(page)
  await page.getByLabel('Deposit amount').fill('5')
  await page.getByRole('button', { name: 'Submit simulated deposit', exact: true }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Simulated deposit completed' })).toBeVisible()
  const graphic = page.getByRole('region', { name: 'Payment transfer flow visualizer' })
  await expect(graphic).toContainText('Ready to submit')
  await expect(graphic).not.toContainText('Server-confirmed commit')
})
