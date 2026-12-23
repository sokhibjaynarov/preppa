import { act, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { CookSettings, DeliveryTerms } from '../api/types.ts'
import { menu, plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

// Every cook form is checked before it is sent, also when Telegram's MainButton saves it (no `required` there).
const listeners: (() => void)[] = []
let native = false
vi.mock('@tma.js/sdk-react', () => ({
  init: vi.fn(),
  retrieveRawInitData: () => undefined,
  retrieveLaunchParams: () => {
    throw new Error('outside Telegram')
  },
  backButton: { show: vi.fn(), hide: vi.fn(), onClick: vi.fn(() => () => {}), mount: vi.fn() },
  mainButton: {
    isMounted: () => native,
    setParams: vi.fn(),
    mount: vi.fn(),
    onClick: (listener: () => void) => {
      listeners.push(listener)
      return () => listeners.splice(listeners.indexOf(listener), 1)
    },
  },
  miniApp: { mount: vi.fn(), ready: vi.fn() },
  themeParams: { mount: vi.fn(), bindCssVars: vi.fn() },
}))

afterEach(() => {
  native = false
  listeners.length = 0
})

const writes = (calls: { method: string }[]) => calls.filter((call) => call.method !== 'GET')
const tap = () => act(() => listeners.at(-1)?.())

describe('a form is checked, then saved', () => {
  it('MainButton: a dish without a name and a price is not sent; both say so and the first has the focus', async () => {
    native = true
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [] })
    renderCook(api, { name: 'dish' })
    const name = await screen.findByLabelText('Nomi')

    tap()

    expect(writes(calls)).toHaveLength(0)
    expect(name).toHaveAccessibleDescription("To'ldiring")
    expect(name).toBeInvalid()
    expect(name).toHaveFocus()
    expect(screen.getByLabelText("Narxi (so'm)")).toHaveAccessibleDescription('Narxni kiriting')
  })

  it('a dish price written with thousands separators is saved whole; a typed 0 is allowed', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [], 'POST /api/cook/dishes': plov })
    renderCook(api, { name: 'dish' })
    await user.type(await screen.findByLabelText('Nomi'), 'Plov')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '25.000')
    await user.type(screen.getByLabelText('Standart limit'), '1.000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(writes(calls)[0]).toMatchObject({ body: { price: 25000, defaultLimit: 1000 } })
  })

  it.each([
    ['abc', 'Raqam kiriting'],
    ['-1', '0 dan 10 000 000 gacha bo\'lsin'],
    ['20000000', '0 dan 10 000 000 gacha bo\'lsin'],
  ])('a dish price %j is refused under its field', async (typed, message) => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [] })
    renderCook(api, { name: 'dish' })
    await user.type(await screen.findByLabelText('Nomi'), 'Plov')
    const price = screen.getByLabelText("Narxi (so'm)")
    await user.type(price, typed)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(writes(calls)).toHaveLength(0)
    expect(price).toHaveAccessibleDescription(message)
    expect(price).toHaveFocus()
  })

  it('a menu row with its price removed is not saved as 0 and does not show the catalog price', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/dishes': [plov],
      'GET /api/cook/sets': [],
      'GET /api/cook/settings': { defaultDeadline: null, defaultDeliveryFrom: null, defaultDeliveryTo: null, language: 'uz' },
      'GET /api/cook/bonuses': [],
    })
    renderCook(api, { name: 'menu-new' })
    await user.click(await screen.findByRole('checkbox', { name: 'Plov' }))
    const row = screen.getByRole('checkbox', { name: 'Plov' }).closest('li')!
    const price = within(row).getByLabelText('Narx')
    await user.clear(price)

    expect(within(row).queryByText("30 000 so'm")).not.toBeInTheDocument()
    expect(within(row).getByText('Narx kiritilmagan')).toBeInTheDocument()

    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(writes(calls)).toHaveLength(0)
    expect(price).toHaveAccessibleDescription('Narxni kiriting')
    expect(price).toHaveFocus()
  })

  it('a live menu row: a limit that is no number is not sent as "no limit"', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/menus/5': menu({ status: 'open' }), 'GET /api/cook/dishes': [plov], 'GET /api/cook/sets': [] })
    renderCook(api, { name: 'menu', id: 5 })
    const limit = await screen.findByLabelText('Limit')
    await user.clear(limit)
    await user.type(limit, '5x')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(writes(calls)).toHaveLength(0)
    expect(limit).toHaveAccessibleDescription('Raqam kiriting')
    expect(limit).toHaveFocus()
  })

  it('delivery: an empty fee is not sent as 0', async () => {
    native = true
    const terms: DeliveryTerms = {
      mode: 'fixed', fixedFee: 0, baseFee: 0, perKmFee: 0, maxRadiusKm: null, kitchen: null, freeFromSubtotal: null,
      freeFromPortions: null, freeWithinKm: null, pickup: { enabled: false, text: null, landmark: null, note: null, point: null }, configured: false,
    }
    const { api, calls } = fakeApi({ 'GET /api/cook/delivery': terms })
    renderCook(api, { name: 'delivery' })
    const fee = await screen.findByLabelText("Yetkazish narxi (so'm)")

    tap()

    expect(writes(calls)).toHaveLength(0)
    expect(fee).toHaveAccessibleDescription('Narxni kiriting')
    expect(fee).toHaveFocus()
  })

  it('delivery: a radius and a free-from amount that are no numbers are not dropped silently', async () => {
    const user = userEvent.setup()
    const terms: DeliveryTerms = {
      mode: 'fixed', fixedFee: 8000, baseFee: 0, perKmFee: 0, maxRadiusKm: null, kitchen: null, freeFromSubtotal: 50000,
      freeFromPortions: null, freeWithinKm: null, pickup: { enabled: false, text: null, landmark: null, note: null, point: null }, configured: true,
    }
    const { api, calls } = fakeApi({ 'GET /api/cook/delivery': terms })
    renderCook(api, { name: 'delivery' })
    const free = await screen.findByLabelText("Summadan (so'm)")
    await user.clear(free)
    await user.type(free, 'ko\'p')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(writes(calls)).toHaveLength(0)
    expect(free).toHaveAccessibleDescription('Raqam kiriting')
  })

  const settings = {
    displayName: 'Malika opa', photoUrl: null, district: null, workDays: [1], defaultDeadline: null, defaultDeliveryFrom: null,
    defaultDeliveryTo: null, cardNumber: null, cardHolder: null, language: 'uz', notifyEachOrder: false,
    subscription: { status: 'active', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null }, bot: { username: 'b', status: 'active', hasMainWebApp: true },
  } as CookSettings

  it('settings: no work day and an empty bot name are not sent', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': settings, 'GET /api/cook/delivery': {} })
    renderCook(api, { name: 'settings' })
    await user.click(await screen.findByRole('checkbox', { name: 'Du' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(screen.getByText('Kamida bitta kunni tanlang')).toBeInTheDocument()

    await user.click(screen.getByRole('checkbox', { name: 'Du' }))
    const botName = screen.getByLabelText('Bot nomi')
    await user.clear(botName)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(botName).toHaveAccessibleDescription("To'ldiring")
    expect(writes(calls)).toHaveLength(0)
  })

  it.each([
    ['address', 'Nomi'],
    ['bonus', 'Nomi'],
    ['set', 'Set nomi'],
  ] as const)('%s: MainButton does not send an empty name', async (screenName, label) => {
    native = true
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [plov], 'GET /api/cook/settings': settings })
    renderCook(api, { name: screenName })
    const name = await screen.findByLabelText(label)

    tap()

    expect(writes(calls)).toHaveLength(0)
    expect(name).toHaveAccessibleDescription("To'ldiring")
    expect(name).toHaveFocus()
  })

  it('a set needs a price and at least two portions', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [plov] })
    renderCook(api, { name: 'set' })
    await user.type(await screen.findByLabelText('Set nomi'), 'Tushlik')
    await user.click(screen.getByRole('checkbox', { name: 'Plov' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(writes(calls)).toHaveLength(0)
    expect(screen.getByText('Setda kamida 2 porsiya bo\'lsin')).toBeInTheDocument()
    expect(screen.getByText('Setda kamida 2 porsiya bo\'lsin')).toHaveFocus()
    expect(screen.getByLabelText(/Set narxi/)).toHaveAccessibleDescription('Narxni kiriting')
  })
})
