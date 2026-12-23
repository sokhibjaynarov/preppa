import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import { plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const refusal = (field: string) => () => {
  throw new ApiError(400, { errors: { [field]: ['English words.'] } })
}

const settings = {
  displayName: 'Malika opa', photoUrl: null, district: null, workDays: [1], defaultDeadline: null, defaultDeliveryFrom: null,
  defaultDeliveryTo: null, cardNumber: null, cardHolder: null, language: 'uz', notifyEachOrder: false,
  subscription: { status: 'active', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null },
  bot: { username: 'malika_bot', status: 'token_revoked', hasMainWebApp: true },
}

describe("the server's refusal reaches the cook in their language", () => {
  it('dish: under the field, which takes the focus', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/dishes': [], 'POST /api/cook/dishes': refusal('name') })
    renderCook(api, { name: 'dish' })
    const name = await screen.findByLabelText('Nomi')
    await user.type(name, 'x')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '1')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Ma'lumotlarni tekshiring")
    expect(name).toHaveAccessibleDescription("1 dan 100 belgigacha bo'lsin")
    expect(name).toHaveFocus()
    expect(screen.queryByText('English words.')).not.toBeInTheDocument()
  })

  it('a field the form does not show still gets a message', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/dishes': [], 'POST /api/cook/dishes': refusal('somethingNew') })
    renderCook(api, { name: 'dish' })
    await user.type(await screen.findByLabelText('Nomi'), 'x')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '1')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Ma'lumotlarni tekshiring")
  })

  it('address: the phone under its field', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'POST /api/cook/addresses': refusal('contactPhone'), 'GET /api/cook/settings': settings })
    renderCook(api, { name: 'address' })
    await user.type(await screen.findByLabelText('Nomi'), 'Ofis')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    await screen.findByRole('alert')
    expect(screen.queryByText('English words.')).not.toBeInTheDocument()
    expect(screen.getByLabelText("Mas'ul telefoni")).toBeInvalid()
  })

  it('a set with a dish the server refuses says so at the composition', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/dishes': [plov], 'POST /api/cook/sets': refusal('items.qty') })
    renderCook(api, { name: 'set' })
    await user.type(await screen.findByLabelText('Set nomi'), 'Set')
    await user.click(screen.getByRole('checkbox', { name: 'Plov' }))
    await user.click(screen.getByRole('button', { name: "Plov: ko'paytirish" }))
    await user.type(screen.getByLabelText(/Set narxi/), '1000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByText("1 dan 9 gacha bo'lsin")).toBeInTheDocument()
  })

  it("settings: the bot's state is in words; a bot that was taken off is said too", async () => {
    const { api } = fakeApi({ 'GET /api/cook/settings': settings, 'GET /api/cook/delivery': {} })
    const view = renderCook(api, { name: 'settings' })
    expect(await screen.findByText(/@malika_bot/)).toHaveTextContent('Token ishlamayapti')
    expect(screen.queryByText(/token_revoked/)).not.toBeInTheDocument()
    view.unmount()

    renderCook(fakeApi({ 'GET /api/cook/settings': { ...settings, bot: null }, 'GET /api/cook/delivery': {} }).api, { name: 'settings' })
    expect(await screen.findByText('Bot ulanmagan')).toBeInTheDocument()
  })
})
