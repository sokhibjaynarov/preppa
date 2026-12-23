import { expect, test } from '@playwright/test'
import type { Page } from '@playwright/test'
import type * as Api from '../src/api/contract.generated.ts'
import { customerMenu, me, menuDays } from '../src/test/customerFixtures.ts'
import { WIDTHS, expectLayout, openApp } from './kit.ts'
import { shot } from './support.ts'

// Erasing a customer's data at 390 and 360 px, with long names of cooks: the question, what is still open, and the end of
// the app, after which the browser itself sends nothing any more. Then the same question on the cook's customer card.

const cooks = ['Malikaxon Abdurahmonova oshxonasi', "Dilnoza opaning uy taomlari va shirinliklari", 'Zarina']
const blockers: Api.ForgetBlocker[] = [
  { cook: cooks[0]!, kind: 'order', amount: null, date: '2026-12-24' },
  { cook: cooks[0]!, kind: 'unpaid', amount: 1_265_000, date: null },
  { cook: cooks[1]!, kind: 'courier_cash', amount: 135_000, date: null },
  { cook: cooks[1]!, kind: 'receipt', amount: null, date: '2026-12-22' },
]

const customer = {
  '/api/customer/me': me(),
  '/api/customer/menus/available': menuDays(),
  '/api/customer/menus/5': customerMenu(),
}

/** Answers `POST` of the path with `status`; everything else stays with `openApp`. */
async function answerPost(page: Page, path: string, status: number, json?: unknown) {
  await page.route(`**${path}`, (route) => {
    if (route.request().method() !== 'POST') return route.fallback()
    return json === undefined ? route.fulfill({ status }) : route.fulfill({ status, json })
  })
}

for (const width of WIDTHS) {
  test.describe(`erasing a customer's data ${width}px`, () => {
    test('the customer: the question names the cooks, and afterwards nothing is asked any more', async ({ page, browserName }) => {
      await page.clock.install()
      await openApp(page, width, { ...customer, '/api/customer/forget': { cooks, blockers: [] } }, { roles: [], query: '&m=5' })
      await answerPost(page, '/api/customer/forget', 204)
      await page.getByRole('button', { name: 'Profil' }).click()
      const open = page.getByRole('button', { name: "Ma'lumotlarimni o'chirish" })
      await expect(open).toBeVisible()
      expect((await open.boundingBox())!.height).toBeGreaterThanOrEqual(44)
      await expectLayout(page, 'the profile')
      await shot(page, width, browserName, 'forget-profile')

      await open.click()
      const question = page.getByRole('group', { name: "Ma'lumotlarimni o'chirish" })
      await expect(question).toContainText(cooks.join(', '))
      await expect(question.getByRole('button', { name: "Yo'q" })).toBeFocused()
      await expectLayout(page, 'the question')
      await shot(page, width, browserName, 'forget-question')

      const requests: string[] = []
      page.on('request', (request) => requests.push(`${request.method()} ${new URL(request.url()).pathname}`))
      await page.evaluate(() => {
        const events: string[] = []
        Object.assign(window, { events })
        ;(window as unknown as { TelegramWebviewProxy: { postEvent: (type: string) => void } }).TelegramWebviewProxy.postEvent = (type) => events.push(type)
      })
      await question.getByRole('button', { name: "Ha, o'chirish" }).click()

      await expect(page.getByRole('heading', { name: "Ma'lumotlaringiz o'chirildi" })).toBeFocused()
      await expect(page.getByRole('button')).toHaveText(['Yopish'])
      await expectLayout(page, 'the end')
      await shot(page, width, browserName, 'forget-end')
      await page.clock.fastForward('31:00')
      await page.clock.runFor('01:00')
      expect(requests).toEqual(['POST /api/customer/forget'])
      expect(await page.evaluate(() => [sessionStorage.length, localStorage.length])).toEqual([0, 0])

      await page.getByRole('button', { name: 'Yopish' }).click()
      expect(await page.evaluate(() => (window as unknown as { events: string[] }).events)).toContain('web_app_close')
    })

    test('the customer: what is still open, a sentence for each', async ({ page, browserName }) => {
      await openApp(page, width, { ...customer, '/api/customer/forget': { cooks, blockers } }, { roles: [], query: '&m=5' })
      await page.getByRole('button', { name: 'Profil' }).click()
      await page.getByRole('button', { name: "Ma'lumotlarimni o'chirish" }).click()

      const alert = page.getByRole('alert')
      await expect(alert.getByRole('listitem')).toHaveCount(4)
      await expect(alert).toContainText(`${cooks[0]}: 1 265 000 so'm to'lanmagan`)
      await expectLayout(page, 'what is open')
      await shot(page, width, browserName, 'forget-open')
    })

    test("the cook: a phone customer's card", async ({ page, browserName }) => {
      const card = {
        id: 1, firstName: 'Dilnoza', phone: '+998901112233', managedByCook: true, canMessage: false, debt: 0, ledgerBalance: 0, addressName: null,
        orderCount: 3, lastOrderDate: '2026-12-08', waitingOrders: 0, unpaidOrders: [], payments: [], addresses: [], pendingCourierCash: 0, pendingCourierMenus: [], pendingReceipts: [],
      } satisfies Api.CustomerDebtDetail
      const today = { now: '2026-12-09T05:00:00Z', menu: null, orders: [], customerCount: 1, upcoming: [], stillOpen: [] }
      await openApp(page, width, { '/api/cook/today': today, '/api/cook/customers?sort=debt': [{ ...card, userId: 1, addressId: null }], '/api/cook/customers/1/debt': card })
      await answerPost(page, '/api/cook/customers/1/forget', 409, { code: 'forget_blocked', cooks: [cooks[0]], blockers: blockers.slice(0, 2) })
      await page.getByRole('button', { name: "Ko'proq" }).click()
      await page.getByRole('button', { name: /^Mijozlar/ }).click()
      await page.getByRole('button', { name: /Dilnoza/ }).click()
      await page.getByRole('button', { name: "Mijoz ma'lumotini o'chirish" }).click()
      const question = page.getByRole('group', { name: "Mijoz ma'lumotini o'chirish" })
      await expect(question).toContainText("Qaytarib bo'lmaydi")
      await expectLayout(page, "the cook's question")

      await question.getByRole('button', { name: "Ha, o'chirish" }).click()
      await expect(page.getByRole('alert').getByRole('listitem')).toHaveText(['24.12.2026 kungi buyurtma hali topshirilmagan', "1 265 000 so'm to'lanmagan"])
      await expectLayout(page, "the cook's answer")
      await shot(page, width, browserName, 'forget-cook')
    })
  })
}
