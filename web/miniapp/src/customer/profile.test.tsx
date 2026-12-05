import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import type { CustomerMe } from '../api/customerTypes.ts'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, groupRef, itPark, me } from '../test/customerFixtures.ts'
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

  it('changes the address only among the group and own addresses', async () => {
    const user = userEvent.setup()
    const bank = { ...itPark, id: 4, name: 'Bank', addressText: null, floor: null, deliveryFee: 7000, isDefault: false }
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, bank],
      'PATCH /api/customer/profile': me({ profile: { id: 9, address: bank, canMessage: true, remindersEnabled: false } }),
    })
    renderCustomer(api, { groupRef })

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Manzilni almashtirish' }))
    await user.click(await screen.findByRole('button', { name: /Bank/ }))

    expect(await screen.findByText('Bank')).toBeInTheDocument()
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 4, group: groupRef })
  })
})
