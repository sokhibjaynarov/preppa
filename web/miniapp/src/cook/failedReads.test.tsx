import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { plov } from '../test/fixtures.ts'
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
