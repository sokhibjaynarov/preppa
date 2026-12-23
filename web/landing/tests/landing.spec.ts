import { expect, test, type Locator, type Page } from '@playwright/test'

const bot = process.env.PUBLIC_PLATFORM_BOT_USERNAME?.trim().replace(/^@/, '')
if (!bot) {
  throw new Error('Set PUBLIC_PLATFORM_BOT_USERNAME to the value the site was built with (e.g. preppa_test_bot).')
}
const ctaUrl = `https://t.me/${bot}?start=src_landing`

const siteUrl = process.env.PUBLIC_SITE_URL?.trim()
if (!siteUrl) {
  throw new Error('Set PUBLIC_SITE_URL to the value the site was built with (e.g. https://preppa.example).')
}
/** The origin the build puts in canonical, hreflang and og:image. */
const site = new URL(siteUrl).origin

async function hasNoHorizontalScroll(page: Page): Promise<void> {
  const { scrollWidth, innerWidth } = await page.evaluate(() => ({
    scrollWidth: document.documentElement.scrollWidth,
    innerWidth: window.innerWidth,
  }))
  expect(scrollWidth).toBeLessThanOrEqual(innerWidth)
}

/** Visible links and buttons, and those under 44×44 px (SPEC "Qabul mezonlari": landing tap targets). */
async function targetsUnder44(page: Page): Promise<{ checked: number; tooSmall: string[] }> {
  const targets = page.locator('a, button, summary')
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

// Step 19c: the payment apps the site was built with (PUBLIC_PAYMENT_APPS; CI builds it with every app, so the widest
// row is the one checked). Without the variable the pricing card has no logo row.
const paymentApps = [...new Set((process.env.PUBLIC_PAYMENT_APPS ?? '').split(',').map((name) => name.trim().toLowerCase()).filter(Boolean))]

test.describe('payment apps', () => {
  if (paymentApps.length === 0) {
    test('are not shown without PUBLIC_PAYMENT_APPS', async ({ page }) => {
      await page.goto('/')
      await expect(page.locator('#narx .pay-apps')).toHaveCount(0)
      await expect(page.locator('img[src^="/pay/"]')).toHaveCount(0)
    })
    return
  }

  for (const width of [360, 390]) {
    test(`show every logo inside the pricing card at ${width} px, with no sideways scroll`, async ({ page }) => {
      await page.setViewportSize({ width, height: 800 })
      // The logos are lazy and load only once the card is near the screen: a slow network (CI) must not fail the test.
      await page.route('**/pay/*.svg', async (route) => {
        await new Promise((resolve) => setTimeout(resolve, 400))
        await route.continue()
      })
      await page.goto('/')
      const card = page.locator('#narx .card')
      const logos = card.locator('.pay-apps img')
      await expect(logos).toHaveCount(paymentApps.length)
      await card.scrollIntoViewIfNeeded()
      const cardBox = (await card.boundingBox())!
      for (const [index, id] of paymentApps.entries()) {
        const logo = logos.nth(index)
        await expect(logo).toHaveAttribute('src', `/pay/${id}.svg`)
        await expect(logo).toBeVisible()
        await expect.poll(() => logo.evaluate((img: HTMLImageElement) => img.complete && img.naturalWidth > 0), { message: id }).toBe(true)
        const box = (await logo.boundingBox())!
        expect(box.x, id).toBeGreaterThanOrEqual(cardBox.x)
        expect(box.x + box.width, id).toBeLessThanOrEqual(cardBox.x + cardBox.width)
      }
      await hasNoHorizontalScroll(page)
    })
  }
})

// Phones from the small Androids to the iPhone Pro: no sideways scroll, 44 px controls (SPEC "Qabul mezonlari").
for (const width of [360, 375, 390]) {
  test.describe(`${width} px (phone)`, () => {
    test.use({ viewport: { width, height: 800 } })

    test('has no horizontal scroll', async ({ page }) => {
      await page.goto('/')
      await hasNoHorizontalScroll(page)
    })

    test('every visible link, button and FAQ question is at least 44×44 px', async ({ page }) => {
      await page.goto('/')
      const { checked, tooSmall } = await targetsUnder44(page)
      expect(checked).toBeGreaterThanOrEqual(8)
      expect(tooSmall, `targets under 44×44: ${tooSmall.join(', ')}`).toEqual([])
    })
  })
}

test.describe('1440 px (desktop)', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('has no horizontal scroll', async ({ page }) => {
    await page.goto('/')
    await hasNoHorizontalScroll(page)
  })
})

test('every CTA opens the platform bot with start=src_landing', async ({ page }) => {
  await page.goto('/')
  // header, hero, pricing card, final block and the sticky bar
  const ctas = page.locator('a[data-cta]')
  await expect(ctas).toHaveCount(5)
  expect(ctaUrl).toContain('start=src_landing')
  for (const href of await ctas.evaluateAll((links) => links.map((link) => link.getAttribute('href')))) {
    expect(href).toBe(ctaUrl)
  }
  await expect(page.locator('a[data-hero-cta]')).toHaveText('Telegram’da bepul boshlash')

  // No other link points at the bot with a different start parameter.
  const botLinks = await page
    .locator(`a[href*="t.me/${bot}"]`)
    .evaluateAll((links) => links.map((link) => link.getAttribute('href')))
  expect(botLinks).toHaveLength(5)
  expect(botLinks.every((href) => href === ctaUrl)).toBe(true)

  await expect(page.getByText(`@${bot}`, { exact: true })).toBeVisible()
})

