import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { Address, Customer, DeliveryTerms, Menu, Order, PersonalAddress } from '../api/types.ts'
import type { Impersonation } from './impersonation.ts'
import { cookTerms, menu } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const blank = { addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null }
const itPark: Address = { id: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, ...blank, contactName: null, contactPhone: null, active: true }
const dilnoza: Customer = { id: 21, userId: 1, firstName: 'Dilnoza', phone: '+998901112233', addressId: 3, managedByCook: false }
const jasur: Customer = { id: 22, userId: 2, firstName: 'Jasur', phone: '+998902223344', addressId: 40, managedByCook: true }
/** Jasur's home, typed by the cook: no map point. */
const jasurHome: PersonalAddress = { id: 40, cookCustomerId: 22, name: 'Uy', lat: null, lng: null, ...blank, addressText: 'Chilonzor 9, 14-uy', active: true }
/** Added by phone, with no address yet. */
const karim: Customer = { id: 23, userId: 3, firstName: 'Karim', phone: '+998903334455', addressId: null, managedByCook: true }

const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T06:00:00Z' })
const byKm = cookTerms({ mode: 'distance', baseFee: 10_000, perKmFee: 2_000, kitchen: { lat: 41.3111, lng: 69.2797 } })

const order: Order = {
  id: 31, menuId: 5, customerId: 21, customerName: 'Dilnoza', customerPhone: '+998901112233', addressId: 3, addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, ...blank },
  status: 'accepted', items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30_000, lineTotal: 60_000 }],
  subtotal: 60_000, deliveryFee: 5_000, discount: 0, total: 65_000, paymentMethod: 'cash', paidStatus: 'unpaid', comment: null,
  createdAt: '2026-12-05T04:00:00Z', paid: 0, fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null,
}

/** The form of a new order, or of `edit`; the two customers above and what they need. */
function openForm({ terms = cookTerms(), on = open, edit, routes = {}, impersonation }: {
  terms?: DeliveryTerms
  on?: Menu
  edit?: Order
  routes?: Record<string, unknown>
  impersonation?: Impersonation
} = {}) {
  const { api, calls } = fakeApi({
    'GET /api/cook/menus/5': on,
    'GET /api/cook/customers': [dilnoza, jasur],
    'GET /api/cook/addresses': [itPark],
    'GET /api/cook/delivery': terms,
    'GET /api/cook/customers/21/addresses': [],
    'GET /api/cook/customers/22/addresses': [jasurHome],
    'GET /api/cook/menus/5/orders': { orders: [edit ?? order], dishes: [], addresses: [] },
    'POST /api/cook/menus/5/orders': { order },
    'PUT /api/cook/orders/31': { order },
    ...routes,
  })
  renderCook(api, edit ? { name: 'order-edit', menuId: 5, orderId: edit.id } : { name: 'order-new', menuId: 5 }, { impersonation })
  const sent = () => calls.filter((call) => call.path.startsWith('/api/cook/menus/5/orders') || call.path.startsWith('/api/cook/orders/')).filter((call) => call.method !== 'GET')
  return { calls, sent }
}

async function type(user: ReturnType<typeof userEvent.setup>, field: HTMLElement, text: string) {
  await user.clear(field)
  if (text) await user.type(field, text)
}

const save = () => screen.getByRole('button', { name: 'Buyurtmani saqlash' })

