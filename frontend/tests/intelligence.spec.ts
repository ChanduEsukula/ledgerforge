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
    await expect(page.locator('.result-title').filter({ hasText: 'Predicted Fraud Probability' })).toBeVisible()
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
  })

  test('Failure Simulation Lab allows executing distributed failure drills', async ({ page }) => {
    await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Reliability/ }).click()
    await page.getByRole('button', { name: 'Failure Simulation Lab', exact: true }).click()

    await expect(page.getByRole('heading', { name: /Failure Simulation Lab/ })).toBeVisible()
    await expect(page.getByRole('heading', { name: /Scenario 1: Lost HTTP Response/ })).toBeVisible()

    const drillBtn = page.getByRole('button', { name: 'Execute Failure Drill' })
    await expect(drillBtn).toBeVisible()
    await drillBtn.click()
    await expect(page.locator('.sim-success-badge')).toContainText('Verified: Checking balance is debited exactly once')
  })
})
