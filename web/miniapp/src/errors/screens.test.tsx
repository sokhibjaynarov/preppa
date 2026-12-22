import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { customerMenu, me, menuDay, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { doneChecklist, today } from '../test/fixtures.ts'
import { renderCook } from '../test/renderCook.tsx'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { watchErrors } from './report.ts'

// One screen of each app throws while it renders.
vi.mock('../customer/screens/HistoryScreen.tsx', () => ({
  HistoryScreen: () => {
    throw new TypeError('history is broken')
  },
}))
vi.mock('../cook/screens/DishesScreen.tsx', () => ({
  DishesScreen: () => {
    throw new TypeError('dishes are broken')
  },
}))

const fetchMock = vi.fn<typeof fetch>()
const reports = () => fetchMock.mock.calls.map(([, init]) => JSON.parse(init!.body as string) as Record<string, string>)
let stop: () => void

describe('a screen that breaks', () => {
  beforeEach(() => {
    fetchMock.mockReset()
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetchMock)
    vi.spyOn(console, 'error').mockImplementation(() => {})
    stop = watchErrors('miniapp')
  })

  afterEach(() => {
    stop()
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
  })

  it("keeps the customer's tab bar and header; another tab works", async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/available': menuDays([menuDay({ id: 5, date: '2026-12-05' })]),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [],
    })
    renderCustomer(api)
    await screen.findByRole('heading', { name: 'Plov' })

    await userEvent.click(screen.getByRole('button', { name: 'Buyurtmalarim' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Xatolik yuz berdi' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Qayta yuklash' })).toBeInTheDocument()
    expect(screen.getByText('Malika opa')).toBeInTheDocument()
    expect(reports()).toEqual([expect.objectContaining({ kind: 'render', message: 'TypeError: history is broken', route: '/customer/orders' })])

    await userEvent.click(screen.getByRole('button', { name: 'Profil' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Profil' })).toBeInTheDocument()
    expect(screen.queryByText('Xatolik yuz berdi')).not.toBeInTheDocument()
  })

  it("keeps the cook's tab bar; another tab works", async () => {
    const { api } = fakeApi({
      'GET /api/cook/today': today(),
      'GET /api/cook/start': doneChecklist,
      'GET /api/cook/settings': { displayName: 'Malika', language: 'uz' },
      'GET /api/cook/dishes': [],
    })
    renderCook(api)
    await screen.findByRole('heading', { level: 1, name: 'Bugun' })

    await userEvent.click(screen.getByRole('button', { name: 'Taomlar' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Xatolik yuz berdi' })).toBeInTheDocument()
    expect(reports()).toEqual([expect.objectContaining({ kind: 'render', message: 'TypeError: dishes are broken', route: '/cook/dishes' })])

    await userEvent.click(screen.getByRole('button', { name: 'Bugun' }))
    expect(await screen.findByRole('heading', { level: 1, name: 'Bugun' })).toBeInTheDocument()
  })
})
