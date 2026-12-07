import { existsSync, readFileSync } from 'node:fs'
import { join } from 'node:path'
import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { customerMenu, customerSetItem, me } from '../src/test/customerFixtures.ts'
import { bread, dishRow, doneChecklist, lunchSet, menu, plov, salad, setRow, today } from '../src/test/fixtures.ts'

// Step 17 (sets): the new and changed screens keep the layout contract at 390 and 360 px (nothing outside its card,
// no overlap, no sideways scroll, 44 px controls). With SHOTS_DIR set, the 390 px Chromium run saves screenshots there
// (photos from PHOTOS_DIR when given; CI has none and draws the screens without them).

const shots = process.env.SHOTS_DIR
const photos = process.env.PHOTOS_DIR

async function shoot(page: Page, width: number, name: string) {
  if (!shots || width !== 390 || page.context().browser()?.browserType().name() !== 'chromium') return
  await page.waitForTimeout(150)
  // The whole screen at once, the fixed bars at its bottom (a full-page shot would leave them mid-page).
  const height = await page.evaluate(() => document.documentElement.scrollHeight)
  await page.setViewportSize({ width, height: Math.max(844, height) })
  await page.waitForTimeout(150)
  await page.screenshot({ path: join(shots, `${name}.png`) })
  await page.setViewportSize({ width, height: 844 })
}

async function withPhotos(page: Page) {
  await page.route('https://img.test/**', (route) => {
    const file = photos ? join(photos, new URL(route.request().url()).pathname.slice(1)) : ''
    return file && existsSync(file) ? route.fulfill({ body: readFileSync(file), contentType: 'image/jpeg' }) : route.fulfill({ status: 404 })
  })
}

/** A segmented option: its radio is visually hidden, the label takes the tap. */
const segment = (page: Page, name: string) => page.getByRole('radiogroup').locator('label').filter({ hasText: new RegExp(`^${name}$`) })

async function expectNoSidewaysScroll(page: Page, where: string) {
  const { scrollWidth, innerWidth } = await page.evaluate(() => ({ scrollWidth: document.documentElement.scrollWidth, innerWidth: window.innerWidth }))
  expect(scrollWidth, `${where}: page scrolls sideways`).toBeLessThanOrEqual(innerWidth)
}

async function expectTargets(page: Page, names: (string | RegExp)[]) {
  for (const name of names) {
    const box = await page.getByRole('button', { name }).first().boundingBox()
    expect(box?.height ?? 0, `${String(name)} is 44 px tall`).toBeGreaterThanOrEqual(44)
  }
}

const photo = (name: string) => `https://img.test/${name}.jpg`
const plovP = { ...plov, photoUrl: photo('plov') }
const saladP = { ...salad, name: 'Achichuk', photoUrl: photo('salat') }
const breadP = { ...bread, photoUrl: null }
const tushlik = {
  ...lunchSet,
  photoUrl: photo('set-tushlik'),
  items: [
    { dishId: 1, name: 'Plov', category: 'second_course', price: 30000, qty: 1, archived: false, photoUrl: photo('plov') },
    { dishId: 3, name: 'Non', category: 'other', price: 4000, qty: 2, archived: false, photoUrl: null },
  ],
}
const bigSet = { ...tushlik, id: 41, name: 'Katta oilaviy tushlik seti: palov, achichuk va non', price: 90000, separateSum: 96000, saving: 6000, photoUrl: null }

const cook: Record<string, unknown> = {
  '/api/cook/today': today({ date: '2026-12-07' }),
  '/api/cook/start': doneChecklist,
  '/api/cook/dishes': [plovP, saladP, breadP],
  '/api/cook/sets': [tushlik, bigSet],
  '/api/cook/menus': [],
  '/api/cook/settings': { displayName: 'Malika', defaultDeadline: '10:30', defaultDeliveryFrom: '12:30', defaultDeliveryTo: '13:30', language: 'uz' },
  '/api/cook/groups': [],
  '/api/cook/addresses': [],
}

const hiddenPlov = dishRow({ id: 11, dishId: 1, name: 'Plov', price: 30000, portionLimit: 20, soldCount: 5, listed: false })
const hiddenBread = dishRow({ id: 13, dishId: 3, name: 'Non', category: 'other', price: 4000, portionLimit: 10, soldCount: 10, soldOut: false, listed: false })
const liveSets = menu({
  id: 5,
  status: 'open',
  sellMode: 'sets',
  items: [setRow({ photoUrl: photo('set-tushlik'), remaining: 0, soldOutReason: 'Non', soldCount: 5 }), hiddenPlov, hiddenBread],
})

