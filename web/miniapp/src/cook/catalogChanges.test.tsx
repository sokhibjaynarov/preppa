import { focusManager } from '@tanstack/react-query'
import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { bread, lunchSet, menu, plov, salad } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

/** The cook comes back to the phone: what is on the screen is read again. */
const comeBack = () =>
  act(async () => {
    focusManager.setFocused(false)
    focusManager.setFocused(true)
  })

describe('the catalog changes on another device while the menu form is open', () => {
  afterEach(() => focusManager.setFocused(undefined))

  const answers = {
    'GET /api/cook/bonuses': [],
    'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: null, defaultDeliveryTo: null },
    'GET /api/cook/groups': [],
    'GET /api/cook/menus/9': menu({ id: 9 }),
    'POST /api/cook/menus': menu({ id: 9 }),
  }

  it('a dish that was added comes into the form, and what was typed stays', async () => {
    const user = userEvent.setup()
    let dishes = [plov]
    const { api, calls } = fakeApi({ ...answers, 'GET /api/cook/dishes': () => dishes, 'GET /api/cook/sets': [] })
    renderCook(api, { name: 'menu-new' })
    const plovBox = await screen.findByRole('checkbox', { name: /Plov/ })
    await user.click(plovBox)
    const price = within(plovBox.closest('li')!).getByLabelText('Narx')
    await user.clear(price)
    await user.type(price, '32000')

    dishes = [plov, salad]
    await comeBack()

    const saladBox = await screen.findByRole('checkbox', { name: /Salat/ })
    expect(saladBox).not.toBeChecked()
    expect(price).toHaveValue('32000')
    await user.click(saladBox)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
      items: [{ dishId: 1, price: 32000 }, { dishId: 2, price: 12000 }],
    })
  })

  it('a set whose archived dish is active again comes into the form', async () => {
    const user = userEvent.setup()
    let sets = [{ ...lunchSet, hasArchivedDish: true }]
    const { api, calls } = fakeApi({ ...answers, 'GET /api/cook/dishes': [plov, bread], 'GET /api/cook/sets': () => sets })
    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('radio', { name: 'Faqat set' }))
    expect(screen.queryByRole('checkbox', { name: /Tushlik set/ })).not.toBeInTheDocument()

    sets = [lunchSet]
    await comeBack()

    await user.click(await screen.findByRole('checkbox', { name: /Tushlik set/ }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({
      sellMode: 'sets',
      items: [{ setId: lunchSet.id, price: lunchSet.price }, { dishId: 1, listed: false }, { dishId: 3, listed: false }],
    })
  })
})
