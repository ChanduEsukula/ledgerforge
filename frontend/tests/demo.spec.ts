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

test('transfer account choices stay distinct when the source changes', async ({ page }) => {
  await launch(page)
  const from = page.getByLabel('From account')
  const to = page.getByLabel('To account')
  await expect(to).toHaveValue('savings')
  await expect(to.locator('option[value="checking"]')).toHaveCount(0)
  await from.selectOption('savings')
  await expect(to).toHaveValue('checking')
  await expect(to.locator('option[value="savings"]')).toHaveCount(0)
  await from.selectOption('checking')
  await expect(to).toHaveValue('savings')
})

test('no other available account disables transfers and rejects programmatic submission', async ({ page }) => {
  await page.route('**/api/v1/accounts', async route => {
    const response = await route.fetch()
    const accounts = await response.json() as { accountId: string }[]
    await route.fulfill({ response, json: accounts.slice(0, 1) })
  })
  await launch(page)
  let posts = 0
  page.on('request', request => { if (request.url().endsWith('/api/v1/transfers')) posts++ })
  await expect(page.getByLabel('To account')).toBeDisabled()
  await expect(transferButton(page)).toBeDisabled()
  await expect(page.getByRole('status').filter({ hasText: 'No other account' })).toBeVisible()
  await page.getByLabel('Transfer amount').fill('1')
  await page.getByLabel('Transfer amount').evaluate(input => (input as HTMLInputElement).form!.requestSubmit())
  await expect(page.getByRole('alert')).toContainText('No other account')
  expect(posts).toBe(0)
})

for (const amount of ['0', '-1', '101']) {
  test(`invalid transfer amount ${amount} has a specific message and sends no write`, async ({ page }) => {
    await launch(page)
    let posts = 0
    page.on('request', request => { if (request.url().endsWith('/api/v1/transfers')) posts++ })
    // Exercise the handler guard independently of native browser constraint validation.
    await page.getByLabel('Transfer amount').evaluate(input => { (input as HTMLInputElement).form!.noValidate = true })
    await page.getByLabel('Transfer amount').fill(amount)
    await transferButton(page).click()
    await expect(page.getByRole('alert')).toContainText('Enter an amount between 0.01 and 100')
    await expect(page.locator('.alert--success')).toHaveCount(0)
    expect(posts).toBe(0)
  })
}

for (const scenario of [
  { status: 400, problem: { errors: { Amount: ['Amount must be greater than zero.'] } }, message: 'Enter an amount between 0.01 and 100' },
  { status: 400, problem: { errors: { DestinationAccountId: ["'Destination Account Id' must not be equal to 'example-id'."] } }, message: 'Choose different source and destination accounts' },
  { status: 409, problem: { title: 'Invalid transfer' }, message: 'Choose different source and destination accounts' },
  { status: 401, problem: { title: 'Demo session expired' }, message: 'Your demo session has expired. Start Fresh' },
  { status: 429, problem: { title: 'Demo write budget exhausted or session expired' }, message: 'used its 20 financial attempts' },
]) {
  test(`ProblemDetails ${scenario.status}: ${scenario.message}`, async ({ page }) => {
    await launch(page)
    await page.route('**/api/v1/transfers', route => route.fulfill({ status: scenario.status,
      contentType: 'application/problem+json', body: JSON.stringify(scenario.problem) }))
    await page.getByLabel('Transfer amount').fill('10')
    await transferButton(page).click()
    await expect(page.getByRole('alert')).toContainText(scenario.message)
    await expect(page.locator('.alert--success')).toHaveCount(0)
  })
}

test('unknown backend details use a safe fallback without guessing insufficient funds', async ({ page }) => {
  await launch(page)
  await page.route('**/api/v1/transfers', route => route.fulfill({ status: 409,
    contentType: 'application/problem+json', body: JSON.stringify({ title: 'Unknown conflict', detail: '<script>private-server-detail</script>' }) }))
  await page.getByLabel('Transfer amount').fill('10')
  await transferButton(page).click()
  await expect(page.getByRole('alert')).toContainText('because of a conflict')
  await expect(page.getByRole('alert')).not.toContainText('insufficient funds')
  await expect(page.locator('body')).not.toContainText('private-server-detail')
})

test('non-JSON backend errors retain the safe status fallback', async ({ page }) => {
  await launch(page)
  await page.route('**/api/v1/transfers', route => route.fulfill({ status: 400, contentType: 'text/html', body: '<h1>private-server-detail</h1>' }))
  await page.getByLabel('Transfer amount').fill('10')
  await transferButton(page).click()
  await expect(page.getByRole('alert')).toContainText('Check the request')
  await expect(page.locator('body')).not.toContainText('private-server-detail')
})

