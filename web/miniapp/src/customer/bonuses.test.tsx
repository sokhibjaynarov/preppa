import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { customerMenu, customerOrder, customerSetItem, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

/** SPEC "Har bir taomga bonus" items 29–33: text only, from the menu rows and the order's copy. */
const base = customerMenu()
const plov = { ...base.items[0]!, bonuses: ['Non', 'Salat'] }
const salad = { ...base.items[1]!, bonuses: ['Qahva'] }

describe('Bonuses on the customer menu', () => {
  it('each card says "+ …" under the price; no top line when the rows differ', async () => {
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu({ items: [plov, salad] }) })

    renderCustomer(api)

    const plovCard = (await screen.findByRole('heading', { name: 'Plov' })).closest('li')!
    expect(within(plovCard).getByText('+ Non, Salat')).toBeInTheDocument()
    const saladCard = screen.getByRole('heading', { name: 'Salat', level: 3 }).closest('li')!
    expect(within(saladCard).getByText('+ Qahva')).toBeInTheDocument()
    expect(screen.queryByText(/Har bir porsiyaga/)).not.toBeInTheDocument()
  })

  it('every row (sets too) with the same bonuses: the top line shows as well', async () => {
    const same = ['Non', 'Salat']
    const menu = customerMenu({ sellMode: 'mixed', items: [customerSetItem({ bonuses: same }), { ...plov, bonuses: same }, { ...salad, bonuses: same }] })
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': menu })

    renderCustomer(api)

    const banner = await screen.findByRole('region', { name: 'Bonus' })
    expect(banner).toHaveTextContent('Har bir porsiyaga: Non, Salat')
    expect(screen.getAllByText('+ Non, Salat')).toHaveLength(3)
  })

  it('one row without bonuses: no top line; a row without bonuses shows nothing', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu({ items: [plov, { ...salad, bonuses: [] }] }),
    })

    renderCustomer(api)

    await screen.findByText('+ Non, Salat')
    expect(screen.queryByRole('region', { name: 'Bonus' })).not.toBeInTheDocument()
    expect(screen.getAllByText(/^\+ /)).toHaveLength(1)
  })

  it('no bonuses anywhere: nothing new on the menu', async () => {
    const { api } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu() })

    renderCustomer(api)

    await screen.findByRole('heading', { name: 'Plov' })
    expect(screen.queryByText(/^\+ /)).not.toBeInTheDocument()
    expect(screen.queryByRole('region', { name: 'Bonus' })).not.toBeInTheDocument()
  })
})

describe('Bonuses in the cart and the order', () => {
  it('the cart: "+ …" under each line and "Bonuslar: Non × 2, …" before the sums', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu({ items: [plov, salad] }),
      'GET /api/customer/addresses': [itPark],
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: "Plov: bittaga ko'paytirish" }))
    await user.click(screen.getByRole('button', { name: "Salat: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await screen.findByRole('heading', { name: 'Savat' })

    expect(screen.getByText('+ Non, Salat')).toBeInTheDocument()
    expect(screen.getByText('+ Qahva')).toBeInTheDocument()
    expect(screen.getByText('Bonuslar:', { exact: false }).closest('p')).toHaveTextContent('Bonuslar: Non × 2, Salat × 2, Qahva × 1')
  })

  it('the order screen: the copy per line and the totals', async () => {
    const user = userEvent.setup()
    const order = customerOrder({
      items: [
        { menuItemId: 11, dishId: 1, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000, bonuses: ['Non', 'Salat'] },
        { menuItemId: 12, dishId: 2, name: 'Salat', qty: 1, unitPrice: 12000, lineTotal: 12000, bonuses: [] },
      ],
    })
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'POST /api/customer/menus/5/orders': { order },
      'GET /api/customer/orders/40': order,
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    await user.click(await screen.findByRole('button', { name: /Tasdiqlash/ }))
    await screen.findByText('Buyurtmangiz qabul qilindi')

    expect(screen.getByText('+ Non, Salat')).toBeInTheDocument()
    expect(screen.getByText('Bonuslar:', { exact: false }).closest('p')).toHaveTextContent('Bonuslar: Non × 2, Salat × 2')
  })
})
