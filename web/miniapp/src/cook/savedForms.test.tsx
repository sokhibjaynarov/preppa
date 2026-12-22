import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { Address } from '../api/types.ts'
import type { ApiClient } from '../api/client.ts'
import { menu, plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { CookApp } from './CookApp.tsx'
import type { CookRoute } from './routes.ts'

/** Like the real app: an answer stays "fresh" for a while, so a form opened again reads it from the cache. */
function renderCached(api: ApiClient, stack: CookRoute[]) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, staleTime: 5_000 } } })
  render(
    <QueryClientProvider client={client}>
      <CookApp api={api} initialRoute={stack} />
    </QueryClientProvider>,
  )
}

const address: Address = {
  id: 3, name: 'IT Park', lat: 41.3, lng: 69.2, addressText: null, entrance: null, floor: null, apartment: null,
  landmark: null, note: null, contactName: null, contactPhone: null, active: true,
} as Address

describe('a form opened again shows what was saved', () => {
  it('address', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/addresses': [address],
      'GET /api/cook/addresses/3': address,
      'GET /api/maps/config': { styleUrl: null },
      'PUT /api/cook/addresses/3': (body: unknown) => ({ ...address, ...(body as object) }),
    })
    renderCached(api, [{ name: 'addresses' }])
    await user.click(await screen.findByRole('button', { name: /IT Park/ }))
    await user.type(await screen.findByLabelText("Mas'ul telefoni"), '+998901234567')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    await user.click(await screen.findByRole('button', { name: /IT Park/ }))

    expect(await screen.findByLabelText("Mas'ul telefoni")).toHaveValue('+998901234567')
  })

  it("a draft menu's edit", async () => {
    const user = userEvent.setup()
    const draft = menu()
    const { api } = fakeApi({
      'GET /api/cook/menus/5': draft,
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/sets': [],
      'GET /api/cook/groups': [],
      'GET /api/cook/bonuses': [],
      'GET /api/cook/settings': { language: 'uz' },
      'GET /api/cook/bonus-defaults?date=2026-12-05': { dishes: {}, sets: {} },
      'PUT /api/cook/menus/5': { ...draft, items: [{ ...draft.items[0]!, price: 35000 }] },
    })
    renderCached(api, [{ name: 'menu', id: 5 }])
    await user.click(await screen.findByRole('button', { name: 'Tahrirlash' }))
    const price = await screen.findByLabelText('Narx')
    await user.clear(price)
    await user.type(price, '35000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    await user.click(await screen.findByRole('button', { name: 'Tahrirlash' }))

    expect(await screen.findByLabelText('Narx')).toHaveValue('35000')
  })
})