describe('what the order costs', () => {
  it('the delivery fee has its own line and is in the total', async () => {
    const user = userEvent.setup()
    openForm()
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await type(user, screen.getByLabelText('Plov soni'), '2')

    expect(screen.getByText("Taomlar: 60 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 65 000 so'm")).toBeInTheDocument()
  })

  it("by distance: the km from the kitchen to the address, and free once the cook's condition is met", async () => {
    const user = userEvent.setup()
    openForm({ terms: { ...byKm, freeFromPortions: 3 } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await type(user, screen.getByLabelText('Plov soni'), '2')

    expect(screen.getByText("Yetkazish: 5,5 km · 21 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 81 000 so'm")).toBeInTheDocument()

    await type(user, screen.getByLabelText('Plov soni'), '3')
    expect(screen.getByText('Yetkazish: bepul')).toBeInTheDocument()
    expect(screen.getByText("Jami: 90 000 so'm")).toBeInTheDocument()
  })

  it('an address without a map point: the line says it cannot be counted until the cook types the fee', async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ terms: byKm })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await type(user, screen.getByLabelText('Plov soni'), '1')

    expect(await screen.findByText("Yetkazish: narxini hisoblab bo'lmaydi")).toBeInTheDocument()
    expect(screen.queryByText(/^Jami:/)).not.toBeInTheDocument()

    await type(user, screen.getByLabelText("Yetkazish narxi (so'm)"), '12000')
    expect(screen.getByText("Yetkazish: 12 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 42 000 so'm")).toBeInTheDocument()
    await user.click(save())
    expect(sent()[0]).toMatchObject({ method: 'POST', body: { cookCustomerId: 22, addressId: 40, deliveryFee: 12_000 } })
  })

  it('says that the address is too far, and shows no total for an order the server refuses', async () => {
    const user = userEvent.setup()
    openForm({ terms: { ...byKm, maxRadiusKm: 5 } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')

    expect(screen.getByText('Bu manzil yetkazish hududidan tashqarida')).toBeInTheDocument()
    expect(screen.queryByText(/^Jami:/)).not.toBeInTheDocument()
  })

  it("an edited order keeps its fee until its lines change; then today's terms price it", async () => {
    const user = userEvent.setup()
    openForm({ terms: cookTerms({ fixedFee: 8_000 }), edit: order })

    expect(await screen.findByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 65 000 so'm")).toBeInTheDocument()
    await type(user, screen.getByLabelText('Plov soni'), '3')
    expect(screen.getByText("Yetkazish: 8 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 98 000 so'm")).toBeInTheDocument()
  })

  it('after the close the fee and an old discount stay in the total', async () => {
    const user = userEvent.setup()
    openForm({ terms: cookTerms({ fixedFee: 8_000 }), on: closed, edit: { ...order, status: 'preparing', discount: 2_000, total: 63_000 } })

    expect(await screen.findByText("Chegirma: 2 000 so'm")).toBeInTheDocument()
    await type(user, screen.getByLabelText('Plov soni'), '3')
    expect(screen.getByText("Yetkazish: 5 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Jami: 93 000 so'm")).toBeInTheDocument()
    expect(screen.getByText("Farq: +30 000 so'm")).toBeInTheDocument()
  })

  it('a taxi: the cook reads who pays the driver', async () => {
    const user = userEvent.setup()
    openForm({ terms: cookTerms({ mode: 'taxi', freeFromPortions: 2 }) })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await type(user, screen.getByLabelText('Plov soni'), '1')
    expect(screen.getByText("Mijoz haydovchiga to'laydi")).toBeInTheDocument()
    expect(screen.getByText("Jami: 30 000 so'm")).toBeInTheDocument()

    await type(user, screen.getByLabelText('Plov soni'), '2')
    expect(screen.getByText("Bepul — taksini siz to'laysiz")).toBeInTheDocument()
  })
})

describe('the address goes with the customer', () => {
  const address = () => screen.getByLabelText('Manzil')
  const fee = () => screen.queryByLabelText("Yetkazish narxi (so'm)")

  it('a customer without an address takes the previous one away', async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ routes: { 'GET /api/cook/customers': [dilnoza, jasur, karim], 'GET /api/cook/customers/23/addresses': [] } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    expect(address()).toHaveDisplayValue('IT Park')

    await user.selectOptions(screen.getByLabelText('Mijoz'), '23')
    expect(address()).toHaveDisplayValue('Manzilni tanlang')

    await user.selectOptions(address(), 'IT Park')
    await type(user, screen.getByLabelText('Plov soni'), '1')
    await user.click(save())
    expect(sent()[0]).toMatchObject({ body: { cookCustomerId: 23, addressId: 3 } })
  })

  it('so does a customer added in the form', async () => {
    const user = userEvent.setup()
    openForm({ routes: { 'POST /api/cook/customers': karim, 'GET /api/cook/customers/23/addresses': [] } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await user.click(screen.getByRole('button', { name: 'Yangi mijoz' }))
    await user.type(screen.getByLabelText('Ism'), 'Karim')
    await user.type(screen.getByLabelText('Telefon'), '90 333 44 55')
    await user.click(screen.getByRole('button', { name: "Mijozni qo'shish" }))

    await waitFor(() => expect(screen.getByLabelText('Mijoz')).toHaveValue('23'))
    expect(address()).toHaveDisplayValue('Manzilni tanlang')
  })

  it("another customer's address, and no typed fee of the one before", async () => {
    const user = userEvent.setup()
    const karimHome: PersonalAddress = { ...jasurHome, id: 41, cookCustomerId: 23, name: 'Uy', addressText: 'Yunusobod 4' }
    openForm({
      terms: byKm,
      routes: { 'GET /api/cook/customers': [dilnoza, jasur, { ...karim, addressId: 41 }], 'GET /api/cook/customers/23/addresses': [karimHome] },
    })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await waitFor(() => expect(address()).toHaveDisplayValue('Uy · Chilonzor 9, 14-uy'))
    await type(user, fee()!, '12000')

    await user.selectOptions(screen.getByLabelText('Mijoz'), '23')
    await waitFor(() => expect(address()).toHaveDisplayValue('Uy · Yunusobod 4'))
    expect(fee()).toHaveValue('')
    expect(screen.getByText("Yetkazish: narxini hisoblab bo'lmaydi")).toBeInTheDocument()
  })

  it('a typed fee is the fee to its address: another address of the same customer asks for its own', async () => {
    const user = userEvent.setup()
    const work: PersonalAddress = { ...jasurHome, id: 42, name: 'Ish', addressText: 'Navoiy 12' }
    openForm({ terms: byKm, routes: { 'GET /api/cook/customers/22/addresses': [jasurHome, work] } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await waitFor(() => expect(address()).toHaveDisplayValue('Uy · Chilonzor 9, 14-uy'))
    await type(user, fee()!, '12000')

    await user.selectOptions(address(), '42')
    expect(fee()).toHaveValue('')
  })

  it('a usual address the cook has put away since is none', async () => {
    const user = userEvent.setup()
    openForm({ routes: { 'GET /api/cook/customers': [dilnoza, { ...jasur, addressId: 9 }] } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')

    await waitFor(() => expect(address()).toHaveDisplayValue('Manzilni tanlang'))
    expect(within(address()).queryByRole('option', { name: 'Mijozning manzili' })).not.toBeInTheDocument()
  })

  it('an edited order shows its own address, also one that is no longer in use', async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ edit: { ...order, addressId: 9, addressName: 'Eski bino', address: { ...order.address, name: 'Eski bino' } } })
    await waitFor(() => expect(address()).toHaveDisplayValue('Eski bino'))

    await user.click(save())
    await waitFor(() => expect(sent()).toHaveLength(1))
    expect(sent()[0]).toMatchObject({ body: { addressId: 9 } })
  })
})

describe('a new customer whose phone the cook already has', () => {
  const customer = () => screen.getByLabelText('Mijoz')
  const jasurs = () => {
    throw new ApiError(409, { code: 'customer_exists', existingCustomerId: 22 })
  }

  async function addByPhone(user: ReturnType<typeof userEvent.setup>) {
    await user.click(screen.getByRole('button', { name: 'Yangi mijoz' }))
    await user.type(screen.getByLabelText('Ism'), 'Jasurbek')
    await user.type(screen.getByLabelText('Telefon'), '90 222 33 44')
    await user.click(screen.getByRole('button', { name: "Mijozni qo'shish" }))
  }

  it('is that customer: the form says who, takes them and their address, and the order is theirs', async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ routes: { 'POST /api/cook/customers': jasurs } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await addByPhone(user)

    expect(await screen.findByText('Bu telefon bilan mijoz bor: Jasur. U tanlandi.')).toHaveAttribute('role', 'status')
    expect(customer()).toHaveValue('22')
    await waitFor(() => expect(screen.getByLabelText('Manzil')).toHaveDisplayValue('Uy · Chilonzor 9, 14-uy'))
    // Nothing went wrong: no error, and the block is closed.
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Telefon')).not.toBeInTheDocument()

    await type(user, screen.getByLabelText('Plov soni'), '1')
    await user.click(save())
    expect(sent()[0]).toMatchObject({ method: 'POST', body: { cookCustomerId: 22, addressId: 40 } })

    // The words are about the customer they name.
    await user.selectOptions(customer(), '21')
    expect(screen.queryByText(/^Bu telefon bilan mijoz bor/)).not.toBeInTheDocument()
  })

  it('also one who came after the list was read', async () => {
    const user = userEvent.setup()
    let list = [dilnoza]
    openForm({
      routes: {
        'GET /api/cook/customers': () => list,
        'POST /api/cook/customers': () => {
          list = [dilnoza, jasur]
          return jasurs()
        },
      },
    })
    await screen.findByLabelText('Mijoz')
    await addByPhone(user)

    expect(await screen.findByText('Bu telefon bilan mijoz bor: Jasur. U tanlandi.')).toBeInTheDocument()
    expect(customer()).toHaveDisplayValue('Jasur · +998902223344')
  })

  it('also one the list is too short to hold', async () => {
    const user = userEvent.setup()
    openForm({ routes: { 'GET /api/cook/customers': [dilnoza], 'POST /api/cook/customers': jasurs, 'GET /api/cook/customers/22': jasur } })
    await screen.findByLabelText('Mijoz')
    await addByPhone(user)

    await waitFor(() => expect(customer()).toHaveDisplayValue('Jasur · +998902223344'))
    // Twice the same person is still one row of the list.
    await addByPhone(user)
    await waitFor(() => expect(screen.queryByLabelText('Telefon')).not.toBeInTheDocument())
    expect(within(customer()).getAllByRole('option', { name: 'Jasur · +998902223344' })).toHaveLength(1)
  })

  it('cannot be read: the form says the phone is taken, and nobody else gets the order', async () => {
    const user = userEvent.setup()
    openForm({
      routes: {
        'GET /api/cook/customers': [dilnoza],
        'POST /api/cook/customers': jasurs,
        'GET /api/cook/customers/22': () => {
          throw new NetworkError()
        },
      },
    })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await addByPhone(user)

    expect(await screen.findByRole('alert')).toHaveTextContent('Bu telefon bilan mijoz bor')
    expect(customer()).toHaveDisplayValue('Mijozni tanlang')
    expect(screen.getByLabelText('Telefon')).toHaveValue('90 222 33 44')
  })

  it('opening it takes the customer chosen before away: a save too early cannot go to them', async () => {
    const user = userEvent.setup()
    openForm()
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await user.click(screen.getByRole('button', { name: 'Yangi mijoz' }))

    expect(customer()).toHaveDisplayValue('Mijozni tanlang')
    expect(screen.getByLabelText('Ism')).toHaveFocus()
  })
})

describe('an order made smaller after its card receipt was confirmed, before the close', () => {
  const paid: Order = { ...order, paymentMethod: 'card', paidStatus: 'paid', receipt: 'confirmed', receiptPaid: 65_000 }

  it('asks first: the cook reads what goes back to the customer', async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ edit: paid })
    await type(user, await screen.findByLabelText('Plov soni'), '1')
    await user.click(save())

    expect(sent()).toHaveLength(0)
    const question = screen.getByRole('group', { name: 'Buyurtmani saqlash' })
    expect(question).toHaveTextContent("30 000 so'm mijozga qaytariladi.")
    // The safe answer comes first and has the focus.
    expect(within(question).getAllByRole('button').map((button) => button.textContent)).toEqual(["Yo'q", 'Ha, saqlash'])
    expect(within(question).getByRole('button', { name: "Yo'q" })).toHaveFocus()

    await user.click(within(question).getByRole('button', { name: 'Ha, saqlash' }))
    await waitFor(() => expect(sent()).toHaveLength(1))
    expect(sent()[0]).toMatchObject({ method: 'PUT', body: { items: [{ menuItemId: 11, qty: 1 }] } })
  })

  it("«Yo'q» saves nothing and gives the save button back", async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ edit: paid })
    await type(user, await screen.findByLabelText('Plov soni'), '1')
    await user.click(save())
    await user.click(screen.getByRole('button', { name: "Yo'q" }))

    expect(screen.queryByRole('group', { name: 'Buyurtmani saqlash' })).not.toBeInTheDocument()
    expect(save()).toHaveFocus()
    expect(sent()).toHaveLength(0)
  })

  it('an edit that changes the sum takes the question away and leaves the field its focus', async () => {
    const user = userEvent.setup()
    openForm({ edit: paid })
    const plov = await screen.findByLabelText('Plov soni')
    await type(user, plov, '1')
    await user.click(save())
    expect(screen.getByText("30 000 so'm mijozga qaytariladi.")).toBeInTheDocument()

    await type(user, plov, '2')
    expect(screen.queryByText(/mijozga qaytariladi/)).not.toBeInTheDocument()
    expect(plov).toHaveFocus()

    // The same sum again is a new question: it opens when the cook saves, not while they type.
    await type(user, plov, '1')
    expect(screen.queryByText(/mijozga qaytariladi/)).not.toBeInTheDocument()
  })

  it('a save that leaves the sum as it was asks nothing', async () => {
    const user = userEvent.setup()
    // Made smaller once already: 35 000 of the 65 000 the receipt covers.
    const smaller: Order = { ...paid, items: [{ ...paid.items[0]!, qty: 1, lineTotal: 30_000 }], subtotal: 30_000, total: 35_000 }
    const { sent } = openForm({ edit: smaller })
    await user.type(await screen.findByLabelText('Izoh'), 'Piyozsiz')
    await user.click(save())

    await waitFor(() => expect(sent()).toHaveLength(1))
  })
})