const summary = {
  menuId: 5, date: '2026-12-07', status: 'closed', final: true, orders: 2, total: 110000,
  kitchen: [
    { dishId: 1, name: 'Plov', qty: 9, sources: [{ setName: 'Tushlik set', qty: 5 }, { setName: null, qty: 4 }] },
    { dishId: 3, name: 'Non', qty: 10, sources: [{ setName: 'Tushlik set', qty: 10 }] },
  ],
  sets: [{ menuItemId: 21, name: 'Tushlik set', qty: 5 }],
  addresses: [{
    addressId: 3, name: 'IT Park', kind: 'shared', lat: null, lng: null, addressText: 'Mirzo Ulug‘bek 49', entrance: null, floor: '3-qavat', apartment: null,
    landmark: null, note: null, contactName: null, contactPhone: null, orders: 1, total: 102000, cash: 102000,
    packing: [{
      orderId: 31, customerName: 'Dilnoza', comment: 'Piyozsiz', gifts: [], total: 102000, paymentMethod: 'cash', paidStatus: 'unpaid', late: false,
      items: [
        { menuItemId: 11, name: 'Plov', qty: 1, isSet: false, components: [] },
        { menuItemId: 21, name: 'Tushlik set', qty: 2, isSet: true, components: [{ dishId: 1, name: 'Plov', qty: 1 }, { dishId: 3, name: 'Non', qty: 2 }] },
      ],
    }],
  }],
}

async function openCook(page: Page, width: number, extra: Record<string, unknown> = {}) {
  await withPhotos(page)
  await openApp(page, width, { ...cook, ...extra })
  await expect(page.getByRole('heading', { name: 'Bugun' })).toBeVisible()
}

const tabButton = (page: Page, name: string) => page.getByRole('navigation').getByRole('button', { name, exact: true })

const setItem = customerSetItem({
  photoUrl: photo('set-tushlik'),
  components: [
    { dishId: 1, name: 'Plov', category: 'second_course', qty: 1, photoUrl: photo('plov') },
    { dishId: 3, name: 'Non', category: 'other', qty: 2, photoUrl: null },
  ],
})
const custPlov = { ...customerMenu().items[0]!, photoUrl: photo('plov') }
const custSalad = { ...customerMenu().items[1]!, name: 'Achichuk', photoUrl: photo('salat') }
const deadlineAt = new Date(Date.now() + 2 * 3600_000 + 41 * 60_000).toISOString()
const mixedMenu = customerMenu({ deadlineAt, sellMode: 'mixed', items: [setItem, customerSetItem({ id: 22, setId: 41, name: bigSet.name, price: 90000, separateSum: 96000, saving: 6000, remaining: null }), custPlov, custSalad] })
const setsMenu = customerMenu({ deadlineAt, sellMode: 'sets', items: [setItem, customerSetItem({ id: 22, setId: 41, name: 'Katta set', soldOut: true, remaining: 0, soldOutReason: 'Plov', saving: 6000 })] })

async function openCustomer(page: Page, width: number, menuBody: unknown) {
  await withPhotos(page)
  await openApp(page, width, { '/api/customer/me': me(), '/api/customer/menus/5': menuBody, '/api/customer/addresses': [] }, { roles: [], query: '&m=5' })
  await expect(page.getByRole('heading', { name: 'Tushlik set' }).first()).toBeVisible()
}

