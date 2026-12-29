import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { SITE, items, serveSite, site, store } from './storeSite.ts'
import type { Site } from './storeSite.ts'

// A cook's public site as the visitor sees it: criteria 1, 8, 9 and 10 of docs/superpowers/specs/2026-12-29-cook-site.md.

const problems = new WeakMap<Page, string[]>()
test.beforeEach(({ page }) => {
  const seen: string[] = []
  problems.set(page, seen)
  page.on('pageerror', (error) => seen.push(error.message))
})
test.afterEach(({ page }) => {
  expect(problems.get(page)).toEqual([])
})

async function open(page: Page, shown?: Site, path = '/') {
  await serveSite(page, shown)
  await page.goto(`${SITE}${path}`)
}

test('shows the cook, the day and its menu, and one plain link to order', async ({ page }) => {
  await open(page)
  await expect(page.getByRole('heading', { level: 1, name: 'Aziza oshxonasi' })).toBeVisible()
  await expect(page.getByRole('heading', { name: '29-dekabr' })).toBeVisible()
  await expect(page.getByText('Buyurtma 10:30 gacha')).toBeVisible()
  await expect(page.getByText('4 ta qoldi')).toBeVisible()
  await expect(page.getByText('Mastava, Toshkent oshi, 2 × Non')).toBeVisible()
  await expect(page.getByText('Olib ketish manzili buyurtma berishda chiqadi.')).toBeVisible()

  const order = page.getByRole('link', { name: "Telegram'da buyurtma berish" })
  await expect(order).toHaveAttribute('href', 'https://t.me/aziza_osh_bot?startapp=m_1')
  await page.getByRole('button', { name: 'Ertaga' }).click()
  await expect(order).toHaveAttribute('href', 'https://t.me/aziza_osh_bot?startapp=m_2')
  await expect(page.getByText('Buyurtma 21:00 gacha')).toBeVisible()
  await expect(page).toHaveURL(`${SITE}/?day=2026-12-30`)
})

test('a dish opens in place, back returns to the same day and place', async ({ page }) => {
  await open(page, undefined, '/?day=2026-12-30&fbclid=x')
  const dish = page.getByRole('link', { name: 'Achichuk' }).first()
  await dish.scrollIntoViewIfNeeded()
  const before = await page.evaluate(() => window.scrollY)
  await dish.click()

  const title = page.getByRole('heading', { level: 1, name: 'Achichuk' })
  await expect(title).toBeFocused()
  await expect(page).toHaveURL(`${SITE}/t/15`)
  await expect(page).toHaveTitle('Achichuk | Aziza oshxonasi')
  expect(await page.evaluate(() => window.scrollY)).toBe(0)
  await expect(page.getByText('Bugun menyuda bor')).toBeVisible()

  await page.goBack()
  await expect(page.getByRole('button', { name: 'Ertaga' })).toHaveAttribute('aria-current', 'true')
  await expect.poll(() => page.evaluate(() => window.scrollY)).toBeGreaterThan(before - 5)
})

test('a dish that is on no open menu, and one the cook does not have', async ({ page }) => {
  await open(page, undefined, '/t/16')
  await expect(page.getByText("Hozir menyuda yo'q")).toBeVisible()
  await expect(page.getByRole('link', { name: "Telegram'da buyurtma berish" })).toHaveCount(0)

  await page.goto(`${SITE}/t/999`)
  await expect(page.getByText("Bunday sahifa yo'q")).toBeVisible()
  await page.getByRole('link', { name: 'Menyuga qaytish' }).click()
  await expect(page.getByRole('heading', { level: 1, name: 'Aziza oshxonasi' })).toBeVisible()
})

test('after the deadline the day says so, takes no order and names the next one', async ({ page }) => {
  const [today, ...later] = store.days
  await open(page, site({ days: [{ ...today!, acceptingOrders: false, orderUrl: null }, ...later] }), '/?day=2026-12-29')
  await expect(page.getByText('Qabul yopildi')).toBeVisible()
  await expect(page.getByRole('link', { name: "Telegram'da buyurtma berish" })).toHaveCount(0)
  await page.getByRole('button', { name: "30-dekabr menyusiga o'tish" }).click()
  await expect(page.getByRole('link', { name: "Telegram'da buyurtma berish" })).toBeVisible()
})

