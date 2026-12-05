import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { addDays, tashkentToday } from '../format.ts'
import { menu, plov, salad } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const groups = [
  { id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [] },
  { id: 8, chatId: -2, title: 'Bank', memberCount: 5, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [] },
]

describe('Menus (Menyu)', () => {
  it('copies the last menu and publishes it in two taps (SPEC: under a minute)', async () => {
    const user = userEvent.setup()
    const tomorrow = addDays(tashkentToday(), 1)
    const copy = menu({ id: 6, date: tomorrow })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus': [menu({ status: 'closed' })],
      'POST /api/cook/menus/copy-last': { menu: copy, groupIds: [7] },
      'GET /api/cook/menus/6': copy,
      'GET /api/cook/groups': groups,
      'GET /api/cook/dishes': [plov, salad],
      'POST /api/cook/menus/6/publish': { ...copy, status: 'open', posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'pending', error: null }] },
    })

    renderCook(api, { name: 'menus' })
    const started = Date.now()
    await user.click(await screen.findByRole('button', { name: 'Oxirgi menyuni nusxalash' }))
    await user.click(await screen.findByRole('button', { name: "E'lon qilish" }))

    expect(calls.find((call) => call.path === '/api/cook/menus/copy-last')?.body).toEqual({ date: tomorrow })
    expect(calls.find((call) => call.path === '/api/cook/menus/6/publish')?.body).toEqual({ groupIds: [7], publishAt: null })
    expect(Date.now() - started).toBeLessThan(60_000)
  })

  it('lists slim menu rows with date, deadline time and status, and a tap opens the menu', async () => {
    const user = userEvent.setup()
    const full = menu({ id: 7, date: '2026-12-04', status: 'closed' })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus': [
        { id: 8, date: '2026-12-05', deadlineAt: '2026-12-05T05:30:00Z', status: 'open' },
        { id: 7, date: '2026-12-04', deadlineAt: '2026-12-04T06:00:00Z', status: 'closed' },
      ],
      'GET /api/cook/menus/7': full,
      'GET /api/cook/groups': groups,
      'GET /api/cook/dishes': [plov],
    })

    renderCook(api, { name: 'menus' })
    const open = await screen.findByRole('button', { name: /05\.12\.2026/ })
    expect(open).toHaveTextContent('10:30')
    expect(open).toHaveTextContent('Qabul ochiq')
    const closed = screen.getByRole('button', { name: /04\.12\.2026/ })
    expect(closed).toHaveTextContent('11:00')
    expect(closed).toHaveTextContent('Yopilgan')

    await user.click(closed)
    await waitFor(() => expect(calls.some((call) => call.path === '/api/cook/menus/7')).toBe(true))
  })

  it('pre-selects the copied groups and lets the cook change them', async () => {
    const user = userEvent.setup()
    const copy = menu({ id: 6 })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/6': copy,
      'GET /api/cook/groups': groups,
      'GET /api/cook/dishes': [plov],
      'POST /api/cook/menus/6/publish': { ...copy, status: 'scheduled' },
    })

    renderCook(api, { name: 'menu', id: 6, groupIds: [7] })
    expect(await screen.findByRole('checkbox', { name: 'IT Park tushlik' })).toBeChecked()
    expect(screen.getByRole('checkbox', { name: 'Bank' })).not.toBeChecked()
    await user.click(screen.getByRole('checkbox', { name: 'Bank' }))
    await user.click(screen.getByRole('radio', { name: 'Belgilangan vaqtda' }))
    await user.clear(screen.getByLabelText("E'lon vaqti"))
    await user.type(screen.getByLabelText("E'lon vaqti"), '08:00')
    await user.click(screen.getByRole('button', { name: "E'lon qilish" }))

    expect(calls.find((call) => call.path === '/api/cook/menus/6/publish')?.body).toEqual({
      groupIds: [7, 8],
      publishAt: `${copy.date}T08:00:00+05:00`,
    })
  })

  it('creates a new menu from the catalog with that day\'s price and limit', async () => {
    const user = userEvent.setup()
    const tomorrow = addDays(tashkentToday(), 1)
    const { api, calls } = fakeApi({
      'GET /api/cook/menus': [],
      'GET /api/cook/dishes': [plov, salad],
      'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: '12:00:00', defaultDeliveryTo: '13:00:00' },
      'POST /api/cook/menus': menu({ id: 9 }),
      'GET /api/cook/menus/9': menu({ id: 9 }),
      'GET /api/cook/groups': groups,
    })

    renderCook(api, { name: 'menus' })
    await user.click(await screen.findByRole('button', { name: 'Yangi menyu' }))
    const plovRow = await screen.findByRole('group', { name: 'Plov' })
    await user.click(within(plovRow).getByRole('checkbox', { name: 'Menyuga qo\'shish' }))
    await user.clear(within(plovRow).getByLabelText('Narx'))
    await user.type(within(plovRow).getByLabelText('Narx'), '32000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toEqual({
      date: tomorrow,
      deadline: '10:30',
      deliveryFrom: '12:00',
      deliveryTo: '13:00',
      items: [{ dishId: 1, price: 32000, portionLimit: 20 }],
    })
  })

  it('after publishing: marks a dish sold out, adds a dish, retries a failed post', async () => {
    const user = userEvent.setup()
    const open = menu({
      status: 'open',
      deadlineAt: '2099-01-01T06:00:00Z',
      posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'failed', error: '403: Forbidden' }],
    })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/groups': groups,
      'GET /api/cook/dishes': [plov, salad],
      'PATCH /api/cook/menus/5/items/11': { ...open.items[0], soldOut: true },
      'POST /api/cook/menus/5/items': { ...open.items[0], id: 12, dishId: 2, name: 'Salat', price: 12000, portionLimit: null },
      'POST /api/cook/menus/5/posts/7/retry': { ...open, posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'pending', error: null }] },
    })

    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('checkbox', { name: 'Plov: tugadi' }))
    await user.selectOptions(screen.getByLabelText("Taom qo'shish"), '2')
    await user.click(screen.getByRole('button', { name: "Qo'shish" }))
    await user.click(screen.getByRole('button', { name: 'Qayta yuborish' }))

    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ soldOut: true })
    expect(calls.find((call) => call.path === '/api/cook/menus/5/items')?.body).toEqual({ dishId: 2, price: 12000, portionLimit: null })
    expect(calls.some((call) => call.path === '/api/cook/menus/5/posts/7/retry')).toBe(true)
    expect(screen.queryByRole('button', { name: "E'lon qilish" })).not.toBeInTheDocument()
  })
})
