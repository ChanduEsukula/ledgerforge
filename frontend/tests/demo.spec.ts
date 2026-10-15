import { test, expect, type Page } from '@playwright/test'

type Session = { sessionId: string; accessToken: string; expiresAt: string; accounts: { accountId: string }[] }
async function launch(page: Page): Promise<Session> {
  await page.goto('/')
  const response = page.waitForResponse(response => response.url().endsWith('/api/v1/demo/sessions') && response.request().method() === 'POST')
  await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first().click()
  const provision = await response
  expect(provision.status()).toBe(201)
  await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toContainText('1,000')
  return provision.json()
}
const checking = (page: Page) => page.locator('.account-card').filter({ hasText: 'Demo Checking' })
const savings = (page: Page) => page.locator('.account-card').filter({ hasText: 'Demo Savings' })
const transferButton = (page: Page) => page.getByRole('button', { name: 'Submit simulated transfer', exact: true })

test('real API: launch, deposit, transfer, statements, navigation, and fresh session', async ({ page }) => {
  const session = await launch(page)
  await page.getByLabel('Deposit amount').fill('25')
  await page.getByRole('button', { name: 'Submit simulated deposit', exact: true }).click()
  await expect(checking(page)).toContainText('1,025')
  await page.getByLabel('Transfer amount').fill('40')
  await transferButton(page).click()
  await expect(checking(page)).toContainText('985')
  await expect(savings(page)).toContainText('40')
  await expect(page.getByRole('status').filter({ hasText: 'Simulated transfer completed' })).toBeVisible()
  await page.getByRole('button', { name: 'View all', exact: true }).click()
  // Initial funding + deposit + transfer; the transfer debit/credit are not duplicated.
  await expect(page.locator('tbody tr')).toHaveCount(3)
  const balances = await page.request.get('/api/v1/accounts', { headers: { Authorization: `Bearer ${session.accessToken}` } })
  expect(balances.status()).toBe(200)
  const accounts = await balances.json() as { accountId: string; balance: number }[]
  expect(accounts.find(account => account.accountId === session.accounts[0].accountId)?.balance).toBe(985)
  expect(accounts.find(account => account.accountId === session.accounts[1].accountId)?.balance).toBe(40)
  await page.getByRole('button', { name: 'Architecture', exact: true }).click()
  await expect(page.getByRole('heading', { name: /Correctness, from request/ })).toBeVisible()
  await page.getByRole('button', { name: 'Open demo', exact: true }).click()
  await expect(checking(page)).toContainText('985')
  const fresh = page.waitForResponse(response => response.url().endsWith('/api/v1/demo/sessions'))
  await page.getByRole('button', { name: 'Start Fresh', exact: true }).click()
  const replacement = await (await fresh).json() as Session
  expect(replacement.sessionId === session.sessionId).toBe(false)
  await expect(checking(page)).toContainText('1,000')
  await expect(savings(page)).toContainText('0')
  expect(await page.evaluate(() => Object.keys(localStorage).length)).toBe(0)
  expect(await page.evaluate(() => Object.keys(sessionStorage).length)).toBe(0)
  const oldAccounts = await page.request.get('/api/v1/accounts', { headers: { Authorization: `Bearer ${session.accessToken}` } })
  expect((await oldAccounts.json() as { balance: number }[]).some(account => account.balance === 985)).toBe(true)
  await page.screenshot({ path: '/tmp/ledgerforge-dashboard.png', fullPage: true })
})

test('real API: insufficient funds is not shown as a successful transfer', async ({ page }) => {
  await launch(page)
  await page.getByLabel('From account').selectOption('savings')
  await page.getByLabel('To account').selectOption('checking')
  await page.getByLabel('Transfer amount').fill('1')
  await transferButton(page).click()
  await expect(page.getByRole('alert')).toContainText('insufficient funds')
  await expect(page.locator('.alert--success')).toHaveCount(0)
  await expect(checking(page)).toContainText('1,000')
  await expect(page.locator('tbody tr')).toHaveCount(1)
})

for (const [status, text] of [[400, 'Check the request'], [403, 'not available'], [409, 'operation was rejected'], [429, 'limit has been reached']] as const) {
  test(`simulated API ${status}: rejection never displays success`, async ({ page }) => {
    await launch(page)
    await page.route('**/api/v1/transfers', route => route.fulfill({ status, contentType: 'application/problem+json', body: JSON.stringify({ status }) }))
    await page.getByLabel('Transfer amount').fill('10')
    await transferButton(page).click()
    await expect(page.getByRole('alert')).toContainText(text)
    await expect(page.locator('.alert--success')).toHaveCount(0)
    await expect(checking(page)).toContainText('1,000')
  })
}

