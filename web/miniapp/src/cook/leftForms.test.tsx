import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import type { Address, DeliveryTerms } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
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
