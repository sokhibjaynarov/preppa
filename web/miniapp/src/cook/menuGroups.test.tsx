import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { Group, Menu } from '../api/types.ts'
import { menu } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const group = (id: number, title: string, extra: Partial<Group> = {}): Group => ({
  id, chatId: -id, title, memberCount: 10, botStatus: 'member', linked: true, linkedAt: '2026-12-01T00:00:00Z',
  botRemovedAt: null, language: 'uz', addressIds: [], ...extra,
})
const itPark = group(7, 'IT Park tushlik')
const office = group(8, 'Chilonzor tushlik')

const answers = (extra: Record<string, unknown>) => ({ 'GET /api/cook/dishes': [], 'GET /api/cook/sets': [], ...extra })
const publishButton = () => screen.getByRole('button', { name: "E'lon qilish" })

describe('publishing waits for the groups', () => {
  it('cannot publish while the groups load', async () => {
    const { api } = fakeApi(answers({ 'GET /api/cook/menus/5': menu(), 'GET /api/cook/groups': () => new Promise(() => {}) }))
    renderCook(api, { name: 'menu', id: 5 })
    await screen.findByRole('heading', { name: 'Guruhlar' })

    expect(publishButton()).toBeDisabled()
  })

  it('cannot publish when the groups failed to load; a retry brings them', async () => {
    const user = userEvent.setup()
    let fails = true
    const { api } = fakeApi(
      answers({
        'GET /api/cook/menus/5': menu(),
        'GET /api/cook/groups': () => {
          if (fails) throw new ApiError(500, {})
          return [itPark]
        },
      }),
    )
    renderCook(api, { name: 'menu', id: 5 })
    const alert = await screen.findByRole('alert')
    expect(publishButton()).toBeDisabled()

    fails = false
    await user.click(within(alert).getByRole('button', { name: 'Qaytadan urinish' }))

    expect(await screen.findByRole('checkbox', { name: 'IT Park tushlik' })).toBeChecked()
    expect(publishButton()).toBeEnabled()
  })

  it('says when no group is chosen, and still publishes', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi(
      answers({ 'GET /api/cook/menus/5': menu(), 'GET /api/cook/groups': [itPark], 'POST /api/cook/menus/5/publish': menu({ status: 'open' }) }),
    )
    renderCook(api, { name: 'menu', id: 5 })
    const box = await screen.findByRole('checkbox', { name: 'IT Park tushlik' })
    expect(screen.queryByText(/Guruh tanlanmagan/)).not.toBeInTheDocument()

    await user.click(box)
    expect(screen.getByText("Guruh tanlanmagan: menyu hech qaysi guruhga chiqmaydi.")).toBeInTheDocument()
    await user.click(publishButton())

    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ groupIds: [], publishAt: null })
  })
})

describe('more groups for a published menu', () => {
  const posted = (extra: Partial<Menu> = {}) => menu({ status: 'open', posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'posted', error: null }], ...extra })

  it.each(['open', 'scheduled'] as const)('a %s menu offers only the groups without a post', async (status) => {
    const user = userEvent.setup()
    let current = posted({ status })
    const { api, calls } = fakeApi(
      answers({
        'GET /api/cook/menus/5': () => current,
        'GET /api/cook/groups': [itPark, office, group(9, 'Chiqib ketilgan', { botStatus: 'kicked' })],
        'POST /api/cook/menus/5/groups': () => {
          current = { ...current, posts: [...current.posts, { groupId: 8, title: office.title, status: 'pending', error: null }] }
          return current
        },
      }),
    )
    renderCook(api, { name: 'menu', id: 5 })
    const box = await screen.findByRole('checkbox', { name: 'Chilonzor tushlik' })

    expect(box).not.toBeChecked()
    expect(screen.queryByRole('checkbox', { name: 'IT Park tushlik' })).not.toBeInTheDocument()
    expect(screen.queryByRole('checkbox', { name: 'Chiqib ketilgan' })).not.toBeInTheDocument()
    const send = screen.getByRole('button', { name: 'Tanlangan guruhlarga chiqarish' })
    expect(send).toBeDisabled()

    await user.click(box)
    await user.click(send)

    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({ groupIds: [8] })
    expect(await screen.findByText(/Chilonzor tushlik · Navbatda/)).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Tanlangan guruhlarga chiqarish' })).not.toBeInTheDocument()
  })

  it('also a menu published to no group, and says why the server refused', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi(
      answers({
        'GET /api/cook/menus/5': menu({ status: 'open' }),
        'GET /api/cook/groups': [itPark],
        'POST /api/cook/menus/5/groups': () => {
          throw new ApiError(409, { code: 'menu_closed' })
        },
      }),
    )
    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('checkbox', { name: 'IT Park tushlik' }))
    await user.click(screen.getByRole('button', { name: 'Tanlangan guruhlarga chiqarish' }))

    expect(await screen.findByRole('alert')).toHaveTextContent('Bu menyuga qabul yopilgan')
  })

  it('a closed menu offers none', async () => {
    const { api, calls } = fakeApi(answers({ 'GET /api/cook/menus/5': posted({ status: 'closed' }), 'GET /api/cook/groups': [office] }))
    renderCook(api, { name: 'menu', id: 5 })
    await screen.findByText(/IT Park tushlik · Chiqdi/)

    expect(screen.queryByRole('checkbox', { name: 'Chilonzor tushlik' })).not.toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/cook/groups')).toBe(false)
  })
})

describe('what became of the posts after the publish', () => {
  afterEach(() => vi.useRealTimers())

  /** The menu's reads, and the menu as the server has it: the publish answers before the bot has sent anything. */
  async function published(post: Partial<Menu['posts'][number]>, status: Menu['status'] = 'open') {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const server = { menu: menu({ status, posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'pending', error: null }] }) }
    const { api, calls } = fakeApi(answers({ 'GET /api/cook/menus/5': () => server.menu, 'GET /api/cook/groups': [itPark] }))
    renderCook(api, { name: 'menu', id: 5 })
    await screen.findByText(/IT Park tushlik · Navbatda/)
    server.menu = { ...server.menu, posts: [{ ...server.menu.posts[0]!, ...post }] }
    const reads = () => calls.filter((call) => call.path === '/api/cook/menus/5').length
    const pass = (seconds: number) => act(() => vi.advanceTimersByTimeAsync(seconds * 1000))
    return { reads, pass }
  }

  it('shows the refusal of a group without leaving the screen', async () => {
    const { pass } = await published({ status: 'failed', error: '403: Forbidden: bot was kicked from the group chat', reason: 'forbidden' })
    await pass(6)

    const post = screen.getByText(/IT Park tushlik · Chiqmadi/)
    expect(post).toHaveTextContent("(bot guruhda yo'q yoki yozish taqiqlangan)")
    expect(post).not.toHaveTextContent('Forbidden')
    expect(screen.getByRole('button', { name: 'Qayta yuborish' })).toBeInTheDocument()
  })

  it('asks only every 10 seconds, as about any open menu, once every post has its answer', async () => {
    const { pass, reads } = await published({ status: 'posted' })
    await pass(6)
    expect(screen.getByText(/IT Park tushlik · Chiqdi/)).toBeInTheDocument()

    const before = reads()
    await pass(60)
    expect(reads()).toBe(before + 6)
  })

  it('does not ask about a scheduled menu, whose posts wait for hours', async () => {
    const { pass, reads } = await published({}, 'scheduled')
    const before = reads()
    await pass(60)

    expect(reads()).toBe(before)
  })
})
