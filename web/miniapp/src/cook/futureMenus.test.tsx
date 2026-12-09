import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import type { MenuOrders, UpcomingMenu } from '../api/types.ts'
import { doneChecklist, menu, plov, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const noOrders: MenuOrders = { orders: [], dishes: [], addresses: [] }
const tomorrowOrders: MenuOrders = { orders: [], dishes: [{ menuItemId: 61, name: 'Manti', qty: 3 }], addresses: [] }

function upcoming(overrides: Partial<UpcomingMenu> & Pick<UpcomingMenu, 'id' | 'date'>): UpcomingMenu {
  return { status: 'open', deadlineAt: `${overrides.date}T06:00:00Z`, publishAt: null, orders: 0, total: 0, ...overrides }
}

const todayMenu = menu({ id: 5, date: '2026-12-05', status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })

describe('future menus for the cook', () => {
  it('"Bugun" lists the later menus below today\'s, each with its orders, total, "Menyu" and "Buyurtmalar"', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({
        menu: todayMenu,
        upcoming: [
          upcoming({ id: 6, date: '2026-12-06', orders: 3, total: 105000 }),
          upcoming({ id: 8, date: '2026-12-08', status: 'scheduled', publishAt: '2026-12-07T13:00:00Z' }),
        ],
      }),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/menus/5': todayMenu,
      'GET /api/cook/menus/6': menu({ id: 6, date: '2026-12-06', status: 'open' }),
      'GET /api/cook/menus/6/orders': tomorrowOrders,
    })

    renderCook(api)

    const section = await screen.findByRole('region', { name: 'Kelgusi menyular' })
    const cards = within(section).getAllByRole('listitem')
    expect(cards).toHaveLength(2)
    expect(within(cards[0]!).getByText('Ertaga, 06.12.2026')).toBeInTheDocument()
    expect(within(cards[0]!).getByText('Qabul ochiq')).toBeInTheDocument()
    expect(within(cards[0]!).getByText('Buyurtma 11:00 gacha')).toBeInTheDocument()
    expect(within(cards[0]!).getByText('buyurtma').closest('div')).toHaveTextContent('3')
    expect(within(cards[0]!).getByText("so'm jami").closest('div')).toHaveTextContent('105 000')
    expect(within(cards[1]!).getByText('08.12.2026')).toBeInTheDocument()
    expect(within(cards[1]!).getByText("18:00 da e'lon qilinadi")).toBeInTheDocument()

    await user.click(within(cards[0]!).getByRole('button', { name: 'Buyurtmalar' }))

    expect(await screen.findByText('Manti × 3')).toBeInTheDocument()
    const chips = screen.getByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getByRole('button', { name: /^Ertaga/ })).toHaveAttribute('aria-current', 'true')
    expect(calls.some((call) => call.path === '/api/cook/menus/6/orders')).toBe(true)
  })

  it('the orders day switcher has today, an earlier day still open and later published days, not drafts', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({
        menu: todayMenu,
        orders: 4,
        upcoming: [
          upcoming({ id: 6, date: '2026-12-06', orders: 3 }),
          upcoming({ id: 7, date: '2026-12-07', status: 'draft' }),
          upcoming({ id: 8, date: '2026-12-08', status: 'scheduled' }),
          upcoming({ id: 9, date: '2026-12-09', status: 'closed', orders: 1 }),
        ],
        stillOpen: [upcoming({ id: 4, date: '2026-12-04', orders: 2 })],
      }),
      'GET /api/cook/menus/5': todayMenu,
      'GET /api/cook/menus/5/orders': noOrders,
      'GET /api/cook/menus/6': menu({ id: 6, date: '2026-12-06', status: 'open' }),
      'GET /api/cook/menus/6/orders': tomorrowOrders,
    })

    renderCook(api, { name: 'orders' })

    const chips = await screen.findByRole('navigation', { name: 'Menyu kuni' })
    expect(within(chips).getAllByRole('button').map((chip) => chip.textContent)).toEqual(['Kecha2', 'Bugun4', 'Ertaga3', '9-dekabr1'])
    expect(within(chips).getByRole('button', { name: /^Bugun/ })).toHaveAttribute('aria-current', 'true')
    await vi.waitFor(() => expect(calls.some((call) => call.path === '/api/cook/menus/5/orders')).toBe(true))

    await user.click(within(chips).getByRole('button', { name: /^Ertaga/ }))

    expect(await screen.findByText('Manti × 3')).toBeInTheDocument()
    expect(screen.getByText('Ertaga, 06.12.2026')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Buyurtma qo'shish/ })).toBeInTheDocument()
  })

  it('without a menu today the orders screen opens the first later day taking orders', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today({ upcoming: [upcoming({ id: 7, date: '2026-12-07', status: 'draft' }), upcoming({ id: 8, date: '2026-12-08', orders: 1 })] }),
      'GET /api/cook/menus/8': menu({ id: 8, date: '2026-12-08', status: 'open' }),
      'GET /api/cook/menus/8/orders': tomorrowOrders,
    })

    renderCook(api, { name: 'orders' })

    expect(await screen.findByText('Manti × 3')).toBeInTheDocument()
    expect(screen.queryByText("Bugun menyu yo'q")).not.toBeInTheDocument()
  })

  it("a later open menu's page can extend its deadline or close it now", async () => {
    const user = userEvent.setup()
    const later = menu({ id: 6, date: '2026-12-06', status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/6': later,
      'GET /api/cook/groups': [],
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/sets': [],
      'POST /api/cook/menus/6/extend-deadline': later,
      'POST /api/cook/menus/6/close-now': { ...later, status: 'closed' },
    })

    renderCook(api, { name: 'menu', id: 6 })

    const section = await screen.findByRole('region', { name: 'Qabul' })
    await user.click(within(section).getByRole('button', { name: "Deadline'ni uzaytirish (+15 daqiqa)" }))
    await vi.waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/menus/6/extend-deadline')).toBe(true))
    await user.click(within(section).getByRole('button', { name: 'Qabulni hozir yopish' }))
    await user.click(within(section).getByRole('button', { name: 'Ha, hozir yopish' }))
    await vi.waitFor(() => expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/menus/6/close-now')).toBe(true))
  })
})
