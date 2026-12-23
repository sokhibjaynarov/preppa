import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CookReport, MenuSummary } from '../api/types.ts'
import { bread, cookTerms, dishRow, lunchSet, menu, plov, salad, setRow } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const settings = { displayName: 'Malika opa', defaultDeadline: '11:00:00', defaultDeliveryFrom: '12:00:00', defaultDeliveryTo: '13:00:00' }

/** Plov (hidden in a set menu, limit 20) and Non (hidden, no limit) under "Tushlik set". */
const hiddenPlov = dishRow({ id: 11, dishId: 1, name: 'Plov', price: 30000, portionLimit: 20, soldCount: 5, listed: false })
const hiddenBread = dishRow({ id: 13, dishId: 3, name: 'Non', category: 'other', price: 4000, listed: false })

describe('Setlar (step 17): catalog', () => {
  it('Taomlar | Setlar: the sets list shows the composition, the saving and an archived dish', async () => {
    const user = userEvent.setup()
    const archivedOne = { ...lunchSet, id: 41, name: 'Eski set', saving: 0, hasArchivedDish: true }
    const { api } = fakeApi({ 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [lunchSet, archivedOne] })

    renderCook(api, { name: 'dishes' })
    await user.click(await screen.findByRole('radio', { name: 'Setlar' }))

    const row = await screen.findByRole('button', { name: /Tushlik set/ })
    expect(row).toHaveTextContent('Plov, Non × 2')
    expect(row).toHaveTextContent('Tejash 2 000')
    expect(row).toHaveTextContent("36 000 so'm")
    const old = screen.getByRole('button', { name: /Eski set/ })
    expect(old).toHaveTextContent('Tarkibida arxivdagi taom')
    expect(old).not.toHaveTextContent('Tejash')
    expect(screen.getByRole('button', { name: "Set qo'shish" })).toBeInTheDocument()
  })

  it('a new set: pick dishes, counts 1–9, the saving is computed, Saqlash posts the composition', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [plov, salad, bread],
      'GET /api/cook/sets': [],
      'POST /api/cook/sets': lunchSet,
    })

    renderCook(api, [{ name: 'dishes' }, { name: 'set' }])
    await user.type(await screen.findByLabelText('Set nomi'), 'Tushlik set')
    await user.click(screen.getByRole('checkbox', { name: /Plov/ }))
    await user.click(screen.getByRole('checkbox', { name: /Non/ }))
    expect(screen.getByRole('button', { name: 'Non: kamaytirish' })).toBeDisabled() // 1 is the least
    await user.click(screen.getByRole('button', { name: "Non: ko'paytirish" }))
    expect(screen.getByLabelText('Non soni')).toHaveValue('2')
    await user.type(screen.getByLabelText("Set narxi (so'm)"), '36000')

    const price = screen.getByRole('group', { name: 'Narx' })
    expect(price).toHaveTextContent("Alohida narxlarda38 000 so'm")
    expect(price).toHaveTextContent("Mijoz tejaydi2 000 so'm · 5%")
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/sets')?.body).toEqual({
      clientRequestId: expect.any(String),
      name: 'Tushlik set',
      description: null,
      price: 36000,
      defaultLimit: null,
      items: [
        { dishId: 1, qty: 1 },
        { dishId: 3, qty: 2 },
      ],
    })
  })

  it('the count stops at 9; a price above the dishes apart warns (still saves)', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/dishes': [plov, bread], 'GET /api/cook/sets': [] })

    renderCook(api, { name: 'set' })
    await user.click(await screen.findByRole('checkbox', { name: /Non/ }))
    const more = screen.getByRole('button', { name: "Non: ko'paytirish" })
    for (let i = 0; i < 10; i++) await user.click(more)
    expect(screen.getByLabelText('Non soni')).toHaveValue('9')
    expect(more).toBeDisabled()
    await user.type(screen.getByLabelText("Set narxi (so'm)"), '40000')

    expect(screen.getByText('Set narxi alohida narxlardan qimmat: mijoz tejamaydi')).toBeInTheDocument()
  })
})

