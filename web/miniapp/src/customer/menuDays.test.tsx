import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import { catalogDishes, customerMenu, customerOrder, groupRef, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { customerKeys } from './queries.ts'

const tomorrowMenu = customerMenu({ id: 6, date: '2026-12-06', deadlineAt: '2099-12-06T06:00:00Z' })

describe('menu days (future menus for the customer)', () => {
  it('shows a chip per day with a menu, the launch menu selected, and switches days', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/menus/6': tomorrowMenu,
    })

    renderCustomer(api, { menuId: 5 })

    const chips = await screen.findByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getAllByRole('button').map((chip) => chip.textContent)).toEqual(['Bugun', 'Ertaga', '8-dekabr'])
    expect(within(chips).getByRole('button', { name: 'Bugun' })).toHaveAttribute('aria-current', 'true')
    expect(screen.getByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()

    await user.click(within(chips).getByRole('button', { name: 'Ertaga' }))

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    const after = screen.getByRole('navigation', { name: 'Menyu kuni' })
    expect(within(after).getByRole('button', { name: 'Ertaga' })).toHaveAttribute('aria-current', 'true')
    expect(within(after).getByRole('button', { name: 'Bugun' })).not.toHaveAttribute('aria-current')
    expect(calls.some((call) => call.path === '/api/customer/menus/6')).toBe(true)
  })

  it('without a launch menu opens the first day still taking orders: today closed, tomorrow open', async () => {
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([
        menuDay({ id: 5, date: '2026-12-05', status: 'closed', acceptingOrders: false }),
        menuDay({ id: 6, date: '2026-12-06' }),
      ]),
      'GET /api/customer/menus/6': tomorrowMenu,
    })

    renderCustomer(api, { menuId: null })

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    const chips = screen.getByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getByRole('button', { name: /Bugun/ })).toHaveTextContent('Bugun · yopildi')
    expect(within(chips).getByRole('button', { name: 'Ertaga' })).toHaveAttribute('aria-current', 'true')
    expect(calls.some((call) => call.path === '/api/customer/menus/today')).toBe(false)
  })

  it('names a later day in the title and marks a day the customer already ordered for', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([
        menuDay({ id: 5, date: '2026-12-05', myOrderId: 40 }),
        menuDay({ id: 7, date: '2026-12-08' }),
      ]),
      'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
      'GET /api/customer/orders/40': customerOrder(),
      'GET /api/customer/menus/7': customerMenu({ id: 7, date: '2026-12-08' }),
    })

    renderCustomer(api, { menuId: 5 })

    const chips = await screen.findByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getByRole('button', { name: /Bugun/ })).toHaveAccessibleName('Bugun, buyurtma berilgan')
    await user.click(within(chips).getByRole('button', { name: '8-dekabr' }))
    expect(await screen.findByRole('heading', { name: '8-dekabr menyusi' })).toBeInTheDocument()
  })

  it('shows no chips when only one day has a menu', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/5': customerMenu(),
    })

    renderCustomer(api, { menuId: 5 })

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Menyu kuni' })).not.toBeInTheDocument()
  })

  it('says there is no menu when no day has one', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([]),
    })

    renderCustomer(api, { menuId: null })

    expect(await screen.findByText("Bugungi menyu yo'q")).toBeInTheDocument()
  })

  it("the cart says which day the order is for (tomorrow's menu)", async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/6': tomorrowMenu,
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark],
    })

    renderCustomer(api, { menuId: 6, groupRef })

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('heading', { name: 'Savat' })
    expect(screen.getByText('Ertaga, 6-dekabr uchun buyurtma')).toBeInTheDocument()
    expect(screen.getByText(/Qabul .* gacha/)).toBeInTheDocument()
  })

  it('"Barcha taomlar" opens the read-only catalog by category and comes back', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/dishes': catalogDishes,
    })

    renderCustomer(api, { menuId: 5 })

    await user.click(await screen.findByRole('button', { name: 'Barcha taomlar' }))

    expect(await screen.findByRole('heading', { name: 'Barcha taomlar' })).toBeInTheDocument()
    expect(within(await screen.findByRole('region', { name: '1-taom' })).getByRole('heading', { name: 'Mastava' })).toBeInTheDocument()
    expect(within(screen.getByRole('region', { name: '2-taom' })).getByText("30 000 so'm")).toBeInTheDocument()
    expect(screen.getByRole('region', { name: 'Salat' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /qo'shish/ })).not.toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Menyuga qaytish' }))
    expect(await screen.findByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
  })

  it("the cook's customer view shows the day switcher too", async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me({ isPreview: true, profile: null }),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/5': customerMenu(),
    })

    renderCustomer(api, { menuId: 5 }, { preview: true })

    expect(await screen.findByRole('navigation', { name: 'Menyu kuni' })).toBeInTheDocument()
  })

  it('"Takrorlash" fills the cart of the first day still taking orders (tomorrow when today is closed)', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [customerOrder({ id: 30, menuId: 4, menuDate: '2026-12-04', status: 'delivered', editable: false })], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      'GET /api/customer/menus/available': menuDays([
        menuDay({ id: 5, date: '2026-12-05', status: 'closed', acceptingOrders: false }),
        menuDay({ id: 6, date: '2026-12-06' }),
      ]),
      'GET /api/customer/menus/6': tomorrowMenu,
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await user.click(await screen.findByRole('button', { name: 'Takrorlash' }))

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Buyurtma berish — / })).toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/customer/menus/today')).toBe(false)
  })

  it('"Takrorlash" skips a day the customer already ordered for: tomorrow, not today', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [customerOrder({ id: 30, menuId: 4, menuDate: '2026-12-04', status: 'delivered', editable: false })], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      'GET /api/customer/menus/available': menuDays([
        menuDay({ id: 5, date: '2026-12-05', myOrderId: 40 }),
        menuDay({ id: 6, date: '2026-12-06' }),
      ]),
      'GET /api/customer/menus/6': tomorrowMenu,
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await user.click(await screen.findByRole('button', { name: 'Takrorlash' }))

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/customer/menus/5')).toBe(false)
  })

  it('"Takrorlash" with an order on every open day opens that order and says so: nothing disappears without a word', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/orders?limit=20': { orders: [customerOrder({ id: 30, menuId: 4, menuDate: '2026-12-04', status: 'delivered', editable: false })], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', myOrderId: 40 })]),
      'GET /api/customer/menus/5': customerMenu({ myOrderId: 40 }),
      'GET /api/customer/orders/40': customerOrder({ items: [{ menuItemId: 12, dishId: 2, name: 'Salat', qty: 1, unitPrice: 12000, lineTotal: 12000 }] }),
    })
    renderCustomer(api, { page: 'orders', menuId: null })

    await user.click(await screen.findByRole('button', { name: 'Takrorlash' }))

    expect(await screen.findByText("Bu menyuga buyurtmangiz bor — uni o'zgartirishingiz mumkin")).toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Salat soni' })).toHaveTextContent('1')
    expect(screen.getByRole('button', { name: "Plov: qo'shish" })).toBeInTheDocument()
  })

  it('falls back to today\'s menu when the day list cannot be read', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': () => {
        throw new ApiError(500, { code: 'server_error' })
      },
      'GET /api/customer/menus/today': customerMenu(),
    })

    renderCustomer(api, { menuId: null })

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    await vi.waitFor(() => expect(screen.queryByRole('navigation', { name: 'Menyu kuni' })).not.toBeInTheDocument())
  })
})