describe('what stops the order is told under its field, and nothing is sent', () => {
  it('nobody and nothing chosen', async () => {
    const user = userEvent.setup()
    const { sent } = openForm()
    await screen.findByLabelText('Mijoz')
    await user.click(save())

    expect(screen.getByLabelText('Mijoz')).toHaveAccessibleDescription('Mijozni tanlang')
    expect(screen.getByLabelText('Mijoz')).toHaveFocus()
    expect(screen.getByText('Kamida bitta taom sonini kiriting')).toHaveAttribute('role', 'alert')
    // The address comes with the customer: one thing to do, not two.
    expect(screen.getByLabelText('Manzil')).not.toBeInvalid()
    expect(sent()).toHaveLength(0)
  })

  it('a customer without an address', async () => {
    const user = userEvent.setup()
    const { sent } = openForm({ routes: { 'GET /api/cook/customers': [karim], 'GET /api/cook/customers/23/addresses': [] } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '23')
    await type(user, screen.getByLabelText('Plov soni'), '1')
    await waitFor(() => expect(screen.getByLabelText('Manzil')).toHaveDisplayValue('Manzilni tanlang'))
    await user.click(save())

    expect(screen.getByLabelText('Manzil')).toBeInvalid()
    expect(screen.getByLabelText('Manzil')).toHaveAccessibleDescription('Manzilni tanlang')
    expect(sent()).toHaveLength(0)
  })

  it.each([
    ['abc', 'Raqam kiriting'],
    ['-1', "0 dan 99 gacha bo'lsin"],
    ['100', "0 dan 99 gacha bo'lsin"],
    ['25.000', "0 dan 99 gacha bo'lsin"],
  ])('%s portions', async (typed, problem) => {
    const user = userEvent.setup()
    const { sent } = openForm()
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '21')
    await type(user, screen.getByLabelText('Plov soni'), typed)
    expect(document.body).not.toHaveTextContent('NaN')
    await user.click(save())

    expect(screen.getByLabelText('Plov soni')).toHaveAccessibleDescription(problem)
    // The field says what is wrong: "at least one dish" next to it would only confuse.
    expect(screen.queryByText('Kamida bitta taom sonini kiriting')).not.toBeInTheDocument()
    expect(sent()).toHaveLength(0)
  })

  it.each([
    ['', 'Narxni kiriting'],
    ['abc', 'Raqam kiriting'],
    ['2 000 000', "0 dan 1 000 000 gacha bo'lsin"],
  ])('the delivery fee typed as "%s"', async (typed, problem) => {
    const user = userEvent.setup()
    const { sent } = openForm({ terms: byKm })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await type(user, screen.getByLabelText('Plov soni'), '1')
    const fee = await screen.findByLabelText("Yetkazish narxi (so'm)")
    await type(user, fee, typed)
    expect(screen.getByText("Yetkazish: narxini hisoblab bo'lmaydi")).toBeInTheDocument()
    await user.click(save())
    expect(fee).toHaveAccessibleDescription(problem)
    expect(sent()).toHaveLength(0)

    await type(user, fee, '25.000')
    await user.click(save())
    expect(sent()[0]).toMatchObject({ body: { deliveryFee: 25_000 } })
  })

  it("an address hidden from an admin: only the server knows whether a fee is needed, so none is asked for", async () => {
    const user = userEvent.setup()
    const hidden: PersonalAddress = { ...jasurHome, name: null, addressText: null, hidden: true }
    const { sent } = openForm({
      terms: byKm, impersonation: { cookName: 'Dilshod', canWrite: true, expiresAt: '2099-01-01T00:00:00Z', end: () => Promise.resolve() },
      routes: { 'GET /api/cook/customers/22/addresses': [hidden] },
    })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await type(user, screen.getByLabelText('Plov soni'), '1')
    await screen.findByLabelText("Yetkazish narxi (so'm)")
    await user.click(save())

    await waitFor(() => expect(sent()).toHaveLength(1))
    expect(sent()[0]).toMatchObject({ body: { addressId: 40, deliveryFee: null } })
  })

  it('a field gone wrong while the refund question is open', async () => {
    const user = userEvent.setup()
    const twoDishes = { ...open, items: [...open.items, { ...open.items[0]!, id: 12, name: 'Somsa' }] }
    const { sent } = openForm({ on: twoDishes, edit: { ...order, paymentMethod: 'card', paidStatus: 'paid', receipt: 'confirmed', receiptPaid: 65_000 } })
    await type(user, await screen.findByLabelText('Plov soni'), '1')
    await user.click(save())
    await type(user, screen.getByLabelText('Somsa soni'), 'abc')
    await user.click(screen.getByRole('button', { name: 'Ha, saqlash' }))

    expect(screen.getByLabelText('Somsa soni')).toHaveAccessibleDescription('Raqam kiriting')
    expect(sent()).toHaveLength(0)
  })

  it('a new customer: name and phone, also when the server does not take the number', async () => {
    const user = userEvent.setup()
    const { calls } = openForm({
      routes: {
        'POST /api/cook/customers': () => {
          throw new ApiError(400, { errors: { phone: ['Not a phone number.'] } })
        },
      },
    })
    await user.click(await screen.findByRole('button', { name: 'Yangi mijoz' }))
    await user.click(screen.getByRole('button', { name: "Mijozni qo'shish" }))
    expect(screen.getByLabelText('Ism')).toHaveAccessibleDescription("To'ldiring")
    expect(screen.getByLabelText('Telefon')).toHaveAccessibleDescription("To'ldiring")
    expect(calls.some((call) => call.method === 'POST')).toBe(false)

    await user.type(screen.getByLabelText('Ism'), 'Karim')
    // Enter in the block is its own button, never the order's.
    await user.type(screen.getByLabelText('Telefon'), '12{Enter}')
    expect(await screen.findByText("Telefon raqami noto'g'ri")).toBeInTheDocument()
    expect(screen.getByLabelText('Telefon')).toHaveFocus()
    expect(screen.getByLabelText('Mijoz')).not.toBeInvalid()
  })

  it("a new address of a phone customer: its name and text", async () => {
    const user = userEvent.setup()
    const { calls } = openForm({ routes: { 'POST /api/cook/customers/22/addresses': { ...jasurHome, id: 43, name: 'Ish', addressText: 'Navoiy 12' } } })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await user.click(screen.getByRole('button', { name: "Mijozga manzil qo'shish" }))
    expect(screen.getByLabelText('Nomi')).toHaveFocus()
    await user.type(screen.getByLabelText('Nomi'), 'Ish{Enter}')
    expect(screen.getByLabelText("Manzil (ko'cha, uy)")).toHaveAccessibleDescription("To'ldiring")

    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), 'Navoiy 12{Enter}')
    await waitFor(() => expect(calls.find((call) => call.method === 'POST')).toMatchObject({ body: { name: 'Ish', addressText: 'Navoiy 12' } }))
    expect(calls.filter((call) => call.path.includes('/orders') && call.method === 'POST')).toHaveLength(0)
  })
})

