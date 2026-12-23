import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CookCustomerRow, CookReceipts, CustomerDebtDetail, PaymentRecorded } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import type { CookCourierLinks, CookCourierPayment } from './courierTypes.ts'

const card: CustomerDebtDetail = {
  id: 1, firstName: 'Dilnoza', phone: '+998901112233', managedByCook: false, canMessage: true,
  debt: 50_000, ledgerBalance: -50_000, addressName: 'IT Park', orderCount: 9, lastOrderDate: '2026-12-08',
  unpaidOrders: [
    { orderId: 11, menuId: 3, menuDate: '2026-12-01', total: 35_000, paid: 0, remaining: 35_000 },
    { orderId: 12, menuId: 4, menuDate: '2026-12-02', total: 30_000, paid: 15_000, remaining: 15_000 },
  ],
  payments: [{ id: 7, amount: 15_000, method: 'cash', note: 'naqd', createdAt: '2026-12-03T07:00:00Z' }],
  addresses: [
    { id: 9, cookCustomerId: 1, active: true, name: 'Uy', addressText: 'Amir Temur 1', lat: 41.3, lng: 69.2, entrance: null, floor: '4', apartment: null, landmark: null, note: null, contactName: null, contactPhone: null, deliveryFee: null } as CustomerDebtDetail['addresses'][number],
  ],
}

const recorded: PaymentRecorded = {
  paymentId: 8, amount: 40_000, method: 'card', debt: 45_000,
  allocations: [
    { orderId: 11, menuDate: '2026-12-01', amount: 35_000, settles: true, remaining: 0 },
    { orderId: 12, menuDate: '2026-12-02', amount: 5_000, settles: false, remaining: 10_000 },
  ],
}