describe('Setlar (step 17): the menu form', () => {
  const routes = (extra: Record<string, unknown> = {}) => ({
    'GET /api/cook/dishes': [plov, salad, bread],
    'GET /api/cook/sets': [lunchSet],
    'GET /api/cook/settings': settings,
    'POST /api/cook/menus': menu({ id: 6 }),
    'GET /api/cook/menus/6': menu({ id: 6 }),
    'GET /api/cook/groups': [],
    ...extra,
  })

  it('"Faqat set": sets only, the set dishes in "Porsiya limitlari" with a limit and no price', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(routes())

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('radio', { name: 'Faqat set' }))
    expect(screen.queryByRole('checkbox', { name: /Salat/ })).not.toBeInTheDocument()
    await user.click(screen.getByRole('checkbox', { name: /Tushlik set/ }))

    const limits = screen.getByRole('region', { name: 'Porsiya limitlari' })
    expect(within(limits).getByText("Set tarkibidagi taomlar: shu limit setlar o'rtasida umumiy.")).toBeInTheDocument()
    expect(within(limits).queryByLabelText(/Narx/)).not.toBeInTheDocument()
    await user.type(within(limits).getByLabelText('Plov: limit'), '20')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toMatchObject({
      sellMode: 'sets',
      items: [
        { setId: 40, price: 36000, portionLimit: 12 },
        { dishId: 1, price: 30000, portionLimit: 20, listed: false },
        { dishId: 3, price: 4000, portionLimit: null, listed: false },
      ],
    })
  })

  it('"Aralash": a set dish ticked to sell alone leaves the limits list; the shared-limit note shows', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(routes())

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('radio', { name: 'Aralash' }))
    await user.click(screen.getByRole('checkbox', { name: /Tushlik set/ }))
    await user.click(screen.getByRole('checkbox', { name: /Plov/ }))

    const limits = screen.getByRole('region', { name: 'Porsiya limitlari' })
    expect(within(limits).queryByLabelText('Plov: limit')).not.toBeInTheDocument()
    expect(within(limits).getByLabelText('Non: limit')).toBeInTheDocument()
    expect(screen.getByText('Set sotilganda tarkibidagi taom limiti ham kamayadi.')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toMatchObject({
      sellMode: 'mixed',
      items: [
        { setId: 40, price: 36000, portionLimit: 12 },
        { dishId: 1, price: 30000, portionLimit: 20 },
        { dishId: 3, price: 4000, portionLimit: null, listed: false },
      ],
    })
  })

  it('a set with an archived dish is not offered; switching "Aralash" → "Faqat set" keeps a ticked dish\'s limit', async () => {
    const user = userEvent.setup()
    const broken = { ...lunchSet, id: 41, name: 'Eski set', hasArchivedDish: true }
    const { api, calls } = fakeApi(routes({ 'GET /api/cook/sets': [lunchSet, broken] }))

    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('radio', { name: 'Aralash' }))
    expect(screen.queryByRole('checkbox', { name: 'Eski set' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('checkbox', { name: 'Tushlik set' }))
    await user.click(screen.getByRole('checkbox', { name: 'Plov' }))
    await user.click(screen.getByRole('radio', { name: 'Faqat set' }))

    expect(screen.getByLabelText('Plov: limit')).toHaveValue('20')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toMatchObject({
      sellMode: 'sets',
      items: [{ setId: 40 }, { dishId: 1, portionLimit: 20, listed: false }, { dishId: 3, portionLimit: null, listed: false }],
    })
  })

  it('a draft in "sets" opens with its set and the hidden limits', async () => {
    const draft = menu({ id: 6, sellMode: 'sets', items: [setRow(), hiddenPlov, hiddenBread] })
    const { api } = fakeApi(routes({ 'GET /api/cook/menus/6': draft }))

    renderCook(api, { name: 'menu-edit', id: 6 })

    expect(await screen.findByRole('radio', { name: 'Faqat set' })).toBeChecked()
    expect(screen.getByRole('checkbox', { name: /Tushlik set/ })).toBeChecked()
    expect(screen.getByLabelText('Plov: limit')).toHaveValue('20')
  })
})

describe('Setlar (step 17): a published menu', () => {
  it('a set row shows its composition and the pool; hidden dishes keep a limit and "tugadi"; no mode switch', async () => {
    const open = menu({
      status: 'open',
      sellMode: 'sets',
      items: [setRow({ remaining: 0, soldOutReason: 'Non' }), hiddenPlov, { ...hiddenBread, portionLimit: 4, soldCount: 4 }],
    })
    const { api } = fakeApi({ 'GET /api/cook/menus/5': open, 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [lunchSet] })

    renderCook(api, { name: 'menu', id: 5 })

    const set = await screen.findByRole('listitem', { name: 'Tushlik set' })
    expect(set).toHaveTextContent('Plov, Non × 2')
    expect(set).toHaveTextContent('Non tugadi')
    const limits = screen.getByRole('region', { name: 'Porsiya limitlari' })
    expect(within(limits).getByRole('checkbox', { name: 'Plov: tugadi' })).toBeInTheDocument()
    expect(within(limits).getByText('Faqat set ichida · 5 / 20')).toBeInTheDocument()
    expect(screen.queryByRole('radio', { name: 'Aralash' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Alohida sotishga qo'yish" })).not.toBeInTheDocument() // sets: never alone
  })

  it('"Aralash": a hidden dish goes on sale alone through the same row', async () => {
    const user = userEvent.setup()
    const open = menu({ status: 'open', sellMode: 'mixed', items: [setRow(), dishRow({ id: 12, dishId: 2, name: 'Salat', price: 12000 }), hiddenBread] })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/dishes': [plov, salad, bread],
      'GET /api/cook/sets': [lunchSet],
      'POST /api/cook/menus/5/items': hiddenBread,
    })

    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: "Alohida sotishga qo'yish" }))

    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ dishId: 3, price: 4000, portionLimit: null })
  })

  it('a set can be added after publishing (sets and mixed)', async () => {
    const user = userEvent.setup()
    const other = { ...lunchSet, id: 41, name: 'Katta set', price: 50000 }
    const open = menu({ status: 'open', sellMode: 'sets', items: [setRow(), hiddenPlov, hiddenBread] })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/dishes': [plov, bread],
      'GET /api/cook/sets': [lunchSet, other, { ...lunchSet, id: 42, name: 'Eski set', hasArchivedDish: true }],
      'POST /api/cook/menus/5/items': setRow({ id: 22, setId: 41, name: 'Katta set' }),
    })

    renderCook(api, { name: 'menu', id: 5 })
    await user.selectOptions(await screen.findByLabelText("Set qo'shish"), '41')
    await user.click(screen.getAllByRole('button', { name: "Qo'shish" })[0]!)

    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ setId: 41, price: 50000, portionLimit: 12 })
    expect(within(screen.getByLabelText("Set qo'shish")).queryByRole('option', { name: /Eski set/ })).not.toBeInTheDocument()
    expect(screen.queryByLabelText("Taom qo'shish")).not.toBeInTheDocument() // sets: no dish alone
  })
})