// The sticky bar is for phones: it shows once the hero button has scrolled away and hides again at the final block.
test.describe('sticky CTA', () => {
  test.use({ viewport: { width: 390, height: 844 } })

  test('appears after the hero button leaves the screen and hides at the final CTA', async ({ page }) => {
    await page.goto('/')
    const bar = page.locator('[data-sticky]')
    await expect(bar).toHaveAttribute('aria-hidden', 'true')
    await expect(bar).not.toHaveClass(/is-on/)

    await page.locator('#narx').scrollIntoViewIfNeeded()
    await expect(bar).toHaveClass(/is-on/)
    await expect(bar).toHaveAttribute('aria-hidden', 'false')
    await expect(bar.getByRole('link')).toHaveAttribute('href', ctaUrl)
    await expect(bar.getByRole('link')).toHaveAttribute('tabindex', '0')
    // slides in (0.25 s) and sits on the bottom edge of the screen
    await expect
      .poll(async () => {
        const box = await bar.boundingBox()
        return box ? Math.round(box.y + box.height) : null
      })
      .toBeLessThanOrEqual(844)
    await hasNoHorizontalScroll(page)

    await page.locator('[data-final]').scrollIntoViewIfNeeded()
    await expect(bar).not.toHaveClass(/is-on/)
    await expect(bar).toHaveAttribute('aria-hidden', 'true')

    // Past the final block, in the footer, it stays away: it would cover the footer's last lines.
    await page.evaluate(() => window.scrollTo(0, document.documentElement.scrollHeight))
    await expect(page.getByRole('contentinfo').getByText(/^© \d{4} Preppa · Toshkent$/)).toBeInViewport()
    await expect(bar).not.toHaveClass(/is-on/)

    await page.evaluate(() => window.scrollTo(0, 0))
    await expect(bar).not.toHaveClass(/is-on/)
  })

  test('is not shown on a desktop screen', async ({ page }) => {
    await page.setViewportSize({ width: 1440, height: 900 })
    await page.goto('/')
    await page.locator('#narx').scrollIntoViewIfNeeded()
    await expect(page.locator('[data-sticky]')).toBeHidden()
  })
})

// Price: only from PUBLIC_PRICE_MONTHLY. The build test (tests/build/price.test.ts) builds both cases;
// this checks the page this run was built with.
test('the price appears only when PUBLIC_PRICE_MONTHLY is set', async ({ page }) => {
  await page.goto('/')
  const price = process.env.PUBLIC_PRICE_MONTHLY?.trim()
  const amount = page.locator('#narx .price')
  if (price) {
    await expect(amount).toContainText(price)
    await expect(page.locator('.facts').first()).toContainText(price)
  } else {
    await expect(amount).toHaveCount(0)
    expect(await page.content()).not.toMatch(/XX\s?XXX|\{price\}/)
    await expect(page.locator('.facts li')).toHaveText(['Sinov davri bepul', 'Komissiya yoʻq', 'Mijozlaringiz hech narsa yuklamaydi'])
  }
})

// The proof section is off until there are real, approved stories (src/data/stories.ts).
test('no proof placeholder is shown', async ({ page }) => {
  await page.goto('/')
  await expect(page.locator('#oshpazlar')).toHaveCount(0)
  await expect(page.getByText(/Joy band|pilot|Pexels|vaqtinchalik/i)).toHaveCount(0)
})

