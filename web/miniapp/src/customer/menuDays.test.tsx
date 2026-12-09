import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import { catalogDishes, customerMenu, customerOrder, groupRef, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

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