for (const rejection of ['identical accounts', 'amount above limit'] as const) {
  test(`real API ProblemDetails: ${rejection}`, async ({ page }) => {
    await launch(page)
    // Keep the UI valid; corrupt the outgoing test request to exercise real backend validation.
    await page.route('**/api/v1/transfers', async route => {
      const body = route.request().postDataJSON() as { sourceAccountId: string; destinationAccountId: string; amount: number }
      if (rejection === 'identical accounts') body.destinationAccountId = body.sourceAccountId
      else body.amount = 101
      await route.continue({ postData: JSON.stringify(body) })
    })
    await page.getByLabel('Transfer amount').fill('10')
    await transferButton(page).click()
    await expect(page.getByRole('alert')).toContainText(rejection === 'identical accounts'
      ? 'Choose different source and destination accounts' : 'Enter an amount between 0.01 and 100')
    await expect(page.locator('.alert--success')).toHaveCount(0)
    await expect(checking(page)).toContainText('1,000')
    await expect(page.locator('tbody tr')).toHaveCount(1)
  })
}

test('money assistant view: displays chat, evidence cards, and handles failure states safely', async ({ page }) => {
  await launch(page)
  await page.getByRole('button', { name: 'Money Assistant', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Understand My Money' })).toBeVisible()

  // Ask starter question and verify response + evidence cards
  await page.getByRole('button', { name: 'Why did my balance change?', exact: true }).click()
  await expect(page.getByRole('article', { name: 'Assistant response 1' })).toContainText('1,000.00 USD')
  await expect(page.getByLabel('Assistant evidence cards')).toContainText('[E1]')
  await expect(page.getByLabel('Assistant evidence cards')).toContainText('[E2]')

  // Verify 503 failure state displays safe alert without losing previous turn
  await page.route('**/api/v1/assistant/messages', route =>
    route.fulfill({
      status: 503,
      contentType: 'application/problem+json',
      body: JSON.stringify({ status: 503, title: 'Money assistant unavailable', detail: 'assistant_disabled' }),
    }))
  await page.getByLabel('Ask Money Assistant').fill('Show my recent transactions.')
  await page.getByRole('button', { name: 'Send assistant question', exact: true }).click()
  await expect(page.getByRole('alert')).toContainText('currently disabled or unavailable')
  await expect(page.getByRole('article', { name: 'Assistant response 1' })).toBeVisible()
})

test('spending & budgets view: loads fictional spending scenario, excludes own-account transfers, and saves monthly category budgets', async ({ page }) => {
  await launch(page)
  await page.getByRole('button', { name: 'Spending & Budgets', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Monthly Spending & Category Budgets' })).toBeVisible()

  await page.getByRole('button', { name: 'Load fictional spending scenario', exact: true }).click()
  await expect(page.getByRole('status').filter({ hasText: 'Loaded isolated fictional spending scenario' })).toBeVisible()
  await expect(page.getByLabel('Spending and budgets')).toContainText('155 USD')
  await expect(page.getByLabel('Spending and budgets')).toContainText('50 USD excluded')
  await expect(page.getByLabel('Spending and budgets')).toContainText('Complete period coverage')

  const groceriesRow = page.getByLabel('Category budgets and actual spending').locator('tbody tr').filter({ hasText: 'Groceries' })
  await expect(groceriesRow).toContainText('95 USD')
  await expect(groceriesRow).toContainText('150 USD')
  await expect(groceriesRow).toContainText('55 USD')
  await expect(groceriesRow).toContainText('Within budget')

  // Verify an additional own-account transfer does not change spending total (remains 155 USD)
  await page.getByRole('button', { name: 'Simulated Transfer', exact: true }).click()
  await page.getByLabel('Transfer amount').fill('25')
  await transferButton(page).click()
  await expect(page.getByRole('status').filter({ hasText: 'Simulated transfer completed' })).toBeVisible()

  await page.getByRole('button', { name: 'Spending & Budgets', exact: true }).click()
  await expect(page.getByLabel('Spending and budgets')).toContainText('155 USD')
  await expect(page.getByLabel('Spending and budgets')).toContainText('75 USD excluded')

  // Ask Money Assistant about monthly budgets and verify evidence card [E1]
  await page.getByRole('button', { name: 'Money Assistant', exact: true }).click()
  await page.getByRole('button', { name: 'How am I doing against my monthly budgets?', exact: true }).click()
  await expect(page.getByRole('article', { name: 'Assistant response 1' })).toContainText('55.00 USD')
  await expect(page.getByLabel('Assistant evidence cards')).toContainText('Groceries')
})

test('spending & budgets view: incomplete monthly coverage labels spending as partial, remaining budgets as provisional, and suppresses unconditional Within budget', async ({ page }) => {
  await launch(page)
  await page.route('**/api/v1/planning/spending-summary*', route =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        period: '2026-11',
        currency: 'USD',
        totalSpending: 95,
        totalBudgeted: 150,
        totalRemainingAcrossBudgetedCategories: 55,
        uncategorizedSpending: 0,
        excludedOwnAccountTransfers: 50,
        isPartialSpending: true,
        areRemainingBudgetsProvisional: true,
        incompleteCoverageWarning:
          'Monthly statement coverage is incomplete (1000 of 1050 statement entries evaluated). Spending totals are partial and remaining budget amounts are provisional.',
        coverage: {
          period: '2026-11',
          periodStartUtc: '2026-11-01T00:00:00Z',
          periodEndExclusiveUtc: '2026-12-01T00:00:00Z',
          totalStatementEntriesInPeriod: 1050,
          evaluatedStatementEntryCount: 1000,
          evaluatedSpendingTransactionCount: 2,
          excludedOwnAccountTransferCount: 1,
          excludedCreditInflowCount: 1,
          isCompletePeriodCoverage: false,
        },
        categories: [
          {
            category: 'Groceries',
            actualSpending: 95,
            budgetAmount: 150,
            remainingAmount: 55,
            transactionCount: 2,
            isOverBudget: false,
            budgetStatus: 'ProvisionalWithinBudget',
            isPartialSpending: true,
            isRemainingAmountProvisional: true,
          },
        ],
        spendingTransactions: [],
        supportedCategories: ['Groceries', 'Dining', 'Uncategorized'],
      }),
    }))

  await page.getByRole('button', { name: 'Spending & Budgets', exact: true }).click()
  await expect(page.getByLabel('Spending and budgets')).toContainText('Partial period coverage')
  await expect(page.getByLabel('Spending and budgets')).toContainText('95 USD (partial)')
  await expect(page.getByLabel('Spending and budgets')).toContainText('55 USD (provisional)')
  await expect(page.getByLabel('Category budgets and actual spending')).toContainText('Provisional (incomplete coverage)')
  await expect(page.getByLabel('Category budgets and actual spending')).not.toContainText('Within budget')
})

