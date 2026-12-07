import { focusManager } from '@tanstack/react-query'
import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeAll, beforeEach, describe, expect, it, vi } from 'vitest'
import { ORDERS_REFETCH_MS } from './queries.ts'
import { doneChecklist, menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

describe('Today (Bugun)', () => {
  it('shows the start checklist while setup is unfinished', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': { ...doneChecklist, groups: 0, mainMiniApp: false, menuCreated: false },
    })

    renderCook(api)

    const checklist = await screen.findByRole('region', { name: 'Boshlash' })
    await userEvent.setup().click(within(checklist).getByRole('button', { name: /Sozlashni tugating/ }))
    expect(within(checklist).getByText('Bot tayyor').closest('li')).toHaveAttribute('data-done', 'true')
    expect(within(checklist).getByText("Botni Telegram guruhingizga qo'shing").closest('li')).toHaveAttribute('data-done', 'false')
    expect(within(checklist).getByText('Botda Mini App yoqilishini kuting').closest('li')).toHaveAttribute('data-done', 'false')
    expect(screen.getByText("Menyu yo'q")).toBeInTheDocument()
  })

  it('shows the nearest upcoming menu instead of "no menu" when only a later day has one', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({
        date: '2026-12-07',
        next: { id: 9, date: '2026-12-08', status: 'open', deadlineAt: '2026-12-08T06:00:00Z', publishAt: null, orders: 2, total: 64000 },
      }),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/menus/9': menu({ id: 9, status: 'open', date: '2026-12-08' }),
    })

    renderCook(api)

    const card = await screen.findByRole('region', { name: 'Keyingi menyu' })
    expect(within(card).getByText('Ertaga, 08.12.2026')).toBeInTheDocument()
    expect(within(card).getByText(/Qabul ochiq/)).toBeInTheDocument()
    expect(within(card).getByText('Buyurtma 11:00 gacha')).toBeInTheDocument()
    expect(within(card).getByText('buyurtma').closest('div')).toHaveTextContent('2')
    expect(within(card).getByText("so'm jami").closest('div')).toHaveTextContent('64 000')
    expect(screen.queryByText("Menyu yo'q")).not.toBeInTheDocument()
    await user.click(within(card).getByRole('button', { name: 'Menyuni ochish' }))
    await vi.waitFor(() => expect(calls).toContainEqual(expect.objectContaining({ method: 'GET', path: '/api/cook/menus/9' })))
  })

  it('labels a menu further ahead with its date only, and offers a new menu when there is none at all', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/today': today({
        date: '2026-12-07',
        next: { id: 9, date: '2026-12-10', status: 'draft', deadlineAt: '2026-12-10T06:00:00Z', publishAt: null, orders: 0, total: 0 },
      }),
      'GET /api/cook/start': doneChecklist,
    })

    const { unmount } = renderCook(api)
    expect(await screen.findByText('10.12.2026')).toBeInTheDocument()
    expect(screen.queryByText(/Ertaga/)).not.toBeInTheDocument()
    unmount()

    const empty = fakeApi({ 'GET /api/cook/today': today({ date: '2026-12-07' }), 'GET /api/cook/start': doneChecklist })
    renderCook(empty.api)
    expect(await screen.findByText("Menyu yo'q")).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Yangi menyu' }))
    expect(await screen.findByRole('heading', { name: 'Yangi menyu' })).toBeInTheDocument()
  })

  it('shows the menu, order totals and address bonus progress; hides a finished checklist', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today({
        menu: menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }),
        orders: 3,
        total: 70000,
        personalOrders: 1,
        addresses: [
          {
            addressId: 3,
            name: 'IT Park',
            orders: 2,
            bonuses: [{ ruleId: 1, type: 'free_delivery', threshold: 3, reached: false, remaining: 1, giftText: null, discountPercent: null }],
          },
        ],
      }),
      'GET /api/cook/start': doneChecklist,
    })

    renderCook(api)

    expect((await screen.findByText('buyurtma')).closest('div')).toHaveTextContent('3')
    expect(screen.getByText("so'm jami").closest('div')).toHaveTextContent('70 000')
    // Personal addresses: only counted, no bonus (SPEC "Bonus faqat umumiy manzilda").
    expect(screen.getByText('Shaxsiy manzillarga: 1 ta')).toBeInTheDocument()
    const address = screen.getByText('IT Park').closest('li')!
    expect(within(address).getByText('2 ta')).toBeInTheDocument()
    const bar = within(address).getByRole('progressbar', { name: 'IT Park' })
    expect(bar).toHaveAttribute('aria-valuenow', '2')
    expect(bar).toHaveAttribute('aria-valuemax', '3')
    expect(within(address).getByText('Tekin yetkazishgacha yana 1 ta')).toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Boshlash' })).not.toBeInTheDocument()
  })

  it('a closed menu offers the courier link and the summary right on Bugun; an open or delivered one does not offer the link', async () => {
    const user = userEvent.setup()
    const closed = menu({ status: 'closed', deadlineAt: '2026-12-05T05:00:00Z' })
    const first = fakeApi({
      'GET /api/cook/today': today({ menu: closed }),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/menus/5/summary': { menuId: 5, date: '2026-12-05', status: 'closed', final: true, orders: 0, total: 0, kitchen: [], addresses: [] },
      'GET /api/cook/menus/5/courier-links': { addresses: [], links: [] },
      'GET /api/cook/settings': { displayName: 'Malika opa' },
    })
    const { unmount } = renderCook(first.api)

    await user.click(await screen.findByRole('button', { name: 'Kuryerga havola' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Kuryer' })).toBeInTheDocument()
    unmount()

    for (const status of ['open', 'delivered'] as const) {
      const other = fakeApi({ 'GET /api/cook/today': today({ menu: menu({ status, deadlineAt: '2099-01-01T06:00:00Z' }) }), 'GET /api/cook/start': doneChecklist })
      const view = renderCook(other.api)
      await screen.findByRole('button', { name: 'Buyurtmalar' })
      expect(screen.queryByRole('button', { name: 'Kuryerga havola' })).not.toBeInTheDocument()
      view.unmount()
    }
  })

  it('closes orders now after a confirmation', async () => {
    const user = userEvent.setup()
    const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
    const { api, calls } = fakeApi({
      'GET /api/cook/today': today({ menu: open }),
      'GET /api/cook/start': doneChecklist,
      'POST /api/cook/menus/5/close-now': { ...open, deadlineAt: '2026-12-05T05:00:00Z' },
    })

    renderCook(api)
    await user.click(await screen.findByRole('button', { name: 'Qabulni hozir yopish' }))
    expect(calls.some((call) => call.path.endsWith('/close-now'))).toBe(false)
    await user.click(screen.getByRole('button', { name: 'Ha, hozir yopish' }))

    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/cook/menus/5/close-now')).toBe(true)
  })

  it('moves between tabs', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/dishes': [],
    })

    renderCook(api)
    await user.click(screen.getByRole('button', { name: 'Taomlar' }))

    expect(await screen.findByRole('heading', { level: 1, name: 'Taomlar' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Taomlar' })).toHaveAttribute('aria-current', 'page')
  })
})

describe('Today (Bugun) refreshes itself', () => {
  // The screen is a lazy chunk: load it for real, before the clock is faked.
  beforeAll(() => import('./screens/TodayScreen.tsx'))
  beforeEach(() => vi.useFakeTimers())
  afterEach(() => {
    focusManager.setFocused(undefined)
    vi.useRealTimers()
  })

  /** Lets answers and lazy screens through (far less than the 10 s poll). */
  const settle = async () => {
    for (let i = 0; i < 5; i++) await act(() => vi.advanceTimersByTimeAsync(40))
  }

  function liveToday() {
    let orders = 3
    let total = 70_000
    const fake = fakeApi({
      'GET /api/cook/today': () => today({ menu: menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }), orders, total }),
      'GET /api/cook/start': doneChecklist,
    })
    const todayCalls = () => fake.calls.filter((call) => call.path === '/api/cook/today').length
    const setOrders = (count: number, sum: number) => {
      orders = count
      total = sum
    }
    return { ...fake, todayCalls, setOrders }
  }

  it('asks again after 10 s and shows the new order count and sum', async () => {
    const { api, todayCalls, setOrders } = liveToday()
    renderCook(api)
    await settle()
    expect(screen.getByText('buyurtma').closest('div')).toHaveTextContent('3')
    expect(screen.getByText("so'm jami").closest('div')).toHaveTextContent('70 000')
    expect(todayCalls()).toBe(1)

    setOrders(4, 95_000)
    await act(() => vi.advanceTimersByTimeAsync(ORDERS_REFETCH_MS))
    await settle()

    expect(todayCalls()).toBe(2)
    expect(screen.getByText('buyurtma').closest('div')).toHaveTextContent('4')
    expect(screen.getByText("so'm jami").closest('div')).toHaveTextContent('95 000')
  })

  it('sends nothing while the app is in the background', async () => {
    const { api, todayCalls } = liveToday()
    renderCook(api)
    await settle()
    expect(todayCalls()).toBe(1)

    focusManager.setFocused(false)
    await act(() => vi.advanceTimersByTimeAsync(ORDERS_REFETCH_MS * 3))

    expect(todayCalls()).toBe(1)
  })
})
