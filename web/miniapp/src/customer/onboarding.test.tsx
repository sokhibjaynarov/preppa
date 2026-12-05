import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { CustomerMe, CustomerAddress } from '../api/customerTypes.ts'
import { customerMenu, groupRef, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { timing } from './queries.ts'

// Inside Telegram for the two permission requests; every other SDK feature is "outside Telegram".
const telegram = vi.hoisted(() => ({
  log: [] as string[],
  onPhone: () => {},
  writeAccess: 'allowed' as string,
}))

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
    requestPhoneAccess: async () => {
      telegram.log.push('requestPhoneAccess')
      telegram.onPhone()
      return 'sent'
    },
    requestWriteAccess: async () => {
      telegram.log.push('requestWriteAccess')
      return telegram.writeAccess
    },
  }
})

const bank: CustomerAddress = { ...itPark, id: 4, name: 'Bank', addressText: null, floor: null, deliveryFee: 7000, isDefault: false }

/** A newcomer whose phone the bot verifies once Telegram shares the contact (after a few polls). */
function server(addresses: CustomerAddress[] | null) {
  const state = { verified: false, created: false, address: null as CustomerAddress | null, canMessage: false }
  telegram.onPhone = () => {
    // The webhook verifies a moment later: the app must poll /me to notice.
    setTimeout(() => {
      state.verified = true
    }, 30)
  }
  const current = (): CustomerMe =>
    me({
      user: { firstName: 'Aziz', phone: state.verified ? '+998901234567' : null, language: 'uz' },
      phoneVerified: state.verified,
      profile: state.created ? { id: 9, address: state.address, canMessage: state.canMessage, remindersEnabled: false } : null,
    })

  const routes: Record<string, unknown> = {
    'GET /api/customer/me': () => current(),
    'GET /api/customer/menus/5': customerMenu(),
    'POST /api/customer/phone': () => {
      telegram.log.push('pending')
      return { status: 'pending', expiresAt: '2099-01-01T00:00:00Z' }
    },
    'POST /api/customer/profile': () => {
      if (!state.verified) throw new Error('profile before verification')
      state.created = true
      return current().profile
    },
    'PATCH /api/customer/profile': (body: unknown) => {
      state.address = [...(addresses ?? [])].find((address) => address.id === (body as { addressId: number }).addressId) ?? null
      return current()
    },
    'POST /api/customer/write-access': () => {
      state.canMessage = true
      return undefined
    },
  }
  if (addresses) routes[`GET /api/customer/addresses?group=${groupRef}`] = addresses
  return { ...fakeApi(routes), state }
}

async function startOrder(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
  await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
  await user.click(await screen.findByRole('button', { name: 'Telefon raqamni yuborish' }))
}

describe('customer onboarding', () => {
  const saved = { ...timing }
  beforeEach(() => {
    telegram.log = []
    telegram.writeAccess = 'allowed'
    timing.phonePollMs = 20
  })
  afterEach(() => Object.assign(timing, saved))

  it('phone (pending first, then Telegram), profile after verification, the single group address, write access, then the cart', async () => {
    const user = userEvent.setup()
    const { api, calls, state } = server([itPark])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)

    expect(await screen.findByRole('heading', { name: 'Savat' }, { timeout: 3000 })).toBeInTheDocument()
    expect(telegram.log).toEqual(['pending', 'requestPhoneAccess', 'requestWriteAccess'])
    expect(calls.filter((call) => call.path === '/api/customer/me').length).toBeGreaterThan(2) // polled until verified
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 3, group: groupRef })
    expect(calls.some((call) => call.path === '/api/customer/write-access')).toBe(true)
    expect(screen.queryByRole('heading', { name: 'Manzilingizni tanlang' })).not.toBeInTheDocument() // single address: no question
    expect(state.address).toEqual(itPark)
    expect(screen.getByText('IT Park, 3-qavat')).toBeInTheDocument()
  })

  it('lists only the group addresses when there are several', async () => {
    const user = userEvent.setup()
    const { api, calls } = server([itPark, bank])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)
    await user.click(await screen.findByRole('button', { name: /Bank/ }, { timeout: 3000 }))

    expect(await screen.findByRole('heading', { name: 'Savat' })).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 4, group: groupRef })
  })

  it('does not ask for the phone again once verified, and skips write access when the bot may already write', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me({ profile: { id: 9, address: null, canMessage: true, remindersEnabled: false } }),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, bank],
    })
    renderCustomer(api, { menuId: 5, groupRef })

    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))

    expect(await screen.findByRole('heading', { name: 'Manzilingizni tanlang' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Telefon raqamni yuborish' })).not.toBeInTheDocument()
    expect(telegram.log).toEqual([])
  })
})