test('payment risk AI view: evaluates low, medium, and high CardSim transactions, matches API scores, and generates cited evidence explanations', async ({ page }, testInfo) => {
  await launch(page)
  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Simulated Card Transaction & Advisory Fraud-Risk AI' })).toBeVisible()

  const submitBtn = page.getByRole('button', { name: 'Submit simulated card transaction', exact: true })
  const assessmentCard = page.getByLabel('Selected payment risk assessment')

  // 1. Low Risk preset (28.50 USD)
  await page.getByRole('button', { name: 'Routine Local POS (Low Risk)', exact: true }).click()
  const lowRespPromise = page.waitForResponse(resp =>
    resp.url().endsWith('/api/v1/risk/simulated-card-transactions') && resp.request().method() === 'POST')
  await submitBtn.click()
  const lowBody = await (await lowRespPromise).json() as {
    transfer: { transferId: string; amount: number }
    riskAssessment: { operationId: string; modelVersion: string; riskScore: number; riskCategory: string; advisoryDecision: string }
  }
  expect(lowBody.riskAssessment.riskCategory).toBe('Low')
  expect(lowBody.riskAssessment.advisoryDecision).toBe('StandardMonitoring')
  expect(lowBody.riskAssessment.modelVersion).toBe('cardsim-hgb-baseline-sigmoid-v1')
  await expect(assessmentCard).toContainText('Low Risk · StandardMonitoring')
  await expect(assessmentCard).toContainText(lowBody.riskAssessment.operationId)
  await expect(assessmentCard).toContainText(`${(lowBody.riskAssessment.riskScore * 100).toFixed(2)}% (${lowBody.riskAssessment.riskScore.toFixed(4)})`)

  // 2. Medium Risk preset (31.95 USD)
  await page.getByRole('button', { name: 'Late-Night Remote Debit (Medium Risk)', exact: true }).click()
  const medRespPromise = page.waitForResponse(resp =>
    resp.url().endsWith('/api/v1/risk/simulated-card-transactions') && resp.request().method() === 'POST')
  await submitBtn.click()
  const medBody = await (await medRespPromise).json() as typeof lowBody
  expect(medBody.riskAssessment.riskCategory).toBe('Medium')
  expect(medBody.riskAssessment.advisoryDecision).toBe('ElevatedMonitoring')
  await expect(assessmentCard).toContainText('Medium Risk · ElevatedMonitoring')
  await expect(assessmentCard).toContainText(medBody.riskAssessment.operationId)
  await expect(assessmentCard).toContainText(`${(medBody.riskAssessment.riskScore * 100).toFixed(2)}% (${medBody.riskAssessment.riskScore.toFixed(4)})`)

  // 3. High Risk preset (240.00 USD)
  await page.getByRole('button', { name: 'High-Amount Nocturnal CNP (High Risk)', exact: true }).click()
  const highRespPromise = page.waitForResponse(resp =>
    resp.url().endsWith('/api/v1/risk/simulated-card-transactions') && resp.request().method() === 'POST')
  await submitBtn.click()
  const highBody = await (await highRespPromise).json() as typeof lowBody
  expect(highBody.riskAssessment.riskCategory).toBe('High')
  expect(highBody.riskAssessment.advisoryDecision).toBe('ReviewRecommended')
  await expect(assessmentCard).toContainText('High Risk · ReviewRecommended')
  await expect(assessmentCard).toContainText(highBody.riskAssessment.operationId)
  await expect(assessmentCard).toContainText(`${(highBody.riskAssessment.riskScore * 100).toFixed(2)}% (${highBody.riskAssessment.riskScore.toFixed(4)})`)
  await expect(page.getByLabel('Counterfactual feature contributions').locator('tbody tr')).toHaveCount(5)
  await expect(page.getByLabel('Session payment risk assessments').locator('tbody tr')).toHaveCount(3)

  // 4. Ask AI why this transaction was assessed and verify grounded evidence cards & no invented claims
  await page.getByRole('button', { name: 'Ask AI why this transaction was assessed', exact: true }).click()
  const explanationCard = page.getByLabel('AI risk explanation')
  await expect(explanationCard).toBeVisible()
  await expect(explanationCard).toContainText(highBody.riskAssessment.operationId)
  await expect(explanationCard).toContainText('cardsim-hgb-baseline-sigmoid-v1')
  await expect(explanationCard).toContainText('High')
  await expect(explanationCard).toContainText('ReviewRecommended')
  await expect(explanationCard).toContainText('explain_my_transaction')
  await expect(explanationCard).toContainText('do not prove fraud')

  await page.screenshot({ path: testInfo.outputPath('payment-risk-ai-demo.png'), fullPage: true })
})