for (const width of WIDTHS) {
  test.describe(`sets ${width}px`, () => {
    test('cook: Setlar list and a new set form fit', async ({ page }) => {
      await openCook(page, width)
      await tabButton(page, 'Taomlar').click()
      await segment(page, 'Setlar').click()
      await expect(page.getByRole('button', { name: /Tushlik set/ })).toBeVisible()
      await expectLayout(page, 'Setlar')
      await shoot(page, width, '02-cook-setlar-royxati')

      await page.getByRole('button', { name: "Set qo'shish" }).first().click()
      await expect(page.getByRole('heading', { name: 'Yangi set' })).toBeVisible()
      await page.getByLabel('Set nomi').fill('Tushlik set')
      await page.getByText('Plov', { exact: true }).click()
      await page.getByText('Non', { exact: true }).click()
      await page.getByRole('button', { name: "Non: ko'paytirish" }).click()
      await page.getByLabel("Set narxi (so'm)").fill('36000')
      await expect(page.getByRole('group', { name: 'Narx' })).toContainText('Mijoz tejaydi')
      await expectLayout(page, 'Yangi set')
      await expectTargets(page, ["Non: ko'paytirish", 'Non: kamaytirish'])
      await shoot(page, width, '01-cook-set-yaratish')
    })

    test('cook: menu form in "Aralash" and "Faqat set" with the portion limits', async ({ page }) => {
      await openCook(page, width)
      await tabButton(page, 'Menyu').click()
      await page.getByRole('button', { name: 'Yangi menyu' }).first().click()
      await segment(page, 'Aralash').click()
      await page.getByText('Tushlik set', { exact: true }).click()
      await page.getByText('Plov', { exact: true }).click()
      await expect(page.getByRole('region', { name: 'Porsiya limitlari' })).toBeVisible()
      await expectLayout(page, 'Yangi menyu: Aralash')
      await shoot(page, width, '03-cook-menyu-aralash')

      await segment(page, 'Faqat set').click()
      await expect(page.getByLabel('Plov: limit')).toBeVisible()
      await expectLayout(page, 'Yangi menyu: Faqat set')
      await shoot(page, width, '04-cook-menyu-faqat-set')
    })

    test('cook: a live "Faqat set" menu and the summary with sets', async ({ page }) => {
      await openCook(page, width, {
        '/api/cook/today': today({ date: '2026-12-07', menu: liveSets, orders: 2, total: 110000 }),
        '/api/cook/menus/5': liveSets,
        '/api/cook/menus/5/summary': summary,
      })
      await page.locator('main').getByRole('button', { name: 'Menyu', exact: true }).click()
      await expect(page.getByRole('region', { name: 'Porsiya limitlari' })).toBeVisible()
      await expect(page.getByText('Non tugadi')).toBeVisible()
      await expectLayout(page, 'Menyu: Faqat set (e\'lon qilingan)')
      await shoot(page, width, '04b-cook-menyu-ochiq-faqat-set')

      await page.reload()
      await expect(page.getByRole('heading', { name: 'Bugun' })).toBeVisible()
      await page.locator('main').getByRole('button', { name: 'Xulosa', exact: true }).click()
      await expect(page.getByRole('region', { name: 'Sotilgan setlar' })).toBeVisible()
      await expect(page.getByText('Tushlik set: 5 · alohida: 4')).toBeVisible()
      await expectLayout(page, 'Xulosa')
      await shoot(page, width, '06-cook-xulosa')
    })

    test('customer: "Aralash" menu, the set screen and the cart', async ({ page }) => {
      await openCustomer(page, width, mixedMenu)
      await expect(page.getByRole('region', { name: 'Setlar' })).toBeVisible()
      await expectLayout(page, 'Mijoz: Aralash')
      await expectTargets(page, ["Tushlik set: qo'shish", "Tushlik set: tarkibini ko'rish"])
      await shoot(page, width, '07-mijoz-menyu-aralash')

      await page.getByRole('button', { name: "Tushlik set: tarkibini ko'rish" }).click()
      await expect(page.getByRole('region', { name: 'Tarkibi' })).toBeVisible()
      // Inside Telegram "Savatga qo'shish" is the native MainButton: the screen itself has no field to measure.
      await expectNoSidewaysScroll(page, 'Mijoz: set')
      await shoot(page, width, '09-mijoz-set-tafsiloti')

      await page.reload()
      await page.getByRole('button', { name: "Tushlik set: qo'shish" }).click()
      await page.getByRole('button', { name: "Plov: qo'shish" }).click()
      await page.evaluate(() => {
        // The native MainButton ("Buyurtma berish") is Telegram's: press it the way Telegram reports a tap.
        const telegram = (window as unknown as { Telegram?: { WebView?: { receiveEvent?: (type: string, data?: unknown) => void } } }).Telegram
        telegram?.WebView?.receiveEvent?.('main_button_pressed')
      })
      await expect(page.getByRole('heading', { name: 'Savat' })).toBeVisible()
      await expect(page.getByText(/Setdan tejadingiz/)).toBeVisible()
      await expectLayout(page, 'Mijoz: savat')
      await shoot(page, width, '10-mijoz-savat')
    })

    test('customer: "Faqat set" menu with a set sold out through its dish', async ({ page }) => {
      await openCustomer(page, width, setsMenu)
      await expect(page.getByText('Bugun menyu faqat setlar bilan.')).toBeVisible()
      await expect(page.getByText('Plov tugadi')).toBeVisible()
      await expectLayout(page, 'Mijoz: Faqat set')
      await shoot(page, width, '08-mijoz-menyu-faqat-set')
    })
  })
}