// Page weight: the first screen loads only the two phone pictures and the dish thumbnail; the rest is lazy.
test('pictures are light: only the hero loads eagerly, all have a size, none is big', async ({ page }) => {
  /** Pictures the page has loaded so far, with their sizes from the browser's resource timing. */
  const loadedImages = () =>
    page.evaluate(() =>
      performance
        .getEntriesByType('resource')
        .filter((entry) => (entry as PerformanceResourceTiming).initiatorType === 'img')
        .map((entry) => ({ url: entry.name, bytes: (entry as PerformanceResourceTiming).encodedBodySize })),
    )

  await page.setViewportSize({ width: 390, height: 844 })
  await page.goto('/')
  await page.waitForLoadState('load')
  await page.waitForLoadState('networkidle')
  const attrsCount = await page.locator('main img').count()
  const first = await loadedImages()
  expect(first.length).toBeGreaterThanOrEqual(1)
  // Chrome also fetches lazy pictures that are about a screen below the fold; the rest wait for the scroll.
  expect(first.length).toBeLessThan(attrsCount)
  expect(first.reduce((sum, image) => sum + image.bytes, 0)).toBeLessThan(250 * 1024)

  const attrs = await page.locator('main img').evaluateAll((list) =>
    list.map((img) => ({
      src: img.getAttribute('src') ?? '',
      loading: img.getAttribute('loading'),
      width: img.getAttribute('width'),
      height: img.getAttribute('height'),
      // the second hero phone is hidden on a phone screen, so it may wait (lazy) until it is shown
      inHero: Boolean(img.closest('.hero')) && img.checkVisibility(),
    })),
  )
  expect(attrs.length).toBeGreaterThanOrEqual(8)
  for (const img of attrs) {
    expect(img.width && img.height, `${img.src} has width and height`).toBeTruthy()
    if (img.inHero) expect(img.loading, `${img.src} (hero)`).not.toBe('lazy')
    else expect(img.loading, `${img.src}`).toBe('lazy')
  }

  // Scroll through the page so the lazy pictures load, then weigh everything.
  await page.evaluate(async () => {
    for (let y = 0; y < document.body.scrollHeight; y += 500) {
      window.scrollTo(0, y)
      await new Promise((resolve) => setTimeout(resolve, 80))
    }
  })
  await page.waitForLoadState('networkidle')
  const all = await loadedImages()
  expect(all.length).toBeGreaterThanOrEqual(8)
  for (const image of all) expect(image.bytes, image.url).toBeLessThan(60 * 1024)
  expect(all.reduce((sum, image) => sum + image.bytes, 0)).toBeLessThan(400 * 1024)
})

test('every feature is live: the page has no "Tez orada" badge and lists the extras', async ({ page }) => {
  await page.goto('/')
  await expect(page.getByText('Tez orada')).toHaveCount(0)
  const features = page.locator('#imkoniyatlar')
  await expect(features.getByRole('heading', { level: 2, name: 'Yana nimalar bor' })).toBeVisible()
  await expect(features.getByRole('listitem')).toHaveCount(8)
  await expect(features.getByRole('heading', { level: 3 })).toHaveText([
    'Oʻz botingiz', 'Yetkazish shartlari', 'Qabul oʻzi yopiladi', 'Kuryer havolasi',
    'Hisobotlar', 'Setlar', 'Karta cheki', '3 til',
  ])
  await expect(features.getByText(/Kunlik va oylik tushum, eng koʻp sotilgan taomlar/)).toBeVisible()
})

test('page has one h1, landmarks and anchor targets', async ({ page }) => {
  await page.goto('/')
  await expect(page.locator('h1')).toHaveCount(1)
  await expect(page.locator('html')).toHaveAttribute('lang', 'uz')
  await expect(page.getByRole('banner')).toHaveCount(1)
  await expect(page.getByRole('main')).toHaveCount(1)
  await expect(page.getByRole('contentinfo')).toHaveCount(1)
  for (const id of ['qanday-ishlaydi', 'ekranlar', 'narx', 'savollar']) {
    await expect(page.locator(`#${id}`)).toHaveCount(1)
  }
  // The phone mock is a picture: nothing inside it can take focus.
  await expect(page.locator('.phone a, .phone button, .phone [tabindex]')).toHaveCount(0)
})

// Step 9: one idea, "manzil"; step 19 removed the team bonus, the office's last example (SPEC "Landing page").
test('speaks of addresses: no "ofis" and no bonus, in the text, title and image texts', async ({ page }) => {
  await page.goto('/')
  const html = await page.content()
  expect(html.match(/.{0,40}(ofis|офис|office|bonus).{0,40}/gi) ?? []).toEqual([])
  await expect(page.locator('#imkoniyatlar').getByText(/^Oʻzingiz tanlaysiz: bepul, bitta narx, masofaga qarab yoki taksi narxida; olib ketish ham boʻladi/)).toBeVisible()
})

// Step 15: the Russian page at /ru/; step 18: the English page at /en/ (SPEC "Landing page", "Til"). Same config, other texts.
const pages = [
  { lang: 'uz', path: '/', ogImage: '/og.png', ogLocale: 'uz_UZ', ogLocaleAlternates: ['ru_RU', 'en_US'] },
  { lang: 'ru', path: '/ru/', ogImage: '/og-ru.png', ogLocale: 'ru_RU', ogLocaleAlternates: ['uz_UZ', 'en_US'] },
  { lang: 'en', path: '/en/', ogImage: '/og-en.png', ogLocale: 'en_US', ogLocaleAlternates: ['uz_UZ', 'ru_RU'] },
] as const

// The trust block: three things Preppa never does, on every page (no commission, no app, customers stay the cook's).
for (const { path } of pages) {
  test(`${path}: the trust block lists three things Preppa never does`, async ({ page }) => {
    await page.goto(path)
    const trust = page.locator('#ishonch')
    await expect(trust.getByRole('heading', { level: 2 })).toBeVisible()
    await expect(trust.getByRole('listitem')).toHaveCount(3)
    // The pricing section keeps one card and its CTA; the "0%" card moved into the trust block.
    await expect(page.locator('#narx .card')).toHaveCount(1)
    await expect(page.locator('#narx a[data-cta]')).toHaveCount(1)
  })
}

