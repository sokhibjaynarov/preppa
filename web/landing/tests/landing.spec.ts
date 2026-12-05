import { expect, test, type Page } from '@playwright/test'

const bot = process.env.PUBLIC_PLATFORM_BOT_USERNAME?.trim().replace(/^@/, '')
if (!bot) {
  throw new Error('Set PUBLIC_PLATFORM_BOT_USERNAME to the value the site was built with (e.g. oshpazim_test_bot).')
}
const ctaUrl = `https://t.me/${bot}?start=src_landing`

async function hasNoHorizontalScroll(page: Page): Promise<void> {
  const { scrollWidth, innerWidth } = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }))
  expect(scrollWidth).toBeLessThanOrEqual(innerWidth)
}

test.describe('375 px (phone)', () => {
  test.use({ viewport: { width: 375, height: 812 } })

  test('has no horizontal scroll', async ({ page }) => {
    await page.goto('/')
    await hasNoHorizontalScroll(page)
  })

  test('every visible link and button is at least 44×44 px', async ({ page }) => {
    await page.goto('/')
    const targets = page.locator('a, button')
    const count = await targets.count()
    expect(count).toBeGreaterThan(0)

    const tooSmall: string[] = []
    let checked = 0
    for (let i = 0; i < count; i++) {
      const target = targets.nth(i)
      if (!(await target.isVisible())) continue
      const box = await target.boundingBox()
      if (!box) continue
      checked++
      if (box.width < 44 || box.height < 44) {
        const text = (await target.innerText()).trim() || (await target.getAttribute('href')) || '?'
        tooSmall.push(`"${text}" ${Math.round(box.width)}×${Math.round(box.height)}`)
      }
    }
    expect(checked).toBeGreaterThanOrEqual(3)
    expect(tooSmall, `targets under 44×44: ${tooSmall.join(', ')}`).toEqual([])
  })
})

test.describe('1440 px (desktop)', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('has no horizontal scroll', async ({ page }) => {
    await page.goto('/')
    await hasNoHorizontalScroll(page)
  })
})

test('every CTA opens the platform bot with src_landing', async ({ page }) => {
  await page.goto('/')
  const ctas = page.locator('a[data-cta]')
  await expect(ctas).toHaveCount(3)
  for (const name of ['Bepul boshlash', 'Bepul sinab koʻrish', 'Telegram’da yozish']) {
    await expect(page.getByRole('link', { name, exact: true })).toHaveAttribute('href', ctaUrl)
  }
  for (const href of await ctas.evaluateAll((links) => links.map((link) => link.getAttribute('href')))) {
    expect(href).toBe(ctaUrl)
  }

  // No other link points at the bot with a different start parameter.
  const botLinks = await page
    .locator(`a[href*="t.me/${bot}"]`)
    .evaluateAll((links) => links.map((link) => link.getAttribute('href')))
  expect(botLinks.every((href) => href === ctaUrl)).toBe(true)

  await expect(page.getByText(`@${bot}`, { exact: true })).toBeVisible()
})

test('every feature is live: the debt ledger (step 10) and the reports (step 12) carry no "Tez orada" badge', async ({ page }) => {
  await page.goto('/')
  const reports = page.locator('[data-feature="hisobotlar"]')
  await expect(reports.getByRole('heading', { name: 'Hisobotlar', exact: true })).toBeVisible()
  await expect(reports.getByText('Tez orada', { exact: true })).toHaveCount(0)
  await expect(reports.getByText(/Kunlik va oylik tushum, eng koʻp sotilgan taomlar, eng faol manzillar/)).toBeVisible()

  const ledger = page.locator('[data-feature="qarz-daftari"]')
  await expect(ledger.getByRole('heading', { name: 'Qarz daftari' })).toBeVisible()
  await expect(ledger.getByText('Tez orada', { exact: true })).toHaveCount(0)
  await expect(ledger.getByText(/Mijozlar balansi roʻyxati va haftalik eslatma/)).toBeVisible()

  await expect(page.getByText('Tez orada', { exact: true })).toHaveCount(0)
})

test('page has one h1, landmarks and anchor targets', async ({ page }) => {
  await page.goto('/')
  await expect(page.locator('h1')).toHaveCount(1)
  await expect(page.locator('html')).toHaveAttribute('lang', 'uz')
  await expect(page.getByRole('banner')).toHaveCount(1)
  await expect(page.getByRole('main')).toHaveCount(1)
  await expect(page.getByRole('contentinfo')).toHaveCount(1)
  for (const id of ['qanday-ishlaydi', 'imkoniyatlar', 'savollar']) {
    await expect(page.locator(`#${id}`)).toHaveCount(1)
  }
  // The phone mock is a picture: nothing inside it can take focus.
  await expect(page.locator('.phone a, .phone button, .phone [tabindex]')).toHaveCount(0)
})

// Step 9: one idea, "manzil"; the office stays only as the example in the team bonus (SPEC "Landing page").
test('speaks of addresses: "ofis" only in "(masalan, ofisdan)", in the text, title and image texts', async ({ page }) => {
  await page.goto('/')
  const html = await page.content()
  expect(html).toContain('(masalan, ofisdan)')
  expect(html.replaceAll('(masalan, ofisdan)', '').match(/.{0,40}(ofis|офис|office).{0,40}/gi) ?? []).toEqual([])

  const bonus = page.locator('[data-feature="jamoaviy-bonus"]')
  await expect(bonus.getByRole('heading', { name: 'Jamoaviy bonus' })).toBeVisible()
  await expect(bonus.getByText('Bitta manzildan (masalan, ofisdan) 10 ta buyurtma boʻlsa, yetkazish tekin.', { exact: false })).toBeVisible()
})
