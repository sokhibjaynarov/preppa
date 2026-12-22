import { screen, within } from '@testing-library/react'
import { ApiError } from '../api/client.ts'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { customerMenu, customerOrder, customerSetItem, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const plov = customerMenu().items[0]!
const mixed = customerMenu({ sellMode: 'mixed', items: [customerSetItem(), plov] })
const setsOnly = customerMenu({ sellMode: 'sets', items: [customerSetItem()] })

const setOrder = customerOrder({
  items: [
    {
      menuItemId: 21, dishId: null, kind: 'set', setId: 40, name: 'Tushlik set', qty: 2, unitPrice: 36000, lineTotal: 72000,
      components: [{ dishId: 1, name: 'Plov', qty: 1 }, { dishId: 3, name: 'Non', qty: 2 }],
    },
  ],
  subtotal: 72000,
  total: 77000,
})

describe('Setlar (step 17): customer menu', () => {
  it('"Aralash": sets on top with composition, crossed separate price, saving and portions left; dishes below', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': mixed })

    renderCustomer(api)

    const sets = await screen.findByRole('region', { name: 'Setlar' })
    const card = within(sets).getAllByRole('listitem')[0]!
    expect(within(card).getByRole('heading', { name: 'Tushlik set' })).toBeInTheDocument()
    expect(within(card).getByText('Plov')).toBeInTheDocument()
    expect(within(card).getByText('2 × Non')).toBeInTheDocument()
    expect(within(card).getByText("38 000 so'm").tagName).toBe('S')
    expect(card).toHaveTextContent("2 000 so'm tejaysiz")
    expect(card).toHaveTextContent('9 ta qoldi')
    expect(screen.getByRole('heading', { name: 'Alohida taomlar' })).toBeInTheDocument()
    expect(screen.getByRole('region', { name: '2-taom' })).toBeInTheDocument()
    const chips = screen.getByRole('navigation', { name: 'Kategoriyalar' })
    expect(within(chips).getAllByRole('button')[0]).toHaveTextContent('Setlar')

    await user.click(within(card).getByRole('button', { name: "Tushlik set: qo'shish" }))
    expect(screen.getByRole('button', { name: "Buyurtma berish — 36 000 so'm" })).toBeInTheDocument()
  })

  it('"Faqat set": only sets and the note, no dish sections', async () => {
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': setsOnly })

    renderCustomer(api)

    expect(await screen.findByText('Bugun menyu faqat setlar bilan.')).toBeInTheDocument()
    expect(screen.getByRole('heading', { name: 'Tushlik set' })).toBeInTheDocument()
    expect(screen.queryByRole('heading', { name: 'Alohida taomlar' })).not.toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Kategoriyalar' })).not.toBeInTheDocument()
  })

  it('a set sold out through its dish says which dish ran out; no saving pill without a saving', async () => {
    const out = customerSetItem({ soldOut: true, remaining: 0, soldOutReason: 'Non', saving: null })
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu({ sellMode: 'sets', items: [out] }) })

    renderCustomer(api)

    const card = (await screen.findByRole('heading', { name: 'Tushlik set' })).closest('li')!
    expect(card).toHaveTextContent('Non tugadi')
    expect(card).not.toHaveTextContent('tejaysiz')
    expect(within(card).queryByRole('button', { name: "Tushlik set: qo'shish" })).not.toBeInTheDocument()
  })

  it('the set screen: composition, separate price, set price, saving; adds to the cart', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': mixed })

    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Tushlik set: tarkibini ko'rish" }))

    const composition = await screen.findByRole('region', { name: 'Tarkibi' })
    expect(composition).toHaveTextContent('Plov × 1')
    expect(composition).toHaveTextContent('Non × 2')
    expect(composition).toHaveTextContent("Alohida olsangiz38 000 so'm")
    expect(composition).toHaveTextContent("Set narxi36 000 so'm")
    expect(composition).toHaveTextContent("Tejaysiz2 000 so'm · 5%")
    expect(screen.getByText(/Set tarkibini o'zgartirib bo'lmaydi/)).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: "Savatga qo'shish — 36 000 so'm" }))
    expect(await screen.findByRole('button', { name: "Buyurtma berish — 36 000 so'm" })).toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Tushlik set soni' })).toHaveTextContent('1')
  })
})

describe('Setlar (step 17): cart, order, history', () => {
  it('the cart shows a set line with its composition and the saving; the placed order lists it the same way', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': mixed,
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': { order: setOrder },
      'GET /api/customer/orders/40': setOrder,
    })

    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Tushlik set: qo'shish" }))
    await user.click(screen.getByRole('button', { name: "Tushlik set: bittaga ko'paytirish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('heading', { name: 'Savat' })

    expect(screen.getByText('Set: Plov, Non × 2')).toBeInTheDocument()
    expect(screen.getByText("Setdan tejadingiz: 4 000 so'm")).toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))

    expect(await screen.findByText('Buyurtmangiz qabul qilindi')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ items: [{ menuItemId: 21, qty: 2 }] })
    expect(screen.getByText('Set: Plov, Non × 2')).toBeInTheDocument()
  })

  it('"Takrorlash" finds a set by its set id, never a dish row', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [{ ...setOrder, id: 30, menuId: 4, status: 'delivered', editable: false }], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/5': customerMenu({ sellMode: 'mixed', items: [customerSetItem({ id: 25 }), plov] }),
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    expect(await screen.findByText(/Tushlik set × 2/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Takrorlash' }))

    expect(await screen.findByRole('button', { name: "Buyurtma berish — 72 000 so'm" })).toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Tushlik set soni' })).toHaveTextContent('2')
    expect(screen.queryByRole('status', { name: 'Plov soni' })).not.toBeInTheDocument()
  })

  it('a refused set line in the cart says which dish ran out', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': mixed,
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': () => {
        throw new ApiError(409, { code: 'sold_out', menuItemIds: [21], soldOutLines: [{ menuItemId: 21, reason: 'Non' }] })
      },
    })

    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Tushlik set: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))

    expect(await screen.findByText('Non tugadi')).toBeInTheDocument()
  })
})