test('without a working bot or without a menu the site still shows what the cook makes', async ({ page }) => {
  await open(page, site({ botUsername: null, days: store.days.map((day) => ({ ...day, orderUrl: null })) }))
  await expect(page.getByText('Buyurtma hozir qabul qilinmaydi')).toBeVisible()
  await expect(page.getByRole('link', { name: "Telegram'da buyurtma berish" })).toHaveCount(0)

  await page.unrouteAll()
  await open(page, site({ days: [] }))
  await expect(page.getByText("Bugungi menyu yo'q")).toBeVisible()
  await expect(page.getByRole('link', { name: 'Manti' })).toBeVisible()
})

test('a cook writes HTML into a name: it is text', async ({ page }) => {
  await open(page, site({ name: '<img src=x onerror=alert(1)>', about: '<script>alert(2)</script>' }))
  await expect(page.getByRole('heading', { level: 1 })).toHaveText('<img src=x onerror=alert(1)>')
  await expect(page.locator('img[src="x"]')).toHaveCount(0)
})

test('an answer that does not come leaves the name and a way to try again', async ({ page }) => {
  // One visit only: WebKit reports a request that a second one cuts off as an error of the page.
  await serveSite(page)
  await page.route(`${SITE}/api/store`, (route) => route.fulfill({ status: 503, json: { code: 'site_unavailable' } }))
  await page.goto(`${SITE}/`)
  await expect(page.getByRole('button', { name: 'Qaytadan urinish' })).toBeVisible({ timeout: 15_000 })
  await page.unroute(`${SITE}/api/store`)
  await page.getByRole('button', { name: 'Qaytadan urinish' }).click()
  await expect(page.getByRole('heading', { name: '29-dekabr' })).toBeVisible()
})

test.describe('languages', () => {
  test('the switch keeps its own colors: WebKit draws a native one light, under white text', async ({ page }) => {
    await open(page)
    await expect(page.getByRole('combobox', { name: 'Til' })).toHaveCSS('appearance', 'none')
  })

  test('the choice is kept', async ({ page }) => {
    await open(page)
    await page.getByRole('combobox', { name: 'Til' }).selectOption('en')
    await expect(page.getByRole('link', { name: 'Order in Telegram' })).toBeVisible()
    await page.reload()
    await expect(page.getByRole('heading', { name: 'Dec 29' })).toBeVisible()
    await expect(page.locator('html')).toHaveAttribute('lang', 'en')
    await expect(page).toHaveTitle('Aziza oshxonasi: menu and prices')
  })

  test.describe('a Russian browser', () => {
    test.use({ locale: 'ru-RU' })
    test('gets Russian', async ({ page }) => {
      await open(page)
      await expect(page.getByRole('link', { name: 'Заказать в Telegram' })).toBeVisible()
    })
  })

  test.describe('an English browser', () => {
    test.use({ locale: 'en-US' })
    test('gets Uzbek: English is only chosen', async ({ page }) => {
      await open(page)
      await expect(page.getByRole('link', { name: "Telegram'da buyurtma berish" })).toBeVisible()
    })
  })
})

// A word of a hundred letters, a cook with many days, every text in every language: nothing is wider than the phone, no
// text key shows through, and what is tapped is big enough.
const long = 'Juda'.repeat(25)
const wide = site(
  { name: `${long} oshxonasi`, about: long, district: long, days: Array.from({ length: 9 }, (_, index) => ({ ...store.days[0]!, id: index + 1, date: `2026-12-${20 + index}` })), today: '2026-12-20' },
  { items: items.map((item) => ({ ...item, name: `${item.name} ${long}`, description: long })) },
)
for (const width of [320, 360, 390]) {
  for (const language of ['uz', 'ru', 'en']) {
    test(`fits ${width} px in ${language}`, async ({ page }) => {
      await page.setViewportSize({ width, height: 800 })
      await page.addInitScript((chosen) => window.localStorage.setItem('preppa.site.language', chosen), language)
      for (const [shown, path] of [[site(), '/'], [wide, '/'], [wide, '/t/12']] as const) {
        await page.unrouteAll()
        await open(page, shown, path)
        await expect(page.getByRole('link', { name: /Telegram/ })).toBeVisible()
        const seen = await page.evaluate(() => ({
          page: document.documentElement.scrollWidth,
          text: document.body.innerText,
          small: [...document.querySelectorAll('button, select, summary, a')]
            // A dish's link covers its whole row with ::after.
            .filter((element) => !element.className.includes('after:inset-0') && element.getBoundingClientRect().height < 43.5)
            .map((element) => element.textContent),
        }))
        expect(seen.page).toBeLessThanOrEqual(width)
        expect(seen.text).not.toMatch(/\b(cust|delivery|code_|cat_|lang_)[A-Z_a-z]*[A-Z_]\w+|\{\w+\}/)
        expect(seen.small).toEqual([])
      }
    })
  }
}
