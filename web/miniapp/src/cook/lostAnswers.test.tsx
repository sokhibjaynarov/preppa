import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { Menu, Order } from '../api/types.ts'
import { bread, cookTerms, dishRow, doneChecklist, menu, plov, salad, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import type { CookCourierLink, CookCourierPayment } from './courierTypes.ts'
import type { CookRoute } from './routes.ts'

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

describe('something new: the server saved it, its answer never came', () => {
  type Person = ReturnType<typeof userEvent.setup>
  type Row = Record<string, unknown> & { id: number }

  /** The server's table: a row for every request id (`CreationRequests`). The first answer is lost. */
  const table = () => {
    const rows = new Map<unknown, Row>()
    let lost = false
    return {
      rows: () => [...rows.values()],
      save: (body: unknown) => {
        const { clientRequestId = `none ${rows.size}`, ...fields } = body as Record<string, unknown>
        const row = { id: rows.get(clientRequestId)?.id ?? rows.size + 1, ...fields }
        rows.set(clientRequestId, row)
        if (lost) return row
        lost = true
        throw new NetworkError()
      },
    }
  }

  const malika = { id: 22, userId: 2, firstName: 'Malika', phone: '+998901112233', addressId: null, managedByCook: true }
  const reads = {
    'GET /api/cook/dishes': [plov],
    'GET /api/cook/sets': [],
    'GET /api/cook/addresses': [],
    'GET /api/cook/menus/5': open,
    'GET /api/cook/menus/5/orders': { orders: [], dishes: [], addresses: [] },
    'GET /api/cook/delivery': cookTerms(),
    'GET /api/cook/customers': [malika],
    'GET /api/cook/customers/22/addresses': [],
  }
  type Form = { what: string; route: CookRoute; post: string; name: string; save: string; fill: (user: Person) => Promise<void> }
  const customersAddress: Form = {
    what: "a phone customer's address", route: { name: 'order-new', menuId: 5 }, post: 'POST /api/cook/customers/22/addresses', name: 'Nomi',
    save: 'Manzilni saqlash',
    fill: async (user) => {
      await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')
      await user.click(await screen.findByRole('button', { name: "Mijozga manzil qo'shish" }))
      await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), 'Chilonzor 5')
    },
  }
  const forms: Form[] = [
    customersAddress,
    {
      what: 'a dish', route: { name: 'dish' }, post: 'POST /api/cook/dishes', name: 'Nomi', save: 'Saqlash',
      fill: async (user) => user.type(await screen.findByLabelText("Narxi (so'm)"), '28000'),
    },
    {
      what: 'a set', route: { name: 'set' }, post: 'POST /api/cook/sets', name: 'Set nomi', save: 'Saqlash',
      fill: async (user) => {
        await user.click(await screen.findByRole('checkbox', { name: 'Plov' }))
        await user.click(screen.getByRole('button', { name: "Plov: ko'paytirish" }))
        await user.type(screen.getByLabelText("Set narxi (so'm)"), '55000')
      },
    },
    {
      what: 'a shared address', route: { name: 'address' }, post: 'POST /api/cook/addresses', name: 'Nomi', save: 'Saqlash',
      fill: async (user) => user.type(await screen.findByLabelText("Manzil (ko'cha, uy)"), "Mirzo Ulug'bek 1"),
    },
  ]

  it.each(forms)('$what, saved again: one, with what the form says now', async ({ route, post, name, save, fill }) => {
    const user = userEvent.setup()
    const saved = table()
    const { api, calls } = fakeApi({ ...reads, [post]: saved.save })
    renderCook(api, route)
    await fill(user)
    await user.type(screen.getByLabelText(name), 'Birinchi')
    await user.click(screen.getByRole('button', { name: save }))
    expect(await screen.findByRole('alert')).toHaveTextContent(failed)

    await user.clear(screen.getByLabelText(name))
    await user.type(screen.getByLabelText(name), 'Tuzatilgan')
    await user.click(screen.getByRole('button', { name: save }))

    await waitFor(() => expect(calls.filter((call) => `${call.method} ${call.path}` === post)).toHaveLength(2))
    expect(saved.rows()).toEqual([expect.objectContaining({ id: 1, name: 'Tuzatilgan' })])
  })

  it("a phone customer's address saved again is in the order's choice once, and chosen", async () => {
    const user = userEvent.setup()
    const saved = table()
    const { route, post, save, fill } = customersAddress
    let readings = 0
    let answer = () => {}
    const { api, calls } = fakeApi({
      ...reads,
      // The third reading (after the second save) is slow: what is chosen from meanwhile is what the form put there itself.
      'GET /api/cook/customers/22/addresses': () =>
        ++readings < 3 ? saved.rows() : new Promise((resolve) => { answer = () => resolve(saved.rows()) }),
      [post]: saved.save,
    })
    renderCook(api, route)
    await fill(user)
    await user.type(screen.getByLabelText('Nomi'), 'Uy')
    await user.click(screen.getByRole('button', { name: save }))
    await screen.findByRole('alert')
    const homes = () => within(screen.getByLabelText('Manzil')).getAllByRole('option', { name: /Uy/ })
    await waitFor(() => expect(homes()).toHaveLength(1))
    await user.click(screen.getByRole('button', { name: save }))

    await waitFor(() => expect(readings).toBe(3))
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(2)
    expect(homes()).toHaveLength(1)
    answer()
    await waitFor(() => expect(screen.getByLabelText('Manzil')).toHaveValue('1'))
    expect(screen.queryByRole('button', { name: save })).not.toBeInTheDocument()
  })

  it('the next new dish is a dish of its own', async () => {
    const user = userEvent.setup()
    const saved = table()
    const { api } = fakeApi({ ...reads, 'GET /api/cook/dishes': saved.rows, 'POST /api/cook/dishes': saved.save })
    renderCook(api, [{ name: 'dishes' }, { name: 'dish' }])
    const fill = async (name: string) => {
      await user.type(await screen.findByLabelText('Nomi'), name)
      await user.type(screen.getByLabelText("Narxi (so'm)"), '28000')
      await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    }
    await fill('Lagmon')
    await screen.findByRole('alert')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    await user.click(await screen.findByRole('button', { name: "Taom qo'shish" }))
    await fill('Manti')

    await waitFor(() => expect(saved.rows().map((row) => row.name)).toEqual(['Lagmon', 'Manti']))
  })
})

