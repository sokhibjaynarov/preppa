import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import type { CustomerMe } from '../api/customerTypes.ts'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, groupRef, home, itPark, me } from '../test/customerFixtures.ts'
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
    const bank = { ...itPark, id: 4, name: 'Bank', addressText: null, floor: null, deliveryFee: 7000, isDefault: false, hasBonuses: false }
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      [`GET /api/customer/addresses?group=${groupRef}`]: [itPark, bank],
      'PATCH /api/customer/profile': me({ profile: { id: 9, address: bank, canMessage: true, remindersEnabled: false, debtRemindersEnabled: true } }),
    })
    renderCustomer(api, { groupRef })

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Bank: standart qilish' }))

    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 4, group: groupRef })
  })

  it("lists the customer's own addresses: make one the default, edit it, deactivate it", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark, home],
      'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
      'PATCH /api/customer/profile': me({ profile: { id: 9, address: { ...home, isDefault: true }, canMessage: true, remindersEnabled: false, debtRemindersEnabled: true } }),
      'PUT /api/customer/addresses/30': { ...home, landmark: 'Korzinka yonida' },
      'POST /api/customer/addresses/30/deactivate': undefined,
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await screen.findByText('IT Park, 3-qavat')
    const list = screen.getByRole('list', { name: 'Manzillarim' })
    expect(list).toHaveTextContent('IT Park, 3-qavat')
    expect(list).toHaveTextContent('Standart')
    expect(list).toHaveTextContent("Navoiy ko'chasi 12, kirish 2, xonadon 17")

    await user.click(screen.getByRole('button', { name: 'Uy: standart qilish' }))
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ addressId: 30, group: null })

    await user.click(screen.getByRole('button', { name: 'Uy: tahrirlash' }))
    expect(await screen.findByRole('heading', { name: 'Manzilni tahrirlash' })).toBeInTheDocument()
    expect(screen.getByLabelText('Nomi (masalan, Uy yoki Ish)')).toHaveValue('Uy')
    const landmark = screen.getByLabelText("Mo'ljal")
    await user.clear(landmark)
    await user.type(landmark, 'Korzinka yonida')
    await user.click(screen.getByRole('button', { name: 'Manzilni saqlash' }))
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ name: 'Uy', lat: 41.2875, lng: 69.2041, landmark: 'Korzinka yonida' })

    await user.click(await screen.findByRole('button', { name: "Uy: o'chirish" }))
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))
    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/customer/addresses/30/deactivate')).toBe(true)
  })

  it('deleting an address is a small text action; the confirm dialog stays', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark, home],
      'POST /api/customer/addresses/30/deactivate': undefined,
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const remove = await screen.findByRole('button', { name: "Uy: o'chirish" })
    expect(remove).toHaveTextContent(/^O'chirish$/)
    // Not a full-width filled button: a link-like text action.
    expect(remove.className).not.toMatch(/\bw-full\b/)
    expect(remove.className).not.toMatch(/bg-tg-danger/)

    await user.click(remove)
    const dialog = screen.getByRole('group', { name: "Uy: o'chirish" })
    await user.click(within(dialog).getByRole('button', { name: 'Bekor' }))
    expect(calls.some((call) => call.path.endsWith('/deactivate'))).toBe(false)
    await user.click(screen.getByRole('button', { name: "Uy: o'chirish" }))
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))
    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/customer/addresses/30/deactivate')).toBe(true)
  })

  it('hides the weekly debt reminder switch when the cook does not send it', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me({ cook: { ...me().cook, debtRemindersEnabled: false } }),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    expect(await screen.findByLabelText('Qabul tugashidan 15 daqiqa oldin eslatish')).toBeInTheDocument()
    expect(screen.queryByLabelText('Haftalik qarz eslatmasi')).not.toBeInTheDocument()
  })

  it('turns the weekly debt reminder off and on again through the profile', async () => {
    const user = userEvent.setup()
    let current: CustomerMe = me({ cook: { ...me().cook, debtRemindersEnabled: true } })
    const { api, calls } = fakeApi({
      'GET /api/customer/me': () => current,
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'PATCH /api/customer/profile': (body: unknown) => {
        current = { ...current, profile: { ...current.profile!, ...(body as { debtRemindersEnabled: boolean }) } }
        return current
      },
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const debtReminder = await screen.findByLabelText('Haftalik qarz eslatmasi')
    expect(debtReminder).toBeChecked()
    expect(screen.getByText("Qarzingiz bo'lsa, juma kuni oshpazning botidan eslatma keladi.")).toBeInTheDocument()
    // A 44 px touch target: the whole row is the label.
    expect(debtReminder.closest('label')?.className).toMatch(/\bmin-h-11\b/)

    await user.click(debtReminder)
    await waitFor(() => expect(screen.getByLabelText('Haftalik qarz eslatmasi')).not.toBeChecked())
    expect(calls.filter((call) => call.method === 'PATCH').map((call) => call.body)).toEqual([{ debtRemindersEnabled: false }])

    await user.click(screen.getByLabelText('Haftalik qarz eslatmasi'))
    await waitFor(() => expect(screen.getByLabelText('Haftalik qarz eslatmasi')).toBeChecked())
    expect(calls.filter((call) => call.method === 'PATCH').map((call) => call.body)).toEqual([{ debtRemindersEnabled: false }, { debtRemindersEnabled: true }])
  })

  it('shows the weekly debt reminder switch in Russian under "Профиль", the tab the reminder text names', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me({ cook: { ...me().cook, debtRemindersEnabled: true }, user: { firstName: 'Aziz', phone: null, language: 'ru' } }),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Профиль' }))
    expect(await screen.findByLabelText('Еженедельное напоминание о долге')).toBeChecked()
  })

  it('adds a new address from the profile', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: "Yangi manzil qo'shish" }))

    expect(await screen.findByRole('heading', { name: 'Yangi manzil' })).toBeInTheDocument()
  })
})
