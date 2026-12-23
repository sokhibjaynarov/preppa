import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Address, DeliveryTerms } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import { peekDraft, saveDraft } from '../ui/formDraft.ts'
import { cookLaunchRoutes } from './launch.ts'

// Without a map the point goes through the bot's chat, and Telegram may close the Mini App when it opens.
vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => false }))
vi.mock('@tma.js/sdk-react', () => {
  const outside = () => {
    throw new Error('outside Telegram')
  }
  const feature = new Proxy({}, { get: () => outside })
  return {
    init: outside, retrieveRawInitData: () => undefined, retrieveLaunchParams: outside,
    backButton: feature, mainButton: feature, miniApp: feature, themeParams: feature,
    requestWriteAccess: async () => 'allowed',
    openTelegramLink: vi.fn(),
  }
})

afterEach(() => {
  window.sessionStorage.clear()
  window.localStorage.clear()
  setLanguage(null)
})

const address = { id: 3, name: 'IT Park', lat: 41.3, lng: 69.2, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null, contactName: null, contactPhone: null, active: true } as Address

describe('a save that finishes after the cook has left the form', () => {
  it('says it was saved and moves no screen', async () => {
    const user = userEvent.setup()
    let release: () => void = () => {}
    const pending = new Promise((resolve) => (release = () => resolve(address)))
    const { api } = fakeApi({
      'GET /api/cook/addresses': [address],
      'GET /api/cook/addresses/3': address,
      'GET /api/cook/settings': { bot: null },
      'GET /api/cook/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
      'PUT /api/cook/addresses/3': () => pending,
    })
    renderCook(api, [{ name: 'more' }, { name: 'addresses' }, { name: 'address', id: 3 }])
    await user.click(await screen.findByRole('button', { name: 'Saqlash' }))
    await user.click(screen.getByRole('button', { name: 'Orqaga' }))
    await act(async () => release())

    expect(await screen.findByText('Manzil saqlandi')).toBeInTheDocument()
    expect(screen.getByRole('heading', { level: 1, name: 'Manzillar' })).toBeInTheDocument()
  })
})

const terms: DeliveryTerms = {
  mode: 'distance', fixedFee: 0, baseFee: 10000, perKmFee: 2000, maxRadiusKm: 7, kitchen: null, freeFromSubtotal: null,
  freeFromPortions: null, freeWithinKm: null, pickup: { enabled: false, text: null, landmark: null, note: null, point: null }, configured: true,
}

describe('the delivery form keeps what was typed while the bot chat is open', () => {
  it('comes back with the typed values when the Mini App opens again', async () => {
    const user = userEvent.setup()
    const routes = {
      'GET /api/cook/delivery': terms,
      'GET /api/cook/settings': { bot: { username: 'malika_bot' } },
      'GET /api/cook/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
      'POST /api/cook/location-request': { status: 'pending', expiresAt: null, lat: null, lng: null },
    }
    const first = renderCook(fakeApi(routes).api, { name: 'delivery' })
    const base = await screen.findByLabelText("Boshlang'ich narx (so'm)")
    await user.clear(base)
    await user.type(base, '12 000')
    await user.click(screen.getByRole('checkbox', { name: "Mijoz o'zi kelib olib ketishi mumkin" }))
    await user.type(screen.getByLabelText('Olib ketish manzili'), 'Amir Temur 12')
    await user.click(screen.getByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))
    first.unmount()

    // The bot's "Mini App'ga qaytish" button opens the app again, where the point is already waiting.
    const stack = cookLaunchRoutes('location')
    expect(stack).toEqual([{ name: 'settings' }, { name: 'delivery' }])
    const reopened = fakeApi({
      ...routes,
      'GET /api/cook/location-request': { status: 'received', expiresAt: '2099-01-01T00:00:00Z', lat: 41.31, lng: 69.28 },
      'PUT /api/cook/delivery': terms,
    })
    renderCook(reopened.api, stack)

    expect(await screen.findByLabelText("Boshlang'ich narx (so'm)")).toHaveValue('12 000')
    expect(screen.getByLabelText('Olib ketish manzili')).toHaveValue('Amir Temur 12')
    await screen.findByText('Joylashuv olindi ✓')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    const sent = reopened.calls.find((call) => call.method === 'PUT')?.body
    expect(sent).toMatchObject({ baseFee: 12000, kitchen: { lat: 41.31, lng: 69.28 } })
    // Once saved it is not brought back again.
    expect(cookLaunchRoutes('location')).not.toContainEqual({ name: 'delivery' })
  })
})

// The app starts in Telegram's language and draws every screen a second time when the settings bring the cook's own one.
it.each<{ role: 'delivery' | 'cook'; typed: Record<string, string>; before: string; after: Record<string, string> }>([
  {
    role: 'delivery',
    typed: { form: JSON.stringify({ baseFee: '12 000', pickupOn: true, pickupText: 'Amir Temur 12' }) },
    before: "Boshlang'ich narx (so'm)",
    after: { 'Базовая цена (сум)': '12 000', 'Адрес самовывоза': 'Amir Temur 12' },
  },
  {
    role: 'cook',
    typed: { name: 'Bank', addressText: 'Navoiy 30' },
    before: 'Nomi',
    after: { 'Название': 'Bank', 'Адрес (улица, дом)': 'Navoiy 30' },
  },
])('what was typed ($role) is still there once the cook\'s own language is known, and goes when the form is left', async ({ role, typed, before, after }) => {
  const user = userEvent.setup()
  saveDraft(role, null, typed)
  let answer: (settings: object) => void = () => {}
  const { api } = fakeApi({
    'GET /api/cook/addresses': [],
    'GET /api/cook/delivery': terms,
    'GET /api/cook/settings': () => new Promise((resolve) => (answer = resolve)),
    'GET /api/cook/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
  })
  renderCook(api, cookLaunchRoutes('location'))
  await screen.findByLabelText(before)

  await act(async () => answer({ bot: { username: 'malika_bot' }, language: 'ru' }))

  for (const [label, value] of Object.entries(after)) expect(await screen.findByLabelText(label)).toHaveValue(value)
  await user.click(screen.getByRole('button', { name: 'Назад' }))
  expect(peekDraft(role)).toBeNull()
})