describe('Setlar (step 17): summary, orders, reports', () => {
  const summary: MenuSummary = {
    menuId: 5, date: '2026-12-05', status: 'closed', final: true, orders: 2, total: 110000,
    kitchen: [
      { dishId: 1, name: 'Plov', qty: 9, sources: [{ setName: 'Tushlik set', qty: 5 }, { setName: null, qty: 4 }] },
      { dishId: 3, name: 'Non', qty: 10, sources: [{ setName: 'Tushlik set', qty: 10 }] },
    ],
    sets: [{ menuItemId: 21, name: 'Tushlik set', qty: 5 }],
    addresses: [{
      addressId: 3, name: 'IT Park', kind: 'shared', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null,
      landmark: null, note: null, contactName: null, contactPhone: null, orders: 1, total: 110000, cash: 0,
      packing: [{
        orderId: 31, customerName: 'Dilnoza', comment: null, total: 102000, paymentMethod: 'cash', paidStatus: 'paid', late: false,
        items: [
          { menuItemId: 11, name: 'Plov', qty: 1, isSet: false, components: [] },
          { menuItemId: 21, name: 'Tushlik set', qty: 2, isSet: true, components: [{ dishId: 1, name: 'Plov', qty: 1 }, { dishId: 3, name: 'Non', qty: 2 }] },
        ],
      }],
    }],
  }

  it('Xulosa: sold sets, the kitchen per dish with its sources, a set packed with its composition', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus/5/summary': summary, 'GET /api/cook/menus/5': menu({ status: 'closed' }) })

    renderCook(api, { name: 'summary', menuId: 5 })

    const sold = await screen.findByRole('region', { name: 'Sotilgan setlar' })
    expect(sold).toHaveTextContent('Tushlik set × 5')
    const kitchen = screen.getByRole('region', { name: "Oshxona ro'yxati" })
    expect(kitchen).toHaveTextContent('Plov × 9')
    expect(kitchen).toHaveTextContent('Tushlik set: 5 · alohida: 4')
    expect(kitchen).toHaveTextContent('Non × 10')
    const packing = screen.getByRole('region', { name: "Qadoqlash ro'yxati" })
    expect(packing).toHaveTextContent('Plov × 1, Tushlik set × 2')
    expect(packing).toHaveTextContent('Tushlik set: Plov, Non × 2')
  })

  it('a phone order offers the set, never a hidden row', async () => {
    const open = menu({ status: 'open', sellMode: 'sets', items: [setRow(), hiddenPlov, hiddenBread] })
    const { api } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
    })

    renderCook(api, { name: 'order-new', menuId: 5 })

    expect(await screen.findByLabelText('Tushlik set soni')).toBeInTheDocument()
    expect(screen.getByText(/Plov, Non × 2/)).toBeInTheDocument()
    expect(screen.queryByLabelText('Plov soni')).not.toBeInTheDocument()
    expect(screen.queryByLabelText('Non soni')).not.toBeInTheDocument()
  })

  it('reports mark a set row', async () => {
    const report: CookReport = {
      granularity: 'day', today: '2026-12-05',
      buckets: [{ start: '2026-12-05', end: '2026-12-05', orders: 1, sales: 108000, received: 0, refunded: 0, net: 0 }],
      selected: { start: '2026-12-05', end: '2026-12-05', orders: 1, sales: 108000, received: 0, refunded: 0, net: 0 },
      averageCheck: 108000,
      dishes: [
        { dishId: null, setId: 40, isSet: true, name: 'Tushlik set', qty: 3, total: 108000 },
        { dishId: 1, setId: null, isSet: false, name: 'Plov', qty: 1, total: 30000 },
      ],
      addresses: [],
      unpaid: { total: 0, ledgerDebt: 0, customers: 0 },
    }
    const { api } = fakeApi({ 'GET /api/cook/reports?granularity=day': report })

    renderCook(api, { name: 'reports' })

    const set = await screen.findByText('Tushlik set')
    await waitFor(() => expect(set.closest('li')).toHaveTextContent('Set'))
    expect(screen.getByText('Plov').closest('li')).not.toHaveTextContent('Set')
  })
})
