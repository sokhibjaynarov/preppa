import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'
import { NetworkError } from '../api/client.ts'
import type { CustomerAddress } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, deliveryTerms, groupRef, home, itPark, me } from '../test/customerFixtures.ts'
import { customerKeys } from './queries.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

async function toCart(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

describe('the deadline passes while the cart is open', () => {
  it('says that the menu is closed: the button does not just go away', async () => {
    const user = userEvent.setup()
    let menu = customerMenu()
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': () => menu, 'GET /api/customer/addresses': [itPark] })
    const { client } = renderCustomer(api)
    await toCart(user)
    expect(await screen.findByRole('button', { name: /Tasdiqlash/ })).toBeInTheDocument()
    expect(screen.getByText(/Qabul 11:00 gacha/)).toBeInTheDocument()

    menu = customerMenu({ acceptingOrders: false, status: 'closed' })
    await act(() => client.refetchQueries({ queryKey: customerKeys.menu(5) }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Bu menyuga qabul yopilgan')
    expect(screen.getByText(/Qabul yopildi/)).toBeInTheDocument()
    expect(screen.queryByText(/Qabul 11:00 gacha/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Tasdiqlash/ })).not.toBeInTheDocument()
  })
})

describe('cart address (SPEC "Manzillar va xarita")', () => {
  it('pre-selects the default address; another one can be chosen for this order and is sent with it', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, home],
      'POST /api/customer/menus/5/orders': { order: customerOrder({ addressId: 30, addressName: 'Uy' }) },
      'GET /api/customer/orders/40': customerOrder({ addressId: 30, addressName: 'Uy' }),
    })
    renderCustomer(api, { groupRef })

    await toCart(user)
    expect(screen.getByText('IT Park, 3-qavat')).toBeInTheDocument()
    expect(screen.getByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^Uy, 4/ }))

    expect(screen.getByText('Uy, 4-qavat')).toBeInTheDocument()
    // Step 19: the cook's terms are the same for every address (fixed 5 000 here), no per-address fee or bonus.
    expect(screen.getByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()
    expect(screen.queryByRole('progressbar')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 35 000 so'm" }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ addressId: 30, group: groupRef })
    expect(calls.some((call) => call.method === 'PATCH')).toBe(false) // the default stays
  })

  it('offers a new address from the cart', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: "Yangi manzil qo'shish" }))

    expect(await screen.findByRole('heading', { name: 'Yangi manzil' })).toBeInTheDocument()
    expect(screen.getByLabelText('Nomi (masalan, Uy yoki Ish)')).toBeInTheDocument()
  })

  it('by distance, a new address changes the km and the fee', async () => {
    const user = userEvent.setup()
    const terms = deliveryTerms({ mode: 'distance', fixedFee: 0, baseFee: 10000, perKmFee: 2000 })
    const { api } = fakeApi({
      'GET /api/customer/me': me({ cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', delivery: terms }, profile: { id: 9, address: { ...itPark, distanceKm: 1.5 }, canMessage: true, remindersEnabled: false } }),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [{ ...itPark, distanceKm: 1.5 }, { ...home, distanceKm: 4 }],
    })
    renderCustomer(api, { groupRef })

    await toCart(user)
    expect(screen.getByText("Yetkazish: 1,5 km · 13 000 so'm")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /^Uy, 4-qavat/ }))
    expect(screen.getByText("Yetkazish: 4,0 km · 18 000 so'm")).toBeInTheDocument()
  })

  it('lists the addresses as rows: name in bold, the address text below', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, home],
    })
    renderCustomer(api, { groupRef })

    await toCart(user)
    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    const row = await screen.findByRole('button', { name: /^Uy, 4-qavat/ })

    const title = within(row).getByText('Uy, 4-qavat')
    expect(title.tagName).toBe('B')
    const text = within(row).getByText("Navoiy ko'chasi 12")
    expect(text.tagName).not.toBe('B')
    expect(title.contains(text)).toBe(false) // the text is its own line, not run into the title
    // No fee per address any more (step 19); the km show only when the terms use distance.
    expect(within(row).queryByText(/so'm/)).not.toBeInTheDocument()
    expect(row).toHaveAttribute('aria-pressed', 'false')
  })
})