test('payment risk AI view: lost-response retry reuses the same Idempotency-Key and debits checking only once', async ({ page }) => {
  await launch(page)
  const keys: (string | undefined)[] = []
  let attempts = 0
  await page.route('**/api/v1/risk/simulated-card-transactions', async route => {
    attempts++
    keys.push(route.request().headers()['idempotency-key'])
    if (attempts === 1) {
      await route.fetch()
      await route.abort('failed')
      return
    }
    await route.continue()
  })

  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()
  const submitBtn = page.getByRole('button', { name: 'Submit simulated card transaction', exact: true })

  // Attempt 1 commits on the server, but the response is lost in transit.
  await submitBtn.click()
  await expect(page.getByRole('alert')).toContainText('retry the same action to reuse its idempotency key')

  // Attempt 2 retries with the exact same Idempotency-Key and returns the cached assessment + transfer.
  await submitBtn.click()
  await expect(page.getByLabel('Selected payment risk assessment')).toContainText('High Risk · ReviewRecommended')
  expect(keys).toHaveLength(2)
  expect(keys[0]).toBeTruthy()
  expect(keys[1]).toBe(keys[0])

  // Verify Demo Checking was debited only once (1,000 - 240 = 760)
  await page.getByRole('button', { name: 'Overview', exact: true }).click()
  await expect(checking(page)).toContainText('760')
})

