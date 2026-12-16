import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { addDays, tashkentToday } from '../format.ts'
import type { Bonus, MenuOrders, MenuSummary, Order } from '../api/types.ts'
import { dishRow, lunchSet, menu, plov, salad, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

/** SPEC "Har bir taomga bonus" items 19–28 (cook Mini App). */
const non: Bonus = { id: 1, name: 'Non', archived: false, photoUrl: 'https://img.test/non.webp' }
const salat: Bonus = { id: 2, name: 'Salat', archived: false, photoUrl: null }
const qahva: Bonus = { id: 3, name: 'Qahva', archived: false, photoUrl: null }
const settings = { displayName: 'Malika opa', defaultDeadline: '11:00:00', defaultDeliveryFrom: '12:00:00', defaultDeliveryTo: '13:00:00' }

describe('Bonuslar: the catalog', () => {
  it('the third tab lists bonuses with the photo or a letter tile, "Bonus qo\'shish" and the archive', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/sets': [],
      'GET /api/cook/bonuses': [non, salat],
      'GET /api/cook/bonuses?archived=true': [{ ...qahva, archived: true }],
    })

    renderCook(api, { name: 'dishes' })
    await user.click(await screen.findByRole('radio', { name: 'Bonuslar' }))

    const row = await screen.findByRole('button', { name: /Non/ })
    expect(row.querySelector('img')).toHaveAttribute('src', 'https://img.test/non.webp') // the thumb is decorative (alt="")
    expect(within(screen.getByRole('button', { name: /Salat/ })).getByText('S')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Bonus qo'shish" })).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Arxivni ko'rsatish" }))
    expect(await screen.findByRole('button', { name: /Qahva/ })).toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/cook/bonuses?archived=true')).toBe(true)
  })

  it('an empty catalog says what bonuses are for', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [], 'GET /api/cook/bonuses': [] })

    renderCook(api, { name: 'dishes' })
    await user.click(await screen.findByRole('radio', { name: 'Bonuslar' }))

    expect(await screen.findByText(/Hali bonus yo'q/)).toBeInTheDocument()
  })

  it('a new bonus: the name (30 max), an optional photo uploaded after the save', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/bonuses': [],
      'POST /api/cook/bonuses': { ...qahva, id: 7 },
      'UPLOAD /api/cook/bonuses/7/photo': { ...qahva, id: 7, photoUrl: 'https://img.test/q.webp' },
    })

    renderCook(api, { name: 'bonus' })
    const name = await screen.findByLabelText('Nomi')
    expect(name).toHaveAttribute('maxLength', '30')
    expect(screen.getByText(/Bonus tekin beriladi va alohida sotilmaydi/)).toBeInTheDocument()
    await user.type(name, 'Qahva')
    const file = new File(['x'], 'q.jpg', { type: 'image/jpeg' })
    await user.upload(screen.getByLabelText(/Rasm/), file)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    await waitFor(() => expect(calls.some((call) => call.method === 'UPLOAD' && call.path === '/api/cook/bonuses/7/photo')).toBe(true))
    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/bonuses')?.body).toEqual({ name: 'Qahva' })
  })

  it('edit: a taken name shows under the field; Arxivlash archives', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/bonuses/3': qahva,
      'PUT /api/cook/bonuses/3': () => {
        throw new ApiError(409, { code: 'bonus_exists', title: 'taken' })
      },
      'POST /api/cook/bonuses/3/archive': { ...qahva, archived: true },
      'GET /api/cook/bonuses': [qahva],
    })

    renderCook(api, { name: 'bonus', id: 3 })
    const name = await screen.findByLabelText('Nomi')
    await user.clear(name)
    await user.type(name, 'Non')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(await screen.findByText('Bu nomli bonus bor')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Arxivlash' }))
    await waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/bonuses/3/archive')).toBe(true))
  })
})

