import { screen, within } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import type { MenuSummary, SummaryAddress } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

// Q3 + Q12: the summary's delivery stops on a map; a phone customer's address without a point is only in the list.
const maplibre = vi.hoisted(() => ({ fake: null as unknown as ReturnType<typeof import('../map/fakeMaplibre.ts').createFakeMaplibre> }))
vi.mock('maplibre-gl', async () => {
  const { createFakeMaplibre } = await import('../map/fakeMaplibre.ts')
  maplibre.fake = createFakeMaplibre()
  return maplibre.fake.module
})
vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => true }))
await import('maplibre-gl')

const blank = { addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null }
const stop = (overrides: Partial<SummaryAddress>): SummaryAddress => ({
  addressId: 0, name: '', kind: 'shared', lat: null, lng: null, ...blank, contactName: null, contactPhone: null,
  orders: 1, total: 35000, cash: 0, packing: [], ...overrides,
})

const summary: MenuSummary = {
  menuId: 5, date: '2026-12-05', status: 'closed', final: true, orders: 3, total: 105000,
  kitchen: [{ dishId: 1, name: 'Plov', qty: 3, sources: [] }],
  sets: [],
  addresses: [
    stop({ addressId: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, contactName: 'Zuhra' }),
    stop({ addressId: 30, name: 'Uy', kind: 'personal', lat: 41.2875, lng: 69.2041, addressText: "Navoiy ko'chasi 12", contactName: 'Aziz' }),
    stop({ addressId: 31, name: 'Uy', kind: 'personal', addressText: 'Chilonzor 9-kvartal, 14-uy', contactName: 'Malika', contactPhone: '+998905557788' }),
  ],
}

describe('Xulosa map', () => {
  beforeEach(() => maplibre.fake?.reset())

  it('puts the stops with a point on the map, numbered as in the delivery list; the rest only in the list', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus/5/summary': summary, 'GET /api/maps/config': { styleUrl: 'https://tiles.example.test/s' } })

    renderCook(api, { name: 'summary', menuId: 5 })

    const delivery = await screen.findByRole('region', { name: "Yetkazish ro'yxati" })
    expect(within(delivery).getByText('Chilonzor 9-kvartal, 14-uy')).toBeInTheDocument()
    expect(within(delivery).getByRole('region', { name: 'Xarita' })).toBeInTheDocument()
    await vi.waitFor(() => expect(maplibre.fake.markers).toHaveLength(2))
    expect(maplibre.fake.markers.map((marker) => marker.getElement().getAttribute('aria-label'))).toEqual(['1. IT Park', '2. Aziz (Uy)'])
  })

  // Step 14: an admin acting as the cook gets a personal stop with no place field and no point.
  it("keeps a hidden personal stop off the map and names it 'Shaxsiy manzil'", async () => {
    const hidden: MenuSummary = {
      ...summary,
      addresses: [
        stop({ addressId: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, contactName: 'Zuhra', cash: 35000 }),
        stop({ addressId: 30, name: null, kind: 'personal', contactName: 'Aziz', cash: 35000, hidden: true }),
      ],
    }
    const { api } = fakeApi({ 'GET /api/cook/menus/5/summary': hidden, 'GET /api/maps/config': { styleUrl: 'https://tiles.example.test/s' } })

    renderCook(api, { name: 'summary', menuId: 5 })

    const delivery = await screen.findByRole('region', { name: "Yetkazish ro'yxati" })
    expect(within(delivery).getByText('2. Aziz (Shaxsiy manzil): 1 ta')).toBeInTheDocument()
    expect(within(delivery).getByRole('button', { name: "Shaxsiy manzil: naqd hammasi to'landi" })).toBeInTheDocument()
    await vi.waitFor(() => expect(maplibre.fake.markers).toHaveLength(1))
    expect(maplibre.fake.markers[0]!.getElement().getAttribute('aria-label')).toBe('1. IT Park')
  })
})