test('complete journey: Overview -> simulated card payment -> review step -> confirmed receipt -> advisory risk -> contextual explanation & transaction detail inspector', async ({ page }, testInfo) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await launch(page)

  // 1. Entry from Overview journey card
  const journeyCard = page.getByLabel('Simulated card payment journey entry')
  await expect(journeyCard).toBeVisible()
  await journeyCard.getByRole('button', { name: 'Launch simulated card payment', exact: true }).click()
  await expect(page.getByRole('heading', { name: 'Simulated Card Transaction & Advisory Fraud-Risk AI' })).toBeVisible()

  // 2. Select High Risk preset and exercise explicit Review Step + keyboard focus
  await page.getByRole('button', { name: 'High-Amount Nocturnal CNP (High Risk)', exact: true }).click()
  const reviewBox = page.getByLabel('Pre-submission payment review')
  await expect(reviewBox).toContainText('240.00 USD')
  await expect(reviewBox).toContainText('Nocturnal Electronics Store')

  await page.getByRole('button', { name: 'Review payment details', exact: true }).click()
  await expect(reviewBox).toContainText('STEP 2 OF 2 · REVIEW & CONFIRM BEFORE SUBMITTING')
  await expect(page.getByLabel('Simulated card amount')).toBeDisabled()
  const submitBtn = page.getByRole('button', { name: 'Submit simulated card transaction', exact: true })
  await expect(submitBtn).toBeFocused()

  // Verify Edit scenario details restores editability and focuses amount input
  await page.getByRole('button', { name: 'Edit scenario details', exact: true }).click()
  await expect(page.getByLabel('Simulated card amount')).toBeEnabled()
  await expect(page.getByLabel('Simulated card amount')).toBeFocused()
  await page.getByRole('button', { name: 'Review payment details', exact: true }).click()

  // Ensure no receipt is visible before server confirmation
  await expect(page.getByLabel('Confirmed payment receipt')).toHaveCount(0)

  // 3. Submit and verify Server-Confirmed Receipt + Separate Payment & Risk Statuses
  const createRespPromise = page.waitForResponse(resp =>
    resp.url().endsWith('/api/v1/risk/simulated-card-transactions') && resp.request().method() === 'POST')
  await submitBtn.click()
  const created = await (await createRespPromise).json() as {
    transfer: { transferId: string; amount: number; status: string }
    riskAssessment: { operationId: string; riskCategory: string; advisoryDecision: string }
  }

  const receipt = page.getByLabel('Confirmed payment receipt')
  await expect(receipt).toBeVisible()
  await expect(receipt).toContainText(created.transfer.transferId)
  await expect(receipt.getByLabel('Payment settlement status')).toContainText('Payment Status: Completed')
  await expect(receipt.getByLabel('Risk assessment status')).toContainText('Risk Status: High Risk · ReviewRecommended')

  // 4. Contextual Evidence-Backed Explanation with Provenance Badge
  await page.getByRole('button', { name: 'Ask AI why this transaction was assessed', exact: true }).click()
  const explanationCard = page.getByLabel('AI risk explanation')
  await expect(explanationCard).toBeVisible()
  await expect(explanationCard.getByLabel('Explanation provenance mode')).toContainText('Live Agentic LLM Output · 2 model turns · 2 tool calls')
  await expect(explanationCard).toContainText(created.riskAssessment.operationId)

  await page.screenshot({ path: testInfo.outputPath('refined-risk-journey-desktop.png'), fullPage: true })
  await page.screenshot({ path: '/tmp/ledgerforge-risk-journey-desktop.png', fullPage: true })

  // 5. Return to Overview, verify linked Risk Status badge on Recent transactions, and inspect Transaction Detail Panel
  await page.getByRole('button', { name: 'Overview', exact: true }).click()
  await expect(checking(page)).toContainText('760')
  const inspectBtn = page.getByRole('button', { name: `Inspect transaction ${created.transfer.transferId}`, exact: true })
  await expect(inspectBtn).toBeVisible()
  await inspectBtn.click()

  const detailPanel = page.getByLabel('Transaction detail panel')
  await expect(detailPanel).toBeVisible()
  await expect(detailPanel).toContainText(created.transfer.transferId)
  await expect(detailPanel.getByLabel('Payment settlement status')).toContainText('Payment Status: Completed')
  await expect(detailPanel.getByLabel('Risk assessment status')).toContainText('Risk Status: High Risk · ReviewRecommended')

  // Press Escape to close the Transaction Detail Panel via keyboard
  await page.keyboard.press('Escape')
  await expect(detailPanel).toHaveCount(0)

  // Verify narrow mobile viewport (390x844) on Payment Risk AI has zero horizontal overflow
  await page.setViewportSize({ width: 390, height: 844 })
  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()
  await expect(receipt).toBeVisible()
  expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
  await page.screenshot({ path: testInfo.outputPath('refined-risk-journey-mobile.png'), fullPage: true })
  await page.screenshot({ path: '/tmp/ledgerforge-risk-journey-mobile.png', fullPage: true })
})

