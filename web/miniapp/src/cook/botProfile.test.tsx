import { screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it } from 'vitest'
import { ApiError } from '../api/client.ts'
import type { CookSettings } from '../api/types.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

const stored = {
  displayName: 'Malika opa', photoUrl: null, district: null, workDays: [1], defaultDeadline: null, defaultDeliveryFrom: null,
  defaultDeliveryTo: null, cardNumber: null, cardHolder: null, cardBank: null, language: 'uz', notifyEachOrder: false,
  subscription: { status: 'active', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null },
  bot: { username: 'malika_bot', status: 'active', hasMainWebApp: true },
} as CookSettings

/** The server keeps the name that was sent; it never tells the bot's description. */
function open(answers: Record<string, unknown> = {}) {
  let current = stored
  const fake = fakeApi({
    'GET /api/cook/settings': () => current,
    'GET /api/cook/delivery': { configured: false },
    'PUT /api/cook/settings': (body: unknown) => (current = { ...current, ...(body as object) }),
    'PATCH /api/cook/bot-profile': (body: unknown) => {
      current = { ...current, displayName: (body as { name: string | null }).name ?? current.displayName }
    },
    ...answers,
  })
  renderCook(fake.api, { name: 'settings' })
  const sent = (method: string) => fake.calls.filter((call) => call.method === method).map((call) => call.body)
  return { ...fake, sent }
}

const save = () => screen.getByRole('button', { name: 'Saqlash' })

