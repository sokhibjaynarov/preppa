import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import type { CustomerMe } from '../api/customerTypes.ts'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, groupRef, itOffice, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

describe('customer profile', () => {
  afterEach(() => setLanguage(null))

  it('switches the language at once and saves it', async () => {
    const user = userEvent.setup()
    let current: CustomerMe = me()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': () => current,
      'GET /api/customer/menus/5': customerMenu(),
      'PATCH /api/customer/profile': (body: unknown) => {
        current = me({ user: { ...current.user, language: (body as { language: 'uz' | 'ru' }).language } })
        return current
      },
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.selectOptions(await screen.findByLabelText('Til'), 'ru')

    expect(await screen.findByRole('heading', { name: 'Профиль' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Мои заказы' })).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ language: 'ru' })
  })

  it('opens in the language saved on the server', async () => {
    const { api } = fakeApi({ 'GET /api/customer/me': me({ user: { firstName: 'Aziz', phone: null, language: 'ru' } }), 'GET /api/customer/menus/5': customerMenu() })
    renderCustomer(api)

    expect(await screen.findByRole('heading', { name: 'Меню на сегодня' })).toBeInTheDocument()
  })

  it('changes the office only among the group offices', async () => {
    const user = userEvent.setup()
    const bank = { id: 4, name: 'Bank', address: null, floorNote: null, deliveryFee: 7000 }
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/offices?group=${groupRef}`]: [itOffice, bank],
      'PATCH /api/customer/profile': me({ profile: { id: 9, office: bank, canMessage: true, remindersEnabled: false } }),
    })
    renderCustomer(api, { groupRef })

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Ofisni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /Bank/ }))

    expect(await screen.findByText('Bank')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ officeId: 4, group: groupRef })
  })

  it('without a group offers no office list, only the request', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/customer/me': me(), 'GET /api/customer/menus/5': customerMenu() })
    renderCustomer(api, { groupRef: null })

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Ofisni almashtirish' }))

    expect(await screen.findByRole('button', { name: "So'rov yuborish" })).toBeInTheDocument()
    expect(calls.some((call) => call.path.startsWith('/api/customer/offices'))).toBe(false)
  })
})