test('payment risk AI view: completed payment with unavailable (failed_open) risk assessment displays separate settlement and fail-open risk statuses, and distinguishes deterministic explanation provenance', async ({ page }) => {
  await launch(page)
  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()

  const fakeOpId = '99999999-8888-4777-a666-555555555555'
  await page.route('**/api/v1/risk/simulated-card-transactions', route =>
    route.fulfill({
      status: 201,
      contentType: 'application/json',
      body: JSON.stringify({
        transfer: {
          transferId: fakeOpId,
          sourceAccountId: '11111111-1111-1111-1111-111111111111',
          destinationAccountId: '22222222-2222-2222-2222-222222222222',
          amount: 45.0,
          status: 'Completed',
          description: 'Simulated card purchase (CNP-Remote/Credit, 02:00 UTC) - Fail-Open Test Merchant',
          occurredOn: '2026-11-09T02:00:00Z',
        },
        riskAssessment: {
          assessmentId: 'aaaaaaaa-bbbb-4ccc-8ddd-eeeeeeeeeeee',
          operationId: fakeOpId,
          customerUserId: '33333333-3333-3333-3333-333333333333',
          sourceAccountId: '11111111-1111-1111-1111-111111111111',
          destinationAccountId: '22222222-2222-2222-2222-222222222222',
          amount: 45.0,
          currency: 'USD',
          status: 'failed_open',
          modelName: 'HistGradientBoostingClassifier+SigmoidCalibration',
          modelVersion: 'cardsim-hgb-baseline-sigmoid-v1',
          featureSchemaVersion: 'cardsim_tx_v1',
          riskScore: null,
          riskCategory: 'Unavailable',
          advisoryDecision: 'UnavailableFailOpen',
          elevatedThreshold: 0.1,
          reviewThreshold: 0.5,
          isAdvisoryOnly: true,
          doesNotBlockPayment: true,
          features: { amount: 45.0, creditCard: 1, remote: 1, hour: 2, distance: 45.0 },
          featureContributions: [],
          explanationSummary: 'Advisory ML risk evaluation was unavailable; the payment completed safely via fail-open design.',
          limitations: ['Fail-open mode preserved financial posting when ML scoring was unavailable.'],
          evaluatedAt: '2026-11-09T02:00:01Z',
        },
      }),
    }))

  await page.route(`**/api/v1/risk/assessments/${fakeOpId}/explain`, route =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: JSON.stringify({
        responseId: 'bbbbbbbb-cccc-4ddd-8eee-ffffffffffff',
        status: 'completed',
        reply: `Simulated card transaction ${fakeOpId} (45.00 USD) completed in the ledger, while the advisory ML risk evaluation recorded status 'failed_open' (UnavailableFailOpen).`,
        findings: [
          {
            claim: `Transaction ${fakeOpId} is a committed 45.00 USD debit from your checking account with verified double-entry journal status: balanced journal recorded.`,
            evidenceIds: ['E1'],
          },
        ],
        assumptionsAndUncertainties: ['Fail-open mode preserved financial posting when ML scoring was unavailable.'],
        evidenceCards: [
          {
            evidenceId: 'E1',
            tool: 'explain_my_transaction',
            kind: 'risk_assessment',
            title: 'Post-Transaction Advisory Risk Assessment (Unavailable)',
            summary: 'Fail-open status recorded; payment completed safely.',
            transactionRef: fakeOpId,
            accountRef: 'acct_1',
            amount: 45.0,
            occurredOn: '2026-11-09T02:00:00Z',
            observedAt: '2026-11-09T02:00:02Z',
          },
        ],
        modelTurns: 0,
        toolCalls: 1,
        isReadOnly: true,
      }),
    }))

  await page.getByLabel('Simulated card amount').fill('45.00')
  await page.getByRole('button', { name: 'Submit simulated card transaction', exact: true }).click()

  const receipt = page.getByLabel('Confirmed payment receipt')
  await expect(receipt).toBeVisible()
  await expect(receipt.getByLabel('Payment settlement status')).toContainText('Payment Status: Completed')
  await expect(receipt.getByLabel('Risk assessment status')).toContainText('Risk Status: Unavailable (Fail-Open) · UnavailableFailOpen')

  const assessmentCard = page.getByLabel('Selected payment risk assessment')
  await expect(assessmentCard).toContainText('Unavailable (Fail-Open) · UnavailableFailOpen')
  await expect(assessmentCard).toContainText('45.00 USD · Completed')

  await page.getByRole('button', { name: 'Ask AI why this transaction was assessed', exact: true }).click()
  const explanationCard = page.getByLabel('AI risk explanation')
  await expect(explanationCard.getByLabel('Explanation provenance mode')).toContainText('Deterministic Evidence Synthesis · 0 LLM turns · 1 tool call')
})

