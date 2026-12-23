import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { Menu } from '../api/types.ts'
import { lunchSet, plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import type { CookRoute } from './routes.ts'

const answers = {
  'GET /api/cook/dishes': [plov],
  'GET /api/cook/sets': [],
  'GET /api/cook/bonuses': [],
  'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: null, defaultDeliveryTo: null, language: 'uz' },
  'GET /api/cook/menus': [],
  'GET /api/cook/groups': [],
  'GET /api/cook/group-link': { link: 'https://t.me/x?startgroup=g_1' },
}

/** Every read fails until `server.up`. */
function offline() {
  const server = { up: false }
  const fake = fakeApi(
    Object.fromEntries(
      Object.entries(answers).map(([key, value]) => [
        key,
        () => {
          if (!server.up) throw new ApiError(500, {})
          return value
        },
      ]),
    ),
  )
  return { ...fake, server }
}

describe('a screen with several reads, all of them failing', () => {
  it.each<[string, CookRoute, () => Promise<unknown>]>([
    ['a new menu', { name: 'menu-new' }, () => screen.findByRole('checkbox', { name: /Plov/ })],
    ['a new set', { name: 'set' }, () => screen.findByRole('button', { name: 'Saqlash' })],
    ['the menus', { name: 'menus' }, () => screen.findByRole('button', { name: 'Yangi menyu' })],
    ['the groups', { name: 'groups' }, () => screen.findByRole('link', { name: /Botni guruhga/ })],
  ])('%s: one alert, and one retry asks for all of them again', async (_, route, opened) => {
    const user = userEvent.setup()
    const { api, server } = offline()
    renderCook(api, route)

    const retry = await screen.findByRole('button', { name: 'Qaytadan urinish' })
    expect(screen.getAllByRole('alert')).toHaveLength(1)
    expect(screen.queryByText('Yuklanmoqda…')).not.toBeInTheDocument()
    server.up = true
    await user.click(retry)

    expect(await opened()).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})

describe('a menu taking orders, what can be added to it not loaded', () => {
  it.each([
    ['dishes', 'separate', "Taom qo'shish", /Plov/],
    ['sets', 'sets', "Set qo'shish", /Tushlik/],
  ] as const)('%s: says so and offers a retry: nothing there would mean that all of them are on the menu', async (kind, sellMode, label, option) => {
    const user = userEvent.setup()
    const menu: Menu = {
      id: 5, date: '2026-12-05', status: 'open', deadlineAt: '2026-12-05T06:00:00Z', deliveryFrom: null, deliveryTo: null, publishAt: null, sellMode, items: [], posts: [],
    }
    let up = false
    const { api } = fakeApi({
      ...answers,
      'GET /api/cook/menus/5': menu,
      [`GET /api/cook/${kind}`]: () => {
        if (!up) throw new ApiError(500, {})
        return kind === 'dishes' ? [plov] : [lunchSet]
      },
    })
    renderCook(api, { name: 'menu', id: 5 })

    const retry = await screen.findByRole('button', { name: 'Qaytadan urinish' })
    expect(screen.queryByLabelText(label)).not.toBeInTheDocument()
    up = true
    await user.click(retry)

    expect(await within(await screen.findByLabelText(label)).findByRole('option', { name: option })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})

describe('one group, its addresses not loaded', () => {
  it('says so and offers a retry: an empty list would mean "this cook has no addresses"', async () => {
    const user = userEvent.setup()
    const group = {
      id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [3],
    }
    let up = false
    const { api } = fakeApi({
      'GET /api/cook/groups': [group],
      'GET /api/cook/addresses': () => {
        if (!up) throw new ApiError(500, {})
        return [{ id: 3, name: 'IT Park' }]
      },
    })
    renderCook(api, { name: 'group', id: 7 })

    const retry = await screen.findByRole('button', { name: 'Qaytadan urinish' })
    expect(screen.queryByText('Yuklanmoqda…')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Saqlash' })).not.toBeInTheDocument()
    up = true
    await user.click(retry)

    expect(await screen.findByRole('checkbox', { name: 'IT Park' })).toBeChecked()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })
})