describe('the server did it, its answer never came, and the screen shows that it was done', () => {
  const calmly = () => expect(screen.queryByRole('alert')).not.toBeInTheDocument()

  /** What the server's handlers answer with: the first answer is lost. */
  const lossy = () => {
    let lost = false
    return (answer?: unknown) => {
      if (lost) return answer
      lost = true
      throw new NetworkError()
    }
  }

  /** The courier screen over three stops; `made`: the stops of every link that was made. */
  const courier = (payments: CookCourierPayment[] = []) => {
    const made: number[][] = []
    const answer = lossy()
    const now = { state: 'active' as CookCourierLink['state'], payments }
    const link = (addressIds: number[], id: number): CookCourierLink => ({
      id, courierName: `Kuryer ${id}`, state: now.state, url: null, addressIds, createdAt: '2026-12-05T07:00:00Z', expiresAt: '2026-12-06T07:00:00Z', startedAt: null,
      expected: 0, marked: 0, pending: 0, confirmed: 0, difference: 0, cookMarked: 0, payments: now.payments,
    })
    const { api, calls } = fakeApi({
      'GET /api/cook/settings': { displayName: 'Malika opa' },
      'GET /api/cook/menus/5/courier-links': () => ({
        addresses: [1, 2, 3].map((id) => ({ id, kind: 'shared', title: `${id}-bino`, orders: 1, cash: 0, hidden: false, linkId: made.findIndex((ids) => ids.includes(id)) + 1 || null })),
        links: made.map((ids, index) => link(ids, index + 1)),
      }),
      'POST /api/cook/menus/5/courier-links': (body: unknown) => {
        made.push((body as { addressIds: number[] }).addressIds)
        return answer(link(made.at(-1)!, made.length))
      },
      'POST /api/cook/courier-links/1/revoke': () => {
        now.state = 'revoked'
        return answer()
      },
      'POST /api/cook/courier-links/1/payments/confirm-all': () => {
        now.payments = now.payments.map((payment) => ({ ...payment, status: 'confirmed' }))
        return answer()
      },
    })
    return { api, calls, made }
  }

  it('"O\'zim yetkazaman" with one stop ticked: pressed again it takes no other stop', async () => {
    const user = userEvent.setup()
    const { api, made } = courier()
    renderCook(api, { name: 'courier', menuId: 5 })
    const deliverMyself = () => user.click(screen.getByRole('button', { name: "O'zim yetkazaman" }))
    await user.click(await screen.findByRole('checkbox', { name: /^1-bino/ }))
    await deliverMyself()

    expect(await screen.findByRole('checkbox', { name: /^1-bino.*havolada bor/ })).toBeDisabled()
    calmly()
    await deliverMyself()
    expect(made).toEqual([[1]])

    // The other stops only when the cook says so: ticked, or with nothing ticked once more.
    await user.click(screen.getByRole('checkbox', { name: /^2-bino/ }))
    await user.click(screen.getByRole('checkbox', { name: /^2-bino/ }))
    await deliverMyself()
    await waitFor(() => expect(made).toEqual([[1], [2, 3]]))
  })

  it('"Havola yaratish": the link is there', async () => {
    const user = userEvent.setup()
    const { api, made } = courier()
    renderCook(api, { name: 'courier', menuId: 5 })
    await user.click(await screen.findByRole('checkbox', { name: /^1-bino/ }))
    await user.click(screen.getByRole('button', { name: 'Havola yaratish' }))

    expect(await screen.findByRole('region', { name: 'Kuryer 1' })).toBeInTheDocument()
    calmly()
    expect(made).toEqual([[1]])
  })

  it('a link revoked, and the cash of a link confirmed', async () => {
    const user = userEvent.setup()
    const cash = (id: number): CookCourierPayment => ({ id, orderId: id, addressId: 1, customerName: `Mijoz ${id}`, amount: 1000, status: 'pending', createdAt: '2026-12-05T08:00:00Z' })
    for (const [first, second, gone] of [['Havolani bekor qilish', 'Ha, bekor qilish', 'Havolani bekor qilish'], ['Hammasini tasdiqlash', null, 'Hammasini tasdiqlash']] as const) {
      const { api, made } = courier([cash(51), cash(52)])
      made.push([1])
      const { unmount } = renderCook(api, { name: 'courier', menuId: 5 })
      await user.click(await screen.findByRole('button', { name: first }))
      if (second) await user.click(screen.getByRole('button', { name: second }))

      await waitFor(() => expect(screen.queryByRole('group', { name: gone }) ?? screen.queryByRole('button', { name: gone })).not.toBeInTheDocument())
      calmly()
      unmount()
    }
  })

  /** The open menu over a server that keeps what it is sent; the first answer is lost. */
  const row = (change: Partial<Menu> = {}) => {
    let current: Menu = { ...open, items: [dishRow({ id: 11, dishId: 1, name: 'Plov', portionLimit: null })], ...change }
    const answer = lossy()
    const fake = fakeApi({
      'GET /api/cook/menus/5': () => current,
      'GET /api/cook/groups': [itPark],
      'GET /api/cook/dishes': [plov, salad],
      'GET /api/cook/sets': [],
      'PATCH /api/cook/menus/5/items/11': (body: unknown) => {
        const { unlimited, ...sent } = body as { soldOut?: boolean; portionLimit?: number; unlimited?: boolean }
        current = { ...current, items: current.items.map((item) => ({ ...item, ...sent, ...(unlimited ? { portionLimit: null } : {}) })) }
        return answer()
      },
      'POST /api/cook/menus/5/items': () => {
        current = { ...current, items: [...current.items, dishRow({ id: 12, dishId: 2, name: 'Salat' })] }
        return answer()
      },
      'POST /api/cook/menus/5/groups': () => {
        current = { ...current, posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'pending', error: null }] }
        return answer()
      },
      'POST /api/cook/menus/5/posts/7/retry': () => {
        current = { ...current, posts: current.posts.map((post) => ({ ...post, status: 'pending', error: null })) }
        return answer()
      },
    })
    return { ...fake, now: () => current }
  }

  it('"Tugadi": the dish is sold out, and no words ask for the tap that would sell it again', async () => {
    const user = userEvent.setup()
    const { api } = row()
    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('checkbox', { name: 'Plov: tugadi' }))

    await waitFor(() => expect(screen.getByRole('checkbox', { name: 'Plov: tugadi' })).toBeChecked())
    calmly()
  })

  it.each([
    ['a limit', '20'],
    ['no limit', ''],
  ])('%s on a row', async (_, typed) => {
    const user = userEvent.setup()
    const { api, now } = row({ items: [dishRow({ id: 11, dishId: 1, name: 'Plov', portionLimit: typed ? null : 15 })] })
    renderCook(api, { name: 'menu', id: 5 })
    const limit = await screen.findByLabelText('Limit')
    await user.clear(limit)
    if (typed) await user.type(limit, typed)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    await waitFor(() => expect(now().items[0]!.portionLimit).toBe(typed ? 20 : null))
    await waitFor(calmly)
  })

  it('a row that was not changed still says so', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/groups': [itPark],
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/sets': [],
      'PATCH /api/cook/menus/5/items/11': () => { throw new NetworkError() },
    })
    renderCook(api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('checkbox', { name: 'Plov: tugadi' }))

    expect(await screen.findByRole('alert')).toHaveTextContent(failed)
    expect(screen.getByRole('checkbox', { name: 'Plov: tugadi' })).not.toBeChecked()
  })

  it('a dish added, more groups, a post sent again', async () => {
    const user = userEvent.setup()
    const added = row()
    const first = renderCook(added.api, { name: 'menu', id: 5 })
    await user.selectOptions(await screen.findByLabelText("Taom qo'shish"), '2')
    await user.click(screen.getByRole('button', { name: "Qo'shish" }))
    expect(await screen.findByRole('listitem', { name: 'Salat' })).toBeInTheDocument()
    calmly()
    first.unmount()

    const groups = row()
    const second = renderCook(groups.api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('checkbox', { name: 'IT Park tushlik' }))
    await user.click(screen.getByRole('button', { name: 'Tanlangan guruhlarga chiqarish' }))
    expect(await screen.findByText(/IT Park tushlik · Navbatda/)).toBeInTheDocument()
    calmly()
    second.unmount()

    const again = row({ posts: [{ groupId: 7, title: 'IT Park tushlik', status: 'failed', error: null }] })
    renderCook(again.api, { name: 'menu', id: 5 })
    await user.click(await screen.findByRole('button', { name: 'Qayta yuborish' }))
    expect(await screen.findByText(/IT Park tushlik · Navbatda/)).toBeInTheDocument()
    calmly()
  })

  it('"Arxivga olish" of a shared address: pressed again it archives, not restores', async () => {
    const user = userEvent.setup()
    let active = true
    const answer = lossy()
    const address = () => ({
      id: 3, name: 'IT Park', lat: 41.3385, lng: 69.3342, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null,
      contactName: null, contactPhone: null, active,
    })
    const { api, calls } = fakeApi({
      'GET /api/cook/addresses': () => [address()],
      'GET /api/cook/addresses/3': address,
      'POST /api/cook/addresses/3/archive': () => { active = false; return answer(address()) },
      'POST /api/cook/addresses/3/restore': () => { active = true; return answer(address()) },
    })
    renderCook(api, [{ name: 'addresses' }, { name: 'address', id: 3 }])
    await user.click(await screen.findByRole('button', { name: 'Arxivga olish' }))
    expect(await screen.findByRole('alert')).toHaveTextContent(failed)
    await user.click(screen.getByRole('button', { name: /^Arxiv/ }))

    await waitFor(() => expect(screen.queryByRole('button', { name: /^Arxiv/ })).not.toBeInTheDocument())
    expect(calls.filter((call) => call.method === 'POST').map((call) => call.path)).toEqual(['/api/cook/addresses/3/archive', '/api/cook/addresses/3/archive'])
    expect(active).toBe(false)
  })

  const order: Order = {
    id: 31, menuId: 5, customerId: 22, customerName: 'Malika', customerPhone: null, addressId: null, addressName: 'Olib ketish',
    address: { kind: 'shared', name: 'Olib ketish', lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null },
    status: 'preparing', items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }], subtotal: 60000, deliveryFee: 0, discount: 0, total: 60000,
    paymentMethod: 'cash', paidStatus: 'unpaid', comment: null, createdAt: '2026-12-05T04:00:00Z', paid: 0, fulfillment: 'pickup', deliveryKm: null, customerPaysDriver: false, readyAt: null,
  }

  it('"Tayyor": its place says so, and "Berildi" stays in its own', async () => {
    const user = userEvent.setup()
    let current = order
    const answer = lossy()
    const closed = menu({ status: 'closed' })
    const { api } = fakeApi({
      'GET /api/cook/today': today({ menu: closed }),
      'GET /api/cook/menus/5': closed,
      'GET /api/cook/menus/5/orders': () => ({ orders: [current], dishes: [], addresses: [] }),
      'POST /api/cook/orders/31/ready': () => { current = { ...current, readyAt: '2026-12-05T07:00:00Z' }; return answer() },
    })
    renderCook(api, { name: 'orders', menuId: 5 })
    const places = () => [...screen.getByRole('button', { name: 'Berildi' }).parentElement!.children].map((child) => child.textContent)
    await user.click(await screen.findByRole('button', { name: 'Tayyor' }))

    expect(await screen.findByText('Tayyor ✓')).toBeInTheDocument()
    calmly()
    expect(places()).toEqual(['Tayyor ✓', 'Berildi'])
  })

  it('an order cancelled in its form: the form says so where its buttons were', async () => {
    const user = userEvent.setup()
    let current: Order = { ...order, status: 'accepted' }
    const answer = lossy()
    const { api } = fakeApi({
      'GET /api/cook/menus/5': open,
      'GET /api/cook/menus/5/orders': () => ({ orders: [current], dishes: [], addresses: [] }),
      'GET /api/cook/customers': [],
      'GET /api/cook/addresses': [],
      'GET /api/cook/delivery': cookTerms(),
      'GET /api/cook/customers/22/addresses': [],
      'POST /api/cook/orders/31/cancel': () => { current = { ...current, status: 'cancelled' }; return answer({ order: current, refunded: 0 }) },
    })
    renderCook(api, { name: 'order-edit', menuId: 5, orderId: 31 })
    await user.click(await screen.findByRole('button', { name: 'Buyurtmani bekor qilish' }))
    await user.click(screen.getByRole('button', { name: 'Ha, bekor qilish' }))

    const [top, bottom] = await screen.findAllByText('Buyurtma bekor qilingan')
    expect(top).toHaveAttribute('role', 'status')
    // Under the last field, where the cook has just pressed.
    expect(screen.getByLabelText('Izoh').compareDocumentPosition(bottom!)).toBe(Node.DOCUMENT_POSITION_FOLLOWING)
    calmly()
    expect(screen.queryByRole('button', { name: 'Buyurtmani saqlash' })).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Buyurtmani bekor qilish' })).not.toBeInTheDocument()
  })
})
