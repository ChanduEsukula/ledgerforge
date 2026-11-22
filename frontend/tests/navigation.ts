import type { Page } from '@playwright/test'

export async function openPayments(page: Page, card = false) {
  await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^Payments/ }).click()
  await page.getByRole('button', { name: card ? 'Payment Risk AI' : 'Simulated Transfer', exact: true }).click()
}
export async function openMore(page: Page, destination: string) {
  await page.locator('.horizontal-nav-tabs summary').filter({ hasText: /^More/ }).click()
  await page.getByRole('button', { name: destination, exact: true }).click()
}
