import { readFileSync } from 'node:fs'
import { expect, test } from '@playwright/test'
import type { Browser, Page, Route } from '@playwright/test'
import { menu, today } from '../src/test/fixtures.ts'
import { BOT, asTelegram, expectLayout, launchHash, shot } from './support.ts'

// Step 16 end to end in a real browser, both sides against one in-memory API: the customer sends a card receipt, the
// cook accepts it (or turns it down and the customer sends another), and the order reads paid. Every screen keeps the
// layout contract at 390 and 360 px; with SCREENS_DIR set, the 390 px screens are saved for the PR.

const WIDTHS = [390, 360]
const image = readFileSync(new URL('./fixtures/receipt-sample.png', import.meta.url))
const card = { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' }

type Receipt = { id: number; status: 'pending' | 'confirmed' | 'rejected'; rejectReason: string | null; createdAt: string }

/** The server's side of one card order (#40, 72 000 so'm): its receipts and whether it is paid. */
class Backend {
  receipts: Receipt[] = []
  uploads: string[] = []
  /** The photo part of each upload: its content type and bytes, as the server would get them. */
  files: { name: string; type: string; bytes: Buffer }[] = []
  /** False: the customer has not ordered yet (the cart). */
  ordered = true
  private nextId = 1

  get paid() {
    return this.receipts.some((receipt) => receipt.status === 'confirmed')
  }

  private address = { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: 'Amir Temur 1', entrance: null, floor: '3-qavat', apartment: null, landmark: null, note: null }
  private items = [
    { menuItemId: 11, dishId: 1, name: 'Palov', qty: 2, unitPrice: 32000, lineTotal: 64000 },
    { menuItemId: 12, dishId: 2, name: 'Kompot', qty: 1, unitPrice: 8000, lineTotal: 8000 },
  ]

  private newestFirst() {
    return [...this.receipts].reverse()
  }

  customerOrder() {
    return {
      id: 40, menuId: 5, menuDate: '2026-12-08', deadlineAt: '2099-12-08T06:00:00Z', status: 'accepted', editable: !this.paid, addressId: 3, addressName: 'IT Park',
      address: this.address, items: this.items, subtotal: 72000, deliveryFee: 0, discount: 0, total: 72000, paymentMethod: 'card',
      paidStatus: this.paid ? 'paid' : 'unpaid', comment: null, createdAt: '2026-12-08T05:12:00Z',
      receipts: this.newestFirst().map((receipt) => ({ ...receipt, amountAtUpload: 72000, cardLast4: '0007', cardHolder: card.holder, decidedAt: null })),
      receiptAttemptsLeft: 5 - this.receipts.length,
    }
  }

  cookOrder() {
    const latest = this.receipts.at(-1)
    return {
      id: 40, menuId: 5, customerId: 21, customerName: 'Aziz', customerPhone: null, addressId: 3, addressName: 'IT Park', address: this.address, status: 'accepted',
      items: this.items, subtotal: 72000, deliveryFee: 0, discount: 0, total: 72000, paymentMethod: 'card', paidStatus: this.paid ? 'paid' : 'unpaid',
      comment: null, createdAt: '2026-12-08T05:12:00Z', paid: 0, receipt: latest?.status ?? null,
    }
  }

  cookView() {
    return {
      order: this.cookOrder(),
      receipts: this.newestFirst().map((receipt) => ({
        ...receipt, amountAtUpload: 72000, confirmedAmount: receipt.status === 'confirmed' ? 72000 : null, cardLast4: '0007', cardHolder: card.holder,
        cardChanged: false, amountChanged: false, decidedAt: null,
      })),
      attemptsLeft: 5 - this.receipts.length,
      card,
    }
  }

  async handle(route: Route, role: 'cook' | 'customer') {
    const request = route.request()
    const url = new URL(request.url())
    const path = url.pathname
    const method = request.method()
    if (path === '/api/auth/miniapp') {
      return route.fulfill({ json: { token: role, expiresAt: '2099-01-01T00:00:00Z', userId: role === 'cook' ? 1 : 2, cookId: 1, roles: role === 'cook' ? ['cook'] : [] } })
    }
    if (/\/receipts\/\d+\/image$/.test(path)) return route.fulfill({ body: image, contentType: 'image/png', headers: { 'Cache-Control': 'private, no-store' } })
    if (method === 'POST' && path === '/api/customer/orders/40/receipts') {
      const body = request.postDataBuffer()?.toString('latin1') ?? ''
      const id = /name="clientRequestId"\r\n\r\n([^\r]+)/.exec(body)?.[1] ?? ''
      this.uploads.push(id)
      const part = /name="file"; filename="([^"]*)"\r\nContent-Type: ([^\r]+)\r\n\r\n/.exec(body)
      if (part) {
        const start = part.index + part[0].length
        const end = body.indexOf('\r\n--', start)
        this.files.push({ name: part[1], type: part[2], bytes: Buffer.from(body.slice(start, end), 'latin1') })
      }
      const receipt: Receipt = { id: this.nextId++, status: 'pending', rejectReason: null, createdAt: '2026-12-08T06:26:00Z' }
      this.receipts.push(receipt)
      return route.fulfill({ status: 201, json: this.customerOrder().receipts[0] })
    }
    const decision = /^\/api\/cook\/orders\/40\/receipts\/(\d+)\/(confirm|reject)$/.exec(path)
    if (method === 'POST' && decision) {
      const receipt = this.receipts.find((candidate) => candidate.id === Number(decision[1]))!
      receipt.status = decision[2] === 'confirm' ? 'confirmed' : 'rejected'
      if (decision[2] === 'reject') receipt.rejectReason = (request.postDataJSON() as { reason: string | null }).reason
      return route.fulfill({ json: this.cookView() })
    }
    if (method !== 'GET') return route.fulfill({ status: 400, json: { code: 'e2e_unexpected' } })

    const open = menu({ id: 5, status: 'open', deadlineAt: '2099-12-08T06:00:00Z' })
    const answers: Record<string, unknown> = {
      '/api/customer/me': {
        cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', card },
        user: { firstName: 'Aziz', phone: '+998901234567', language: 'uz' }, phoneVerified: true,
        profile: { id: 9, address: { id: 3, ...this.address, deliveryFee: 0, isDefault: true, hasBonuses: false }, canMessage: true, remindersEnabled: false }, isPreview: false,
      },
      '/api/customer/menus/5': {
        id: 5, date: '2026-12-08', deadlineAt: '2099-12-08T06:00:00Z', deliveryFrom: '2026-12-08T07:30:00Z', deliveryTo: '2026-12-08T08:30:00Z', status: 'open',
        acceptingOrders: true, progress: null, myOrderId: this.ordered ? 40 : null,
        items: [
          { id: 11, dishId: 1, name: 'Palov', description: null, category: 'second_course', photoUrl: null, price: 32000, remaining: null, soldOut: false },
          { id: 12, dishId: 2, name: 'Kompot', description: null, category: 'drink', photoUrl: null, price: 8000, remaining: null, soldOut: false },
        ],
      },
      '/api/customer/orders/40': this.customerOrder(),
      '/api/cook/today': today({ menu: open }),
      '/api/cook/menus/5': open,
      '/api/cook/menus/5/orders': { orders: [this.cookOrder()], dishes: [{ menuItemId: 11, name: 'Palov', qty: 2 }], addresses: [] },
      '/api/cook/orders/40/receipts': this.cookView(),
    }
    return route.fulfill({ json: answers[path] ?? [] })
  }
}

