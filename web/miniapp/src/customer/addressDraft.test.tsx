import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { CustomerMe } from '../api/customerTypes.ts'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { peekDraft, saveDraft } from '../ui/formDraft.ts'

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
    mainButton: feature,
    miniApp: feature,
    themeParams: feature,
    requestWriteAccess: async () => 'allowed',
    locationManager: { isSupported: () => false },
    openTelegramLink: (url: string) => telegram.links.push(url),
  }
})
vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => false }))

const none = { status: 'none', expiresAt: null, lat: null, lng: null }

describe('the customer address form keeps its typing across the bot chat (map fallback)', () => {
  beforeEach(() => {
    window.sessionStorage.clear()
    window.localStorage.clear()
    telegram.links.length = 0
  })
  afterEach(() => setLanguage(null))

  it('restores name, text, entrance, floor, apartment, landmark and note when the app opens again (p=location)', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me({ profile: { id: 9, address: null, canMessage: true, remindersEnabled: false } }),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [],
      'GET /api/customer/location-request': none,
      'POST /api/customer/location-request': { status: 'pending', expiresAt: null, lat: null, lng: null },
    })

    const first = renderCustomer(api, { page: 'location' })
    await user.type(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)'), 'Ish')
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), 'Navoiy 30')
    await user.type(screen.getByLabelText('Podyezd'), '2')
    await user.type(screen.getByLabelText('Qavat'), '7')
    await user.type(screen.getByLabelText('Xonadon'), '704')
    await user.type(screen.getByLabelText("Mo'ljal"), 'Bank yonida')
    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))
    expect(telegram.links).toEqual(['https://t.me/malika_bot'])
    first.unmount() // Telegram closed the Mini App; the bot's button opens it again at ?p=location

    renderCustomer(api, { page: 'location' })
    expect(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)')).toHaveValue('Ish')
    expect(screen.getByLabelText("Manzil (ko'cha, uy)")).toHaveValue('Navoiy 30')
    expect(screen.getByLabelText('Podyezd')).toHaveValue('2')
    expect(screen.getByLabelText('Qavat')).toHaveValue('7')
    expect(screen.getByLabelText('Xonadon')).toHaveValue('704')
    expect(screen.getByLabelText("Mo'ljal")).toHaveValue('Bank yonida')
  })

  it("is still there once the customer's own language is known, and goes when the form is left", async () => {
    saveDraft('customer', null, { name: 'Ish', addressText: 'Navoiy 30', landmark: 'Bank yonida' })
    let answer: (known: CustomerMe) => void = () => {}
    const { api } = fakeApi({
      'GET /api/customer/me': () => new Promise<CustomerMe>((resolve) => (answer = resolve)),
      'GET /api/customer/addresses': [],
      'GET /api/customer/location-request': none,
    })
    const view = renderCustomer(api, { page: 'location' })
    expect(await screen.findByLabelText('Nomi (masalan, Uy yoki Ish)')).toHaveValue('Ish')

    await act(async () => answer(me({ user: { firstName: 'Aziz', phone: '+998901234567', language: 'ru' } })))

    expect(await screen.findByLabelText('Название (например, Дом или Работа)')).toHaveValue('Ish')
    expect(screen.getByLabelText('Ориентир')).toHaveValue('Bank yonida')
    view.unmount()
    expect(peekDraft('customer')).toBeNull()
  })
})
