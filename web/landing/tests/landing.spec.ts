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

// Step 15: the Russian page at /ru/ (SPEC "Landing page", "Til"). Same config, other texts.
const pages = [
  { lang: 'uz', path: '/', ogImage: '/og.png', ogLocale: 'uz_UZ', ogLocaleAlternate: 'ru_RU' },
  { lang: 'ru', path: '/ru/', ogImage: '/og-ru.png', ogLocale: 'ru_RU', ogLocaleAlternate: 'uz_UZ' },
] as const

/** Pathname of a link or meta URL: relative without PUBLIC_SITE_URL, absolute with it. */
function pathOf(url: string | null): string {
  expect(url).toBeTruthy()
  return new URL(url!, 'http://relative.invalid').pathname
}

/** Opens /ru/ and checks it is the built Russian page, so no test passes on a 404. */
async function gotoRussian(page: Page): Promise<void> {
  const response = await page.goto('/ru/')
  expect(response?.status()).toBe(200)
  await expect(page.locator('html')).toHaveAttribute('lang', 'ru')
}

async function targetsUnder44(page: Page): Promise<{ checked: number; tooSmall: string[] }> {
  const targets = page.locator('a, button')
  const tooSmall: string[] = []
  let checked = 0
  for (let i = 0; i < (await targets.count()); i++) {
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
  return { checked, tooSmall }
}

test.describe('/ru/ at 375 px (phone)', () => {
  test.use({ viewport: { width: 375, height: 812 } })

  test('has no horizontal scroll', async ({ page }) => {
    await gotoRussian(page)
    await hasNoHorizontalScroll(page)
  })

  test('every visible link and button is at least 44×44 px', async ({ page }) => {
    await gotoRussian(page)
    const { checked, tooSmall } = await targetsUnder44(page)
    expect(checked).toBeGreaterThanOrEqual(4)
    expect(tooSmall, `targets under 44×44: ${tooSmall.join(', ')}`).toEqual([])
  })
})

test.describe('/ru/ at 1440 px (desktop)', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('has no horizontal scroll', async ({ page }) => {
    await gotoRussian(page)
    await hasNoHorizontalScroll(page)
  })
})

test('/ru/ is Russian: html lang, one h1, landmarks', async ({ page }) => {
  await gotoRussian(page)
  await expect(page.locator('html')).toHaveAttribute('lang', 'ru')
  await expect(page.locator('h1')).toHaveCount(1)
  await expect(page.getByRole('banner')).toHaveCount(1)
  await expect(page.getByRole('main')).toHaveCount(1)
  await expect(page.getByRole('contentinfo')).toHaveCount(1)
  await expect(page.getByRole('link', { name: 'Перейти к основному содержанию' })).toHaveAttribute('href', '#asosiy')
})

for (const { lang, path, ogImage, ogLocale, ogLocaleAlternate } of pages) {
  test(`${path}: hreflang uz, ru and x-default, its own canonical and OG locale/image`, async ({ page }) => {
    await page.goto(path)
    const alternates = await page
      .locator('link[rel="alternate"][hreflang]')
      .evaluateAll((links) => links.map((link) => [link.getAttribute('hreflang'), link.getAttribute('href')]))
    expect(Object.fromEntries(alternates.map(([hreflang, href]) => [hreflang, pathOf(href)]))).toEqual({
      uz: '/',
      ru: '/ru/',
      'x-default': '/',
    })
    expect(alternates).toHaveLength(3)

    const canonical = page.locator('link[rel="canonical"]')
    await expect(canonical).toHaveCount(1)
    expect(pathOf(await canonical.getAttribute('href'))).toBe(path)

    await expect(page.locator('html')).toHaveAttribute('lang', lang)
    await expect(page.locator('meta[property="og:locale"]')).toHaveAttribute('content', ogLocale)
    await expect(page.locator('meta[property="og:locale:alternate"]')).toHaveAttribute('content', ogLocaleAlternate)
    expect(pathOf(await page.locator('meta[property="og:image"]').getAttribute('content'))).toBe(ogImage)
    expect(pathOf(await page.locator('meta[name="twitter:image"]').getAttribute('content'))).toBe(ogImage)

    const image = await page.request.get(ogImage)
    expect(image.status()).toBe(200)
    expect(image.headers()['content-type']).toBe('image/png')
  })
}