async function open(browser: Browser, backend: Backend, role: 'cook' | 'customer', width: number): Promise<Page> {
  const context = await browser.newContext({ viewport: { width, height: 844 }, hasTouch: true, locale: 'uz-UZ', timezoneId: 'Asia/Tashkent' })
  const page = await context.newPage()
  await asTelegram(page)
  await page.route('**/api/**', (route) => backend.handle(route, role))
  await page.goto(`/?b=${BOT}${role === 'customer' ? '&m=5' : ''}${launchHash(role === 'cook' ? 'Malika' : 'Aziz', role === 'cook' ? 7000000001 : 7000000002)}`)
  return page
}


async function customerOrder(page: Page) {
  await page.getByRole('button', { name: "Buyurtmamni ko'rish" }).click()
  const section = page.getByRole('region', { name: 'Chek rasmi' })
  await expect(section).toBeVisible()
  return section
}

async function sendReceipt(page: Page) {
  const section = page.getByRole('region', { name: 'Chek rasmi' })
  await section.getByLabel('Galereyadan').setInputFiles({ name: 'chek.png', mimeType: 'image/png', buffer: image })
  await expect(section.getByRole('img', { name: 'Tanlangan chek rasmi' })).toBeVisible()
  return section
}

/** Width and height from a JPEG's SOF marker. */
function jpegSize(bytes: Buffer): { width: number; height: number } {
  let at = 2
  while (at < bytes.length) {
    const marker = bytes[at + 1]
    const length = bytes.readUInt16BE(at + 2)
    if (marker >= 0xc0 && marker <= 0xcf && marker !== 0xc4 && marker !== 0xc8 && marker !== 0xcc) {
      return { height: bytes.readUInt16BE(at + 5), width: bytes.readUInt16BE(at + 7) }
    }
    at += 2 + length
  }
  throw new Error('no SOF marker')
}

