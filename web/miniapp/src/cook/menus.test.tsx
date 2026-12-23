import { act, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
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
      'GET /api/cook/dishes': [plov, salad], 'GET /api/cook/sets': [],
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
      'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [],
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
    const copy = menu({ id: 6, date: addDays(tashkentToday(), 1) })
    const { api, calls } = fakeApi({
      'GET /api/cook/menus/6': copy,
      'GET /api/cook/groups': groups,
      'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [],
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

  describe('"Belgilangan vaqtda"', () => {
    afterEach(() => vi.useRealTimers())

    /** The draft for 23 December, opened at `now` (Tashkent time) and set to go out later: the field says 08:00. */
    const planned = async (now: string) => {
      vi.useFakeTimers({ shouldAdvanceTime: true })
      vi.setSystemTime(new Date(`${now}+05:00`))
      const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
      const draft = menu({ id: 6, date: '2026-12-23' })
      const { api, calls } = fakeApi({
        'GET /api/cook/menus/6': draft,
        'GET /api/cook/groups': groups,
        'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [],
        'POST /api/cook/menus/6/publish': { ...draft, status: 'scheduled' },
      })
      renderCook(api, { name: 'menu', id: 6 })
      await screen.findByRole('checkbox', { name: 'Bank' })
      await user.click(screen.getByRole('radio', { name: 'Belgilangan vaqtda' }))
      return {
        user,
        field: () => screen.getByLabelText("E'lon vaqti"),
        publish: () => user.click(screen.getByRole('button', { name: "E'lon qilish" })),
        sent: () => calls.filter((call) => call.method === 'POST').map((call) => (call.body as { publishAt: string }).publishAt),
      }
    }

    it('a time that has passed is not sent, which would publish the menu at once: the field says it', async () => {
      const { user, field, publish, sent } = await planned('2026-12-23T09:30:00')
      await publish()

      expect(field()).toBeInvalid()
      expect(field()).toHaveAccessibleDescription("Bu vaqt o'tib ketgan")
      expect(field()).toHaveFocus()
      expect(sent()).toEqual([])

      await user.clear(field())
      await user.type(field(), '10:00')
      expect(field()).toBeValid()
      await publish()
      expect(sent()).toEqual(['2026-12-23T10:00:00+05:00'])
    })

    it('neither is one that passed while the cook looked at the screen', async () => {
      const { field, publish, sent } = await planned('2026-12-23T07:59:30')
      await act(() => vi.advanceTimersByTimeAsync(30_000))
      await publish()

      expect(field()).toHaveAccessibleDescription("Bu vaqt o'tib ketgan")
      expect(sent()).toEqual([])
    })

    it('an early hour of another day is sent', async () => {
      const { publish, sent } = await planned('2026-12-22T09:30:00')
      await publish()

      expect(sent()).toEqual(['2026-12-23T08:00:00+05:00'])
    })
  })

  it('creates a new menu from the catalog with that day\'s price and limit', async () => {
    const user = userEvent.setup()
    const tomorrow = addDays(tashkentToday(), 1)
    const { api, calls } = fakeApi({
      'GET /api/cook/menus': [],
      'GET /api/cook/dishes': [plov, salad], 'GET /api/cook/sets': [],
      'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: '12:00:00', defaultDeliveryTo: '13:00:00' },
      'POST /api/cook/menus': menu({ id: 9 }),
      'GET /api/cook/menus/9': menu({ id: 9 }),
      'GET /api/cook/groups': groups,
    })

    renderCook(api, { name: 'menus' })
    await user.click(await screen.findByRole('button', { name: 'Yangi menyu' }))
    const plovBox = await screen.findByRole('checkbox', { name: /Plov/ })
    const plovRow = plovBox.closest('li')!
    await user.click(plovBox)
    await user.clear(within(plovRow).getByLabelText('Narx'))
    await user.type(within(plovRow).getByLabelText('Narx'), '32000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST' && call.path === '/api/cook/menus')?.body).toEqual({
      date: tomorrow,
      deadline: '10:30',
      deliveryFrom: '12:00',
      deliveryTo: '13:00',
      sellMode: 'separate',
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
      'GET /api/cook/dishes': [plov, salad], 'GET /api/cook/sets': [],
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

  it.each([
    ['draft', false], ['scheduled', true], ['open', true], ['closed', false], ['delivered', false], ['cancelled', false],
  ] as const)('a dish of a menu that is %s: its limit and "Tugadi" can be changed: %s', async (status, changeable) => {
    const { api } = fakeApi({
      'GET /api/cook/menus/5': menu({ status, deadlineAt: '2099-01-01T06:00:00Z' }),
      'GET /api/cook/groups': [], 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [],
    })
    renderCook(api, { name: 'menu', id: 5 })

    const row = within(await screen.findByRole('listitem', { name: 'Plov' }))
    expect(row.getByText('Sotildi: 2 / 5')).toBeInTheDocument()
    expect(row.queryAllByLabelText('Limit')).toHaveLength(changeable ? 1 : 0)
    expect(row.queryAllByRole('checkbox', { name: 'Plov: tugadi' })).toHaveLength(changeable ? 1 : 0)
    expect(row.queryAllByRole('button')).toHaveLength(changeable ? 1 : 0)
  })

  describe('the dish picker of the menu form', () => {
    const open = async () => {
      const user = userEvent.setup()
      const { api } = fakeApi({
        'GET /api/cook/menus': [],
        'GET /api/cook/dishes': [plov, { ...salad, photoUrl: 'https://img.test/salat.webp' }], 'GET /api/cook/sets': [],
        'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: null, defaultDeliveryTo: null },
      })
      renderCook(api, { name: 'menu-new' })
      await screen.findByRole('checkbox', { name: /Plov/ })
      return user
    }

    it('shows each dish as one row: picture or first letter, name, price; no repeated "Menyuga qo\'shish" boxes', async () => {
      await open()

      const row = screen.getByRole('checkbox', { name: /Plov/ }).closest('li')!
      expect(row).toHaveTextContent('Plov')
      expect(row).toHaveTextContent("30 000 so'm")
      expect(within(row).getByText('P')).toBeInTheDocument() // no photo: the first letter
      expect(screen.getByRole('checkbox', { name: /Salat/ }).closest('li')!.querySelector('img')).toHaveAttribute('src', 'https://img.test/salat.webp')
      expect(screen.queryByText("Menyuga qo'shish")).not.toBeInTheDocument()
      expect(screen.queryByRole('group', { name: 'Plov' })).not.toBeInTheDocument()
    })

    it('a tap anywhere on the row selects it: highlighted, price and limit open inline only then', async () => {
      const user = await open()
      const row = screen.getByRole('checkbox', { name: /Plov/ }).closest('li')!

      expect(within(row).queryByLabelText('Narx')).not.toBeInTheDocument()
      await user.click(within(row).getByText('Plov')) // the name, not the checkbox
      expect(screen.getByRole('checkbox', { name: /Plov/ })).toBeChecked()
      expect(row).toHaveClass('border-tg-button')
      expect(within(row).getByLabelText('Narx')).toBeInTheDocument()
      expect(within(row).getByLabelText('Limit')).toBeInTheDocument()

      await user.click(within(row).getByText('Plov'))
      expect(screen.getByRole('checkbox', { name: /Plov/ })).not.toBeChecked()
      expect(row).not.toHaveClass('border-tg-button')
      expect(within(row).queryByLabelText('Narx')).not.toBeInTheDocument()
    })

    it('the row is at least 44 px tall (min-h-16 = 64 px)', async () => {
      await open()
      expect(screen.getByRole('checkbox', { name: /Plov/ }).closest('label')).toHaveClass('min-h-16')
    })
  })

  it('a form screen has no tab bar (it would stack on the save button); a list screen has', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus': [], 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [], 'GET /api/cook/settings': { defaultDeadline: '10:30:00', defaultDeliveryFrom: null, defaultDeliveryTo: null } })

    const form = renderCook(api, { name: 'menu-new' })
    const save = await screen.findByRole('button', { name: 'Saqlash' })
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
    expect(save.closest('div.fixed')).toHaveClass('bottom-0') // one save bar
    form.unmount()

    renderCook(api, { name: 'menus' })
    expect(await screen.findByRole('navigation')).toBeInTheDocument()
  })

  it('the empty Menyu card: "Hali menyu yo\'q" inside it, the two actions stacked, both full width', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus': [], 'GET /api/cook/dishes': [plov] })
    renderCook(api, { name: 'menus' })

    const copy = await screen.findByRole('button', { name: 'Oxirgi menyuni nusxalash' })
    const create = screen.getByRole('button', { name: 'Yangi menyu' })
    expect(copy.parentElement).toBe(create.parentElement)
    expect(copy.parentElement).toHaveClass('grid', 'gap-2')
    for (const button of [copy, create]) expect(button).toHaveClass('w-full', 'min-h-11', 'rounded-control')
    expect(copy.closest('section')).toContainElement(await screen.findByText("Hali menyu yo'q"))
  })
})
