import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { Menu } from '../api/types.ts'
import { bread, dishRow, doneChecklist, menu, plov, salad, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const itPark = { id: 7, chatId: -7, title: 'IT Park tushlik', memberCount: 10, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [] }
/** Its deadline is 11:00. */
const open = menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' })
const later = { ...open, deadlineAt: '2099-01-01T06:15:00Z' }
const failed = "Xatolik yuz berdi. Qaytadan urinib ko'ring."

/** The menu's screen over a server that has `stored`; `action` answers the POST, or says that it did not. */
const server = (stored: Menu, path: string, action: (set: (next: Menu) => void) => unknown) => {
  let current = stored
  return fakeApi({
    'GET /api/cook/menus/5': () => current,
    'GET /api/cook/groups': [itPark],
    'GET /api/cook/dishes': [plov, salad, bread],
    'GET /api/cook/sets': [],
    [`POST /api/cook/menus/5/${path}`]: () => action((next) => { current = next }),
  })
}
const noAnswer = (next?: Menu) => (set: (menu: Menu) => void) => {
  if (next) set(next)
  throw new NetworkError()
}

describe("the cook's menu: the server did it, its answer never came", () => {
  it('"+15 daqiqa": the new deadline is on the screen and nothing asks to try once more', async () => {
    const user = userEvent.setup()
    const { api } = server(open, 'extend-deadline', noAnswer(later))
    renderCook(api, { name: 'menu', id: 5 })

    expect(await screen.findByText(/Qabul tugashi: 11:00/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /\+15 daqiqa/ }))

    expect(await screen.findByText(/Qabul tugashi: 11:15/)).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('"+15 daqiqa" that did not reach the server says so', async () => {
    const user = userEvent.setup()
    const { api } = server(open, 'extend-deadline', noAnswer())
    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: /\+15 daqiqa/ }))

    expect(await screen.findByRole('alert')).toHaveTextContent(failed)
    expect(screen.getByText(/Qabul tugashi: 11:00/)).toBeInTheDocument()
  })

  it('"+15 daqiqa" on "Bugun": the same', async () => {
    const user = userEvent.setup()
    let stored = { ...open, deadlineAt: new Date(Date.now() + 30 * 60_000).toISOString() }
    const { api } = fakeApi({
      'GET /api/cook/today': () => today({ menu: stored }),
      'GET /api/cook/start': doneChecklist,
      'POST /api/cook/menus/5/extend-deadline': () => {
        stored = { ...stored, deadlineAt: new Date(Date.now() + 45 * 60_000).toISOString() }
        throw new NetworkError()
      },
    })
    renderCook(api)

    expect(await screen.findByText(/^(30:00|29:\d\d)$/)).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: '+15 daqiqa' }))

    expect(await screen.findByText(/^(45:00|44:\d\d)$/)).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('"E\'lon qilish": the menu is published on the screen too, with no second publish to press', async () => {
    const user = userEvent.setup()
    const published = { ...open, posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'posted' as const, error: null }] }
    const { api } = server(menu(), 'publish', noAnswer(published))
    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: "E'lon qilish" }))

    expect(await screen.findByText('Qabul ochiq')).toBeInTheDocument()
    expect(screen.getByText(/IT Park tushlik · /)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "E'lon qilish" })).not.toBeInTheDocument()
  })

  it('a dish added: it is on the menu, and the picker is empty', async () => {
    const user = userEvent.setup()
    const { api } = server(open, 'items', noAnswer({ ...open, items: [...open.items, dishRow({ id: 12, dishId: 2, name: 'Salat' })] }))
    renderCook(api, { name: 'menu', id: 5 })
    await user.selectOptions(await screen.findByLabelText("Taom qo'shish"), '2')
    await user.click(screen.getByRole('button', { name: "Qo'shish" }))

    expect(await screen.findByRole('listitem', { name: 'Salat' })).toBeInTheDocument()
    expect(within(screen.getByLabelText("Taom qo'shish")).queryByRole('option', { name: /Salat/ })).not.toBeInTheDocument()
    expect(screen.getByLabelText("Taom qo'shish")).toHaveValue('')
    expect(screen.getByRole('button', { name: "Qo'shish" })).toBeDisabled()
  })
})

describe("the cook's menu: refused, because the screen showed an old state", () => {
  const refuses = (code: string, next: Menu) => (set: (menu: Menu) => void) => {
    set(next)
    throw new ApiError(409, { code })
  }

  it('published on another phone: the published menu takes the place of the button', async () => {
    const user = userEvent.setup()
    const { api } = server(menu(), 'publish', refuses('menu_already_published', open))
    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: "E'lon qilish" }))

    expect(await screen.findByText('Qabul ochiq')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "E'lon qilish" })).not.toBeInTheDocument()
  })

  it.each([
    ['"+15 daqiqa"', 'extend-deadline', async (user: ReturnType<typeof userEvent.setup>) => user.click(await screen.findByRole('button', { name: /\+15 daqiqa/ }))],
    ['"Qabulni hozir yopish"', 'close-now', async (user: ReturnType<typeof userEvent.setup>) => {
      await user.click(await screen.findByRole('button', { name: 'Qabulni hozir yopish' }))
      await user.click(screen.getByRole('button', { name: 'Ha, hozir yopish' }))
    }],
  ])('%s of a menu that has closed: the closed menu, without these buttons', async (_, path, press) => {
    const user = userEvent.setup()
    const { api } = server(open, path, refuses('not_open', { ...open, status: 'closed' }))
    renderCook(api, { name: 'menu', id: 5 })
    await press(user)

    expect(await screen.findByText('Yopilgan')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /\+15 daqiqa/ })).not.toBeInTheDocument()
  })

  it.each([
    ['a dish added', 'items', 'menu_closed'],
    ['more groups', 'groups', 'menu_closed'],
  ])('%s to a menu that has closed: the closed menu', async (_, path, code) => {
    const user = userEvent.setup()
    const { api, calls } = server(open, path, refuses(code, { ...open, status: 'closed' }))
    renderCook(api, { name: 'menu', id: 5 })
    if (path === 'items') {
      await user.selectOptions(await screen.findByLabelText("Taom qo'shish"), '2')
      await user.click(screen.getByRole('button', { name: "Qo'shish" }))
    } else {
      await user.click(await screen.findByRole('checkbox', { name: 'IT Park tushlik' }))
      await user.click(screen.getByRole('button', { name: 'Tanlangan guruhlarga chiqarish' }))
    }

    expect(await screen.findByText('Yopilgan')).toBeInTheDocument()
    await waitFor(() => expect(calls.filter((call) => call.path === '/api/cook/menus/5')).toHaveLength(2))
  })
})
