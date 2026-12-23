import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerMe } from '../api/customerTypes.ts'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, groupRef, home, itPark, me, menuDays } from '../test/customerFixtures.ts'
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

  it('switches to English when the customer picks it, with each language named in its own language', async () => {
    const user = userEvent.setup()
    let current: CustomerMe = me()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': () => current,
      'GET /api/customer/menus/5': customerMenu(),
      'PATCH /api/customer/profile': (body: unknown) => {
        current = me({ user: { ...current.user, language: (body as { language: 'en' }).language } })
        return current
      },
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const picker = await screen.findByLabelText('Til')
    expect(within(picker).getAllByRole('option').map((option) => option.textContent)).toEqual(["O'zbekcha", 'Русский', 'English'])
    await user.selectOptions(picker, 'en')

    expect(await screen.findByRole('heading', { name: 'Profile' })).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'My orders' })).toBeInTheDocument()
    expect(screen.getByLabelText('Language')).toHaveValue('en')
    expect(document.documentElement.lang).toBe('en')
    expect(calls.find((call) => call.method === 'PATCH')?.body).toEqual({ language: 'en' })
  })

  it('opens in the language saved on the server', async () => {
    const { api } = fakeApi({
      'GET /api/customer/me': me({ user: { firstName: 'Aziz', phone: null, language: 'ru' } }),
      'GET /api/customer/menus/available': menuDays(),
      'GET /api/customer/menus/5': customerMenu(),
    })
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
      'PATCH /api/customer/profile': me({ profile: { id: 9, address: bank, canMessage: true, remindersEnabled: false } }),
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
      'PATCH /api/customer/profile': me({ profile: { id: 9, address: { ...home, isDefault: true }, canMessage: true, remindersEnabled: false } }),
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

  it.each([
    ['made the default', ['Uy: standart qilish'], 'PATCH /api/customer/profile'],
    ['taken off', ["Uy: o'chirish", "Ha, o'chirish"], 'POST /api/customer/addresses/30/deactivate'],
  ])('an address %s by a try whose answer was lost: the list shows it, and nothing asks to try once more', async (_, buttons, request) => {
    const user = userEvent.setup()
    let addresses = [itPark, home]
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': () => addresses,
      [request]: () => {
        addresses = request.startsWith('PATCH') ? addresses.map((address) => ({ ...address, isDefault: address.id === home.id })) : [itPark]
        throw new NetworkError()
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const asked = async () => (await screen.findByRole('list', { name: 'Manzillarim' })) && calls.filter((call) => call.path === '/api/customer/me').length
    const before = await asked()
    for (const name of buttons) await user.click(await screen.findByRole('button', { name }))

    await waitFor(() => expect(screen.queryByRole('button', { name: buttons[0]! })).not.toBeInTheDocument())
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
    // The cart takes the default from the profile.
    await waitFor(async () => expect(await asked()).toBeGreaterThan(before))
  })

  it('two buttons of the address list, one place for the error: it is about the one pressed last', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark, home],
      'PATCH /api/customer/profile': () => { throw new ApiError(404, { code: 'address_not_found' }) },
      'POST /api/customer/addresses/30/deactivate': () => { throw new NetworkError() },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Uy: standart qilish' }))
    expect(await screen.findByRole('alert')).toHaveTextContent('Bu manzil topilmadi')

    await user.click(screen.getByRole('button', { name: "Uy: o'chirish" }))
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))
    await waitFor(() => expect(screen.getByRole('alert')).toHaveTextContent("Server bilan aloqa yo'q"))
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
    await user.click(within(dialog).getByRole('button', { name: "Yo'q" }))
    expect(calls.some((call) => call.path.endsWith('/deactivate'))).toBe(false)
    await user.click(screen.getByRole('button', { name: "Uy: o'chirish" }))
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))
    expect(calls.some((call) => call.method === 'POST' && call.path === '/api/customer/addresses/30/deactivate')).toBe(true)
  })

  it.each([
    ['"O\'chirish": it is gone, as was asked', "Uy: o'chirish", null],
    ['"Standart qilish": the words say why, and the list is the new one', "Uy: standart qilish", 'Bu manzil topilmadi. Manzilni qaytadan tanlang'],
  ])('an address taken off on another device, %s', async (_, button, words) => {
    const user = userEvent.setup()
    let list = [itPark, home]
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': () => list,
      'POST /api/customer/addresses/30/deactivate': () => {
        throw new ApiError(404, {})
      },
      'PATCH /api/customer/profile': () => {
        throw new ApiError(404, { code: 'address_not_found' })
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const press = await screen.findByRole('button', { name: button })
    list = [itPark]
    await user.click(press)
    if (!words) await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))

    await waitFor(() => expect(within(screen.getByRole('list', { name: 'Manzillarim' })).queryByText(/^Uy/)).not.toBeInTheDocument())
    if (words) expect(await screen.findByRole('alert')).toHaveTextContent(words)
    else expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('a save that fails does not stand next to the "Saqlandi" of the one before it', async () => {
    const user = userEvent.setup()
    let down = false
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'PATCH /api/customer/profile': (body: unknown) => {
        if (down) throw new ApiError(500, {})
        return me({ profile: { ...me().profile!, ...(body as object) } })
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const reminders = await screen.findByLabelText('Qabul tugashidan 15 daqiqa oldin eslatish')
    await user.click(reminders)
    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()

    down = true
    await user.click(reminders)
    expect(await screen.findByRole('alert')).toHaveTextContent("Xatolik yuz berdi. Qaytadan urinib ko'ring.")
    const page = screen.getByRole('main')
    expect(within(page).queryByText('Saqlandi')).not.toBeInTheDocument()
  })

  it('a name typed but not saved is still there after the language is changed', async () => {
    const user = userEvent.setup()
    let current = me()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': () => current,
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'PATCH /api/customer/profile': (body: unknown) => {
        current = me({ user: { ...current.user, ...(body as object) } })
        return current
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const name = await screen.findByLabelText('Ism')
    await user.clear(name)
    await user.type(name, 'Azizbek')
    await user.selectOptions(screen.getByLabelText('Til'), 'ru')

    expect(await screen.findByRole('heading', { name: 'Профиль' })).toBeInTheDocument()
    expect(screen.getByLabelText('Имя')).toHaveValue('Azizbek')
    expect(calls.filter((call) => call.method === 'PATCH').map((call) => call.body)).toEqual([{ language: 'ru' }])
    await user.click(screen.getByRole('button', { name: 'Сохранить' }))
    expect(calls.filter((call) => call.method === 'PATCH').at(-1)?.body).toEqual({ firstName: 'Azizbek' })

    // Another screen, and back: the saved name, nothing half typed.
    await user.click(screen.getByRole('button', { name: 'Мои заказы' }))
    await user.click(screen.getByRole('button', { name: 'Профиль' }))
    expect(await screen.findByLabelText('Имя')).toHaveValue('Azizbek')
    expect(screen.queryByRole('button', { name: 'Сохранить' })).not.toBeInTheDocument()
  })

  it.each([
    ['saved', { name: 'Имя', save: 'Сохранить', edit: 'Uy: изменить', saveAddress: 'Сохранить адрес' }],
    ['refused', { name: 'Ism', save: 'Saqlash', edit: 'Uy: tahrirlash', saveAddress: 'Manzilni saqlash' }],
  ] as const)('a name saved after the language was %s is not taken back by what was typed before it', async (language, words) => {
    const user = userEvent.setup()
    let current = me()
    const { api } = fakeApi({
      'GET /api/customer/me': () => current,
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark, home],
      'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
      'PUT /api/customer/addresses/30': home,
      'PATCH /api/customer/profile': (body: unknown) => {
        if (language === 'refused' && (body as { language?: string }).language) throw new ApiError(500, {})
        current = me({ user: { ...current.user, ...(body as object) } })
        return current
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const name = await screen.findByLabelText('Ism')
    await user.clear(name)
    await user.type(name, 'Azizbe')
    await user.selectOptions(screen.getByLabelText('Til'), 'ru')
    if (language === 'refused') await screen.findByRole('alert')
    await user.type(await screen.findByLabelText(words.name), 'k')
    await user.click(screen.getByRole('button', { name: words.save }))
    await waitFor(() => expect(screen.queryByRole('button', { name: words.save })).not.toBeInTheDocument())

    // Into an address and back: the profile is drawn from its route again.
    await user.click(await screen.findByRole('button', { name: words.edit }))
    await user.click(await screen.findByRole('button', { name: words.saveAddress }))
    expect(await screen.findByLabelText(words.name)).toHaveValue('Azizbek')
    expect(screen.queryByRole('button', { name: words.save })).not.toBeInTheDocument()
  })

  it('an empty name is refused in words, and so is one the server refuses', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
      'PATCH /api/customer/profile': () => {
        throw new ApiError(400, { errors: { firstName: ['1–64 characters.'] } })
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    const name = await screen.findByLabelText('Ism')
    expect(name).toHaveAttribute('maxlength', '64')
    await user.clear(name)
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(name).toHaveAccessibleDescription("To'ldiring")
    expect(name).toHaveFocus()
    expect(calls.some((call) => call.method === 'PATCH')).toBe(false)

    await user.type(name, 'Azizbek')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    await waitFor(() => expect(name).toHaveAccessibleDescription("1 dan 64 belgigacha bo'lsin"))
    expect(name).toHaveFocus()
  })

  it('has no weekly debt reminder switch (owner, 2026-12-07: no credit)', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      'GET /api/customer/me': me(),
      'GET /api/customer/menus/5': customerMenu(),
      'GET /api/customer/addresses': [itPark],
    })
    renderCustomer(api)

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    expect(await screen.findByLabelText('Qabul tugashidan 15 daqiqa oldin eslatish')).toBeInTheDocument()
    expect(screen.getAllByRole('checkbox')).toHaveLength(1)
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