async function cookReceipt(page: Page) {
  await page.getByRole('navigation').getByRole('button', { name: 'Buyurtmalar', exact: true }).click()
  await page.getByRole('button', { name: "Chekni ko'rish" }).click()
  await expect(page.getByRole('heading', { name: 'Buyurtma #40' })).toBeVisible()
  await expect(page.getByRole('img', { name: 'Chek rasmi' })).toBeVisible()
}

/** 44 px or more for every button of the screen's main area. */
async function expectTapTargets(page: Page, where: string) {
  const small = await page.locator('main button:visible').evaluateAll((buttons) =>
    buttons.map((b) => ({ text: (b.textContent ?? '').trim().slice(0, 30), height: b.getBoundingClientRect().height })).filter((b) => b.height < 44),
  )
  expect(small, where).toEqual([])
}

for (const width of WIDTHS) {
  test.describe(`${width}px`, () => {
    test("cart: the cook's card under \"Karta\" fits, copy button 44 px", async ({ browser, browserName }) => {
      const backend = new Backend()
      backend.ordered = false
      const customer = await open(browser, backend, 'customer', width)
      await customer.getByRole('button', { name: "Palov: qo'shish" }).click()
      // "Buyurtma berish" is Telegram's own button here: press it the way Telegram does.
      await customer.evaluate(() => window.postMessage(JSON.stringify({ eventType: 'main_button_pressed', eventData: {} }), '*'))
      await expect(customer.getByRole('heading', { name: 'Savat' })).toBeVisible()
      await customer.getByRole('radio', { name: 'Karta' }).check({ force: true })
      await expect(customer.getByText('8600 0000 0000 0007')).toBeVisible()
      await expectLayout(customer, 'cart with card')
      await expectTapTargets(customer, 'cart with card')
      await shot(customer, width, browserName, '00-mijoz-savat-karta')
    })

    test('a big camera photo leaves the phone as a JPEG of at most 1600 px', async ({ browser, browserName }) => {
      const backend = new Backend()
      const customer = await open(browser, backend, 'customer', width)
      const section = await customerOrder(customer)
      // A 3200×2400 photo drawn by the browser itself, so the engine under test decodes and shrinks it.
      const big = await customer.evaluate(() => {
        const canvas = document.createElement('canvas')
        canvas.width = 3200
        canvas.height = 2400
        const context = canvas.getContext('2d')!
        const gradient = context.createLinearGradient(0, 0, 3200, 2400)
        gradient.addColorStop(0, 'rgb(240, 240, 240)')
        gradient.addColorStop(1, 'rgb(30, 60, 120)')
        context.fillStyle = gradient
        context.fillRect(0, 0, 3200, 2400)
        context.fillStyle = 'rgb(0, 0, 0)'
        context.font = '200px sans-serif'
        context.fillText('72 000', 400, 1200)
        return canvas.toDataURL('image/png').split(',')[1]
      })
      await section.getByLabel('Galereyadan').setInputFiles({ name: 'IMG_0001.png', mimeType: 'image/png', buffer: Buffer.from(big, 'base64') })
      await expect(section.getByRole('img', { name: 'Tanlangan chek rasmi' })).toBeVisible()
      await section.getByRole('button', { name: 'Chekni yuborish' }).click()
      await expect(section.getByText('Tasdiq kutilmoqda')).toBeVisible()
      expect(backend.files).toHaveLength(1)
      expect(backend.files[0].type).toBe('image/jpeg')
      expect(backend.files[0].name).toBe('IMG_0001.jpg')
      // Playwright's WebKit hands the route an empty file part (the request body of a Blob is not exposed): the size is
      // read where the engine gives the bytes, and the unit tests pin the 1600 px rule itself.
      if (browserName !== 'webkit') expect(jpegSize(backend.files[0].bytes)).toEqual({ width: 1600, height: 1200 })
    })

    test('card receipt: sent, accepted by the cook, the order is paid', async ({ browser, browserName }) => {
      const backend = new Backend()
      const customer = await open(browser, backend, 'customer', width)
      let section = await customerOrder(customer)
      await expect(customer.getByText('8600 0000 0000 0007')).toBeVisible()
      await expectLayout(customer, 'order, no receipt yet')
      await expectTapTargets(customer, 'order, no receipt yet')
      await shot(customer, width, browserName, '01-mijoz-chek-yoq')

      section = await sendReceipt(customer)
      await expectLayout(customer, 'receipt preview')
      await shot(customer, width, browserName, '02-mijoz-chek-tanlandi')
      const send = section.getByRole('button', { name: 'Chekni yuborish' })
      await send.dblclick()
      await expect(section.getByText('Tasdiq kutilmoqda')).toBeVisible()
      expect(backend.uploads).toHaveLength(1)
      await expect(section.getByRole('img', { name: 'Chek rasmi' })).toBeVisible()
      await expectLayout(customer, 'receipt pending')
      await shot(customer, width, browserName, '03-mijoz-chek-kutilmoqda')

      const cook = await open(browser, backend, 'cook', width)
      await cook.getByRole('navigation').getByRole('button', { name: 'Buyurtmalar', exact: true }).click()
      await expect(cook.getByText('Chek yuborildi')).toBeVisible()
      await expectLayout(cook, 'orders with a receipt')
      await shot(cook, width, browserName, '06-oshpaz-buyurtmalar')
      await cook.getByRole('button', { name: "Chekni ko'rish" }).click()
      await expect(cook.getByRole('img', { name: 'Chek rasmi' })).toBeVisible()
      await expectLayout(cook, 'receipt review')
      await expectTapTargets(cook, 'receipt review')
      await shot(cook, width, browserName, '07-oshpaz-chek-korish')
      await cook.getByRole('button', { name: "To'lov qabul qilindi" }).click()
      await cook.getByRole('button', { name: 'Ha, pul tushdi' }).click()
      await expect(cook.getByText("To'langan").first()).toBeVisible()

      await customer.reload()
      section = await customerOrder(customer)
      await expect(section.getByText("To'lov qabul qilindi")).toBeVisible()
      await expect(customer.getByText('To\'langan', { exact: true })).toBeVisible()
      // Paid: nothing left to tap on this screen, so only the sideways scroll is checked.
      expect(await customer.evaluate(() => document.documentElement.scrollWidth <= window.innerWidth)).toBe(true)
      await shot(customer, width, browserName, '04-mijoz-chek-qabul')
    })

    test('card receipt: turned down with a reason, sent again, accepted', async ({ browser, browserName }) => {
      const backend = new Backend()
      const customer = await open(browser, backend, 'customer', width)
      await customerOrder(customer)
      let section = await sendReceipt(customer)
      await section.getByRole('button', { name: 'Chekni yuborish' }).click()
      await expect(section.getByText('Tasdiq kutilmoqda')).toBeVisible()

      const cook = await open(browser, backend, 'cook', width)
      await cookReceipt(cook)
      await cook.getByLabel('Rad sababi (ixtiyoriy)').fill("Summa mos emas: 50 000 so'm")
      await cook.getByRole('button', { name: 'Rad etish' }).click()
      await expect(cook.getByText("Chek rad etildi: Summa mos emas: 50 000 so'm")).toBeVisible()

      await customer.reload()
      section = await customerOrder(customer)
      await expect(section.getByRole('alert')).toContainText('Summa mos emas')
      await expect(section.getByText('Yana 4 marta yuborish mumkin')).toBeVisible()
      await expectLayout(customer, 'receipt rejected')
      await expectTapTargets(customer, 'receipt rejected')
      await shot(customer, width, browserName, '05-mijoz-chek-rad-etildi')
      section = await sendReceipt(customer)
      await section.getByRole('button', { name: 'Chekni yuborish' }).click()
      await expect(section.getByText('Tasdiq kutilmoqda')).toBeVisible()
      expect(new Set(backend.uploads).size).toBe(2) // a new photo is a new request

      await cook.reload()
      await cookReceipt(cook)
      await expect(cook.getByRole('region', { name: 'Oldingi cheklar' })).toBeVisible()
      await cook.getByRole('button', { name: "To'lov qabul qilindi" }).click()
      await cook.getByRole('button', { name: 'Ha, pul tushdi' }).click()
      await expect(cook.getByText("To'langan").first()).toBeVisible()
      expect(backend.paid).toBe(true)
    })
  })
}
