import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { customerMenu, customerOrder, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { parseLaunch } from './launch.ts'

// 21-qadam: the cart a customer filled on the cook's site, taken over by the Mini App.

const token = 'site-cart_site-cart_01'
const notFound = () => {
  throw new ApiError(404, {})
}

function server(lines: { menuItemId: number; qty: number }[], more: Record<string, unknown> = {}) {
  return fakeApi({
    'GET /api/customer/me': me(),
    [`GET /api/customer/web-carts/${token}`]: { menuId: 5, lines },
    'GET /api/customer/menus/available': menuDays(),
    'GET /api/customer/menus/5': customerMenu(),
    'GET /api/customer/addresses': [itPark],
    'POST /api/customer/menus/5/orders': { order: customerOrder() },
    'GET /api/customer/orders/40': customerOrder(),
    ...more,
  })
}
const open = (api: ReturnType<typeof server>['api'], options?: { preview?: boolean }) => renderCustomer(api, { menuId: null, webCart: token }, options)

describe("the site's cart in the Mini App", () => {
  it('opens as the cart, at the prices of the menu now, and the order names it', async () => {
    const user = userEvent.setup()
    const { api, calls } = server([{ menuItemId: 11, qty: 2 }, { menuItemId: 12, qty: 1 }])
    open(api)

    expect(await screen.findByText("30 000 so'm × 2")).toBeInTheDocument()
    expect(screen.getByText("12 000 so'm × 1")).toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: /^Tasdiqlash/ }))

    await screen.findByText('Buyurtmangiz qabul qilindi')
    const order = calls.find((call) => call.method === 'POST')!
    expect(order.body).toMatchObject({ webCart: token, items: [{ menuItemId: 11, qty: 2 }, { menuItemId: 12, qty: 1 }] })
  })

  it('goes back to the menu with the same quantities, and the order still names the cart after a change', async () => {
    const user = userEvent.setup()
    const { api, calls } = server([{ menuItemId: 11, qty: 2 }])
    open(api)

    await user.click(await screen.findByRole('button', { name: "Taomlarni o'zgartirish" }))
    expect(await screen.findByLabelText('Plov soni')).toHaveTextContent('2')
    await user.click(screen.getByRole('button', { name: "Salat: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /^Buyurtma berish/ }))
    await user.click(await screen.findByRole('button', { name: /^Tasdiqlash/ }))

    await screen.findByText('Buyurtmangiz qabul qilindi')
    expect(calls.find((call) => call.method === 'POST')!.body).toMatchObject({ webCart: token, items: [{ menuItemId: 11, qty: 2 }, { menuItemId: 12, qty: 1 }] })
  })

  it('keeps what is left and says that some dishes ran out', async () => {
    const { api } = server([{ menuItemId: 11, qty: 5 }, { menuItemId: 99, qty: 1 }])
    open(api)

    expect(await screen.findByText("Ba'zi taomlar tugadi: savatda hozir bor miqdor qoldi.")).toBeInTheDocument()
    expect(screen.getByLabelText('Plov soni')).toHaveTextContent('3')
    expect(screen.getByRole('button', { name: "Buyurtma berish — 90 000 so'm" })).toBeInTheDocument()
  })

  it('says so when nothing of the cart is left', async () => {
    const plov = customerMenu().items[0]!
    const { api } = server([{ menuItemId: 11, qty: 1 }], { 'GET /api/customer/menus/5': customerMenu({ items: [{ ...plov, remaining: 0, soldOut: true }, customerMenu().items[1]!] }) })
    open(api)

    expect(await screen.findByText('Savatdagi taomlar tugadi. Menyudan boshqasini tanlang.')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /^Buyurtma berish/ })).not.toBeInTheDocument()
  })

  it('a closed day: says which one, and shows the first open day', async () => {
    const closed = { status: 'closed', acceptingOrders: false } as const
    const { api } = server([{ menuItemId: 11, qty: 1 }], {
      'GET /api/customer/menus/5': customerMenu(closed),
      'GET /api/customer/menus/6': customerMenu({ id: 6, date: '2026-12-06' }),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', ...closed }), menuDay({ id: 6, date: '2026-12-06' })]),
    })
    open(api)

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    expect(await screen.findByText('5-dekabr uchun qabul yopildi. Quyida ochiq kunning menyusi.')).toBeInTheDocument()
    expect(screen.queryByLabelText('Plov soni')).not.toBeInTheDocument()
  })

  it('a closed day and no open one: its own menu, closed', async () => {
    const closed = { status: 'closed', acceptingOrders: false } as const
    const { api } = server([{ menuItemId: 11, qty: 1 }], {
      'GET /api/customer/menus/5': customerMenu(closed),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', ...closed })]),
    })
    open(api)

    expect(await screen.findByText("Qabul yopildi: menyuni faqat ko'rish mumkin")).toBeInTheDocument()
  })

  it('an order for that menu stays as it is, and opens to be changed', async () => {
    const { api, calls } = server([{ menuItemId: 12, qty: 4 }], { 'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }) })
    open(api)

    expect(await screen.findByText("Bu menyuga buyurtmangiz bor — uni o'zgartirishingiz mumkin")).toBeInTheDocument()
    expect(await screen.findByLabelText('Plov soni')).toHaveTextContent('2')
    expect(screen.queryByLabelText('Salat soni')).not.toBeInTheDocument()
    expect(calls.every((call) => call.method === 'GET')).toBe(true)
  })

  it('a cart too old, or of nobody: the ordinary menu, with a word about it', async () => {
    const { api } = server([], { [`GET /api/customer/web-carts/${token}`]: notFound })
    open(api)

    expect(await screen.findByText('Savat eskirgan. Taomlarni menyudan qaytadan tanlang.')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
  })

  it('a menu the cook took back: the menu screen says it, with a day to go to', async () => {
    const { api } = server([{ menuItemId: 11, qty: 1 }], { 'GET /api/customer/menus/5': notFound })
    open(api)
    expect(await screen.findByText("Bu menyu endi yo'q")).toBeInTheDocument()
  })

  it('takes the place of an unsent cart, and a reload does not undo what was changed since', async () => {
    const user = userEvent.setup()
    window.sessionStorage.setItem('preppa.cart.42.5', JSON.stringify({ lines: { 12: 7 }, comment: '', paymentMethod: 'cash', clientRequestId: null, editingOrderId: null, original: {}, addressId: null }))
    const { api, calls } = server([{ menuItemId: 11, qty: 2 }])
    const first = open(api)

    await user.click(await screen.findByRole('button', { name: "Taomlarni o'zgartirish" }))
    expect(screen.queryByLabelText('Salat soni')).not.toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: "Plov: bittaga kamaytirish" }))
    first.unmount()

    renderCustomer(api, parseLaunch('?b=42', `w_${token}`, 42))
    expect(await screen.findByLabelText('Plov soni')).toHaveTextContent('1')
    expect(calls.filter((call) => call.path.includes('web-carts'))).toHaveLength(1)
  })

  it('a failed read can be tried again', async () => {
    const user = userEvent.setup()
    let down = true
    const { api } = server([], {
      [`GET /api/customer/web-carts/${token}`]: () => {
        if (down) throw new ApiError(500, {})
        return { menuId: 5, lines: [{ menuItemId: 11, qty: 1 }] }
      },
    })
    open(api)

    const retry = await screen.findByRole('button', { name: 'Qaytadan urinish' })
    down = false
    await user.click(retry)
    expect(await screen.findByText("30 000 so'm × 1")).toBeInTheDocument()
  })

  it("the cook's look at their own Mini App leaves the cart alone", async () => {
    const { api, calls } = server([{ menuItemId: 11, qty: 1 }])
    open(api, { preview: true })
    expect(await screen.findByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
    expect(calls.some((call) => call.path.includes('web-carts'))).toBe(false)
  })
})