/** A cart left with one Plov and "Uy" (30) chosen for it, not the default IT Park (3). */
function cartTo(addressId: number | null, overrides: Record<string, unknown> = {}) {
  sessionStorage.setItem(
    'preppa.cart.42.5',
    JSON.stringify({ lines: { 11: 1 }, comment: '', paymentMethod: 'cash', clientRequestId: null, editingOrderId: null, original: {}, addressId, ...overrides }),
  )
}

async function openCart(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: /Buyurtma berish/ }))
  await screen.findByRole('heading', { name: 'Savat' })
}

/** A held answer: `resolve` gives it. */
function held<T>() {
  let resolve!: (value: T) => void
  const promise = new Promise<T>((done) => (resolve = done))
  return { promise, resolve }
}

describe("the cart's address is the one the order goes to", () => {
  beforeEach(() => window.sessionStorage.clear())

  it("an address saved from the cart becomes this order's; the default stays", async () => {
    const user = userEvent.setup()
    let list: CustomerAddress[] | Promise<CustomerAddress[]> = [itPark]
    const readAgain = held<CustomerAddress[]>()
    const work: CustomerAddress = { ...home, id: 31, name: 'Ish', floor: null }
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': () => list,
      'GET /api/customer/location-request': { status: 'received', expiresAt: '2099-01-01T00:00:00Z', lat: 41.2875, lng: 69.2041 },
      'POST /api/customer/addresses': () => {
        list = readAgain.promise
        return work
      },
      'POST /api/customer/menus/5/orders': { order: customerOrder({ addressId: 31, addressName: 'Ish' }) },
      'GET /api/customer/orders/40': customerOrder({ addressId: 31, addressName: 'Ish' }),
    })
    renderCustomer(api)

    await toCart(user)
    await user.click(screen.getByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: "Yangi manzil qo'shish" }))
    await user.type(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)'), 'Ish')
    await screen.findByText('Joylashuv olindi ✓')
    await user.click(screen.getByRole('button', { name: 'Manzilni saqlash' }))

    // At once, before the list is read again: never the old default in between, and the order need not wait.
    expect(await screen.findByRole('heading', { name: 'Savat' })).toBeInTheDocument()
    expect(screen.getByText('Ish')).toBeInTheDocument()
    expect(screen.queryByText('IT Park, 3-qavat')).not.toBeInTheDocument()

    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
    await screen.findByText('Buyurtmangiz qabul qilindi')
    expect(calls.find((call) => call.path === '/api/customer/menus/5/orders')?.body).toMatchObject({ addressId: 31 })
    expect(calls.some((call) => call.method === 'PATCH')).toBe(false)
  })

  it('while the list loads, the chosen address is not replaced by the default and nothing can be sent', async () => {
    const user = userEvent.setup()
    cartTo(30)
    const list = held<CustomerAddress[]>()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': () => list.promise,
      'POST /api/customer/menus/5/orders': { order: customerOrder({ addressId: 30, addressName: 'Uy' }) },
      'GET /api/customer/orders/40': customerOrder({ addressId: 30, addressName: 'Uy' }),
    })
    renderCustomer(api)

    await openCart(user)
    expect(screen.queryByText('IT Park, 3-qavat')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Tasdiqlash/ })).not.toBeInTheDocument()
    // The fee depends on the address: no total without it.
    expect(screen.queryByText(/^Jami/)).not.toBeInTheDocument()

    list.resolve([itPark, home])
    expect(await screen.findByText('Uy, 4-qavat')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Tasdiqlash — 35 000 so'm" }))
    await screen.findByText('Buyurtmangiz qabul qilindi')
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ addressId: 30 })
  })

  it.each([
    ['a chosen address', 30],
    ['the default address', null],
  ])('a failed list blocks the order to %s and offers a retry', async (_, addressId) => {
    const user = userEvent.setup()
    cartTo(addressId)
    let online = false
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': () => {
        if (!online) throw new NetworkError()
        return [itPark, home]
      },
    })
    renderCustomer(api)

    await openCart(user)
    expect(await screen.findByRole('alert')).toHaveTextContent("Server bilan aloqa yo'q")
    expect(screen.queryByRole('button', { name: /Tasdiqlash/ })).not.toBeInTheDocument()

    online = true
    await user.click(within(screen.getByRole('alert')).getByRole('button', { name: 'Qaytadan urinish' }))
    expect(await screen.findByRole('button', { name: /Tasdiqlash/ })).toBeInTheDocument()
    expect(screen.getByText(addressId === 30 ? 'Uy, 4-qavat' : 'IT Park, 3-qavat')).toBeInTheDocument()
  })

  it('a pickup order needs no address list', async () => {
    const user = userEvent.setup()
    cartTo(null, { pickup: true })
    const pickup = { text: 'Amir Temur 12', landmark: null, note: null, point: null }
    const { api } = fakeApi({
      'GET /api/customer/me': me({ cook: { ...me().cook, delivery: deliveryTerms({ pickup }) } }),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': () => {
        throw new NetworkError()
      },
    })
    renderCustomer(api)

    await openCart(user)
    expect(await screen.findByRole('button', { name: "Tasdiqlash — 30 000 so'm" })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('a chosen address that is gone is said, and another one must be picked', async () => {
    const user = userEvent.setup()
    cartTo(99)
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark, home],
    })
    renderCustomer(api)

    await openCart(user)
    expect(await screen.findByRole('alert')).toHaveTextContent('Bu manzil topilmadi. Manzilni qaytadan tanlang')
    expect(screen.queryByRole('button', { name: /Tasdiqlash/ })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: /^IT Park/ }))
    expect(await screen.findByRole('button', { name: /Tasdiqlash/ })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})

