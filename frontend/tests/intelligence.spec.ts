import { test, expect } from '@playwright/test'

test.describe('LedgerForge Intelligence Dashboards', () => {
  test.beforeEach(async ({ page }) => {
    await page.goto('/')
    // Launch interactive demo to start isolated session
    await page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }).click()
    await expect(page.locator('.account-card').filter({ hasText: 'Demo Checking' })).toBeVisible()
  })

  test('Fraud Intelligence dashboard displays predictions, SHAP attributions, and benchmarks', async ({ page }) => {
    // Open Intelligence dropdown and click Fraud Intelligence
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Intelligence/ }).click()
    await page.getByRole('button', { name: 'Fraud Intelligence', exact: true }).click()

    await expect(page.getByRole('heading', { name: /Fraud Intelligence & Risk Scoring/ })).toBeVisible()
    await expect(page.locator('.stat-label').filter({ hasText: 'Total Risk Evaluations' })).toBeVisible()
    await expect(page.locator('.result-title')).toContainText('Illustrative heuristic score')
    await expect(page.getByText('ML service unavailable · illustrative heuristic', { exact: false })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Contributing Feature Attributions/ })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Model Benchmark Comparisons/ })).toBeVisible()
    await expect(page.locator('.glass-table')).toContainText('HistGradientBoosting')
  })

  test('Anomaly Detection dashboard renders PyTorch Autoencoder and Isolation Forest comparison', async ({ page }) => {
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Intelligence/ }).click()
    await page.getByRole('button', { name: 'Anomaly Detection', exact: true }).click()

    await expect(page.getByRole('heading', { name: /Unsupervised Anomaly Detection & Deep Learning/ })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Deep Tabular Autoencoder' })).toBeVisible()
    await expect(page.getByRole('heading', { name: 'Isolation Forest' })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Reconstruction Error Distribution/ })).toBeVisible()
    await expect(page.locator('.glass-svg-chart')).toBeVisible()
  })

  test('Model Performance dashboard renders confusion matrix, PR-AUC, and feature ranking', async ({ page }) => {
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Intelligence/ }).click()
    await page.getByRole('button', { name: 'Model Performance', exact: true }).click()

    await expect(page.getByRole('heading', { name: /Model Performance & Evaluation Artifacts/ })).toBeVisible()
    await expect(page.locator('.cm-label').filter({ hasText: 'True Negatives' })).toBeVisible()
    await expect(page.locator('.cm-label').filter({ hasText: 'False Positives' })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Feature Importance Ranking/ })).toBeVisible()
    await expect(page.locator('.feature-importance-bars')).toBeVisible()
  })

  test('Reliability Center renders outbox, inbox deduplication, and trial balance', async ({ page }) => {
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Reliability/ }).click()
    await page.getByRole('button', { name: 'Reliability Center', exact: true }).click()

    await expect(page.getByRole('heading', { name: /Engineering Reliability Center/ })).toBeVisible()
    await expect(page.locator('.stat-label').filter({ hasText: 'Trial Balance Reconciliation' })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Transactional Outbox Telemetry/ })).toBeVisible()
    await expect(page.locator('.code-block')).toContainText('SKIP LOCKED')

    // Reconciliation sub-tab renders clean Unicode math and honest unqueried status (no raw LaTeX or fabricated Pass)
    await page.getByRole('button', { name: /Ledger Reconciliation/ }).click()
    await expect(page.locator('.recon-status').first()).toContainText('Σ Debits = Σ Credits (Enforced)')
    await expect(page.getByText('Not queried in demo view (Admin JWT required)')).toBeVisible()
    await expect(page.locator('body')).not.toContainText('$\\Sigma')
    await expect(page.locator('body')).not.toContainText('Pass (0 Discrepancies)')
  })

  test('Architecture diagram FastAPI ML node maps to ML Intelligence details', async ({ page }) => {
    await page.goto('/#/architecture')
    const mlNode = page.locator('svg g').filter({ hasText: 'FastAPI ML' }).first()
    await expect(mlNode).toBeVisible()
    await mlNode.click()
    await expect(page.locator('.architecture-inspector, .node-detail-card, main')).toContainText(/CardSim|ML|Fraud/i)
  })

  test('Failure Simulation Lab labels conceptual walkthrough outcomes without claiming verification', async ({ page }) => {
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Reliability/ }).click()
    await page.getByRole('button', { name: 'Failure Simulation Lab', exact: true }).click()

    await expect(page.getByRole('heading', { name: /Failure Simulation Lab/ })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Scenario 1: Lost HTTP Response/ })).toBeVisible()

    const drillBtn = page.getByRole('button', { name: 'Play failure walkthrough' })
    await expect(drillBtn).toBeVisible()
    await drillBtn.click()
    await expect(page.locator('.sim-success-badge')).toContainText('Expected outcome (not verified here): Checking balance is debited exactly once')
    await expect(page.getByText('Conceptual walkthroughs, not live fault injection or verification.', { exact: false })).toBeVisible()
  })
})
