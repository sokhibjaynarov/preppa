import { focusManager } from '@tanstack/react-query'
import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import type { CookRoute } from './routes.ts'

/** The app comes back to the front, so every query on the screen asks again. */
const comeBack = () =>
  act(() => {
    focusManager.setFocused(false)
    focusManager.setFocused(true)
  })

const itPark = {
  id: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null,
  landmark: null, note: null, contactName: null, contactPhone: null, active: true,
}

const settings = {
  displayName: 'Malika opa', photoUrl: null, district: 'Chilonzor', workDays: [1], defaultDeadline: '11:00:00',
  defaultDeliveryFrom: null, defaultDeliveryTo: null, cardNumber: null, cardHolder: null, language: 'uz', notifyEachOrder: false,
  subscription: { status: 'active', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null }, bot: null,
}

/** The screens with a read of their own: the route, its answers, something of theirs on screen. */
const screens: [string, CookRoute, Record<string, unknown>, RegExp][] = [
  ['addresses', { name: 'addresses' }, { 'GET /api/cook/addresses': [itPark] }, /IT Park/],
  ['dishes', { name: 'dishes' }, { 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [], 'GET /api/cook/bonuses': [] }, /Plov/],
  ['menus', { name: 'menus' }, { 'GET /api/cook/menus': [{ id: 8, date: '2026-12-05', deadlineAt: '2026-12-05T05:30:00Z', status: 'open' }], 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [] }, /05\.12\.2026/],
  ['groups', { name: 'groups' }, { 'GET /api/cook/group-link': { link: 'https://t.me/x?startgroup=g_1' }, 'GET /api/cook/groups': [{ id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [] }] }, /IT Park tushlik/],
]

describe('a background refresh that fails', () => {
  afterEach(() => focusManager.setFocused(undefined))

  it.each(screens)('%s: keeps what is there and says once that it is not fresh', async (_, route, answers, shown) => {
    const user = userEvent.setup()
    const { api, routes } = fakeApi(answers)
    renderCook(api, route)
    expect((await screen.findAllByText(shown))[0]).toBeInTheDocument()

    const healthy = { ...routes }
    for (const key of Object.keys(routes)) {
      routes[key] = () => {
        throw new ApiError(500, {})
      }
    }
    comeBack()

    expect(await screen.findByText("Ma'lumot yangilanmadi")).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getAllByText(shown)[0]).toBeInTheDocument()
    Object.assign(routes, healthy)
    await user.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))
    await expect.poll(() => screen.queryByText("Ma'lumot yangilanmadi")).toBeNull()
  })

  it('an opened form keeps what was typed', async () => {
    const user = userEvent.setup()
    const { api, routes } = fakeApi({ 'GET /api/cook/settings': settings, 'GET /api/cook/delivery': { configured: false } })
    renderCook(api, { name: 'settings' })
    const holder = await screen.findByLabelText('Karta egasi')
    await user.type(holder, 'Malika xola')

    routes['GET /api/cook/settings'] = () => {
      throw new ApiError(500, {})
    }
    comeBack()

    expect(await screen.findByText("Ma'lumot yangilanmadi")).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    expect(screen.getByLabelText('Karta egasi')).toHaveValue('Malika xola')
  })
})