describe('cart card transfer (step 16)', () => {
  const card = { number: '8600000000000007', holder: 'Malika Karimova', bank: 'Uzcard' }
  const withCard = () => me({ cook: { ...me().cook, card } })

  it('shows the whole card with a copy button only while "Karta" is chosen', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/customer/me': withCard(), 'GET /api/customer/menus/5': customerMenu(), 'GET /api/customer/addresses': [itPark] })
    renderCustomer(api)

    await toCart(user)
    expect(screen.queryByText('Oshpaz kartasi')).not.toBeInTheDocument()
    await user.click(screen.getByRole('radio', { name: 'Karta' }))
    expect(screen.getByText('Oshpaz kartasi')).toBeInTheDocument()
    expect(screen.getByText('8600 0000 0000 0007')).toBeInTheDocument()
    expect(screen.getByText('Uzcard').closest('p')).toHaveTextContent('Malika Karimova · Uzcard')
    expect(screen.getByRole('button', { name: 'Raqamni nusxalash' })).toBeInTheDocument()
    expect(screen.getByText(/Shu summani oshpaz kartasiga o'tkazing/)).toBeInTheDocument()
    await user.click(screen.getByRole('radio', { name: 'Naqd' }))
    expect(screen.queryByText('8600 0000 0000 0007')).not.toBeInTheDocument()
  })

  it('offers no "Karta" when the cook set no card, and a card left in the cart becomes cash', async () => {
    const user = userEvent.setup()
    // A cart kept from before the cook removed their card.
    sessionStorage.setItem('preppa.cart.42.5', JSON.stringify({ lines: { 11: 1 }, comment: '', paymentMethod: 'card', clientRequestId: null, editingOrderId: null, original: {}, addressId: null }))
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': { order: customerOrder() },
      'GET /api/customer/orders/40': customerOrder(),
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('heading', { name: 'Savat' })
    const payment = screen.getByRole('radiogroup', { name: "To'lov" })
    expect(within(payment).queryByRole('radio', { name: 'Karta' })).not.toBeInTheDocument()
    expect(within(payment).getByRole('radio', { name: 'Naqd' })).toBeChecked()
    await user.click(screen.getByRole('button', { name: /Tasdiqlash/ }))
    await screen.findByText('Buyurtmangiz qabul qilindi')
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ paymentMethod: 'cash' })
  })

  it('an edited card order keeps "Karta" even after the cook removed the card', async () => {
    const user = userEvent.setup()
    const order = customerOrder({ paymentMethod: 'card' })
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
      'GET /api/customer/orders/40': order,
      'GET /api/customer/addresses': [itPark],
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: "Buyurtmamni ko'rish" }))
    await user.click(await screen.findByRole('button', { name: "Buyurtmani o'zgartirish" }))
    await user.click(await screen.findByRole('button', { name: /Buyurtmani o'zgartirish —/ }))
    await screen.findByRole('heading', { name: 'Savat' })
    expect(within(screen.getByRole('radiogroup', { name: "To'lov" })).getByRole('radio', { name: 'Karta' })).toBeChecked()
  })
})