test('server 401 ends the client session and fresh-session provisioning still works', async ({ page }) => {
  await launch(page)
  await page.route('**/api/v1/deposits', route => route.fulfill({ status: 401, contentType: 'application/problem+json', body: '{}' }))
  await page.getByLabel('Deposit amount').fill('1')
  await page.getByRole('button', { name: 'Submit simulated deposit', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Your session has expired.' })).toBeVisible()
  await page.getByRole('button', { name: 'Launch another demo', exact: true }).click()
  await expect(checking(page)).toContainText('1,000')
})

test('countdown follows elapsed wall time through architecture navigation', async ({ page }) => {
  await page.clock.install()
  await launch(page)
  await page.getByRole('button', { name: 'Architecture', exact: true }).click()
  await page.clock.fastForward(16 * 60 * 1000)
  await page.getByRole('button', { name: 'Open demo', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Your session has expired.' })).toBeVisible()
  // A browser timer cannot renew or provision a session by itself.
  await expect(page.getByRole('button', { name: 'Launch another demo', exact: true })).toBeVisible()
})

test('real API: lost transfer response retries with the same key without double posting', async ({ page }) => {
  const session = await launch(page)
  const keys: string[] = []
  const correlations: string[] = []
  await page.route('**/api/v1/transfers', async route => {
    keys.push(route.request().headers()['idempotency-key'])
    correlations.push(route.request().headers()['x-correlation-id'])
    if (keys.length === 1) {
      const response = await route.fetch()
      expect(response.status()).toBe(201)
      await route.abort('failed') // Banking transaction committed; browser sees no response.
    } else await route.continue()
  })
  await page.getByLabel('Transfer amount').fill('10')
  await transferButton(page).click()
  await expect(page.getByRole('alert')).toContainText('retry the same action')
  await expect(page.locator('.alert--success')).toHaveCount(0)
  await transferButton(page).click()
  await expect(savings(page)).toContainText('10')
  expect(keys.length).toBe(2)
  expect(keys[0] === keys[1]).toBe(true)
  expect(correlations[0] === correlations[1]).toBe(false)
  const response = await page.request.get('/api/v1/accounts', { headers: { Authorization: `Bearer ${session.accessToken}` } })
  const accounts = await response.json() as { accountId: string; balance: number }[]
  expect(accounts.find(account => account.accountId === session.accounts[0].accountId)?.balance).toBe(990)
  await expect(page.locator('tbody tr')).toHaveCount(2)
})

test('a confirmed write with failed refresh retries reads without another financial POST', async ({ page }) => {
  await launch(page)
  let posts = 0
  page.on('request', request => { if (request.url().endsWith('/api/v1/deposits') && request.method() === 'POST') posts++ })
  await page.route('**/api/v1/accounts', async route => {
    await route.fulfill({ status: 500, body: '{}' })
    await page.unroute('**/api/v1/accounts')
  })
  await page.getByLabel('Deposit amount').fill('10')
  const button = page.getByRole('button', { name: 'Submit simulated deposit', exact: true })
  await button.click()
  await expect(page.getByRole('alert')).toContainText('operation was accepted')
  await button.click()
  await expect(checking(page)).toContainText('1,010')
  expect(posts).toBe(1)
})

test('provisioning limits retain an actionable error instead of inventing a session', async ({ page }) => {
  await page.route('**/api/v1/demo/sessions', route => route.fulfill({ status: 429, body: '{}' }))
  await page.goto('/')
  await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).first().click()
  await expect(page.getByRole('alert')).toContainText('provisioning limits')
  await expect(page.locator('.account-card')).toHaveCount(0)
})

test('mobile layout preserves navigation and has no horizontal document overflow', async ({ page }) => {
  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/')
  await page.screenshot({ path: '/tmp/ledgerforge-landing-mobile.png', fullPage: true })
  await launch(page)
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await expect(page.getByLabel('Transfer amount')).toBeVisible()
  await page.screenshot({ path: '/tmp/ledgerforge-dashboard-mobile.png', fullPage: true })
})

test('real API: the twenty-attempt financial quota cannot be extended in the browser', async ({ page }) => {
  await launch(page)
  for (let index = 1; index <= 20; index++) {
    await page.getByLabel('Deposit amount').fill('1')
    await page.getByRole('button', { name: 'Submit simulated deposit', exact: true }).click()
    await expect(checking(page)).toContainText((1000 + index).toLocaleString('en-US'))
  }
  await page.getByLabel('Deposit amount').fill('1')
  await page.getByRole('button', { name: 'Submit simulated deposit', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('20 financial attempts')
  await expect(page.locator('.alert--success')).toHaveCount(0)
  await expect(checking(page)).toContainText('1,020')
  await page.getByRole('button', { name: 'View all', exact: true }).click()
  await expect(page.locator('.pagination')).toContainText('of 21')
})
