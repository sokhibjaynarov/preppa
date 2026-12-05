import { screen } from '@testing-library/react'
import { describe, expect, it, vi } from 'vitest'
import { customerMenu, customerOrder, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { doneChecklist, menu, today } from '../test/fixtures.ts'
import { renderCook } from '../test/renderCook.tsx'
import { renderCustomer } from '../test/renderCustomer.tsx'

// SPEC "Manzillar va xarita": MapLibre loads only on an address or map screen; menu, cart and orders never load it.
const loader = vi.hoisted(() => ({ loadMap: vi.fn(() => new Promise(() => {})) }))
vi.mock('./loadMap.ts', () => ({ loadMap: loader.loadMap, mapTiming: { loadTimeoutMs: 10_000 } }))

describe('MapLibre stays lazy', () => {
  it('is not loaded by the customer menu, cart and orders', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/today': customerMenu(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/orders?limit=20': { orders: [customerOrder()], nextBefore: null },
      'GET /api/customer/orders/40': customerOrder(),
      'GET /api/customer/balance': { debt: 0, ledgerBalance: 0, openCreditOrders: 0, creditLimit: null, card: null },
    })
    const view = renderCustomer(api)
    expect(await screen.findByRole('heading', { name: 'Bugungi menyu' })).toBeInTheDocument()
    view.unmount()

    renderCustomer(api, { menuId: 5 })
    expect(await screen.findByText('Plov')).toBeInTheDocument()

    expect(loader.loadMap).not.toHaveBeenCalled()
  })

  it("is not loaded by the cook's today and orders screens", async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }), orders: 2, total: 70000 }),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/menus/5/orders': { orders: [], dishes: [], addresses: [] },
      'GET /api/cook/menus/5': menu({ status: 'open' }),
    })
    const view = renderCook(api, { name: 'today' })
    expect(await screen.findByText('buyurtma')).toBeInTheDocument()
    view.unmount()

    renderCook(api, { name: 'orders', menuId: 5 })
    await screen.findByRole('heading', { name: 'Buyurtmalar' })

    expect(loader.loadMap).not.toHaveBeenCalled()
  })
})
