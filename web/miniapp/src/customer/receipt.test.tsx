import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerOrder, CustomerReceipt } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const card = { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' }
const receipt = (overrides: Partial<CustomerReceipt> = {}): CustomerReceipt => ({
  id: 3, status: 'pending', amountAtUpload: 65000, cardLast4: '0007', cardHolder: 'Malika Karimova', rejectReason: null,
  createdAt: '2026-12-05T06:26:00Z', decidedAt: null, ...overrides,
})
const cardOrder = (overrides: Partial<CustomerOrder> = {}) => customerOrder({ paymentMethod: 'card', receipts: [], receiptAttemptsLeft: 5, ...overrides })
const photo = () => new File(['receipt'], 'chek.jpg', { type: 'image/jpeg' })

function routes(order: CustomerOrder, extra: Record<string, unknown> = {}) {
  return {
    'GET /api/customer/me': me({ cook: { ...me().cook, card } }),
    'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
    'GET /api/customer/orders/40': order,
    ...extra,
  }
}

async function openOrder(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Buyurtmamni ko'rish" }))
  return screen.findByRole('region', { name: 'Chek rasmi' })
}

/** A cancelled order is opened from the history: no menu names it. */
async function openCancelled(user: ReturnType<typeof userEvent.setup>, order: CustomerOrder, extra: Record<string, unknown> = {}) {
  const history = { 'GET /api/customer/orders?limit=20': { orders: [order], nextBefore: null }, 'GET /api/customer/balance': { debt: 0, card } }
  renderCustomer(fakeApi(routes(order, { ...history, ...extra })).api, { page: 'orders' })
  await user.click(await screen.findByRole('button', { name: /^05\.12\.2026/ }))
  return screen.findByRole('region', { name: 'Chek rasmi' })
}

describe('card receipt (customer)', () => {
  let made = 0
  beforeEach(() => {
    made = 0
    URL.createObjectURL = vi.fn(() => `blob:${++made}`)
    URL.revokeObjectURL = vi.fn()
  })
  afterEach(() => vi.restoreAllMocks())

  it('a card order shows where to transfer and asks for the receipt; a cash order has no receipt section', async () => {
    const user = userEvent.setup()
    renderCustomer(fakeApi(routes(cardOrder())).api)

    const section = await openOrder(user)
    expect(screen.getByText('8600 0000 0000 0007')).toBeInTheDocument()
    expect(within(section).getByText(/chek rasmini yuboring/)).toBeInTheDocument()
    expect(within(section).getByRole('button', { name: 'Suratga olish' })).toBeInTheDocument()
    expect(within(section).getByRole('button', { name: 'Galereyadan' })).toBeInTheDocument()
    expect(within(section).getByLabelText('Suratga olish')).toHaveAttribute('capture', 'environment')
  })

  it('no receipt section for a cash order', async () => {
    const user = userEvent.setup()
    renderCustomer(fakeApi(routes(customerOrder())).api)
    await user.click(await screen.findByRole('button', { name: "Buyurtmamni ko'rish" }))
    await screen.findByText("To'lov: Naqd")
    expect(screen.queryByRole('region', { name: 'Chek rasmi' })).not.toBeInTheDocument()
  })

  it('picks, replaces, removes and sends a photo as multipart with one request id; a second tap sends nothing more', async () => {
    const user = userEvent.setup()
    let answer!: (value: CustomerReceipt) => void
    const { api, calls } = fakeApi(
      routes(cardOrder(), {
        'FORM /api/customer/orders/40/receipts': () => new Promise<CustomerReceipt>((resolve) => (answer = resolve)),
      }),
    )
    renderCustomer(api)
    const section = await openOrder(user)

    await user.upload(within(section).getByLabelText('Galereyadan'), photo())
    expect(within(section).getByRole('img', { name: 'Tanlangan chek rasmi' })).toHaveAttribute('src', 'blob:1')
    await user.click(within(section).getByRole('button', { name: "O'chirish" }))
    expect(within(section).queryByRole('img')).not.toBeInTheDocument()
    expect(URL.revokeObjectURL).toHaveBeenCalledWith('blob:1')

    await user.upload(within(section).getByLabelText('Suratga olish'), photo())
    await user.upload(within(section).getByLabelText('Galereyadan'), new File(['other'], 'chek2.png', { type: 'image/png' }))
    expect(within(section).getByRole('img', { name: 'Tanlangan chek rasmi' })).toHaveAttribute('src', 'blob:3')

    const sendButton = within(section).getByRole('button', { name: 'Chekni yuborish' })
    await user.click(sendButton)
    await user.click(sendButton)
    const sent = calls.filter((call) => call.method === 'FORM')
    expect(sent).toHaveLength(1)
    expect(sent[0].path).toBe('/api/customer/orders/40/receipts')
    const form = sent[0].body as FormData
    expect((form.get('file') as File).name).toBe('chek2.png')
    expect(form.get('clientRequestId')).toMatch(/^[0-9a-f-]{36}$/)
    answer(receipt())
    await waitFor(() => expect(calls.filter((call) => call.path === '/api/customer/orders/40').length).toBeGreaterThan(1))
  })

  it('a retry after a lost answer repeats the same request id', async () => {
    const user = userEvent.setup()
    let attempt = 0
    const { api, calls } = fakeApi(
      routes(cardOrder(), {
        'FORM /api/customer/orders/40/receipts': () => {
          attempt += 1
          if (attempt === 1) throw new NetworkError()
          return receipt()
        },
      }),
    )
    renderCustomer(api)
    const section = await openOrder(user)

    await user.upload(within(section).getByLabelText('Galereyadan'), photo())
    await user.click(within(section).getByRole('button', { name: 'Chekni yuborish' }))
    await user.click(await within(section).findByRole('button', { name: 'Qaytadan urinish' }))
    const ids = calls.filter((call) => call.method === 'FORM').map((call) => (call.body as FormData).get('clientRequestId'))
    expect(ids).toHaveLength(2)
    expect(ids[0]).toBe(ids[1])
  })

  it('says why a receipt was refused by the server', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi(
      routes(cardOrder(), {
        'FORM /api/customer/orders/40/receipts': () => {
          throw new ApiError(409, { code: 'receipt_exists' })
        },
      }),
    )
    renderCustomer(api)
    const section = await openOrder(user)
    await user.upload(within(section).getByLabelText('Galereyadan'), photo())
    await user.click(within(section).getByRole('button', { name: 'Chekni yuborish' }))
    expect(await within(section).findByRole('alert')).toHaveTextContent('Chek allaqachon yuborilgan')
  })

  it('waiting for the cook: the sent image, no more uploads', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi(routes(cardOrder({ receipts: [receipt()], receiptAttemptsLeft: 4 }), { 'BLOB /api/customer/orders/40/receipts/3/image': new Blob(['x']) }))
    renderCustomer(api)
    const section = await openOrder(user)

    expect(within(section).getByText('Tasdiq kutilmoqda')).toBeInTheDocument()
    expect(within(section).getByText('Chek yuborildi. Oshpaz tasdiqlashini kutyapti.')).toBeInTheDocument()
    expect(await within(section).findByRole('img', { name: 'Chek rasmi' })).toHaveAttribute('src', 'blob:1')
    expect(within(section).queryByRole('button', { name: 'Galereyadan' })).not.toBeInTheDocument()
    // The card it was sent for, not the cook's current one (which may have changed since).
    expect(within(section).getByText(/Chek shu kartaga o'tkazma uchun yuborilgan: •••• 0007/)).toHaveTextContent('Malika Karimova')
    expect(screen.queryByText('8600 0000 0000 0007')).not.toBeInTheDocument()
  })

  it('turned down by the system (order cancelled, or no longer card): says so, not "the cook rejected"', async () => {
    const user = userEvent.setup()
    const turnedDown = cardOrder({ status: 'cancelled', editable: false, receipts: [receipt({ status: 'rejected', rejectedBySystem: true })], receiptAttemptsLeft: 4 })
    const section = await openCancelled(user, turnedDown, { 'BLOB /api/customer/orders/40/receipts/3/image': new Blob(['x']) })
    expect(within(section).getByRole('alert')).toHaveTextContent("chek ko'rib chiqilmadi")
    expect(within(section).queryByText(/To'g'ri chekni qayta yuboring/)).not.toBeInTheDocument()
  })

  it('accepted: "To\'lov qabul qilindi", the card block is gone', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi(
      routes(cardOrder({ paidStatus: 'paid', receipts: [receipt({ status: 'confirmed' })], receiptAttemptsLeft: 4 }), {
        'BLOB /api/customer/orders/40/receipts/3/image': new Blob(['x']),
      }),
    )
    renderCustomer(api)
    const section = await openOrder(user)
    expect(within(section).getByText("To'lov qabul qilindi")).toBeInTheDocument()
    expect(screen.queryByText('8600 0000 0000 0007')).not.toBeInTheDocument()
  })

  it('turned down: the reason, the dimmed image, a new upload, the attempts left and the history', async () => {
    const user = userEvent.setup()
    const order = cardOrder({
      receipts: [receipt({ id: 4, status: 'rejected', rejectReason: 'Summa mos emas' }), receipt({ id: 3, status: 'rejected', rejectReason: 'Xira' })],
      receiptAttemptsLeft: 3,
    })
    const { api } = fakeApi(routes(order, { 'BLOB /api/customer/orders/40/receipts/4/image': new Blob(['x']) }))
    renderCustomer(api)
    const section = await openOrder(user)

    expect(within(section).getByRole('alert')).toHaveTextContent('Chek rad etildi: Summa mos emas')
    expect(within(section).getByText('Qayta yuborish kerak')).toBeInTheDocument()
    expect(await within(section).findByRole('img', { name: 'Chek rasmi' })).toHaveClass('opacity-60')
    expect(within(section).getByRole('button', { name: 'Galereyadan' })).toBeInTheDocument()
    expect(within(section).getByText('Yana 3 marta yuborish mumkin')).toBeInTheDocument()
    expect(within(section).getByText('Oldingi cheklar')).toBeInTheDocument()
    expect(within(section).getByText('Chek rad etildi: Xira')).toBeInTheDocument()
  })

  it('no attempts left: no upload, a note to write to the cook', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi(
      routes(cardOrder({ receipts: [receipt({ status: 'rejected' })], receiptAttemptsLeft: 0 }), { 'BLOB /api/customer/orders/40/receipts/3/image': new Blob(['x']) }),
    )
    renderCustomer(api)
    const section = await openOrder(user)
    expect(within(section).getByText(/imkoniyati tugadi/)).toBeInTheDocument()
    expect(within(section).queryByRole('button', { name: 'Galereyadan' })).not.toBeInTheDocument()
  })

  it('a deleted image (past 90 days) says so', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi(
      routes(cardOrder({ receipts: [receipt({ status: 'confirmed' })] }), {
        'BLOB /api/customer/orders/40/receipts/3/image': () => {
          throw new ApiError(404, {})
        },
      }),
    )
    renderCustomer(api)
    const section = await openOrder(user)
    expect(await within(section).findByText("Rasm o'chirilgan")).toBeInTheDocument()
  })

  it('no card to transfer to and no upload on a cancelled order', async () => {
    const user = userEvent.setup()
    const section = await openCancelled(user, cardOrder({ status: 'cancelled', editable: false }))
    expect(screen.queryByText('8600 0000 0000 0007')).not.toBeInTheDocument()
    expect(within(section).queryByRole('button', { name: 'Galereyadan' })).not.toBeInTheDocument()
  })

  it("the cook's customer view sends no receipt", async () => {
    const user = userEvent.setup()
    renderCustomer(fakeApi(routes(cardOrder())).api, {}, { preview: true })
    const section = await openOrder(user)
    expect(within(section).queryByRole('button', { name: 'Galereyadan' })).not.toBeInTheDocument()
    expect(within(section).queryByLabelText('Galereyadan')).not.toBeInTheDocument()
  })

  it('makes a big camera photo small on the phone and sends the small JPEG (a 12 MB photo is no longer refused)', async () => {
    vi.stubGlobal('createImageBitmap', vi.fn(async () => ({ width: 4032, height: 3024, close: vi.fn() })))
    vi.spyOn(HTMLCanvasElement.prototype, 'getContext').mockReturnValue({ fillRect: vi.fn(), drawImage: vi.fn() } as unknown as CanvasRenderingContext2D)
    vi.spyOn(HTMLCanvasElement.prototype, 'toBlob').mockImplementation((callback, type) => callback(new Blob([new Uint8Array(350_000)], { type })))
    try {
      const user = userEvent.setup()
      const { api, calls } = fakeApi(routes(cardOrder(), { 'FORM /api/customer/orders/40/receipts': receipt() }))
      renderCustomer(api)
      const section = await openOrder(user)

      const big = new File([new Uint8Array(12 * 1024 * 1024)], 'IMG_0042.jpg', { type: 'image/jpeg' })
      await user.upload(within(section).getByLabelText('Suratga olish'), big)
      expect(await within(section).findByRole('img', { name: 'Tanlangan chek rasmi' })).toBeInTheDocument()
      expect(within(section).queryByRole('alert')).not.toBeInTheDocument()
      await user.click(within(section).getByRole('button', { name: 'Chekni yuborish' }))

      const sent = (calls.find((call) => call.method === 'FORM')!.body as FormData).get('file') as File
      expect([sent.type, sent.size, sent.name]).toEqual(['image/jpeg', 350_000, 'IMG_0042.jpg'])
    } finally {
      vi.unstubAllGlobals()
    }
  })

  // Only where the phone cannot shrink it (jsdom has no createImageBitmap): the original goes, and the server's limit holds.
  it('a photo over 10 MB is refused before any upload', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(routes(cardOrder()))
    renderCustomer(api)
    const section = await openOrder(user)
    const big = new File([new Uint8Array(10 * 1024 * 1024 + 1)], 'katta.jpg', { type: 'image/jpeg' })
    await user.upload(within(section).getByLabelText('Galereyadan'), big)
    expect(within(section).getByRole('alert')).toHaveTextContent('Rasm 10 MB dan katta')
    expect(within(section).queryByRole('img')).not.toBeInTheDocument()
    expect(calls.some((call) => call.method === 'FORM')).toBe(false)
  })

  it('a receipt waiting for the cook is read again until decided', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    try {
      const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
      let order = cardOrder({ receipts: [receipt()], receiptAttemptsLeft: 4 })
      const { api } = fakeApi(routes(order, { 'GET /api/customer/orders/40': () => order, 'BLOB /api/customer/orders/40/receipts/3/image': new Blob(['x']) }))
      renderCustomer(api)
      const section = await openOrder(user)
      expect(within(section).getByText('Tasdiq kutilmoqda')).toBeInTheDocument()
      order = cardOrder({ paidStatus: 'paid', receipts: [receipt({ status: 'confirmed' })], receiptAttemptsLeft: 4 })
      await vi.advanceTimersByTimeAsync(15_000)
      expect(await within(section).findByText("To'lov qabul qilindi")).toBeInTheDocument()
    } finally {
      vi.useRealTimers()
    }
  })
})