describe('Bonuslar: the menu form', () => {
  const routes = (extra: Record<string, unknown> = {}) => ({
    'GET /api/cook/dishes': [plov, salad],
    'GET /api/cook/sets': [lunchSet],
    'GET /api/cook/settings': settings,
    'GET /api/cook/bonuses': [non, salat, qahva],
    'POST /api/cook/menus': menu({ id: 6 }),
    'GET /api/cook/menus/6': menu({ id: 6 }),
    'GET /api/cook/groups': [],
    ...extra,
  })

  it('a ticked dish takes the last choice (bonus-defaults); the chips change it; the body sends bonusIds', async () => {
    const user = userEvent.setup()
    const defaults = { dishes: { '1': [1, 2] }, sets: {} }
    const { api, calls } = fakeApi(routes({ ['GET /api/cook/bonus-defaults?date=' + addDays(tashkentToday(), 1)]: defaults }))

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('checkbox', { name: /Plov/ }))
    const chips = await screen.findByRole('group', { name: 'Plov: bonuslar' })
    expect(within(chips).getByRole('button', { name: 'Non' })).toHaveAttribute('aria-pressed', 'true')
    expect(within(chips).getByRole('button', { name: 'Salat' })).toHaveAttribute('aria-pressed', 'true')
    await user.click(within(chips).getByRole('button', { name: 'Qahva' }))
    await user.click(within(chips).getByRole('button', { name: 'Non' }))
    await user.click(screen.getByRole('checkbox', { name: /Salat/ }))
    expect(within(screen.getByRole('group', { name: 'Salat: bonuslar' })).queryAllByRole('button', { pressed: true })).toHaveLength(0)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toMatchObject({
      items: [
        { dishId: 1, bonusIds: [2, 3] },
        { dishId: 2, bonusIds: [] },
      ],
    })
  })

  it('when the last choice fails to load, untouched rows send no bonusIds (the API fills them), a touched row sends its own', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(routes()) // no bonus-defaults answer: the request fails

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('checkbox', { name: /Plov/ }))
    await user.click(screen.getByRole('checkbox', { name: /Salat/ }))
    await waitFor(() => expect(calls.some((call) => call.path.startsWith('/api/cook/bonus-defaults'))).toBe(true))
    await user.click(within(screen.getByRole('group', { name: 'Salat: bonuslar' })).getByRole('button', { name: 'Qahva' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    const body = calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body as { items: Record<string, unknown>[] }
    expect(body.items[0]).toMatchObject({ dishId: 1 })
    expect(body.items[0]).not.toHaveProperty('bonusIds')
    expect(body.items[1]).toMatchObject({ dishId: 2, bonusIds: [3] })
  })

  it('"Hammasiga qo\'llash" puts the chosen bonuses on every ticked row', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(routes())

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('checkbox', { name: /Plov/ }))
    await user.click(screen.getByRole('checkbox', { name: /Salat/ }))
    await user.click(screen.getByRole('button', { name: "Hammasiga qo'llash" }))
    const all = screen.getByRole('group', { name: "Hammasiga qo'llash" })
    await user.click(within(all).getByRole('button', { name: 'Non' }))
    await user.click(within(all).getByRole('button', { name: 'Qahva' }))
    await user.click(screen.getByRole('button', { name: "Qo'llash (2)" }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toMatchObject({
      items: [
        { dishId: 1, bonusIds: [1, 3] },
        { dishId: 2, bonusIds: [1, 3] },
      ],
    })
  })

  it('at most 5 bonuses on a row: a sixth chip is not taken and the hint shows', async () => {
    const user = userEvent.setup()
    const many: Bonus[] = ['A', 'B', 'C', 'D', 'E', 'F'].map((name, index) => ({ id: index + 1, name, archived: false, photoUrl: null }))
    const { api } = fakeApi(routes({ 'GET /api/cook/bonuses': many }))

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('checkbox', { name: /Plov/ }))
    const chips = screen.getByRole('group', { name: 'Plov: bonuslar' })
    for (const name of ['A', 'B', 'C', 'D', 'E', 'F']) await user.click(within(chips).getByRole('button', { name }))

    expect(within(chips).getByRole('button', { name: 'F' })).toHaveAttribute('aria-pressed', 'false')
    expect(screen.getByText('Ko\'pi bilan 5 ta bonus')).toBeInTheDocument()
  })

  it('a draft keeps its bonuses; an archived one shows "Arxivda" with the publish warning', async () => {
    const draft = menu({
      id: 6,
      items: [dishRow({ id: 11, dishId: 1, name: 'Plov', price: 30000, bonuses: [{ id: 1, name: 'Non', archived: false }, { id: 9, name: 'Kompot', archived: true }] })],
    })
    const { api } = fakeApi(routes({ 'GET /api/cook/menus/6': draft }))

    renderCook(api, { name: 'menu-edit', id: 6 })
    const chips = await screen.findByRole('group', { name: 'Plov: bonuslar' })

    expect(within(chips).getByRole('button', { name: 'Non' })).toHaveAttribute('aria-pressed', 'true')
    expect(within(chips).getByRole('button', { name: /Kompot/ })).toHaveTextContent('Arxivda')
    expect(screen.getByText(/e'lon qilishda olib tashlanadi/)).toBeInTheDocument()
  })

  it('no bonuses in the catalog: the form is as before and sends no bonusIds', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(routes({ 'GET /api/cook/bonuses': [] }))

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('checkbox', { name: /Plov/ }))

    expect(screen.queryByRole('group', { name: 'Plov: bonuslar' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Hammasiga qo'llash" })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    const body = calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body as { items: object[] }
    expect(body.items[0]).not.toHaveProperty('bonusIds')
  })
})

describe('Bonuslar: menu, orders and summary', () => {
  it('the menu screen shows "+ …" under a row', async () => {
    const shown = menu({ id: 5, items: [dishRow({ id: 11, dishId: 1, name: 'Plov', price: 30000, bonuses: [{ id: 1, name: 'Non', archived: false }, { id: 2, name: 'Salat', archived: false }] })] })
    const { api } = fakeApi({ 'GET /api/cook/menus/5': shown, 'GET /api/cook/groups': [] })

    renderCook(api, { name: 'menu', id: 5 })

    expect(await screen.findByText('+ Non, Salat')).toBeInTheDocument()
  })

  it('an order in "Buyurtmalar" shows its bonuses from the copy', async () => {
    const order: Order = {
      id: 31, menuId: 5, customerId: 21, customerName: 'Dilnoza', customerPhone: null, addressId: 3, addressName: 'IT Park',
      address: { kind: 'shared', name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
      status: 'accepted',
      items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000, bonuses: ['Non', 'Salat'] }],
      subtotal: 60000, deliveryFee: 5000, discount: 0, total: 65000, paymentMethod: 'cash', paidStatus: 'unpaid', comment: null,
      createdAt: '2026-12-05T04:00:00Z', paid: 0, fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null,
    }
    const orders: MenuOrders = { orders: [order], dishes: [{ menuItemId: 11, name: 'Plov', qty: 2 }], addresses: [{ addressId: 3, name: 'IT Park', orders: 1, total: 65000 }] }
    const { api } = fakeApi({ 'GET /api/cook/today': today({ menu: menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }) }), 'GET /api/cook/menus/5/orders': orders })

    renderCook(api, { name: 'orders' })

    expect(await screen.findByText('+ Non × 2, Salat × 2')).toBeInTheDocument()
  })

  it('"Xulosa": bonus totals after the kitchen list and under each packed order', async () => {
    const summary: MenuSummary = {
      menuId: 5, date: '2026-12-05', status: 'closed', final: true, orders: 1, total: 65000,
      kitchen: [{ dishId: 1, name: 'Plov', qty: 2, sources: [] }],
      sets: [],
      bonuses: [{ name: 'Non', qty: 2 }, { name: 'Salat', qty: 2 }],
      addresses: [{
        addressId: 3, name: 'IT Park', kind: 'shared', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null,
        landmark: null, note: null, contactName: null, contactPhone: null, orders: 1, total: 65000, cash: 0,
        packing: [{
          orderId: 31, customerName: 'Dilnoza', items: [{ menuItemId: 11, name: 'Plov', qty: 2 }], comment: null, total: 65000,
          paymentMethod: 'card', paidStatus: 'unpaid', late: false, bonuses: [{ name: 'Non', qty: 2 }, { name: 'Salat', qty: 2 }],
        }],
      }],
    }
    const { api } = fakeApi({ 'GET /api/cook/menus/5/summary': summary })

    renderCook(api, { name: 'summary', menuId: 5 })

    const kitchen = await screen.findByRole('region', { name: "Oshxona ro'yxati" })
    expect(within(kitchen).getByText('Bonuslar: Non × 2, Salat × 2')).toBeInTheDocument()
    const packing = screen.getByRole('region', { name: "Qadoqlash ro'yxati" })
    expect(within(packing).getByText('+ Non × 2, Salat × 2')).toBeInTheDocument()
  })
})