test('the language switcher goes to /ru/ and back to /', async ({ page }) => {
  await page.goto('/')
  const toRussian = page.getByRole('banner').getByRole('link', { name: 'Русский', exact: true })
  await expect(toRussian).toHaveAttribute('hreflang', 'ru')
  await expect(toRussian).toHaveAttribute('lang', 'ru')
  await toRussian.click()
  await expect(page).toHaveURL(/\/ru\/$/)
  await expect(page.locator('html')).toHaveAttribute('lang', 'ru')

  const toUzbek = page.getByRole('banner').getByRole('link', { name: 'Oʻzbekcha', exact: true })
  await expect(toUzbek).toHaveAttribute('hreflang', 'uz')
  await expect(toUzbek).toHaveAttribute('lang', 'uz')
  await toUzbek.click()
  await expect(page).toHaveURL(/127\.0\.0\.1:\d+\/$/)
  await expect(page.locator('html')).toHaveAttribute('lang', 'uz')
})

test('/ru/: every bot link opens the platform bot with src_landing', async ({ page }) => {
  await gotoRussian(page)
  const ctas = page.locator('a[data-cta]')
  await expect(ctas).toHaveCount(3)
  for (const name of ['Начать бесплатно', 'Попробовать бесплатно', 'Написать в Telegram']) {
    await expect(page.getByRole('link', { name, exact: true })).toHaveAttribute('href', ctaUrl)
  }
  const botLinks = await page
    .locator(`a[href*="t.me/${bot}"]`)
    .evaluateAll((links) => links.map((link) => link.getAttribute('href')))
  expect(botLinks).toHaveLength(3)
  expect(botLinks.every((href) => href === ctaUrl)).toBe(true)
  await expect(page.getByText(`@${bot}`, { exact: true })).toBeVisible()
})

test('/ru/: the Russian text has no Uzbek letters and no "Скоро"', async ({ page }) => {
  await gotoRussian(page)
  // Visible text and accessible labels in Russian; the switcher link to Uzbek is marked lang="uz".
  const russianText = await page.evaluate(() => {
    const isRussian = (element: Element | null) => element?.closest('[lang]')?.getAttribute('lang') === 'ru'
    const parts: string[] = [document.title]
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const parent = node.parentElement
      if (!parent || !isRussian(parent) || !parent.checkVisibility()) continue
      parts.push(node.textContent ?? '')
    }
    for (const element of document.querySelectorAll('[aria-label]')) {
      if (isRussian(element)) parts.push(element.getAttribute('aria-label') ?? '')
    }
    return parts.join('\n')
  })
  // \s also matches the no-break space that keeps "в" with "Telegram".
  expect(russianText.replace(/\s+/g, ' ')).toContain('Пусть заказы в Telegram собираются сами')
  expect(russianText.match(/.{0,30}(ʻ|[og][‘’']).{0,30}/gi) ?? []).toEqual([])
  expect(russianText).not.toContain('Скоро')
  await expect(page.getByText('Скоро')).toHaveCount(0)
  await expect(page.getByText('Tez orada')).toHaveCount(0)
})

test('/ru/ speaks of addresses: "офис" only in "(например, из офиса)"', async ({ page }) => {
  await gotoRussian(page)
  const html = await page.content()
  expect(html).toContain('(например, из офиса)')
  expect(html.replaceAll('(например, из офиса)', '').match(/.{0,40}(ofis|офис|office).{0,40}/gi) ?? []).toEqual([])
  const bonus = page.locator('[data-feature="jamoaviy-bonus"]')
  await expect(bonus.getByRole('heading', { name: 'Командный бонус' })).toBeVisible()
})

test('/ru/: the FAQ price answer comes from the shared config', async ({ page }) => {
  await gotoRussian(page)
  const price = process.env.PUBLIC_PRICE_MONTHLY?.trim()
  const answer = page.locator('#narx dd')
  await expect(answer).toHaveText(
    price ? `Пробный период бесплатный. Затем ${price} сум в месяц.` : 'Пробный период бесплатный.',
  )
})