// FAQ: ten questions on every page (eleven with PUBLIC_PAYMENT_APPS, step 19c), the price first; the first two are open.
for (const { path } of pages) {
  test(`${path}: the FAQ has ten questions (eleven with payment apps), the first two open`, async ({ page }) => {
    await page.goto(path)
    const questions = page.locator('#savollar details')
    await expect(questions).toHaveCount(paymentApps.length > 0 ? 11 : 10)
    await expect(page.locator('#savollar details[open]')).toHaveCount(2)
  })
}

// Soft scroll-in animation (Reveal.astro): only with motion allowed, never on what is on screen at load,
// and every block ends up shown once scrolled to.
test.describe('scroll-in animation', () => {
  test('is off for prefers-reduced-motion', async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'reduce' })
    await page.goto('/')
    await expect(page.locator('.reveal')).toHaveCount(0)
  })

  test('hides nothing on the first screen and shows every block once scrolled to', async ({ page }) => {
    await page.emulateMedia({ reducedMotion: 'no-preference' })
    await page.goto('/')
    await expect.poll(() => page.locator('.reveal').count()).toBeGreaterThan(10)
    const onFirstScreen = await page
      .locator('.reveal')
      .evaluateAll((list) => list.filter((el) => el.getBoundingClientRect().top - 18 < window.innerHeight).length)
    expect(onFirstScreen).toBe(0)

    await page.evaluate(async () => {
      for (let y = 0; y < document.documentElement.scrollHeight; y += 400) {
        window.scrollTo(0, y)
        await new Promise((resolve) => setTimeout(resolve, 50))
      }
      window.scrollTo(0, document.documentElement.scrollHeight)
    })
    await expect(page.locator('.reveal:not(.is-in)')).toHaveCount(0)
  })
})

// The footer: what Preppa is, the sections, the three languages (each link in its own language) and the copyright.
for (const { lang, path } of pages) {
  test(`${path}: the footer links the sections and the other two languages`, async ({ page }) => {
    await page.goto(path)
    const footer = page.getByRole('contentinfo')
    for (const id of ['qanday-ishlaydi', 'ekranlar', 'narx', 'savollar']) {
      await expect(footer.locator(`a[href="#${id}"]`)).toHaveCount(1)
    }
    await expect(footer.locator('[aria-current="page"]')).toHaveAttribute('lang', lang)
    const languages = await footer
      .locator('a[hreflang]')
      .evaluateAll((list) => list.map((link) => [link.getAttribute('href'), link.getAttribute('lang')]))
    const all = [['/', 'uz'], ['/ru/', 'ru'], ['/en/', 'en']]
    expect(languages).toEqual(all.filter(([, code]) => code !== lang))
    await expect(footer.locator('.logo')).toHaveAttribute('href', path)
  })
}

/** Opens /en/ and checks it is the built English page, so no test passes on a 404. */
async function gotoEnglish(page: Page): Promise<void> {
  const response = await page.goto('/en/')
  expect(response?.status()).toBe(200)
  await expect(page.locator('html')).toHaveAttribute('lang', 'en')
}

/** Opens /ru/ and checks it is the built Russian page, so no test passes on a 404. */
async function gotoRussian(page: Page): Promise<void> {
  const response = await page.goto('/ru/')
  expect(response?.status()).toBe(200)
  await expect(page.locator('html')).toHaveAttribute('lang', 'ru')
}