describe('Customer card', () => {
  beforeEach(() => {
    vi.useFakeTimers({ toFake: ['Date'] })
    vi.setSystemTime(new Date('2026-12-09T10:30:00+05:00'))
  })
  afterEach(() => {
    vi.useRealTimers()
    setLanguage(null)
  })

  it('opens from the list', async () => {
    const user = userEvent.setup()
    const row: CookCustomerRow = { id: 1, userId: 1, firstName: 'Dilnoza', phone: null, addressId: null, managedByCook: false, debt: 50_000, ledgerBalance: -50_000, canMessage: true, addressName: null, orderCount: 0, lastOrderDate: null }
    const { api } = fakeApi({ 'GET /api/cook/customers?sort=debt': [row], 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customers' })
    await user.click(await screen.findByRole('button', { name: /Dilnoza/ }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Dilnoza' })).toBeInTheDocument()
  })

  it('shows the unpaid sum, unpaid orders with what is left, addresses and payments', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customer', id: 1 })

    expect(await screen.findByText("50 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("To'lanmagan")).toBeInTheDocument()
    expect(screen.getByText('2-dek').closest('li')).toHaveTextContent("Jami 30 000, to'langan 15 000")
    expect(screen.getByText('2-dek').closest('li')).toHaveTextContent("15 000 so'm")
    expect(screen.getByText('1-dek').closest('li')).toHaveTextContent("35 000 so'm")
    expect(screen.getByRole('heading', { name: "To'lanmagan buyurtmalar · 2" })).toBeInTheDocument()
    expect(screen.getByText('Uy, 4-qavat')).toBeInTheDocument()
    expect(screen.getByText('03.12.2026 12:00 · naqd')).toBeInTheDocument()
  })

  it("dates a payment made late in the evening (UTC) by Tashkent's day", async () => {
    const late = { ...card, payments: [{ id: 7, amount: 15_000, method: 'cash', note: null, createdAt: '2026-12-03T20:30:00Z' }] }
    renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': late }).api, { name: 'customer', id: 1 })

    expect(await screen.findByText('04.12.2026 01:30')).toBeInTheDocument()
  })

  it('shows how many orders and the last one, then who they are: phone, address, how they order', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customer', id: 1 })

    const hero = (await screen.findByText("To'lanmagan")).closest('.rounded-card') as HTMLElement
    expect(within(hero).getByText('Buyurtmalar').previousElementSibling).toHaveTextContent('9')
    expect(within(hero).getByText('Oxirgi buyurtma').previousElementSibling).toHaveTextContent('kecha')
    const contact = screen.getByRole('list', { name: 'Aloqa' })
    expect(within(contact).getByRole('link', { name: '+998901112233' })).toHaveAttribute('href', 'tel:+998901112233')
    expect(within(contact).getByText('Manzil').closest('li')).toHaveTextContent('IT Park')
    expect(contact).toHaveTextContent('Telegram orqali buyurtma beradi')
  })

  it.each([
    ['nothing ordered yet', { orderCount: 0, lastOrderDate: null, waitingOrders: 0 }, 'Hali buyurtma bermagan'],
    ['an order on a menu still open, charged only when it closes', { orderCount: 3, waitingOrders: 1 }, 'Menyu hali ochiq'],
    ['every order charged and paid', { orderCount: 3, waitingOrders: 0 }, "Hammasi to'langan"],
    ['an API older than this app', { orderCount: 3 }, "Hammasi to'langan"],
  ])('with no unpaid sum says why: %s', async (_, orders, text) => {
    const detail: CustomerDebtDetail = { ...card, debt: 0, ledgerBalance: 0, unpaidOrders: [], ...orders }
    renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': detail }).api, { name: 'customer', id: 1 })

    const hero = (await screen.findByText("To'lanmagan")).closest('.rounded-card') as HTMLElement
    expect(within(hero).getByText("To'lanmagan").nextElementSibling).toHaveTextContent(text)
  })

  it('has no phone row for a customer without a phone, and says a hand-added one orders by phone', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, phone: null, addressName: null, managedByCook: true, orderCount: 0, lastOrderDate: null } })
    renderCook(api, { name: 'customer', id: 1 })

    const contact = await screen.findByRole('list', { name: 'Aloqa' })
    expect(within(contact).queryByText('Telefon')).not.toBeInTheDocument()
    expect(within(contact).queryByText('Manzil')).not.toBeInTheDocument()
    expect(contact).toHaveTextContent("Qo'lda qo'shilgan (Telegramsiz)")
    expect(screen.getByText('Oxirgi buyurtma').previousElementSibling).toHaveTextContent('—') // only the hero has this caption
  })

  it('shows a masked phone (an admin acting as the cook) as plain text, not as a call link', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, phone: '+998 90 *** ** 12' } })
    renderCook(api, { name: 'customer', id: 1 })

    const contact = await screen.findByRole('list', { name: 'Aloqa' })
    expect(contact).toHaveTextContent('+998 90 *** ** 12')
    expect(within(contact).queryByRole('link')).not.toBeInTheDocument()
  })

  it('lists what is unpaid before the payment form', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customer', id: 1 })

    const unpaid = await screen.findByRole('heading', { name: "To'lanmagan buyurtmalar · 2" })
    const payment = screen.getByRole('heading', { name: "To'lov qabul qilish" })
    expect(unpaid.compareDocumentPosition(payment) & Node.DOCUMENT_POSITION_FOLLOWING).toBeTruthy()
  })

  it('records a payment with one request id, kept for a retry after a failure', async () => {
    const user = userEvent.setup()
    let attempt = 0
    const { api, calls } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/payments': () => {
        attempt += 1
        if (attempt === 1) throw new ApiError(500, {})
        return recorded
      },
    })
    renderCook(api, { name: 'customer', id: 1 })

    const amount = await screen.findByLabelText("Summa (so'm)")
    expect(amount).toHaveAttribute('inputmode', 'numeric')
    await user.type(amount, '40000')
    expect(amount).toHaveValue('40 000')
    await user.click(screen.getByRole('radio', { name: 'Karta' }))
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 40 000 so'm" }))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 40 000 so'm" }))

    expect(await screen.findByText("1 ta buyurtma to'landi, 1 tasi qisman")).toBeInTheDocument()
    const posts = calls.filter((call) => call.method === 'POST')
    expect(posts).toHaveLength(2)
    expect(posts[0]!.body).toMatchObject({ amount: 40_000, method: 'card', note: null })
    expect((posts[1]!.body as { clientRequestId: string }).clientRequestId).toBe((posts[0]!.body as { clientRequestId: string }).clientRequestId)
    await waitFor(() => expect(calls.filter((call) => call.path === '/api/cook/customers/1/debt').length).toBeGreaterThan(1))
  })

  it('the next payment on the same card is a new request, also of the same sum: under the first id the server would answer with the first payment', async () => {
    const user = userEvent.setup()
    const [oldest, newest] = card.unpaidOrders
    let stored = card
    const { api, calls } = fakeApi({
      'GET /api/cook/customers/1/debt': () => stored,
      'POST /api/cook/customers/1/payments': () => {
        stored = { ...card, debt: 40_000, ledgerBalance: -40_000, unpaidOrders: [{ ...oldest!, paid: 10_000, remaining: 25_000 }, newest!] }
        return { paymentId: 8, amount: 10_000, method: 'cash', debt: 40_000, allocations: [{ orderId: 11, menuDate: '2026-12-01', amount: 10_000, settles: false, remaining: 25_000 }] } satisfies PaymentRecorded
      },
    })
    renderCook(api, { name: 'customer', id: 1 })
    const ids = () => calls.filter((call) => call.method === 'POST').map((call) => (call.body as { clientRequestId: string }).clientRequestId)

    const amount = await screen.findByLabelText("Summa (so'm)")
    await user.type(amount, '10000')
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 10 000 so'm" }))
    await waitFor(() => expect(amount).toHaveValue(''))
    await user.type(amount, '10000')
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 10 000 so'm" }))

    await waitFor(() => expect(ids()).toHaveLength(2))
    expect(ids()[1]).not.toBe(ids()[0])
  })

  describe('the first try was recorded, its answer was lost and the cook typed another amount (409 payment_already_recorded)', () => {
    const pay = async (user: ReturnType<typeof userEvent.setup>, sum: string) => {
      const amount = await screen.findByLabelText("Summa (so'm)")
      await user.clear(amount)
      await user.type(amount, sum)
      await user.click(screen.getByRole('button', { name: /To'lovni belgilash/ }))
    }
    /** The server after the lost answer: the payment is there, `left` is still unpaid. `unread`: the phone is still offline when the card is read again. */
    const lostAnswer = (amount: number, left: CustomerDebtDetail, { unread = false } = {}) => {
      let stored = card
      let attempt = 0
      let reads = 0
      return fakeApi({
        'GET /api/cook/customers/1/debt': () => {
          reads += 1
          if (unread && reads === 2) throw new NetworkError()
          return stored
        },
        'POST /api/cook/customers/1/payments': () => {
          attempt += 1
          stored = left
          if (attempt === 1) throw new NetworkError()
          if (attempt === 2) throw new ApiError(409, { code: 'payment_already_recorded', amount })
          return recorded
        },
      })
    }

    it('says what is recorded, reloads, empties the amount, and the next payment is a new request', async () => {
      const user = userEvent.setup()
      const { api, calls } = lostAnswer(40_000, {
        ...card, debt: 10_000, ledgerBalance: -10_000,
        unpaidOrders: [{ orderId: 12, menuId: 4, menuDate: '2026-12-02', total: 30_000, paid: 20_000, remaining: 10_000 }],
      })
      renderCook(api, { name: 'customer', id: 1 })

      await pay(user, '40000')
      expect(await screen.findByRole('alert')).toHaveTextContent('Xatolik')
      await pay(user, '45000')

      const alert = await screen.findByText(/allaqachon yozilgan/)
      expect(alert).toHaveTextContent("To'lov allaqachon yozilgan: 40 000 so'm. Mijoz yana to'lagan bo'lsa, yangi summani kiriting")
      // What is left now, not what the screen showed before; and nothing that one more tap would send again.
      expect(screen.getByRole('button', { name: "Hammasi: 10 000 so'm" })).toBeInTheDocument()
      expect(screen.getByLabelText("Summa (so'm)")).toHaveValue('')

      await pay(user, '10000')
      await waitFor(() => expect(screen.queryByText(/allaqachon yozilgan/)).not.toBeInTheDocument())
      const ids = calls.filter((call) => call.method === 'POST').map((call) => (call.body as { clientRequestId: string }).clientRequestId)
      expect(ids).toHaveLength(3)
      expect(ids[1]).toBe(ids[0])
      expect(ids[2]).not.toBe(ids[0])
    })

    it('that payment left nothing unpaid: the card read again shows it, and nothing says that it failed', async () => {
      const user = userEvent.setup()
      const { api } = lostAnswer(50_000, {
        ...card, debt: 0, ledgerBalance: 0, unpaidOrders: [],
        payments: [{ id: 8, amount: 50_000, method: 'cash', note: null, createdAt: '2026-12-09T05:30:00Z' }, ...card.payments],
      })
      renderCook(api, { name: 'customer', id: 1 })

      await pay(user, '50000')

      expect(await screen.findByText("Hammasi to'langan")).toBeInTheDocument()
      expect(within(screen.getByRole('list', { name: "To'lovlar tarixi" })).getByText("50 000 so'm")).toBeInTheDocument()
      expect(screen.queryByLabelText("Summa (so'm)")).not.toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    })

    it('says so also when that payment left nothing unpaid and the card could not be read again before the next try', async () => {
      const user = userEvent.setup()
      const { api } = lostAnswer(50_000, { ...card, debt: 0, ledgerBalance: 0, unpaidOrders: [] }, { unread: true })
      renderCook(api, { name: 'customer', id: 1 })

      await pay(user, '50000')
      await screen.findByRole('alert')
      await pay(user, '45000')

      expect(await screen.findByText(/To'lov allaqachon yozilgan: 50 000 so'm/)).toBeInTheDocument()
      expect(screen.queryByLabelText("Summa (so'm)")).not.toBeInTheDocument()
    })
  })

  describe('cash a courier took and the cook has not confirmed yet', () => {
    const waiting: CustomerDebtDetail = { ...card, pendingCourierCash: 35_000, pendingCourierMenus: [{ menuId: 3, menuDate: '2026-12-01', amount: 35_000 }] }
    const payment = { id: 51, orderId: 11, addressId: 3, customerName: 'Dilnoza', amount: 35_000, status: 'pending' as const, createdAt: '2026-12-01T08:00:00Z' }
    const courierLinks = (payments: CookCourierPayment[]): CookCourierLinks => ({
      addresses: [{ id: 3, kind: 'shared', title: 'IT Park', orders: 1, cash: 35_000, linkId: 7, hidden: false }],
      links: [{
        id: 7, courierName: 'Jasur', state: 'expired', url: null, addressIds: [3], createdAt: '2026-12-01T07:00:00Z', expiresAt: '2026-12-02T07:00:00Z',
        startedAt: null, expected: 35_000, marked: 35_000, pending: 35_000, confirmed: 0, difference: 0, cookMarked: 0, payments,
      }],
    })

    it('is told in the payment form, with the way to where it is confirmed; then the card is up to date', async () => {
      const user = userEvent.setup()
      let stored = waiting
      const { api } = fakeApi({
        'GET /api/cook/customers/1/debt': () => stored,
        'GET /api/cook/menus/3/courier-links': () => courierLinks(stored === waiting ? [payment] : []),
        'GET /api/cook/settings': {},
        'POST /api/cook/courier-payments/51/confirm': () => {
          stored = { ...card, debt: 15_000, ledgerBalance: -15_000, unpaidOrders: [card.unpaidOrders[1]!], pendingCourierCash: 0, pendingCourierMenus: [] }
          return courierLinks([])
        },
      })
      renderCook(api, { name: 'customer', id: 1 }, { staleTime: 5_000 })

      const note = await screen.findByRole('note')
      expect(note).toHaveTextContent("Kuryer bu mijozdan 35 000 so'm naqd olgan, siz hali tasdiqlamagansiz. Shu pulni bu yerda yozmang, kuryer ekranida tasdiqlang")
      // Told, not refused: the form stays as it was.
      expect(screen.getByRole('button', { name: "Hammasi: 50 000 so'm" })).toBeEnabled()

      await user.click(within(note).getByRole('button', { name: 'Kuryer ekrani · 1-dek' }))
      await user.click(await screen.findByRole('button', { name: 'Tasdiqlash: Dilnoza' }))
      await waitFor(() => expect(screen.queryByRole('button', { name: 'Tasdiqlash: Dilnoza' })).not.toBeInTheDocument())
      await user.click(screen.getByRole('button', { name: 'Orqaga' }))

      expect(await screen.findByRole('button', { name: "Hammasi: 15 000 so'm" })).toBeInTheDocument()
      expect(screen.queryByRole('note')).not.toBeInTheDocument()
    })

    it('of two days has a way to each', async () => {
      const both = { ...waiting, pendingCourierCash: 42_000, pendingCourierMenus: [...waiting.pendingCourierMenus!, { menuId: 4, menuDate: '2026-12-02', amount: 7_000 }] }
      renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': both }).api, { name: 'customer', id: 1 })

      const note = await screen.findByRole('note')
      expect(note).toHaveTextContent("42 000 so'm")
      expect(within(note).getAllByRole('button').map((button) => button.textContent)).toEqual(['Kuryer ekrani · 1-dek', 'Kuryer ekrani · 2-dek'])
    })

    it.each([
      ['none', { ...card, pendingCourierCash: 0, pendingCourierMenus: [], pendingReceipts: [] }],
      ['an API older than this app', card],
    ])('says nothing without it: %s', async (_, detail) => {
      renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': detail }).api, { name: 'customer', id: 1 })
      expect(await screen.findByLabelText("Summa (so'm)")).toBeInTheDocument()
      expect(screen.queryByRole('note')).not.toBeInTheDocument()
    })
  })

  describe('a card receipt the cook has not decided on yet', () => {
    const waiting: CustomerDebtDetail = { ...card, pendingReceipts: [{ orderId: 11, menuId: 3, menuDate: '2026-12-01', remaining: 35_000 }] }
    const receipts = (status: 'pending' | 'confirmed'): CookReceipts => ({
      order: {
        id: 11, menuId: 3, customerId: 1, customerName: 'Dilnoza', customerPhone: null, addressId: 3, addressName: 'IT Park',
        address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
        status: 'delivered',
        items: [{ menuItemId: 5, name: 'Plov', qty: 1, unitPrice: 35_000, lineTotal: 35_000 }], subtotal: 35_000, deliveryFee: 0, discount: 0, total: 35_000,
        paymentMethod: 'card', paidStatus: status === 'pending' ? 'unpaid' : 'paid', comment: null, createdAt: '2026-12-01T05:00:00Z', paid: status === 'pending' ? 0 : 35_000,
        receipt: status, fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null,
      },
      receipts: [{
        id: 9, status, amountAtUpload: 35_000, confirmedAmount: status === 'pending' ? null : 35_000, cardLast4: '0007', cardHolder: 'Malika', cardChanged: false,
        amountChanged: false, rejectReason: null, createdAt: '2026-12-01T06:26:00Z', decidedAt: null,
      }],
      attemptsLeft: 4,
      card: null,
    })

    it('is told in the payment form, with the way to where it is decided; then the card is up to date', async () => {
      const user = userEvent.setup()
      let stored = waiting
      const { api } = fakeApi({
        'GET /api/cook/customers/1/debt': () => stored,
        'GET /api/cook/orders/11/receipts': () => receipts('pending'),
        'BLOB /api/cook/orders/11/receipts/9/image': new Blob(['x'], { type: 'image/webp' }),
        'POST /api/cook/orders/11/receipts/9/confirm': () => {
          stored = { ...card, debt: 15_000, ledgerBalance: -15_000, unpaidOrders: [card.unpaidOrders[1]!], pendingReceipts: [] }
          return receipts('confirmed')
        },
      })
      renderCook(api, { name: 'customer', id: 1 }, { staleTime: 5_000 })

      const note = await screen.findByRole('note')
      expect(note).toHaveTextContent('Mijoz chek yuborgan, siz hali tekshirmagansiz. Shu pulni bu yerda yozmang, chek ekranida tasdiqlang')
      // Told, not refused: the form stays as it was.
      expect(screen.getByRole('button', { name: "Hammasi: 50 000 so'm" })).toBeEnabled()

      await user.click(within(note).getByRole('button', { name: "Chek · 1-dek · 35 000 so'm" }))
      await user.click(await screen.findByRole('button', { name: "To'lov qabul qilindi" }))
      await user.click(screen.getByRole('button', { name: 'Ha, pul tushdi' }))
      expect(await screen.findByText("To'langan")).toBeInTheDocument()
      await user.click(screen.getByRole('button', { name: 'Orqaga' }))

      expect(await screen.findByRole('button', { name: "Hammasi: 15 000 so'm" })).toBeInTheDocument()
      expect(screen.queryByRole('note')).not.toBeInTheDocument()
    })

    it('of several orders has a way to each, without a sum where nothing is left to pay', async () => {
      const both = {
        ...waiting,
        pendingReceipts: [
          { orderId: 12, menuId: 4, menuDate: '2026-12-02', remaining: 15_000 },
          { orderId: 13, menuId: 5, menuDate: '2026-12-03', remaining: 0 },
          { orderId: 31, menuId: 9, menuDate: '2026-12-09', remaining: 65_000 },
        ],
      }
      renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': both }).api, { name: 'customer', id: 1 })

      const note = await screen.findByRole('note')
      expect(within(note).getAllByRole('button').map((button) => button.textContent)).toEqual([
        "Chek · 2-dek · 15 000 so'm", 'Chek · 3-dek', "Chek · 9-dek · 65 000 so'm",
      ])
    })

    it("next to a courier's cash: both are told", async () => {
      const both = { ...waiting, pendingCourierCash: 15_000, pendingCourierMenus: [{ menuId: 4, menuDate: '2026-12-02', amount: 15_000 }] }
      renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': both }).api, { name: 'customer', id: 1 })

      const notes = await screen.findAllByRole('note')
      expect(notes).toHaveLength(2)
      expect(notes[0]).toHaveTextContent(/Kuryer bu mijozdan 15 000 so'm naqd olgan/)
      expect(notes[1]).toHaveTextContent(/Mijoz chek yuborgan/)
    })
  })

  it.each(['', 'abc'])('an amount that is none (%j) cannot be sent', async (typed) => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customer', id: 1 })

    await user.type(await screen.findByLabelText("Summa (so'm)"), `${typed}{Enter}`)
    expect(screen.getByLabelText("Summa (so'm)")).toHaveValue('')
    expect(screen.getByRole('button', { name: "To'lovni belgilash" })).toBeDisabled()
    expect(document.body).not.toHaveTextContent('NaN')
    expect(calls.filter((call) => call.method === 'POST')).toEqual([])
  })

  it('reads an amount typed with a thousands separator', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/customers/1/debt': card, 'POST /api/cook/customers/1/payments': recorded })
    renderCook(api, { name: 'customer', id: 1 })

    await user.type(await screen.findByLabelText("Summa (so'm)"), '25.000')
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 25 000 so'm" }))
    await waitFor(() => expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ amount: 25_000 }))
  })

  // The server reads the unpaid sum first and the orders after it: what is written in between is only in the orders.
  it.each([
    ['a payment recorded on another phone', [card.unpaidOrders[1]!], "Hammasi: 15 000 so'm"],
    ['a menu that closed', [...card.unpaidOrders, { orderId: 31, menuId: 9, menuDate: '2026-12-09', total: 65_000, paid: 0, remaining: 65_000 }], "Hammasi: 50 000 so'm"],
  ])('offers no more than the orders owe, and no more than the unpaid sum, when the two differ: %s', async (_, unpaidOrders, all) => {
    renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': { ...card, unpaidOrders } }).api, { name: 'customer', id: 1 })

    expect(await screen.findByRole('button', { name: all })).toBeInTheDocument()
  })

  it('refused because part of it was paid meanwhile: the card shows what is left now', async () => {
    const user = userEvent.setup()
    let stored = card
    const { api } = fakeApi({
      'GET /api/cook/customers/1/debt': () => stored,
      'POST /api/cook/customers/1/payments': () => {
        stored = { ...card, debt: 15_000, ledgerBalance: -15_000, unpaidOrders: [card.unpaidOrders[1]!] }
        throw new ApiError(409, { code: 'payment_exceeds_debt', maxAmount: 15_000 })
      },
    })
    renderCook(api, { name: 'customer', id: 1 })

    await user.click(await screen.findByRole('button', { name: "Hammasi: 50 000 so'm" }))
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 50 000 so'm" }))

    expect(await screen.findByText(/Ko'pi bilan 15 000 so'm/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Hammasi: 15 000 so'm" })).toBeInTheDocument()
  })

  it('explains a payment over the unpaid sum', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/customers/1/debt': card,
      'POST /api/cook/customers/1/payments': () => {
        throw new ApiError(409, { code: 'payment_exceeds_debt', maxAmount: 50_000 })
      },
    })
    renderCook(api, { name: 'customer', id: 1 })
    await user.type(await screen.findByLabelText("Summa (so'm)"), '60000')
    await user.click(screen.getByRole('button', { name: "To'lovni belgilash — 60 000 so'm" }))

    expect(await screen.findByRole('alert')).toHaveTextContent("To'lov to'lanmagan summadan ko'p bo'lib qoldi")
    expect(screen.getByRole('alert')).toHaveTextContent("Ko'pi bilan 50 000 so'm")
  })

  it('has no credit limit, statement or weekly reminder (owner, 2026-12-07: no credit)', async () => {
    const { api } = fakeApi({ 'GET /api/cook/customers/1/debt': card })
    renderCook(api, { name: 'customer', id: 1 })

    expect(await screen.findByText("50 000 so'm")).toBeInTheDocument()
    expect(screen.queryByText(/limit/i)).not.toBeInTheDocument()
    expect(screen.queryByText(/Hisob-kitob/)).not.toBeInTheDocument()
    expect(screen.queryByText(/eslatma/i)).not.toBeInTheDocument()
  })

  it('names the sum in Russian as unpaid, not as a debt', async () => {
    setLanguage('ru')
    try {
      renderCook(fakeApi({ 'GET /api/cook/customers/1/debt': card }).api, { name: 'customer', id: 1 })
      expect(await screen.findByText('Не оплачено')).toBeInTheDocument()
      expect(screen.getByRole('heading', { name: 'Неоплаченные заказы · 2' })).toBeInTheDocument()
    } finally {
      setLanguage(null)
    }
  })
})
