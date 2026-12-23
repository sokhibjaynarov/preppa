import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerOrder } from '../api/customerTypes.ts'
import { customerMenu, customerOrder, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

/** Telegram's "back" button: the way out of an order to the menu it was opened from. */
const telegram = vi.hoisted(() => ({ back: null as (() => void) | null }))
vi.mock('@tma.js/sdk-react', () => {
  const outside = () => {
    throw new Error('outside Telegram')
  }
  const feature = new Proxy({}, { get: () => outside })
  return {
    init: outside,
    retrieveRawInitData: () => undefined,
    retrieveLaunchParams: outside,
    backButton: {
      isMounted: () => true,
      show: () => {},
      hide: () => {},
      onClick: (handler: () => void) => {
        telegram.back = handler
        return () => {
          telegram.back = null
        }
      },
    },
    hapticFeedback: feature,
    mainButton: feature,
    miniApp: feature,
    themeParams: feature,
    viewport: feature,
  }
})

const delivered = customerOrder({ id: 30, menuId: 4, menuDate: '2026-12-04', status: 'delivered', editable: false })

/** The menu of the 5th with the customer's order 40, which they cancel; `menuAfter`: whether the menu can be read again then. */
function kitchen({ ordered = true, menuAfter = 'loads' }: { ordered?: boolean; menuAfter?: 'loads' | 'fails' } = {}) {
  let order: CustomerOrder | null = ordered ? customerOrder() : null
  const live = () => (order && order.status !== 'cancelled' ? order.id : null)
  return fakeApi({
    'GET /api/customer/me': me(),
    'GET /api/customer/addresses': [itPark],
    'GET /api/customer/balance': { debt: 0, card: null },
    'GET /api/customer/orders?limit=20': () => ({ orders: [...(order ? [order] : []), delivered], nextBefore: null }),
    'GET /api/customer/menus/available': () => menuDays([menuDay({ id: 5, date: '2026-12-05', myOrderId: live() })]),
    'GET /api/customer/menus/5': () => {
      if (order?.status === 'cancelled' && menuAfter === 'fails') throw new NetworkError()
      return customerMenu({ myOrderId: live() })
    },
    'GET /api/customer/orders/40': () => order,
    'POST /api/customer/menus/5/orders': () => {
      // Made on another device since this menu was read.
      order = customerOrder()
      throw new ApiError(409, { code: 'already_ordered', existingOrderId: 40 })
    },
    'POST /api/customer/orders/40/cancel': () => {
      order = customerOrder({ status: 'cancelled', editable: false })
      return { order }
    },
  })
}

type User = ReturnType<typeof userEvent.setup>

const ways: [string, boolean, (user: User) => Promise<void>][] = [
  [
    '"Buyurtmani o\'zgartirish"',
    true,
    async (user) => {
      await user.click(await screen.findByRole('button', { name: /^05\.12\.2026/ }))
      await user.click(await screen.findByRole('button', { name: "Buyurtmani o'zgartirish" }))
    },
  ],
  [
    '"Takrorlash" with an order on every open day',
    true,
    async (user) => {
      const again = await screen.findAllByRole('button', { name: 'Takrorlash' })
      await user.click(again[again.length - 1]!)
    },
  ],
  [
    'an order that was there already (409 already_ordered)',
    false,
    async (user) => {
      await user.click(await screen.findByRole('button', { name: 'Menyu' }))
      await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
      await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
      await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
    },
  ],
]

describe('the menu that was opened for an order takes a new one once that order is cancelled', () => {
  beforeEach(() => {
    telegram.back = null
  })

  const cancelAndGoBack = async (user: User) => {
    await user.click(await screen.findByRole('button', { name: "Buyurtmamni ko'rish" }))
    await user.click(await screen.findByRole('button', { name: 'Buyurtmani bekor qilish' }))
    await user.click(screen.getByRole('button', { name: 'Ha, bekor qilish' }))
    await screen.findByText('Bekor qilingan')
    act(() => telegram.back!())
  }

  it.each(ways)('opened by %s', async (_, ordered, open) => {
    const user = userEvent.setup()
    const { api } = kitchen({ ordered })
    renderCustomer(api, { page: 'orders', menuId: null })
    await open(user)
    await cancelAndGoBack(user)

    expect(await screen.findByRole('button', { name: "Salat: qo'shish" })).toBeInTheDocument()
    expect(screen.queryByText(/Bu menyuga buyurtmangiz bor/)).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Salat: qo'shish" }))
    // The cancelled order's dishes are still in the cart: a new order, not a change of that one.
    expect(screen.getByRole('button', { name: "Buyurtma berish — 72 000 so'm" })).toBeInTheDocument()
  })

  it('also while the menu could not be read again and still names that order', async () => {
    const user = userEvent.setup()
    const { api } = kitchen({ menuAfter: 'fails' })
    renderCustomer(api)
    await cancelAndGoBack(user)

    expect(await screen.findByRole('button', { name: "Salat: qo'shish" })).toBeInTheDocument()
    expect(screen.queryByText(/Bu menyuga buyurtmangiz bor/)).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Buyurtma berish — 60 000 so'm" })).toBeInTheDocument()
  })
})
