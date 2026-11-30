import { test, expect } from '@playwright/test'

// Layout assertions are separate from PNG captures for manual review.
for (const width of [320, 390, 768, 1024, 1440]) {
  test(`Landing controls, spacing and decorative material at ${width}px`, async ({ page }, info) => {
    await page.setViewportSize({ width, height: 900 })
    await page.emulateMedia({ reducedMotion: 'reduce' })
    let sessions = 0
    page.on('request', request => { if (request.url().endsWith('/api/v1/demo/sessions')) sessions++ })
    await page.goto('/')
    await expect(page.getByRole('heading', { level: 1 })).toHaveText('Move money.Explore reliability.')
    const nav = page.getByRole('navigation', { name: 'Main navigation' })
    for (const control of [nav.getByRole('button', { name: 'About', exact: true }),
      nav.getByRole('button', { name: 'Architecture', exact: true }),
      nav.getByRole('button', { name: 'Technology', exact: true }),
      page.getByRole('button', { name: 'Open demo', exact: true }),
      page.getByRole('button', { name: 'Launch Interactive Demo', exact: true }),
      page.getByRole('button', { name: 'Explore Architecture', exact: true })]) {
      await expect(control).toBeVisible()
      await control.scrollIntoViewIfNeeded()
      expect(await control.evaluate(el => {
        const r = el.getBoundingClientRect()
        const hit = document.elementFromPoint(r.x + r.width / 2, r.y + r.height / 2)
        return r.x >= 0 && r.right <= innerWidth + 1 && !!hit && (el === hit || el.contains(hit))
      })).toBe(true)
    }
    const items = page.locator('.landing-stack li')
    await expect(items).toHaveText(['C# / .NET 10', 'PostgreSQL', 'RabbitMQ', 'Docker', 'React + TypeScript'])
    const rects = await items.evaluateAll(items => items.map(el => { const r = el.getBoundingClientRect(); return { x:r.x, y:r.y, right:r.right, bottom:r.bottom } }))
    for (let i=0;i<rects.length;i++) for(let j=i+1;j<rects.length;j++) {
      const a=rects[i],b=rects[j]
      expect(a.right <= b.x || b.right <= a.x || a.bottom <= b.y || b.bottom <= a.y).toBe(true)
    }
    await expect(page.locator('.landing-payment figcaption')).toHaveText('Decorative payment illustration · not live activity')
    await expect(page.locator('.landing-payment > [aria-hidden="true"]')).toHaveCount(1)
    await expect(page.locator('.landing-payment button, .landing-payment [role="status"]')).toHaveCount(0)
    await expect(page.locator('.landing')).not.toContainText('Demo live')
    const hero = await page.locator('.hero').boundingBox()
    const copy = await page.locator('.hero__content').boundingBox()
    const art = await page.locator('.landing-payment').boundingBox()
    if (width >= 768) {
      expect(copy!.x+copy!.width).toBeLessThanOrEqual(art!.x)
      expect(art!.y).toBeLessThan(hero!.y+hero!.height)
    } else expect(art!.y).toBeGreaterThanOrEqual(copy!.y+copy!.height)
    expect(await page.evaluate(() => document.documentElement.scrollWidth <= innerWidth)).toBe(true)
    expect(sessions).toBe(0) // No fabricated preview session/activity on arrival.
    await page.evaluate(() => window.scrollTo(0, 0))
    await page.screenshot({ path: info.outputPath(`landing-${width}.png`), fullPage: true })
  })
}

test('Landing keyboard, anchors, hover and navigation', async ({ page }) => {
  await page.emulateMedia({ reducedMotion: 'reduce' })
  await page.goto('/')
  await page.keyboard.press('Tab')
  await expect(page.getByRole('link', { name: 'Skip to content' })).toBeFocused()
  await page.keyboard.press('Enter')
  await expect(page.locator('main')).toBeFocused()
  const tech = page.getByRole('button', { name: 'Technology', exact: true })
  await tech.focus()
  expect(await tech.evaluate(el=>getComputedStyle(el).outlineStyle)).toBe('solid')
  await tech.press('Enter')
  await expect(page.locator('#stack')).toBeFocused()
  await page.getByRole('button', { name: 'About', exact: true }).press('Enter')
  await expect(page.locator('#about')).toBeFocused()
  const cta=page.getByRole('button', { name: 'Launch Interactive Demo', exact: true })
  const before=await cta.evaluate(el=>getComputedStyle(el).boxShadow)
  await cta.hover()
  await expect.poll(()=>cta.evaluate(el=>getComputedStyle(el).boxShadow)).not.toBe(before)
  const github=page.getByRole('link', { name: /View on GitHub/ })
  await expect(github).toHaveAttribute('href', 'https://github.com/ChanduEsukula/ledgerforge')
  await expect(github).toHaveAttribute('target', '_blank')
  await page.locator('footer .brand').click()
  await expect.poll(()=>page.evaluate(()=>window.scrollY)).toBe(0)
  await page.getByRole('button', { name: 'Explore Architecture', exact: true }).press('Enter')
  await expect(page.getByRole('heading', { name: /Correctness, from request/ })).toBeVisible()
})

test('Landing has no continuous motion; reduced motion remains static', async ({ page }) => {
  await page.goto('/')
  for (const preference of ['no-preference', 'reduce'] as const) {
    await page.emulateMedia({ reducedMotion: preference })
    expect(await page.locator('.landing').evaluate(root=>[root,...root.querySelectorAll('*')].every(el=>
      [null,'::before','::after'].every(pseudo=>getComputedStyle(el,pseudo).animationName==='none')))).toBe(true)
  }
  // No continuous animation means no pause control is necessary on Landing.
})

test('Landing launch waits for real provisioning and shows honest failure', async ({ page }) => {
  let release!:()=>void
  const gate=new Promise<void>(resolve=>{release=resolve})
  await page.route('**/api/v1/demo/sessions', async route=>{ await gate; await route.fulfill({ status:429, body:'{}' }) })
  await page.goto('/')
  await page.getByRole('button', { name:'Open demo', exact:true }).click()
  await expect(page.getByLabel('Loading account data')).toBeVisible()
  await expect(page.locator('.account-card')).toHaveCount(0)
  release()
  await expect(page.getByRole('alert')).toContainText('provisioning limits')
  await expect(page.locator('.account-card')).toHaveCount(0)
})

test('Landing primary action provisions a real isolated session', async ({ page }) => {
  await page.goto('/')
  const provision=page.waitForResponse(r=>r.url().endsWith('/api/v1/demo/sessions')&&r.request().method()==='POST')
  await page.getByRole('button', { name:'Launch Interactive Demo', exact:true }).click()
  expect((await provision).status()).toBe(201)
  await expect(page.locator('.account-card').filter({hasText:'Demo Checking'})).toContainText('1,000')
  await expect(page.locator('.session-timer')).toBeVisible()
  expect(await page.evaluate(()=>Object.keys(localStorage).length+Object.keys(sessionStorage).length)).toBe(0)
})
