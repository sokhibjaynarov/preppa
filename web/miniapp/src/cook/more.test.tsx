import { screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import type { CookSettings, Group, Address } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const itPark: Address = {
  id: 3, name: 'IT Park', addressText: null, lat: 41.3385, lng: 69.3342, entrance: null, floor: null, apartment: null, landmark: null, note: null, contactName: null, contactPhone: null, active: true,
}

const group: Group = {
  id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'member', linked: true,
  linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [],
}

const settings: CookSettings = {
  displayName: 'Malika opa', photoUrl: null, district: 'Chilonzor', workDays: [1, 2, 3, 4, 5],
  defaultDeadline: '11:00:00', defaultDeliveryFrom: null, defaultDeliveryTo: null, cardNumber: null, cardHolder: null,
  language: 'uz', notifyEachOrder: false,
  subscription: { status: 'trial', trialEndsAt: '2026-12-31T00:00:00Z', planName: null, monthlyPrice: null, perOrderPrice: null },
  bot: { username: 'malika_bot', status: 'active', hasMainWebApp: false },
}

describe("More (Ko'proq)", () => {
  afterEach(() => setLanguage(null))

  it('opens addresses; no bonus rules any more', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/addresses': [itPark] })

    renderCook(api, { name: 'more' })
    await user.click(await screen.findByRole('button', { name: 'Manzillar' }))

    expect(await screen.findByText('IT Park')).toBeInTheDocument()
  })

  it("shows the trial's end as Tashkent's day", async () => {
    const late = { ...settings, subscription: { ...settings.subscription, trialEndsAt: '2026-12-30T20:00:00Z' } }
    renderCook(fakeApi({ 'GET /api/cook/settings': late, 'GET /api/cook/groups': [] }).api, { name: 'settings' })

    expect(await screen.findByText(/31\.12\.2026/)).toBeInTheDocument()
  })

  it('lists no "Bonus qoidalari"', async () => {
    renderCook(fakeApi({}).api, { name: 'more' })
    expect(await screen.findByRole('button', { name: 'Manzillar' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: /Bonus/ })).not.toBeInTheDocument()
  })

  it('adds an address without a fee of its own (step 19)', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/addresses': [], 'POST /api/cook/addresses': itPark })

    renderCook(api, { name: 'address' })
    await user.type(await screen.findByLabelText('Nomi'), 'IT Park')
    await user.type(screen.getByLabelText("Manzil (ko'cha, uy)"), "Mirzo Ulug'bek")
    expect(screen.queryByLabelText("Yetkazish narxi (so'm)")).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ name: 'IT Park', addressText: "Mirzo Ulug'bek" })
    expect(calls.find((call) => call.method === 'POST')?.body).not.toHaveProperty('deliveryFee')
  })

  it("sets a group's post language and linked addresses", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/groups': [group],
      'GET /api/cook/addresses': [itPark],
      'GET /api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_abc' },
      'PUT /api/cook/groups/7': { ...group, language: 'ru', addressIds: [3] },
    })

    renderCook(api, { name: 'group', id: 7 })
    await user.selectOptions(await screen.findByLabelText('Post tili'), 'ru')
    await user.click(screen.getByRole('checkbox', { name: 'IT Park' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({ language: 'ru', addressIds: [3] })
  })

  it('shows the group link for adding the bot to a group', async () => {
    const { api } = fakeApi({
      'GET /api/cook/groups': [group],
      'GET /api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_abc' },
    })

    renderCook(api, { name: 'groups' })

    expect(await screen.findByRole('link', { name: "Botni guruhga qo'shish" })).toHaveAttribute('href', 'https://t.me/malika_bot?startgroup=g_abc')
    expect(await screen.findByRole('button', { name: 'IT Park tushlik' })).toBeInTheDocument()
  })

  it('saves settings', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': settings, 'PUT /api/cook/settings': settings })

    renderCook(api, { name: 'settings' })
    await user.click(await screen.findByRole('checkbox', { name: 'Sh' }))
    await user.type(screen.getByLabelText('Karta raqami'), '8600 1234 5678 9012')
    await user.type(screen.getByLabelText('Karta egasi'), 'Malika Karimova')
    await user.type(screen.getByLabelText('Bank (ixtiyoriy)'), 'Kapitalbank')
    await user.click(screen.getByRole('checkbox', { name: 'Har bir yangi buyurtma haqida xabar' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      workDays: [1, 2, 3, 4, 5, 6],
      defaultDeadline: '11:00',
      defaultDeliveryFrom: null,
      defaultDeliveryTo: null,
      cardNumber: '8600123456789012',
      cardHolder: 'Malika Karimova',
      cardBank: 'Kapitalbank',
      language: 'uz',
      notifyEachOrder: true,
    })
    expect(screen.getByText('Sinov davri')).toBeInTheDocument()
  })

  it('lists the three languages, each in its own language, and the panel follows the saved one', async () => {
    const user = userEvent.setup()
    let current: CookSettings = settings
    const { api, calls } = fakeApi({
      'GET /api/cook/settings': () => current,
      'PUT /api/cook/settings': (body: unknown) => {
        current = { ...current, language: (body as { language: 'en' }).language }
        return current
      },
    })

    renderCook(api, { name: 'settings' })
    const picker = await screen.findByLabelText('Til')
    expect(within(picker).getAllByRole('option').map((option) => option.textContent)).toEqual(["O'zbekcha", 'Русский', 'English'])
    await user.selectOptions(picker, 'en')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ language: 'en' })
    expect(await screen.findByLabelText('Language')).toHaveValue('en')
    expect(screen.getByText('Trial')).toBeInTheDocument()
    expect(document.documentElement.lang).toBe('en')
  })

  it('an ownerless cook (admin acting as it before the handover) has no language field; the save keeps working', async () => {
    const user = userEvent.setup()
    const ownerless: CookSettings = { ...settings, hasOwner: false, bot: null }
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': ownerless, 'PUT /api/cook/settings': ownerless })

    renderCook(api, { name: 'settings' })
    await screen.findByLabelText('Karta raqami')
    expect(screen.queryByLabelText('Til')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ language: 'uz' })
  })

  it('a card number with a typo or too few digits is not saved', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': settings, 'PUT /api/cook/settings': settings })

    renderCook(api, { name: 'settings' })
    const field = await screen.findByLabelText('Karta raqami')
    await user.type(field, '8600 1234')
    expect(screen.queryByText('Karta raqami 16 ta raqamdan iborat')).not.toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(screen.getByText('Karta raqami 16 ta raqamdan iborat')).toBeInTheDocument()
    await user.type(field, '5678 9013')
    expect(screen.getByText("Karta raqami noto'g'ri: tekshirib qayta kiriting")).toBeInTheDocument()
    expect(field).toHaveAttribute('aria-invalid', 'true')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)

    await user.type(field, '{Backspace}2')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ cardNumber: '8600123456789012', cardBank: null })
  })

  it('a stored card is shown grouped and saved again as it is, even one saved before the check', async () => {
    const user = userEvent.setup()
    const stored = { ...settings, cardNumber: '8600000000000008', cardHolder: 'Malika', cardBank: 'Humo' }
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': stored, 'PUT /api/cook/settings': stored })

    renderCook(api, { name: 'settings' })
    expect(await screen.findByLabelText('Karta raqami')).toHaveValue('8600 0000 0000 0008')
    expect(screen.getByLabelText('Bank (ixtiyoriy)')).toHaveValue('Humo')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(calls.find((call) => call.method === 'PUT')?.body).toMatchObject({ cardNumber: '8600000000000008', cardHolder: 'Malika', cardBank: 'Humo' })
  })

  it('has no delivery fee field: a "Yetkazish shartlari" row opens the terms (step 19)', async () => {
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': settings, 'PUT /api/cook/settings': settings, 'GET /api/cook/delivery': { mode: 'fixed', fixedFee: 0, baseFee: 0, perKmFee: 0, maxRadiusKm: null, kitchen: null, freeFromSubtotal: null, freeFromPortions: null, freeWithinKm: null, pickup: { enabled: false, text: null, landmark: null, note: null, point: null }, configured: false } })

    renderCook(api, { name: 'settings' })
    expect(await screen.findByRole('button', { name: /Yetkazish shartlari/ })).toHaveTextContent('Yetkazish shartlarini belgilang')
    expect(screen.queryByLabelText(/yetkazish narxi/i)).not.toBeInTheDocument()
    await userEvent.setup().click(screen.getByRole('button', { name: 'Saqlash' }))
    expect(JSON.parse(JSON.stringify(calls.filter((call) => call.method === 'PUT').at(-1)?.body))).not.toHaveProperty('defaultDeliveryFee')
  })

  it('has no credit or weekly debt reminder switch (owner, 2026-12-07: no credit)', async () => {
    const { api } = fakeApi({ 'GET /api/cook/settings': settings })
    renderCook(api, { name: 'settings' })

    await screen.findByLabelText('Karta raqami')
    expect(screen.queryByRole('checkbox', { name: /nasiya|limit|eslatma/i })).not.toBeInTheDocument()
  })

  it('the settings screen: work days in one row of chips, delivery times under one group label, no tab bar', async () => {
    const { api } = fakeApi({ 'GET /api/cook/settings': settings })
    const { container } = renderCook(api, { name: 'settings' })

    const days = await screen.findByRole('group', { name: 'Ish kunlari' })
    expect(within(days).getAllByRole('checkbox')).toHaveLength(7)
    expect(days.querySelector('.grid')).toHaveClass('grid-cols-7')
    const times = screen.getByRole('group', { name: 'Standart yetkazish vaqti' })
    expect(within(times).getByLabelText('Standart yetkazish boshlanishi')).toBeInTheDocument()
    expect(within(times).getByText('dan')).toBeInTheDocument()
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument()
    expect(container.querySelector('input[type=file]')).toHaveClass('sr-only') // no native "Choose File"
  })
})