describe("the bot's name and description in Sozlamalar", () => {
  afterEach(() => setLanguage(null))

  it('go with the one save button of the screen, and stay in their fields', async () => {
    const user = userEvent.setup()
    const { sent } = open()
    await user.clear(await screen.findByLabelText('Bot nomi'))
    await user.type(screen.getByLabelText('Bot nomi'), ' Malika oshxonasi ')
    await user.type(screen.getByLabelText('Bot tavsifi'), 'Har kuni issiq tushlik')
    await user.click(save())

    await waitFor(() => expect(sent('PATCH')).toEqual([{ name: 'Malika oshxonasi', description: 'Har kuni issiq tushlik' }]))
    expect(sent('PUT')).toHaveLength(1)
    expect(await screen.findAllByText('Saqlandi')).not.toHaveLength(0)
    expect(screen.getByLabelText('Bot tavsifi')).toHaveValue('Har kuni issiq tushlik')
  })

  it('are not sent when nobody changed them: Telegram lets a bot be renamed only a few times a day', async () => {
    const user = userEvent.setup()
    const { sent } = open()
    await user.click(await screen.findByRole('checkbox', { name: 'Se' }))
    await user.click(save())
    await screen.findAllByText('Saqlandi')

    expect(sent('PATCH')).toEqual([])

    // A description alone does not rename the bot, and the next save does not send it again.
    await user.type(screen.getByLabelText('Bot tavsifi'), 'Uy taomlari')
    await user.click(save())
    await waitFor(() => expect(sent('PATCH')).toEqual([{ name: null, description: 'Uy taomlari' }]))
    await user.click(await screen.findByRole('button', { name: 'Saqlash' }))
    await waitFor(() => expect(sent('PUT')).toHaveLength(3))

    expect(sent('PATCH')).toHaveLength(1)
  })

  it('a name that another device gave meanwhile is not taken back by a save of something else', async () => {
    const user = userEvent.setup()
    const { sent, routes } = open()
    await screen.findByLabelText('Bot nomi')
    const renamed = { ...stored, displayName: 'Malika va qizlari' }
    routes['GET /api/cook/settings'] = renamed
    routes['PUT /api/cook/settings'] = renamed
    await user.click(screen.getByRole('checkbox', { name: 'Se' }))
    await user.click(save())
    await screen.findAllByText('Saqlandi')
    await user.click(await screen.findByRole('button', { name: 'Saqlash' }))
    await waitFor(() => expect(sent('PUT')).toHaveLength(2))

    expect(sent('PATCH')).toEqual([])
  })

  it('a refusal stands under its field, and nothing says that it was saved', async () => {
    const user = userEvent.setup()
    open({
      'PATCH /api/cook/bot-profile': () => {
        throw new ApiError(400, { errors: { description: ['At most 512 characters.'] } })
      },
    })
    await user.type(await screen.findByLabelText('Bot tavsifi'), 'Juda uzun')
    await user.click(save())

    await waitFor(() => expect(screen.getByLabelText('Bot tavsifi')).toHaveAccessibleDescription('512 belgidan oshmasin'))
    expect(screen.getByLabelText('Bot tavsifi')).toHaveFocus()
    expect(screen.queryByText('Saqlandi')).toBeNull()
  })

  it('a new language draws the panel anew only once all is saved: until then what was typed stays, and so do the words', async () => {
    const user = userEvent.setup()
    const { sent, routes } = open()
    const taken = routes['PATCH /api/cook/bot-profile']
    routes['PATCH /api/cook/bot-profile'] = () => {
      throw new ApiError(400, { errors: { description: ['At most 512 characters.'] } })
    }
    await user.selectOptions(await screen.findByLabelText('Til'), 'ru')
    await user.clear(screen.getByLabelText('Bot nomi'))
    await user.type(screen.getByLabelText('Bot nomi'), 'Malika oshxonasi')
    await user.type(screen.getByLabelText('Bot tavsifi'), 'Juda uzun')
    await user.click(save())

    await waitFor(() => expect(screen.getByLabelText('Bot tavsifi')).toHaveAccessibleDescription('512 belgidan oshmasin'))
    expect(screen.getByLabelText('Bot nomi')).toHaveValue('Malika oshxonasi')
    expect(screen.getByLabelText('Bot tavsifi')).toHaveValue('Juda uzun')

    routes['PATCH /api/cook/bot-profile'] = taken
    await user.click(save())
    expect(await screen.findByLabelText('Имя бота')).toHaveValue('Malika oshxonasi')
    expect(sent('PATCH')).toHaveLength(2)
    expect(sent('PUT')).toMatchObject([{ language: 'ru' }])
  })

  it('a name the bot has got is not sent again when the settings were refused after it, and can be given back', async () => {
    const user = userEvent.setup()
    const { sent, routes } = open()
    const taken = routes['PUT /api/cook/settings']
    routes['PUT /api/cook/settings'] = () => {
      throw new ApiError(400, { code: 'card_invalid' })
    }
    await user.clear(await screen.findByLabelText('Bot nomi'))
    await user.type(screen.getByLabelText('Bot nomi'), 'Malika oshxonasi')
    await user.click(save())
    await screen.findByRole('alert')
    await user.click(save())
    await waitFor(() => expect(sent('PUT')).toHaveLength(2))
    expect(sent('PATCH')).toEqual([{ name: 'Malika oshxonasi', description: null }])

    routes['PUT /api/cook/settings'] = taken
    await user.clear(screen.getByLabelText('Bot nomi'))
    await user.type(screen.getByLabelText('Bot nomi'), 'Malika opa')
    await user.click(save())
    await screen.findByText('Saqlandi')
    expect(sent('PATCH')).toHaveLength(2)
    expect(sent('PATCH')[1]).toEqual({ name: 'Malika opa', description: null })
  })

  it('"Saqlandi" does not stay in the form: it may be changed again', async () => {
    const user = userEvent.setup()
    open()
    await user.click(await screen.findByRole('checkbox', { name: 'Se' }))
    await user.click(save())

    expect(await screen.findByText('Saqlandi')).toBeInTheDocument()
    expect(within(screen.getByRole('main')).queryByText('Saqlandi')).not.toBeInTheDocument()
  })

  it('an empty description field says that the bot keeps its own one', async () => {
    open()

    expect(await screen.findByLabelText('Bot tavsifi')).toHaveAttribute('placeholder', "Bo'sh qolsa, hozirgi tavsif o'zgarmaydi")
  })
})