test('payment risk AI view: authoritative reconciliation by Idempotency-Key never matches an earlier identical payment and preserves retry identity', async ({ page }) => {
  await launch(page)
  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()

  // 1. Payment A succeeds with Routine Local POS (Low Risk) preset ($28.50)
  await page.getByRole('button', { name: 'Routine Local POS (Low Risk)', exact: true }).click()
  const submitBtn = page.getByRole('button', { name: 'Submit simulated card transaction', exact: true })

  const createAPromise = page.waitForResponse(resp =>
    resp.url().endsWith('/api/v1/risk/simulated-card-transactions') && resp.request().method() === 'POST')
  await submitBtn.click()
  const createdA = await (await createAPromise).json() as {
    transfer: { transferId: string; amount: number }
  }
  const opIdA = createdA.transfer.transferId
  await expect(page.getByLabel('Confirmed payment receipt')).toContainText(opIdA)

  // 2. Payment B has identical inputs ($28.50, CreditCard=0, Remote=0, Hour=14, Distance=3.2, Neighborhood Market POS)
  //    but a different request identity (Idempotency-Key).
  //    First, interrupt B BEFORE it reaches the server (so B has NOT committed on the server yet, while A IS committed).
  const bPostKeys: (string | undefined)[] = []
  const reconcileKeys: (string | undefined)[] = []
  let bStage: 'abort_before_server' | 'abort_after_server_commit' | 'pass_through' = 'abort_before_server'

  await page.route('**/api/v1/risk/simulated-card-transactions', async route => {
    bPostKeys.push(route.request().headers()['idempotency-key'])
    if (bStage === 'abort_before_server') {
      await route.abort('failed')
      return
    }
    if (bStage === 'abort_after_server_commit') {
      await route.fetch()
      await route.abort('failed')
      return
    }
    await route.continue()
  })

  await page.route('**/api/v1/risk/simulated-card-transactions/reconcile', async route => {
    reconcileKeys.push(route.request().headers()['idempotency-key'])
    await route.continue()
  })

  // 3a. Submit B when B is interrupted before reaching the server
  await submitBtn.click()
  await expect(page.getByLabel('Confirmed payment receipt')).toHaveCount(0)
  await expect(page.getByRole('alert')).toContainText('retry the same action to reuse its idempotency key')

  // 4a. Clicking Reconcile from ledger must query by B's Idempotency-Key, receive 404,
  //     and NEVER display Payment A's receipt as confirmation of B!
  await page.getByRole('button', { name: 'Reconcile from ledger', exact: true }).click()
  await expect(page.getByLabel('Confirmed payment receipt')).toHaveCount(0)
  await expect(page.getByRole('alert')).toContainText("No committed transaction was found for this request's Idempotency-Key")
  expect(bPostKeys).toHaveLength(1)
  expect(reconcileKeys).toEqual([bPostKeys[0]])

  // 3b. Now retry B with the preserved Idempotency-Key; this time B commits on the server,
  //     but the HTTP response is interrupted in transit.
  bStage = 'abort_after_server_commit'
  await submitBtn.click()
  await expect(page.getByLabel('Confirmed payment receipt')).toHaveCount(0)
  expect(bPostKeys).toHaveLength(2)
  expect(bPostKeys[1]).toBe(bPostKeys[0])

  // 4b. Now Reconcile from ledger queries by B's exact Idempotency-Key and confirms B's distinct operationId (never A's)
  await page.getByRole('button', { name: 'Reconcile from ledger', exact: true }).click()
  const receipt = page.getByLabel('Confirmed payment receipt')
  await expect(receipt).toBeVisible()
  await expect(receipt).not.toContainText(opIdA)
  await expect(receipt).toContainText('28.50 USD')

  // 5. Verify total financial operations: A ($28.50) + B ($28.50) = $57.00 -> Demo Checking is 943.00 (at most 1 operation for B)
  await page.getByRole('button', { name: 'Overview', exact: true }).click()
  await expect(checking(page)).toContainText('943')
})

