import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { customerMenu, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

describe('customer menu', () => {
  it('opens the menu of the link (?m=) with dishes, portions left and the own address progress', async () => {
    const { api, calls } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu() })

    renderCustomer(api, { menuId: 5 })

    expect(await screen.findByRole('heading', { name: 'Plov' })).toBeInTheDocument()
    expect(screen.getByText('Guruch, sabzi')).toBeInTheDocument()
    expect(screen.getByText('3 ta qoldi')).toBeInTheDocument()
    expect(screen.getByRole('region', { name: '2-taom' })).toBeInTheDocument()
    expect(screen.getByText("IT Park, 3-qavat: 7/10 — yana 3 ta buyurtma bo'lsa, yetkazish tekin")).toBeInTheDocument()
    expect(screen.getByRole('progressbar', { name: 'IT Park, 3-qavat' })).toHaveAttribute('aria-valuenow', '7')
    expect(screen.getByRole('navigation', { name: 'Kategoriyalar' })).toBeInTheDocument()
    expect(await screen.findByText('Malika opa')).toBeInTheDocument() // cook header
    expect(calls.some((call) => call.path === '/api/customer/menus/5')).toBe(true)
  })

  it("opens today's menu without a menu id, and says when there is none", async () => {
    const { ApiError } = await import('../api/client.ts')
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/today': () => {
        throw new ApiError(404, { code: 'no_menu_today' })
      },
    })

    renderCustomer(api, { menuId: null })

    expect(await screen.findByText("Bugungi menyu yo'q")).toBeInTheDocument()
  })

  it('+ and − change the quantity and the order button total', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu() })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" }))
    await user.click(screen.getByRole('button', { name: "Salat: qo'shish" }))
    expect(screen.getByRole('button', { name: "Buyurtma berish — 72 000 so'm" })).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Plov: bittaga kamaytirish' }))
    expect(screen.getByRole('button', { name: "Buyurtma berish — 42 000 so'm" })).toBeInTheDocument()
  })

  it('never goes past the portions left', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu() })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    const more = screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" })
    for (let i = 0; i < 4; i++) await user.click(more)

    expect(screen.getByRole('status', { name: 'Plov soni' })).toHaveTextContent('3')
    expect(more).toBeDisabled()
  })

  it('after the deadline shows "Qabul yopildi" and only lets the customer look', async () => {
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu({ acceptingOrders: false, status: 'closed' }) })
    renderCustomer(api)

    expect(await screen.findByText('Qabul yopildi')).toBeInTheDocument()
    expect(screen.getByText("Qabul yopildi: menyuni faqat ko'rish mumkin")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /ko'paytirish|qo'shish/ })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Buyurtma berish/ })).not.toBeInTheDocument()
  })

  it('shows the "Non va boshqa" category last', async () => {
    const menu = customerMenu()
    menu.items = [
      { id: 13, dishId: 3, name: 'Non', description: null, category: 'other', photoUrl: null, price: 5000, remaining: null, soldOut: false },
      ...menu.items,
      { id: 14, dishId: 4, name: 'Chak-chak', description: null, category: 'dessert', photoUrl: null, price: 15000, remaining: null, soldOut: false },
    ]
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': menu })
    renderCustomer(api)

    await screen.findByRole('heading', { name: 'Non' })
    const categories = screen.getAllByRole('region').map((region) => region.getAttribute('aria-labelledby')).filter((id) => id?.startsWith('cat-'))
    expect(categories).toEqual([
      'cat-second_course-title',
      'cat-salad-title',
      'cat-dessert-title',
      'cat-other-title',
    ])
    expect(screen.getByRole('region', { name: 'Non va boshqa' })).toBeInTheDocument()
  })

  it('marks a sold-out dish "Tugadi" without a stepper', async () => {
    const menu = customerMenu()
    menu.items[0] = { ...menu.items[0]!, remaining: 0, soldOut: true }
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': menu })
    renderCustomer(api)

    const card = (await screen.findByRole('heading', { name: 'Plov' })).closest('li')!
    expect(within(card).getByText(/Tugadi/)).toBeInTheDocument()
    expect(within(card).queryByRole('button')).not.toBeInTheDocument()
  })
})
