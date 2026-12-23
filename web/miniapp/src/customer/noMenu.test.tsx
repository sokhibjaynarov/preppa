import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError } from '../api/client.ts'
import { catalogDishes, customerMenu, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { customerKeys } from './queries.ts'

const telegram = vi.hoisted(() => ({ links: [] as string[] }))
vi.mock('@tma.js/sdk-react', () => {
  const outside = () => {
    throw new Error('outside Telegram')
  }
  const feature = new Proxy({}, { get: () => outside })
  return {
    init: outside,
    retrieveRawInitData: () => undefined,
    retrieveLaunchParams: outside,
    backButton: feature,
    hapticFeedback: feature,
    mainButton: feature,
    miniApp: feature,
    themeParams: feature,
    viewport: feature,
    openTelegramLink: (url: string) => telegram.links.push(url),
  }
})

const gone = () => {
  throw new ApiError(404, {})
}

describe('without a menu there is a next step', () => {
  beforeEach(() => {
    telegram.links.length = 0
  })

  it("no day has a menu: when one shows up, the cook's dishes and the bot's chat", async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([]),
      'GET /api/customer/dishes': catalogDishes,
    })
    renderCustomer(api, { menuId: null })

    expect(await screen.findByText("Bugungi menyu yo'q")).toBeInTheDocument()
    expect(screen.getByText("Oshpaz yangi menyuni e'lon qilishi bilan u shu yerda chiqadi.")).toBeInTheDocument()

    await user.click(await screen.findByRole('button', { name: 'Botni ochish' }))
    expect(telegram.links).toEqual(['https://t.me/malika_bot'])

    await user.click(screen.getByRole('button', { name: 'Barcha taomlar' }))
    expect(await screen.findByRole('heading', { name: 'Barcha taomlar', level: 1 })).toBeInTheDocument()
    await user.click(await screen.findByRole('button', { name: 'Menyuga qaytish' }))
    expect(await screen.findByText("Bugungi menyu yo'q")).toBeInTheDocument()
  })

  it('the new menu does show up there', async () => {
    let published = false
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': () => menuDays(published ? [menuDay({ id: 5, date: '2026-12-05' })] : []),
      'GET /api/customer/menus/5': customerMenu(),
    })
    const { client } = renderCustomer(api, { menuId: null })
    await screen.findByText("Bugungi menyu yo'q")

    published = true
    await client.refetchQueries({ queryKey: customerKeys.menuDays })

    expect(await screen.findByRole('button', { name: "Plov: qo'shish" })).toBeInTheDocument()
    expect(screen.queryByText("Bugungi menyu yo'q")).not.toBeInTheDocument()
  })

  it("an old button's menu is gone and no day is open: the same steps", async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([]),
      'GET /api/customer/menus/4': gone,
    })
    renderCustomer(api, { menuId: 4 })

    expect(await screen.findByText("Bu menyu endi yo'q")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Barcha taomlar' })).toBeInTheDocument()
    expect(await screen.findByRole('button', { name: 'Botni ochish' })).toBeInTheDocument()
  })

  it('an open day comes first: its button, without the bot', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 6, date: '2026-12-06' })]),
      'GET /api/customer/menus/4': gone,
    })
    renderCustomer(api, { menuId: 4 })

    expect(await screen.findByRole('button', { name: "Ertangi menyuga o'tish" })).toBeInTheDocument()
    expect(await screen.findByText('Malika opa')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Botni ochish' })).not.toBeInTheDocument()
    expect(screen.queryByText(/e'lon qilishi bilan/)).not.toBeInTheDocument()
  })
})
