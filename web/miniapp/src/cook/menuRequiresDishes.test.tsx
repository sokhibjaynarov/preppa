import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import { en } from '../i18n/en.ts'
import { ru } from '../i18n/ru.ts'
import { uz } from '../i18n/uz.ts'
import { dishRow, doneChecklist, menu, plov, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

// Spec docs/superpowers/specs/2026-12-16-menu-requires-dishes.md: no menu before the first dish.
const archivedPlov = { ...plov, archived: true }
const settings = { defaultDeadline: '11:00:00', defaultDeliveryFrom: '12:00:00', defaultDeliveryTo: '13:30:00' }
const oldMenus = [
  { id: 12, date: '2026-12-17', deadlineAt: '2026-12-17T06:00:00Z', status: 'draft' },
  { id: 11, date: '2026-12-15', deadlineAt: '2026-12-15T06:00:00Z', status: 'closed' },
]

describe('Menu requires dishes', () => {
  it('Menyu tab, no dish and no menu: the "Avval taom qo\'shing" card instead of copy and new menu; its button opens a new dish', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/menus': [],
      'GET /api/cook/dishes': [],
      'GET /api/cook/dishes?archived=true': [],
      'GET /api/cook/settings': settings,
    })

    renderCook(api, { name: 'menus' })

    const card = (await screen.findByText("Avval taom qo'shing")).closest('section')!
    expect(within(card).getByText("Menyu tuzish uchun katalogda kamida bitta faol taom bo'lishi kerak.")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Oxirgi menyuni nusxalash' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Yangi menyu' })).not.toBeInTheDocument()
    expect(screen.queryByText("Hali menyu yo'q")).not.toBeInTheDocument()
    await user.click(within(card).getByRole('button', { name: "Taom qo'shish" }))
    expect(await screen.findByRole('heading', { name: 'Yangi taom' })).toBeInTheDocument()
  })

  it('Menyu tab, every dish archived and old menus: the card with the archive hint, the list below still opens a menu', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/menus': oldMenus,
      'GET /api/cook/dishes': [],
      'GET /api/cook/dishes?archived=true': [archivedPlov],
      'GET /api/cook/menus/12': menu({ id: 12, date: '2026-12-17' }),
      'GET /api/cook/groups': [],
    })

    renderCook(api, { name: 'menus' })

    expect(await screen.findByText("Barcha taomlaringiz arxivda. Arxivdan taomni tiklang yoki yangi taom qo'shing.")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Yangi menyu' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: /17\.12\.2026/ }))
    await vi.waitFor(() => expect(calls).toContainEqual(expect.objectContaining({ method: 'GET', path: '/api/cook/menus/12' })))
  })

  it('Menyu tab with an active dish: unchanged (copy and new menu, no card)', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus': [], 'GET /api/cook/dishes': [plov] })

    renderCook(api, { name: 'menus' })

    expect(await screen.findByRole('button', { name: 'Yangi menyu' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Oxirgi menyuni nusxalash' })).toBeInTheDocument()
    expect(screen.queryByText("Avval taom qo'shing")).not.toBeInTheDocument()
  })

  it('Menyu tab: while dishes load no menu button shows; a failed load offers a retry', async () => {
    const { api } = fakeApi({
      'GET /api/cook/menus': [],
      'GET /api/cook/dishes': () => {
        throw new ApiError(500, { code: 'server' })
      },
    })

    renderCook(api, { name: 'menus' })

    expect(await screen.findByRole('button', { name: 'Qaytadan urinish' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Yangi menyu' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Oxirgi menyuni nusxalash' })).not.toBeInTheDocument()
  })

  it('Bugun tab, no menu and no dish: the same card, no "Menyu yo\'q" and no "Yangi menyu"', async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': { ...doneChecklist, dishes: 0, menuCreated: false },
      'GET /api/cook/dishes': [],
      'GET /api/cook/dishes?archived=true': [],
    })

    renderCook(api)

    expect(await screen.findByText("Avval taom qo'shing")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: "Taom qo'shish" })).toBeInTheDocument()
    expect(screen.queryByText("Menyu yo'q")).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Yangi menyu' })).not.toBeInTheDocument()
  })

  it('a new menu opened with no dish shows the card instead of the form', async () => {
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [],
      'GET /api/cook/dishes?archived=true': [],
      'GET /api/cook/sets': [],
      'GET /api/cook/settings': settings,
    })

    renderCook(api, [{ name: 'menus' }, { name: 'menu-new' }])

    expect(await screen.findByText("Avval taom qo'shing")).toBeInTheDocument()
    expect(screen.queryByLabelText('Sana')).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Saqlash' })).not.toBeInTheDocument()
    expect(calls.filter((call) => call.method !== 'GET')).toEqual([])
  })

  it('saving a new menu with nothing ticked sends nothing and says so under the list; ticking a dish clears it', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/sets': [],
      'GET /api/cook/settings': settings,
    })

    renderCook(api, [{ name: 'menus' }, { name: 'menu-new' }])
    await user.click(await screen.findByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Menyuga kamida bitta taom yoki set qo'shing")
    expect(calls.filter((call) => call.method === 'POST')).toEqual([])
    await user.click(screen.getByRole('checkbox', { name: /Plov/ }))
    expect(screen.queryByText("Menyuga kamida bitta taom yoki set qo'shing")).not.toBeInTheDocument()
  })

  it('a draft with nothing to sell: the "Menyuda taom yo\'q" warning, no empty Taomlar section; publishing still shows the server reason', async () => {
    const user = userEvent.setup()
    const draft = menu({ id: 12, date: '2026-12-17', items: [] })
    const { api } = fakeApi({
      'GET /api/cook/menus/12': draft,
      'GET /api/cook/groups': [],
      'POST /api/cook/menus/12/publish': () => {
        throw new ApiError(400, { code: 'no_items' })
      },
    })

    renderCook(api, { name: 'menu', id: 12 })

    const warning = await screen.findByText("Menyuda taom yo'q")
    expect(warning.closest('[role="alert"]')).toHaveTextContent("E'lon qilish uchun menyuga kamida bitta taom yoki set qo'shing.")
    expect(screen.queryByRole('heading', { name: 'Taomlar' })).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "E'lon qilish" }))
    expect(await screen.findByText("Avval taom qo'shing")).toBeInTheDocument()
  })

  it('a draft whose every dish is archived: rows stay listed with "Arxivda" under the warning with the archive hint', async () => {
    const draft = menu({
      id: 12,
      date: '2026-12-17',
      items: [dishRow({ id: 11, dishId: 1, name: 'Plov', category: 'second_course', price: 30000, archived: true })],
    })
    const { api } = fakeApi({ 'GET /api/cook/menus/12': draft, 'GET /api/cook/groups': [] })

    renderCook(api, { name: 'menu', id: 12 })

    const warning = (await screen.findByText("Menyuda taom yo'q")).closest('[role="alert"]')!
    expect(warning).toHaveTextContent("Menyudagi taom va setlar arxivda. Ularni arxivdan tiklang yoki menyuga boshqa taom qo'shing.")
    const row = screen.getByRole('listitem', { name: 'Plov' })
    expect(within(row).getByText('Arxivda')).toBeInTheDocument()
  })

  it('a draft with one live and one archived dish: no warning, only the archived row is marked', async () => {
    const draft = menu({
      id: 12,
      date: '2026-12-17',
      items: [
        dishRow({ id: 11, dishId: 1, name: 'Plov', category: 'second_course', price: 30000, archived: true }),
        dishRow({ id: 12, dishId: 2, name: "Lag'mon", category: 'second_course', price: 28000 }),
      ],
    })
    const { api } = fakeApi({ 'GET /api/cook/menus/12': draft, 'GET /api/cook/groups': [] })

    renderCook(api, { name: 'menu', id: 12 })

    expect(await screen.findByRole('heading', { name: 'Taomlar' })).toBeInTheDocument()
    expect(screen.queryByText("Menyuda taom yo'q")).not.toBeInTheDocument()
    expect(within(screen.getByRole('listitem', { name: 'Plov' })).getByText('Arxivda')).toBeInTheDocument()
    expect(within(screen.getByRole('listitem', { name: "Lag'mon" })).queryByText('Arxivda')).not.toBeInTheDocument()
  })

  it('copy-last refused with no_dishes (a stale catalog): the dishes reload and the card replaces the buttons', async () => {
    const user = userEvent.setup()
    let dishes = [plov]
    const { api } = fakeApi({
      'GET /api/cook/menus': [],
      'GET /api/cook/dishes': () => dishes,
      'GET /api/cook/dishes?archived=true': [archivedPlov],
      'POST /api/cook/menus/copy-last': () => {
        dishes = []
        throw new ApiError(400, { code: 'no_dishes' })
      },
    })

    renderCook(api, { name: 'menus' })
    await user.click(await screen.findByRole('button', { name: 'Oxirgi menyuni nusxalash' }))

    expect(await screen.findByText("Barcha taomlaringiz arxivda. Arxivdan taomni tiklang yoki yangi taom qo'shing.")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Oxirgi menyuni nusxalash' })).not.toBeInTheDocument()
  })

  it('a draft with a dish has no warning', async () => {
    const { api } = fakeApi({ 'GET /api/cook/menus/5': menu(), 'GET /api/cook/groups': [] })

    renderCook(api, { name: 'menu', id: 5 })

    expect(await screen.findByRole('heading', { name: 'Taomlar' })).toBeInTheDocument()
    expect(screen.queryByText("Menyuda taom yo'q")).not.toBeInTheDocument()
  })

  it('the new texts and the no_dishes code exist in uz, ru and en', () => {
    const keys = ['menuNeedsDishesTitle', 'menuNeedsDishesHint', 'menuNeedsDishesArchivedHint', 'menuNoItems', 'draftNoItemsTitle', 'draftNoItemsHint', 'draftArchivedItemsHint', 'code_no_dishes']
    for (const dictionary of [uz, ru, en] as Record<string, string>[]) {
      for (const key of keys) expect(dictionary[key], key).toBeTruthy()
    }
  })
})
