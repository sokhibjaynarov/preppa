import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import type { CustomerMe, CustomerOffice } from '../api/customerTypes.ts'
import { customerMenu, groupRef, itOffice, me } from '../test/customerFixtures.ts'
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

const officeB: CustomerOffice = { id: 4, name: 'Bank', address: null, floorNote: null, deliveryFee: 7000 }

/** A newcomer whose phone the bot verifies once Telegram shares the contact (after a few polls). */
function server(offices: CustomerOffice[] | null) {
  const state = { verified: false, created: false, office: null as CustomerOffice | null, canMessage: false }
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
      profile: state.created ? { id: 9, office: state.office, canMessage: state.canMessage, remindersEnabled: false } : null,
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
      state.office = [...(offices ?? [])].find((office) => office.id === (body as { officeId: number }).officeId) ?? null
      return current()
    },
    'POST /api/customer/write-access': () => {
      state.canMessage = true
      return undefined
    },
    'POST /api/customer/office-request': () => ({}),
  }
  if (offices) routes[`GET /api/customer/offices?group=${groupRef}`] = offices
  return { ...fakeApi(routes), state }
}

async function startOrder(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: "Plov: bittaga ko'paytirish" }))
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

  it('phone (pending first, then Telegram), profile after verification, the single group office, write access, then the cart', async () => {
    const user = userEvent.setup()
    const { api, calls, state } = server([itOffice])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)

    expect(await screen.findByRole('heading', { name: 'Savat' }, { timeout: 3000 })).toBeInTheDocument()
    expect(telegram.log).toEqual(['pending', 'requestPhoneAccess', 'requestWriteAccess'])
    expect(calls.filter((call) => call.path === '/api/customer/me').length).toBeGreaterThan(2) // polled until verified
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ officeId: 3, group: groupRef })
    expect(calls.some((call) => call.path === '/api/customer/write-access')).toBe(true)
    expect(screen.queryByRole('heading', { name: 'Ofisingizni tanlang' })).not.toBeInTheDocument() // single office: no question
    expect(state.office).toEqual(itOffice)
    expect(screen.getByText('IT ofis, 3-qavat')).toBeInTheDocument()
  })

  it('lists only the group offices when there are several', async () => {
    const user = userEvent.setup()
    const { api, calls } = server([itOffice, officeB])
    renderCustomer(api, { menuId: 5, groupRef })

    await startOrder(user)
    await user.click(await screen.findByRole('button', { name: /Bank/ }, { timeout: 3000 }))

    expect(await screen.findByRole('heading', { name: 'Savat' })).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ officeId: 4, group: groupRef })
  })

  it('without a group shows no office list, only the "Mening ofisim yo\'q" request', async () => {
    const user = userEvent.setup()
    const { api, calls } = server(null)
    renderCustomer(api, { menuId: 5, groupRef: null })

    await startOrder(user)
    await user.type(await screen.findByLabelText('Ofis nomi va manzili', {}, { timeout: 3000 }), 'Bank, 2-qavat')
    await user.click(screen.getByRole('button', { name: "So'rov yuborish" }))

    expect(await screen.findByText(/So'rov yuborildi/)).toBeInTheDocument()
    expect(calls.some((call) => call.path.startsWith('/api/customer/offices'))).toBe(false)
    expect(calls.find((call) => call.path === '/api/customer/office-request')?.body).toEqual({ comment: 'Bank, 2-qavat', group: null })
    expect(screen.queryByRole('heading', { name: 'Savat' })).not.toBeInTheDocument()
  })

  it('does not ask for the phone again once verified, and skips write access when the bot may already write', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me({ profile: { id: 9, office: null, canMessage: true, remindersEnabled: false } }),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/offices?group=${groupRef}`]: [itOffice, officeB],
    })
    renderCustomer(api, { menuId: 5, groupRef })

    await user.click(await screen.findByRole('button', { name: "Plov: bittaga ko'paytirish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))

    expect(await screen.findByRole('heading', { name: 'Ofisingizni tanlang' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Telefon raqamni yuborish' })).not.toBeInTheDocument()
    expect(telegram.log).toEqual([])
  })
})
