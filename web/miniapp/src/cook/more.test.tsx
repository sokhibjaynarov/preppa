import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import type { CookSettings, Group, Office } from '../api/types.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const itPark: Office = {
  id: 3, name: 'IT Park', address: null, lat: null, lng: null, floorNote: null, contactName: null, contactPhone: null, deliveryFee: 5000, active: true,
}

const group: Group = {
  id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'member', linked: true,
  linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', officeIds: [],
}

const settings: CookSettings = {
  displayName: 'Malika opa', photoUrl: null, district: 'Chilonzor', workDays: [1, 2, 3, 4, 5],
  defaultDeadline: '11:00:00', defaultDeliveryFrom: null, defaultDeliveryTo: null, cardNumber: null, cardHolder: null,
  creditAllowed: false, creditBlock: false, language: 'uz', notifyEachOrder: false,
  subscription: { status: 'trial', trialEndsAt: '2026-12-31T00:00:00Z', planName: null, monthlyPrice: null, perOrderPrice: null },
  bot: { username: 'malika_bot', status: 'active', hasMainWebApp: false },
}

describe("More (Ko'proq)", () => {
  it('opens offices, bonus rules, groups and settings', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/offices': [itPark] })

    renderCook(api, { name: 'more' })
    await user.click(await screen.findByRole('button', { name: 'Ofislar' }))

    expect(await screen.findByText('IT Park')).toBeInTheDocument()
  })

  it('adds an office with its delivery fee', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/offices': [], 'POST /api/cook/offices': itPark })

    renderCook(api, { name: 'office' })
    await user.type(await screen.findByLabelText('Nomi'), 'IT Park')
    await user.type(screen.getByLabelText('Manzil'), "Mirzo Ulug'bek")
    await user.type(screen.getByLabelText("Yetkazish narxi (so'm)"), '5000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'POST')?.body).toMatchObject({ name: 'IT Park', address: "Mirzo Ulug'bek", deliveryFee: 5000 })
  })

  it('adds a discount bonus rule for one office', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/bonus-rules': [],
      'GET /api/cook/offices': [itPark],
      'POST /api/cook/bonus-rules': { id: 1, officeId: 3, type: 'discount', threshold: 20, giftText: null, discountPercent: 5, active: true },
    })

    renderCook(api, { name: 'bonus-rules' })
    await user.selectOptions(await screen.findByLabelText('Turi'), 'discount')
    await user.selectOptions(screen.getByLabelText('Ofis'), '3')
    await user.clear(screen.getByLabelText('Chegara (buyurtma)'))
    await user.type(screen.getByLabelText('Chegara (buyurtma)'), '20')
    await user.type(screen.getByLabelText('Chegirma (%)'), '5')
    await user.click(screen.getByRole('button', { name: "Qoida qo'shish" }))

    expect(calls.find((call) => call.method === 'POST')?.body).toEqual({
      officeId: 3, type: 'discount', threshold: 20, giftText: null, discountPercent: 5, active: true,
    })
  })

  it("sets a group's post language and linked offices", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({
      'GET /api/cook/groups': [group],
      'GET /api/cook/offices': [itPark],
      'GET /api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_abc' },
      'PUT /api/cook/groups/7': { ...group, language: 'ru', officeIds: [3] },
    })

    renderCook(api, { name: 'group', id: 7 })
    await user.selectOptions(await screen.findByLabelText('Post tili'), 'ru')
    await user.click(screen.getByRole('checkbox', { name: 'IT Park' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({ language: 'ru', officeIds: [3] })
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
    await user.click(screen.getByRole('checkbox', { name: 'Nasiyaga ruxsat' }))
    await user.click(screen.getByRole('checkbox', { name: 'Har bir yangi buyurtma haqida xabar' }))
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(calls.find((call) => call.method === 'PUT')?.body).toEqual({
      workDays: [1, 2, 3, 4, 5, 6],
      defaultDeadline: '11:00',
      defaultDeliveryFrom: null,
      defaultDeliveryTo: null,
      cardNumber: '8600 1234 5678 9012',
      cardHolder: null,
      creditAllowed: true,
      creditBlock: false,
      language: 'uz',
      notifyEachOrder: true,
    })
    expect(screen.getByText('Sinov davri')).toBeInTheDocument()
  })
})