test('overview & transaction detail inspector: committed card payment remains recognizable with separate settlement and fail-open risk status when risk assessment creation or lookup is unavailable', async ({ page }) => {
  await launch(page)

  // Simulate risk assessments list returning empty (as if assessment persistence or lookup was unavailable)
  await page.route('**/api/v1/risk/assessments', route =>
    route.fulfill({
      status: 200,
      contentType: 'application/json',
      body: '[]',
    }))

  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()

  // Create a committed simulated card transaction
  await page.getByRole('button', { name: 'Routine Local POS (Low Risk)', exact: true }).click()
  const createPromise = page.waitForResponse(resp =>
    resp.url().endsWith('/api/v1/risk/simulated-card-transactions') && resp.request().method() === 'POST')
  await page.getByRole('button', { name: 'Submit simulated card transaction', exact: true }).click()
  const created = await (await createPromise).json() as {
    transfer: { transferId: string }
  }
  const opId = created.transfer.transferId

  await page.getByRole('button', { name: 'Overview', exact: true }).click()
  await expect(checking(page)).toContainText('971.5')

  // Even with no risk assessment returned, the committed card payment in Recent transactions
  // displays Completed settlement status alongside Unavailable (Fail-Open) risk status.
  const inspectBtn = page.getByRole('button', { name: `Inspect transaction ${opId}`, exact: true })
  await expect(inspectBtn).toBeVisible()
  await inspectBtn.click()

  const detailPanel = page.getByLabel('Transaction detail panel')
  await expect(detailPanel).toBeVisible()
  await expect(detailPanel.getByLabel('Payment settlement status')).toContainText('Payment Status: Completed')
  await expect(detailPanel.getByLabel('Risk assessment status')).toContainText('Risk Status: Unavailable (Fail-Open) · UnavailableFailOpen')
  await expect(detailPanel).toContainText('never interprets a missing or unavailable risk assessment as a failed payment')
})

test('reconciliation with missing advisory risk assessment preserves confirmed payment and displays original scenario details unavailable without fabricated defaults', async ({ page }) => {
  await launch(page)
  await page.getByRole('button', { name: 'Payment Risk AI', exact: true }).click()

  // Select non-default preset (High Risk: $240.00, Credit Card (1), Remote (1), Hour 2, Distance 45 km)
  await page.getByRole('button', { name: 'High-Amount Nocturnal CNP (High Risk)', exact: true }).click()
  const submitBtn = page.getByRole('button', { name: 'Submit simulated card transaction', exact: true })

  let aborted = false
  await page.route('**/api/v1/risk/simulated-card-transactions', async route => {
    if (!aborted) {
      aborted = true
      const response = await route.fetch()
      const json = (await response.json()) as { transfer: { transferId: string } }
      await page.route('**/api/v1/risk/simulated-card-transactions/reconcile', async recRoute => {
        await recRoute.fulfill({
          status: 200,
          contentType: 'application/json',
          body: JSON.stringify({
            transfer: {
              transferId: json.transfer.transferId,
              sourceAccountId: '00000000-0000-0000-0000-000000000001',
              destinationAccountId: '00000000-0000-0000-0000-000000000002',
              amount: 240.0,
              status: 'Completed',
              description: 'Simulated card purchase',
              occurredOn: new Date().toISOString(),
            },
            riskAssessment: {
              assessmentId: '00000000-0000-0000-0000-000000000000',
              operationId: json.transfer.transferId,
              ownerUserId: '00000000-0000-0000-0000-000000000003',
              sourceAccountId: '00000000-0000-0000-0000-000000000001',
              destinationAccountId: '00000000-0000-0000-0000-000000000002',
              amount: 240.0,
              description: 'Simulated card purchase',
              status: 'failed_open',
              modelName: 'Unavailable',
              modelVersion: 'Unavailable',
              featureSchemaVersion: 'Unavailable',
              riskScore: null,
              rawLogOdds: null,
              riskCategory: 'Unavailable',
              advisoryDecision: 'UnavailableFailOpen',
              elevatedThreshold: 0.15,
              reviewThreshold: 0.46,
              features: null,
              featureContributions: [],
              explanationSummary:
                'Advisory risk assessment record was not found for this committed transfer; payment completion is confirmed by the idempotency and ledger records (fail-open).',
              limitations: ['Advisory ML risk evaluation failed open.'],
              evaluatedAt: null,
            },
          }),
        })
      })
      await route.abort('failed')
      return
    }
    await route.continue()
  })

  await submitBtn.click()
  await expect(page.getByRole('alert')).toContainText('retry the same action to reuse its idempotency key')

  // Click Reconcile from ledger
  await page.getByRole('button', { name: 'Reconcile from ledger', exact: true }).click()
  const receipt = page.getByLabel('Confirmed payment receipt')
  await expect(receipt).toBeVisible()
  await expect(receipt).toContainText('240.00 USD')
  await expect(receipt).toContainText('Payment Status: Completed')

  // Inspect the selected assessment card
  const selectedAssessment = page.getByLabel('Selected payment risk assessment')
  await expect(selectedAssessment).toBeVisible()
  await expect(selectedAssessment).toContainText('Original scenario details unavailable.')
  await expect(selectedAssessment).toContainText('Evaluated: Unavailable')
  // Verify no fabricated default values appear
  await expect(selectedAssessment).not.toContainText('12:00 UTC')
  await expect(selectedAssessment).not.toContainText('0.0 km')
})




