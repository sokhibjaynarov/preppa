import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import { customerMenu, customerOrder, home, itPark, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

function server() {
  return fakeApi({
    'GET /api/customer/me': me(),
    'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
    'GET /api/customer/menus/5': customerMenu(),
    'GET /api/customer/addresses': [itPark, home],
    'GET /api/customer/orders?limit=20': { orders: [customerOrder()], nextBefore: null },
    'GET /api/customer/orders/40': customerOrder(),
    'GET /api/customer/balance': { debt: 0, card: null },
  })
}

/** Tabs until the element with this name has the focus, as a keyboard user does. */
async function tabTo(user: ReturnType<typeof userEvent.setup>, name: string | RegExp) {
  for (let step = 0; step < 40; step++) {
    await user.tab()
    if (document.activeElement === screen.queryByRole('button', { name })) return
  }
  throw new Error(`No way to ${String(name)} with Tab`)
}

describe('a change of screen (keyboard)', () => {
  beforeEach(() => window.sessionStorage.clear())

  // The first test of the file on purpose: only the first screen of a page (here: of the module) is exempt.
  it('leaves the focus alone when the app opens', async () => {
    renderCustomer(server().api)
    await screen.findByRole('heading', { name: 'Plov' })
    expect(document.body).toHaveFocus()
  })

  it('moves the focus to the heading of each new screen, without scrolling to it', async () => {
    const user = userEvent.setup()
    const focus = vi.spyOn(HTMLElement.prototype, 'focus')
    renderCustomer(server().api)
    await screen.findByRole('heading', { name: 'Plov' })

    await tabTo(user, 'Buyurtmalarim')
    await user.keyboard('{Enter}')
    const orders = await screen.findByRole('heading', { name: 'Buyurtmalarim', level: 1 })
    expect(orders).toHaveFocus()
    expect(focus).toHaveBeenLastCalledWith({ preventScroll: true })

    // The next Tab goes on inside the new screen, not from the page start.
    await tabTo(user, /Plov × 2/)
    await user.keyboard('{Enter}')
    expect(await screen.findByRole('heading', { name: /№\s?40|40/, level: 1 })).toHaveFocus()

    await tabTo(user, 'Profil')
    await user.keyboard('{Enter}')
    expect(await screen.findByRole('heading', { name: 'Profil', level: 1 })).toHaveFocus()
    focus.mockRestore()
  })
})

describe("the cart's list of addresses (keyboard)", () => {
  it('takes the focus when it opens, and gives it back to its button when an address is chosen', async () => {
    const user = userEvent.setup()
    renderCustomer(server().api)
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('heading', { name: 'Savat', level: 1 })

    await tabTo(user, 'Manzilni almashtirish')
    await user.keyboard('{Enter}')
    expect(screen.getByRole('heading', { name: 'Manzilingizni tanlang' })).toHaveFocus()

    await tabTo(user, /^Uy/)
    await user.keyboard('{Enter}')
    expect(screen.queryByRole('heading', { name: 'Manzilingizni tanlang' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Manzilni almashtirish' })).toHaveFocus()
  })
})

describe('the way out of a day that takes no orders (keyboard)', () => {
  beforeEach(() => window.sessionStorage.clear())

  const tomorrow = customerMenu({ id: 6, date: '2026-12-06' })

  it.each([
    ['a closed menu', customerMenu({ acceptingOrders: false, status: 'closed' })],
    [
      'a menu that is gone',
      () => {
        throw new ApiError(404, {})
      },
    ],
  ])('from %s the focus goes to the heading of the day it leads to', async (_, menu) => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 6, date: '2026-12-06' })]),
      'GET /api/customer/menus/5': menu,
      'GET /api/customer/menus/6': tomorrow,
    })
    renderCustomer(api)

    await screen.findByRole('button', { name: "Ertangi menyuga o'tish" })
    await tabTo(user, "Ertangi menyuga o'tish")
    await user.keyboard('{Enter}')

    expect(await screen.findByRole('heading', { name: 'Ertangi menyu', level: 1 })).toHaveFocus()
    await screen.findByRole('heading', { name: 'Plov' })
    expect(screen.getByRole('heading', { name: 'Ertangi menyu', level: 1 })).toHaveFocus()
  })
})