for (const width of [360, 375, 390]) {
  test.describe(`/ru/ at ${width} px (phone)`, () => {
    test.use({ viewport: { width, height: 800 } })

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
}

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

for (const { lang, path, ogImage, ogLocale, ogLocaleAlternates } of pages) {
  test(`${path}: absolute hreflang uz, ru, en and x-default, its own canonical and OG locale/image`, async ({ page }) => {
    await page.goto(path)
    // Google ignores a relative hreflang: every URL here is absolute on PUBLIC_SITE_URL.
    const alternates = await page
      .locator('link[rel="alternate"][hreflang]')
      .evaluateAll((links) => links.map((link) => [link.getAttribute('hreflang'), link.getAttribute('href')]))
    expect(alternates).toEqual([
      ['uz', `${site}/`],
      ['ru', `${site}/ru/`],
      ['en', `${site}/en/`],
      ['x-default', `${site}/`],
    ])

    const canonical = page.locator('link[rel="canonical"]')
    await expect(canonical).toHaveCount(1)
    await expect(canonical).toHaveAttribute('href', `${site}${path}`)
    await expect(page.locator('meta[property="og:url"]')).toHaveAttribute('content', `${site}${path}`)

    await expect(page.locator('html')).toHaveAttribute('lang', lang)
    await expect(page.locator('meta[property="og:locale"]')).toHaveAttribute('content', ogLocale)
    const localeAlternates = await page
      .locator('meta[property="og:locale:alternate"]')
      .evaluateAll((metas) => metas.map((meta) => meta.getAttribute('content')))
    expect(localeAlternates).toEqual([...ogLocaleAlternates])
    await expect(page.locator('meta[property="og:image"]')).toHaveAttribute('content', `${site}${ogImage}`)
    await expect(page.locator('meta[name="twitter:image"]')).toHaveAttribute('content', `${site}${ogImage}`)

    const image = await page.request.get(ogImage)
    expect(image.status()).toBe(200)
    expect(image.headers()['content-type']).toBe('image/png')
  })
}

// The brand is Preppa (owner 2026-12-14): the wordmark in the header and footer, the Preppa favicons, no "Oshpazim" (the former name) left.
const logoLabels = { uz: 'Preppa, bosh sahifa', ru: 'Preppa, главная страница', en: 'Preppa, home page' }
for (const { lang, path } of pages) {
  test(`${path}: the Preppa wordmark, favicons and site name; no "Oshpazim"`, async ({ page }) => {
    await page.goto(path)
    for (const region of [page.getByRole('banner'), page.getByRole('contentinfo')]) {
      const logo = region.getByRole('link', { name: logoLabels[lang], exact: true })
      await expect(logo).toHaveAttribute('href', path)
      await expect(logo.locator('svg.wordmark:visible path')).toHaveCount(2)
      const box = await logo.boundingBox()
      expect(box?.height).toBeGreaterThanOrEqual(44)
    }
    await expect(page.locator('meta[property="og:site_name"]')).toHaveAttribute('content', 'Preppa')
    expect(await page.title()).toMatch(/^Preppa: /)
    for (const href of ['/favicon.ico', '/favicon.svg', '/apple-touch-icon.png']) {
      await expect(page.locator(`head link[href="${href}"]`)).toHaveCount(1)
      expect((await page.request.get(href)).status()).toBe(200)
    }
    // the configured bot username and site host may still say oshpazim; nothing else may
    const html = (await page.content()).replaceAll(bot, '').replaceAll(new URL(site).host, '')
    expect(html.match(/.{0,30}oshpazim.{0,30}/gi) ?? []).toEqual([])
  })
}

// The header is a floating pill that stays on screen; wide screens narrow it once scrolled, the full wordmark stays.
test.describe('floating header at 1440 px', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('stays at the top while scrolling, narrows and keeps the full wordmark', async ({ page }) => {
    await page.goto('/ru/')
    const pill = page.locator('.hdr__pill')
    const before = await pill.boundingBox()
    const logo = page.getByRole('banner').locator('svg.wordmark')
    await expect(logo).toBeVisible()
    const logoBefore = await logo.boundingBox()
    await page.evaluate(() => window.scrollTo(0, 2000))
    await expect(page.locator('.hdr')).toHaveClass(/is-scrolled/)
    await expect(logo).toBeVisible()
    expect((await logo.boundingBox())!.width).toBe(logoBefore!.width)
    await expect.poll(async () => (await pill.boundingBox())?.width).toBeLessThan(before!.width)
    const after = await pill.boundingBox()
    expect(after!.y).toBeGreaterThanOrEqual(0)
    expect(after!.y).toBeLessThan(24)
    // nothing inside the narrow pill overflows (the Russian labels are the longest)
    expect(await pill.evaluate((el) => el.scrollWidth <= el.clientWidth)).toBe(true)
    await expect(page.getByRole('banner').getByRole('link', { name: 'Цена', exact: true })).toBeVisible()
  })

  test('a section link leaves the heading below the pill', async ({ page }) => {
    await page.goto('/')
    await page.getByRole('banner').getByRole('navigation').getByRole('link', { name: 'Narx' }).click()
    await expect(page).toHaveURL(/#narx$/)
    const pillBottom = (await page.locator('.hdr__pill').boundingBox())!
    await expect.poll(async () => (await page.locator('#narx').boundingBox())!.y).toBeGreaterThanOrEqual(pillBottom.y + pillBottom.height - 1)
  })
})

/** The element is what a tap in its middle meets: nothing lies over it. */
const onTop = (element: Locator) =>
  element.evaluate((el) => {
    const box = el.getBoundingClientRect()
    return el.contains(document.elementFromPoint(box.left + box.width / 2, box.top + box.height / 2))
  })

for (const width of [360, 1440]) {
  test(`the first Tab shows the link to the content over the floating header at ${width} px`, async ({ page }) => {
    await page.setViewportSize({ width, height: 900 })
    for (const path of ['/', '/ru/', '/en/']) {
      await page.goto(path)
      await page.keyboard.press('Tab')
      const link = page.locator('.skip-link')
      await expect(link).toBeFocused()
      expect(await onTop(link), path).toBe(true)
    }
  })
}

test('the FAQ title stays below the floating header while its questions scroll by (desktop)', async ({ page }) => {
  await page.setViewportSize({ width: 1440, height: 900 })
  await page.goto('/')
  // The middle of the questions at the top of the screen: the title sticks.
  await page.locator('.faq').evaluate((faq) => {
    const box = faq.getBoundingClientRect()
    window.scrollTo({ top: window.scrollY + box.top + box.height / 3, behavior: 'instant' })
  })
  const pill = (await page.locator('.hdr__pill').boundingBox())!
  await expect.poll(async () => (await page.locator('#faq-title').boundingBox())!.y).toBeGreaterThanOrEqual(pill.y + pill.height)
})

test.describe('header menu at 360 px', () => {
  test.use({ viewport: { width: 360, height: 800 } })

  test('the menu button opens the sections; a link, Escape or a tap outside closes it', async ({ page }) => {
    await page.goto('/')
    const menu = page.getByRole('banner').locator('details.menu')
    const button = menu.locator('summary')
    const panel = menu.getByRole('navigation')
    await expect(page.getByRole('banner').locator('.hdr__cta')).toBeHidden()
    await expect(button).toHaveAccessibleName('Menyu')
    await expect(panel).toBeHidden()

    await button.click()
    await expect(panel).toBeVisible()
    for (const label of ['Qanday ishlaydi', 'Ekranlar', 'Narx', 'Savollar']) {
      const box = await panel.getByRole('link', { name: label }).boundingBox()
      expect(box!.height).toBeGreaterThanOrEqual(44)
    }
    await panel.getByRole('link', { name: 'Savollar' }).click()
    await expect(page).toHaveURL(/#savollar$/)
    await expect(panel).toBeHidden()

    await button.click()
    await expect(panel).toBeVisible()
    await page.keyboard.press('Escape')
    await expect(panel).toBeHidden()
    await expect(button).toBeFocused()

    await button.click()
    await page.mouse.click(180, 700)
    await expect(panel).toBeHidden()
  })
})

// Each page's switcher links to the other two pages, each link marked with its own language.
for (const { lang, path } of pages) {
  test(`${path}: the language switcher links to the other two pages`, async ({ page }) => {
    await page.goto(path)
    const switcher = page.getByRole('banner').getByRole('group')
    await expect(switcher.locator('[aria-current="page"]')).toHaveAttribute('lang', lang)
    const links = await switcher
      .getByRole('link')
      .evaluateAll((list) => list.map((link) => [link.getAttribute('href'), link.getAttribute('hreflang'), link.getAttribute('lang'), link.getAttribute('aria-label')]))
    const all = [
      // The accessible name starts with the visible "UZ", so voice control finds the link by what is on screen.
      ['/', 'uz', 'uz', 'UZ, Oʻzbekcha'],
      ['/ru/', 'ru', 'ru', 'RU, Русский'],
      ['/en/', 'en', 'en', 'EN, English'],
    ]
    expect(links).toEqual(all.filter(([, code]) => code !== lang))
  })
}

test('the language switcher goes / → /ru/ → /en/ → /', async ({ page }) => {
  await page.goto('/')
  const toRussian = page.getByRole('banner').getByRole('link', { name: 'RU, Русский', exact: true })
  await expect(toRussian).toHaveAttribute('hreflang', 'ru')
  await expect(toRussian).toHaveAttribute('lang', 'ru')
  await toRussian.click()
  await expect(page).toHaveURL((url) => url.pathname === '/ru/')
  await expect(page.locator('html')).toHaveAttribute('lang', 'ru')

  await page.getByRole('banner').getByRole('link', { name: 'EN, English', exact: true }).click()
  await expect(page).toHaveURL((url) => url.pathname === '/en/')
  await expect(page.locator('html')).toHaveAttribute('lang', 'en')

  const toUzbek = page.getByRole('banner').getByRole('link', { name: 'UZ, Oʻzbekcha', exact: true })
  await expect(toUzbek).toHaveAttribute('hreflang', 'uz')
  await expect(toUzbek).toHaveAttribute('lang', 'uz')
  await toUzbek.click()
  await expect(page).toHaveURL((url) => url.pathname === '/')
  await expect(page.locator('html')).toHaveAttribute('lang', 'uz')
})

test('/ru/: every bot link opens the platform bot with src_landing', async ({ page }) => {
  await gotoRussian(page)
  const ctas = page.locator('a[data-cta]')
  await expect(ctas).toHaveCount(5)
  await expect(page.locator('a[data-hero-cta]')).toHaveText('Начать бесплатно в Telegram')
  const botLinks = await page
    .locator(`a[href*="t.me/${bot}"]`)
    .evaluateAll((links) => links.map((link) => link.getAttribute('href')))
  expect(botLinks).toHaveLength(5)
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

test('/ru/ speaks of addresses: no "офис" and no bonus', async ({ page }) => {
  await gotoRussian(page)
  const html = await page.content()
  expect(html.match(/.{0,40}(ofis|офис|office|бонус).{0,40}/gi) ?? []).toEqual([])
  await expect(page.locator('#imkoniyatlar').getByText(/^Выбираете сами: бесплатно, одна цена, по расстоянию или по цене такси; можно и самовывоз/)).toBeVisible()
})

test('/ru/: the FAQ price answer comes from the shared config', async ({ page }) => {
  await gotoRussian(page)
  const price = process.env.PUBLIC_PRICE_MONTHLY?.trim()
  const answer = page.locator('#savollar details').first().locator('p')
  await expect(answer).toHaveText(
    price ? `Пробный период бесплатный. Затем ${price} сум в месяц.` : 'Пробный период бесплатный.',
  )
})

// Step 18: the English page at /en/.
for (const width of [360, 375, 390]) {
  test.describe(`/en/ at ${width} px (phone)`, () => {
    test.use({ viewport: { width, height: 800 } })

    test('has no horizontal scroll', async ({ page }) => {
      await gotoEnglish(page)
      await hasNoHorizontalScroll(page)
    })

    test('every visible link, button and FAQ question is at least 44×44 px', async ({ page }) => {
      await gotoEnglish(page)
      const { checked, tooSmall } = await targetsUnder44(page)
      expect(checked).toBeGreaterThanOrEqual(8)
      expect(tooSmall, `targets under 44×44: ${tooSmall.join(', ')}`).toEqual([])
    })
  })
}

test.describe('/en/ at 1440 px (desktop)', () => {
  test.use({ viewport: { width: 1440, height: 900 } })

  test('has no horizontal scroll', async ({ page }) => {
    await gotoEnglish(page)
    await hasNoHorizontalScroll(page)
  })
})

test('/en/ is English: html lang, one h1, landmarks, English Mini App screens', async ({ page }) => {
  await gotoEnglish(page)
  await expect(page.locator('h1')).toHaveCount(1)
  await expect(page.locator('h1')).toHaveText('Let Telegram collect your orders for you')
  await expect(page.getByRole('banner')).toHaveCount(1)
  await expect(page.getByRole('main')).toHaveCount(1)
  await expect(page.getByRole('contentinfo')).toHaveCount(1)
  await expect(page.getByRole('link', { name: 'Skip to main content' })).toHaveAttribute('href', '#asosiy')
  const shots = await page.locator('main img[src*="/shots/"]').evaluateAll((list) => list.map((img) => img.getAttribute('src')))
  expect(shots.length).toBeGreaterThanOrEqual(5)
  for (const src of shots) expect(src).toMatch(/^\/shots\/en\//)
  for (const src of new Set(shots)) expect((await page.request.get(src!)).status()).toBe(200)
})

test('/en/: every bot link opens the platform bot with src_landing', async ({ page }) => {
  await gotoEnglish(page)
  const ctas = page.locator('a[data-cta]')
  await expect(ctas).toHaveCount(5)
  await expect(page.locator('a[data-hero-cta]')).toHaveText('Start free in Telegram')
  const botLinks = await page
    .locator(`a[href*="t.me/${bot}"]`)
    .evaluateAll((links) => links.map((link) => link.getAttribute('href')))
  expect(botLinks).toHaveLength(5)
  expect(botLinks.every((href) => href === ctaUrl)).toBe(true)
  await expect(page.getByText(`@${bot}`, { exact: true })).toBeVisible()
})

test('/en/: the English text has no Uzbek or Cyrillic letters, no debt words and no "Coming soon"', async ({ page }) => {
  await gotoEnglish(page)
  // Visible text and accessible labels in English; the switcher links to the other pages carry their own lang.
  const englishText = await page.evaluate(() => {
    const isEnglish = (element: Element | null) => element?.closest('[lang]')?.getAttribute('lang') === 'en'
    const parts: string[] = [document.title]
    const walker = document.createTreeWalker(document.body, NodeFilter.SHOW_TEXT)
    for (let node = walker.nextNode(); node; node = walker.nextNode()) {
      const parent = node.parentElement
      if (!parent || !isEnglish(parent) || !parent.checkVisibility()) continue
      parts.push(node.textContent ?? '')
    }
    for (const element of document.querySelectorAll('[aria-label]')) {
      if (isEnglish(element)) parts.push(element.getAttribute('aria-label') ?? '')
    }
    return parts.join('\n')
  })
  expect(englishText).toContain('Let Telegram collect your orders for you')
  expect(englishText.match(/.{0,30}(ʻ|[\u0400-\u04ff]).{0,30}/gi) ?? []).toEqual([])
  expect(englishText.match(/.{0,30}\b(debt|credit|loan)\b.{0,30}/gi) ?? []).toEqual([])
  expect(englishText).not.toMatch(/soʻm|so'm|Coming soon/i)
  await expect(page.getByText('Tez orada')).toHaveCount(0)
})

test('/en/ speaks of addresses: no "office" and no bonus', async ({ page }) => {
  await gotoEnglish(page)
  const html = await page.content()
  expect(html.match(/.{0,40}(ofis|офис|office|bonus).{0,40}/gi) ?? []).toEqual([])
  await expect(page.locator('#imkoniyatlar').getByText(/^Your choice: free, one price, by distance or at the taxi fare; pickup too/)).toBeVisible()
})

test('/en/: the FAQ price answer comes from the shared config, in UZS with en-US grouping', async ({ page }) => {
  await gotoEnglish(page)
  const price = process.env.PUBLIC_PRICE_MONTHLY?.trim()
  const shown = price && /^[\d\s\u00a0]+$/.test(price) ? Number(price.replace(/\D/g, '')).toLocaleString('en-US') : price
  const answer = page.locator('#savollar details').first().locator('p')
  await expect(answer).toHaveText(price ? `The trial is free. After that, ${shown} UZS a month.` : 'The trial is free.')
})

/** Every focusable element's focus ring against what is behind it, lightest case first (a translucent overlay over white). */
async function weakFocusRings(page: Page): Promise<string[]> {
  const targets = page.locator('a[href]:visible, button:visible, summary:visible')
  const weak: string[] = []
  for (let i = 0; i < (await targets.count()); i++) {
    const target = targets.nth(i)
    await target.focus()
    const result = await target.evaluate((element) => {
      const parse = (color: string) => (color.match(/[\d.]+/g) ?? []).map(Number)
      const luminance = (rgb: number[]) =>
        rgb.slice(0, 3).reduce((sum, value, index) => {
          const c = value / 255
          return sum + [0.2126, 0.7152, 0.0722][index]! * (c <= 0.03928 ? c / 12.92 : ((c + 0.055) / 1.055) ** 2.4)
        }, 0)
      let behind = [255, 255, 255]
      for (let node = element.parentElement; node; node = node.parentElement) {
        const style = getComputedStyle(node)
        // A gradient over a photo: its lightest stop, composed over white.
        const stops = style.backgroundImage.startsWith('linear-gradient') ? (style.backgroundImage.match(/rgba?\([^)]*\)/g) ?? []) : []
        const color = stops[0] ?? style.backgroundColor
        const [r = 0, g = 0, b = 0, a = 1] = parse(color)
        if (a < 0.5) continue
        behind = [r, g, b].map((value) => value * a + 255 * (1 - a))
        break
      }
      const ring = getComputedStyle(element)
      const [one, two] = [luminance(parse(ring.outlineColor)), luminance(behind)].sort((x, y) => y - x) as [number, number]
      return { ratio: (one + 0.05) / (two + 0.05), style: ring.outlineStyle, text: element.textContent?.trim().slice(0, 30) }
    })
    if (result.style === 'none' || result.ratio < 3.5) weak.push(`"${result.text}" ${result.ratio.toFixed(2)}:1 ${result.style}`)
  }
  return weak
}

// The brand red on the dark blocks is only about 3:1; there the ring is light. 3.5 leaves a margin above the 3:1 minimum.
test('every focus ring stands out clearly from its block', async ({ page }) => {
  await page.goto('/')
  await page.keyboard.press('Tab') // keyboard focus from here on, so :focus-visible applies
  expect(await weakFocusRings(page)).toEqual([])
})

// The documents are built only with PUBLIC_LEGAL_OPERATOR (export it for the build and for this run).
const published = Boolean(process.env.PUBLIC_LEGAL_OPERATOR?.trim())
const documentPaths = ['', '/ru', '/en'].flatMap((folder) => [`${folder}/privacy/`, `${folder}/terms/`])
const sitePaths = [...pages.map(({ path }) => path), ...(published ? documentPaths : [])]

for (const path of sitePaths) {
  test(`${path}: no sideways scroll from 360 to 1280 px, and a clean console`, async ({ page }) => {
    const problems: string[] = []
    page.on('console', (message) => {
      if (message.type() === 'error' || message.type() === 'warning') problems.push(message.text())
    })
    page.on('pageerror', (error) => problems.push(String(error)))
    for (const width of [360, 390, 768, 1280]) {
      await page.setViewportSize({ width, height: 800 })
      const response = await page.goto(path)
      expect(response?.status()).toBe(200)
      await page.waitForLoadState('load')
      await hasNoHorizontalScroll(page)
    }
    expect(problems).toEqual([])
  })
}

if (published) {
  for (const path of documentPaths) {
    test(`${path}: one h1, the operator, 44 px targets and clear focus rings`, async ({ page }) => {
      await page.setViewportSize({ width: 360, height: 800 })
      await page.goto(path)
      await expect(page.locator('h1')).toHaveCount(1)
      await expect(page.getByRole('main')).toContainText(process.env.PUBLIC_LEGAL_OPERATOR!.trim())
      const { tooSmall } = await targetsUnder44(page)
      expect(tooSmall, `targets under 44×44: ${tooSmall.join(', ')}`).toEqual([])
      await page.keyboard.press('Tab')
      expect(await weakFocusRings(page)).toEqual([])
    })
  }

  test('a document leads back to the sections and to the same document in another language', async ({ page }) => {
    await page.goto('/privacy/')
    await page.getByRole('banner').getByRole('link', { name: 'RU, Русский', exact: true }).click()
    await expect(page).toHaveURL((url) => url.pathname === '/ru/privacy/')
    await page.getByRole('contentinfo').getByRole('link', { name: 'Условия для поваров' }).click()
    await expect(page).toHaveURL((url) => url.pathname === '/ru/terms/')
    await page.getByRole('contentinfo').getByRole('link', { name: 'Цена', exact: true }).click()
    await expect(page).toHaveURL((url) => url.pathname === '/ru/' && url.hash === '#narx')
  })
} else {
  test('the documents are not there until the operator is set', async ({ page }) => {
    for (const path of documentPaths) expect((await page.request.get(path)).status(), path).toBe(404)
  })
}