/** Yesterday's menu, opened from its old group post. */
const yesterdayMenu = customerMenu({ id: 4, date: '2026-12-04', status: 'closed', acceptingOrders: false, deadlineAt: '2026-12-04T06:00:00Z' })

describe('a menu opened from an old button', () => {
  it("shows yesterday's closed menu with the day chips and leads to today's", async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/4': yesterdayMenu,
      'GET /api/customer/menus/5': customerMenu(),
    })

    renderCustomer(api, { menuId: 4 })

    expect(await screen.findByRole('heading', { name: '4-dekabr menyusi' })).toBeInTheDocument()
    expect(await screen.findByText("Qabul yopildi: menyuni faqat ko'rish mumkin")).toBeInTheDocument()
    const chips = await screen.findByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getAllByRole('button').map((chip) => chip.textContent)).toEqual(['Kecha · yopildi', 'Bugun'])
    expect(within(chips).getByRole('button', { name: /Kecha/ })).toHaveAttribute('aria-current', 'true')

    await user.click(screen.getByRole('button', { name: "Bugungi menyuga o'tish" }))

    expect(await screen.findByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: "Plov: qo'shish" })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /o'tish/ })).not.toBeInTheDocument()
  })

  it.each([
    ['2026-12-06', "Ertangi menyuga o'tish"],
    ['2026-12-08', "8-dekabr menyusiga o'tish"],
  ])('names the open day it leads to (%s)', async (date, name) => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([
        menuDay({ id: 5, date: '2026-12-05', status: 'closed', acceptingOrders: false }),
        menuDay({ id: 6, date }),
      ]),
      'GET /api/customer/menus/5': customerMenu({ status: 'closed', acceptingOrders: false }),
    })

    renderCustomer(api, { menuId: 5 })

    expect(await screen.findByRole('button', { name })).toBeInTheDocument()
  })

  it('offers no other day when none takes orders', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', status: 'closed', acceptingOrders: false })]),
      'GET /api/customer/menus/4': yesterdayMenu,
    })

    renderCustomer(api, { menuId: 4 })

    const chips = await screen.findByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getAllByRole('button').map((chip) => chip.textContent)).toEqual(['Kecha · yopildi', 'Bugun · yopildi'])
    expect(screen.queryByRole('button', { name: /o'tish/ })).not.toBeInTheDocument()
  })

  it('leads to the open day from a menu that is gone', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/4': () => {
        throw new ApiError(404, {})
      },
      'GET /api/customer/menus/5': customerMenu(),
    })

    renderCustomer(api, { menuId: 4 })

    await user.click(await screen.findByRole('button', { name: "Bugungi menyuga o'tish" }))
    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
  })

  it("does not say today's menu is missing when the missing one is an old button's", async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05', status: 'closed', acceptingOrders: false })]),
      'GET /api/customer/menus/4': () => {
        throw new ApiError(404, {})
      },
    })

    renderCustomer(api, { menuId: 4 })

    expect(await screen.findByText("Bu menyu endi yo'q")).toBeInTheDocument()
    expect(screen.queryByText("Bugungi menyu yo'q")).not.toBeInTheDocument()
    expect(await screen.findByRole('button', { name: 'Bugun · yopildi' })).toBeInTheDocument()
  })

  it('a menu cancelled while it is open leaves the screen: no dishes to order from, the open day is offered', async () => {
    let cancelled = false
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': () => menuDays(cancelled ? [menuDay({ id: 6, date: '2026-12-06' })] : [menuDay({ id: 5, date: '2026-12-05' }), menuDay({ id: 6, date: '2026-12-06' })]),
      'GET /api/customer/menus/5': () => {
        if (cancelled) throw new ApiError(404, {})
        return customerMenu()
      },
    })
    const { client } = renderCustomer(api, { menuId: 5 })
    await screen.findByRole('button', { name: "Plov: qo'shish" })

    cancelled = true
    await client.refetchQueries({ queryKey: customerKeys.menus })

    expect(await screen.findByText("Bu menyu endi yo'q")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Plov: qo'shish" })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Ertangi menyuga o'tish" })).toBeInTheDocument()
    expect(within(screen.getByRole('navigation', { name: 'Menyu kuni' })).getAllByRole('button').map((chip) => chip.textContent)).toEqual(['Ertaga'])
  })

  it('keeps the focus on the picked day chip', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/menus/6': tomorrowMenu,
    })
    renderCustomer(api, { menuId: 5 })

    await user.click(await screen.findByRole('button', { name: 'Ertaga' }))

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Ertaga' })).toHaveFocus()
  })

  it('the "Menyu" tab goes to the current menus, not back to the closed one', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' }), menuDay({ id: 6, date: '2026-12-06' })]),
      'GET /api/customer/menus/4': yesterdayMenu,
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/orders?limit=20': { orders: [], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
    })

    renderCustomer(api, { menuId: 4 })
    await screen.findByRole('heading', { name: '4-dekabr menyusi' })
    await user.click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    await screen.findByRole('heading', { name: 'Buyurtmalarim' })
    await user.click(screen.getByRole('button', { name: 'Menyu' }))

    expect(await screen.findByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: "Plov: qo'shish" })).toBeInTheDocument()
    expect(calls.at(-1)?.path).not.toBe('/api/customer/menus/4')
  })

  it("the \"Menyu\" tab comes back to the post's menu while it takes orders, with the post's group", async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/6': tomorrowMenu,
      'GET /api/customer/orders?limit=20': { orders: [], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark],
    })

    renderCustomer(api, { menuId: 6, groupRef })
    await screen.findByRole('heading', { name: 'Ertangi menyu' })
    await user.click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    await screen.findByRole('heading', { name: 'Buyurtmalarim' })
    await user.click(screen.getByRole('button', { name: 'Menyu' }))

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu' })).toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    expect(await screen.findByText(/IT Park/)).toBeInTheDocument()
  })

  it("without the day list the tab still comes back to the post's open menu, not to today's", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': () => {
        throw new ApiError(500, {})
      },
      'GET /api/customer/menus/6': tomorrowMenu,
      'GET /api/customer/orders?limit=20': { orders: [], nextBefore: null },
      'GET /api/customer/balance': { debt: 0, card: null },
    })

    renderCustomer(api, { menuId: 6 })
    await screen.findByRole('button', { name: "Plov: qo'shish" })
    await user.click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    await screen.findByRole('heading', { name: 'Buyurtmalarim' })
    await user.click(screen.getByRole('button', { name: 'Menyu' }))

    expect(await screen.findByRole('button', { name: "Plov: qo'shish" })).toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/customer/menus/today')).toBe(false)
  })

  it('stays on its day when the deadline passes: the next day is one tap away, not a jump', async () => {
    const days = { value: menuDays([menuDay({ id: 5, date: '2026-12-05' }), menuDay({ id: 6, date: '2026-12-06' })]) }
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': () => days.value,
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/menus/6': tomorrowMenu,
    })
    const { client } = renderCustomer(api, { menuId: null })
    await screen.findByRole('button', { name: "Plov: qo'shish" })

    days.value = menuDays([menuDay({ id: 5, date: '2026-12-05', status: 'closed', acceptingOrders: false }), menuDay({ id: 6, date: '2026-12-06' })])
    await client.refetchQueries({ queryKey: customerKeys.menuDays })

    expect(await screen.findByRole('button', { name: /Bugun · yopildi/ })).toHaveAttribute('aria-current', 'true')
    expect(screen.getByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
  })
})