describe('a dish that has run out', () => {
  it.each([
    ['marked by the cook', { soldOut: true, remaining: 0 }],
    ['no portions left', { portionLimit: 10, soldCount: 10, remaining: 0 }],
  ])('is sold out, not closed: %s', async (_, state) => {
    openForm({ on: { ...open, items: [{ ...open.items[0]!, ...state }] } })
    expect(await screen.findByLabelText('Plov soni')).toHaveAccessibleDescription("30 000 so'm · Tugadi")
    expect(screen.queryByText(/Yopilgan/)).not.toBeInTheDocument()
  })

  it('one that is left only names its price', async () => {
    openForm({ on: { ...open, items: [{ ...open.items[0]!, portionLimit: 10, soldCount: 4, remaining: 6 }] } })
    const plov = await screen.findByLabelText('Plov soni')
    expect(plov).toHaveAccessibleDescription("30 000 so'm")
    // A price is never gray.
    expect(document.getElementById(plov.getAttribute('aria-describedby')!)).not.toHaveClass('text-tg-hint')
  })
})

describe('what was just saved, when the reload after it fails', () => {
  const offline = () => {
    throw new NetworkError()
  }

  it('the same order opened again shows it', async () => {
    const user = userEvent.setup()
    const { api, routes } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [dilnoza],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/21/addresses': [],
      'GET /api/cook/menus/5/orders': { orders: [order], dishes: [], addresses: [] },
      'PUT /api/cook/orders/31': () => {
        routes['GET /api/cook/menus/5/orders'] = offline
        return { order: { ...order, items: [{ ...order.items[0]!, qty: 4, lineTotal: 120_000 }], subtotal: 120_000, total: 125_000, version: 'v2' }, refunded: 0 }
      },
    })
    renderCook(api, [{ name: 'orders', menuId: 5 }, { name: 'order-edit', menuId: 5, orderId: 31 }])
    await type(user, await screen.findByLabelText('Plov soni'), '4')
    await user.click(save())

    await user.click(await screen.findByRole('button', { name: /Dilnoza/ }))
    expect(await screen.findByLabelText('Plov soni')).toHaveValue('4')
    expect(screen.getByText("Jami: 125 000 so'm")).toBeInTheDocument()
  })

  it('a new address is chosen', async () => {
    const user = userEvent.setup()
    const work: PersonalAddress = { ...jasurHome, id: 43, name: 'Ish', addressText: 'Navoiy 12' }
    let saved = false
    openForm({
      routes: {
        'GET /api/cook/customers/22/addresses': () => (saved ? offline() : [jasurHome]),
        'POST /api/cook/customers/22/addresses': () => {
          saved = true
          return work
        },
      },
    })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
    await user.click(screen.getByRole('button', { name: "Mijozga manzil qo'shish" }))
    await user.type(screen.getByLabelText('Nomi'), 'Ish')
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), 'Navoiy 12{Enter}')

    await waitFor(() => expect(screen.getByLabelText('Manzil')).toHaveDisplayValue('Ish · Navoiy 12'))
  })
})

describe('the reads the form stands on', () => {
  it("without the cook's terms there is no form that could name a wrong sum: one alert with a retry", async () => {
    const user = userEvent.setup()
    let up = false
    openForm({
      routes: {
        'GET /api/cook/delivery': () => {
          if (!up) throw new ApiError(500, {})
          return cookTerms()
        },
      },
    })

    const retry = await screen.findByRole('button', { name: 'Qaytadan urinish' })
    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.queryByText('Yuklanmoqda…')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Mijoz')).not.toBeInTheDocument()
    up = true
    await user.click(retry)
    expect(await screen.findByLabelText('Mijoz')).toBeInTheDocument()
  })
})
