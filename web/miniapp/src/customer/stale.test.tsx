import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import { catalogDishes, customerMenu, customerOrder, customerSetItem, home, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const note = "Ma'lumot yangilanmadi"

/** The whole server; `down` makes every read fail from then on, or until it is up again. */
function server(overrides: Record<string, unknown> = {}) {
  const state = { down: false }
  const answers: Record<string, unknown> = {
    'GET /api/customer/me': me(),
    'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
    'GET /api/customer/menus/5': customerMenu({ items: [...customerMenu().items, customerSetItem()] }),
    'GET /api/customer/addresses': [itPark, home],
    'GET /api/customer/dishes': catalogDishes,
    'GET /api/customer/orders?limit=20': { orders: [customerOrder()], nextBefore: null },
    'GET /api/customer/orders/40': customerOrder(),
    'GET /api/customer/balance': { debt: 30000, card: null },
    ...overrides,
  }
  const routes = Object.fromEntries(
    Object.entries(answers).map(([key, answer]) => [
      key,
      () => {
        if (state.down) throw new NetworkError()
        return typeof answer === 'function' ? (answer as () => unknown)() : answer
      },
    ]),
  )
  return { ...fakeApi(routes), state }
}

type View = ReturnType<typeof renderCustomer>
const refreshAll = (client: View['client']) => act(() => client.refetchQueries({ type: 'active' }))

describe('a background refresh that fails (customer)', () => {
  beforeEach(() => window.sessionStorage.clear())

  it('keeps the menu, says so quietly, and the retry clears the note', async () => {
    const user = userEvent.setup()
    const { api, state } = server()
    const { client } = renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))

    state.down = true
    await refreshAll(client)

    expect(await screen.findByText(note)).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByRole('status', { name: 'Plov soni' })).toHaveTextContent('1')

    state.down = false
    await user.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))
    await waitFor(() => expect(screen.queryByText(note)).not.toBeInTheDocument())
  })

  it('keeps the focus on the retry while it works, then on the heading of the screen (keyboard)', async () => {
    const user = userEvent.setup()
    const { api, state } = server()
    const { client } = renderCustomer(api)
    await screen.findByRole('heading', { name: 'Plov' })
    state.down = true
    await refreshAll(client)

    const retry = await screen.findByRole('button', { name: 'Qaytadan urinish' })
    act(() => retry.focus())
    await user.keyboard('{Enter}')
    await screen.findByText(note)
    expect(retry).toHaveFocus()

    state.down = false
    await user.keyboard('{Enter}')
    await waitFor(() => expect(screen.queryByText(note)).not.toBeInTheDocument())
    expect(screen.getByRole('heading', { level: 1 })).toHaveFocus()
  })

  it('keeps the balance and the orders, with one note for both', async () => {
    const { api, state } = server()
    const { client } = renderCustomer(api, { page: 'orders' })
    await screen.findByText(/30 000 so'm/)
    await screen.findByRole('button', { name: /Plov × 2/ })

    state.down = true
    await refreshAll(client)

    expect(await screen.findAllByText(note)).toHaveLength(1)
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByText(/30 000 so'm/)).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Plov × 2/ })).toBeInTheDocument()
  })

  it('keeps the order, the profile, the catalog and a set', async () => {
    const user = userEvent.setup()
    const { api, state } = server()
    const { client } = renderCustomer(api)
    const failsOver = async (shown: () => HTMLElement) => {
      state.down = true
      await refreshAll(client)
      expect(await screen.findByText(note)).toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
      expect(shown()).toBeInTheDocument()
      state.down = false
      await refreshAll(client)
      await waitFor(() => expect(screen.queryByText(note)).not.toBeInTheDocument())
    }

    await user.click(await screen.findByRole('button', { name: "Tushlik set: tarkibini ko'rish" }))
    await screen.findByRole('heading', { name: 'Tushlik set', level: 1 })
    await failsOver(() => screen.getByRole('region', { name: 'Tarkibi' }))

    await user.click(screen.getByRole('button', { name: 'Menyu' }))
    await user.click(await screen.findByRole('button', { name: 'Barcha taomlar' }))
    await screen.findByRole('heading', { name: 'Mastava' })
    await failsOver(() => screen.getByRole('heading', { name: 'Mastava' }))

    await user.click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    await user.click(await screen.findByRole('button', { name: /Plov × 2/ }))
    await screen.findByText('Manzil: IT Park')
    await failsOver(() => screen.getByText('Manzil: IT Park'))

    await user.click(screen.getByRole('button', { name: 'Profil' }))
    await screen.findByText('Uy, 4-qavat')
    await failsOver(() => screen.getByText('Uy, 4-qavat'))
  })

  it('keeps the address list open in the cart', async () => {
    const user = userEvent.setup()
    const { api, state } = server()
    const { client } = renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await user.click(await screen.findByRole('button', { name: 'Manzilni almashtirish' }))
    await screen.findByRole('button', { name: /^Uy, 4-qavat/ })

    state.down = true
    await refreshAll(client)

    expect(await screen.findByText(note)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /^Uy, 4-qavat/ }))
    expect(screen.getByText('Uy, 4-qavat')).toBeInTheDocument()
    expect(screen.getByRole('button', { name: /Tasdiqlash/ })).toBeInTheDocument()
  })

  it('without anything to show, a screen gives the error with a retry and no note', async () => {
    const user = userEvent.setup()
    sessionStorage.setItem('preppa.cart.42.5', JSON.stringify({ lines: { 11: 1 }, comment: '', paymentMethod: 'cash', clientRequestId: null, editingOrderId: null, original: {}, addressId: null }))
    const { api, state } = server()
    state.down = true
    renderCustomer(api)

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Server bilan aloqa yo'q")
    expect(screen.queryByText(note)).not.toBeInTheDocument()
    state.down = false
    await user.click(within(alert).getByRole('button', { name: 'Qaytadan urinish' }))
    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
  })

  it('a menu cancelled while its cart is open: the cart says so and leads to the menu', async () => {
    const user = userEvent.setup()
    let cancelled = false
    const { api } = server({
      'GET /api/customer/menus/5': () => {
        if (cancelled) throw new ApiError(404, {})
        return customerMenu()
      },
    })
    const { client } = renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('button', { name: /Tasdiqlash/ })

    cancelled = true
    await refreshAll(client)

    expect(await screen.findByText("Bu menyu endi yo'q")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Tasdiqlash/ })).not.toBeInTheDocument()
    expect(screen.queryByText(note)).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Menyuga qaytish' })).toBeInTheDocument()
  })
})
