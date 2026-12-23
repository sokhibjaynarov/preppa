import { screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerAddress } from '../api/customerTypes.ts'
import { customerMenu, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => false }))

const nameLabel = 'Nomi (masalan, Uy yoki Ish)'
const save = () => screen.getByRole('button', { name: 'Manzilni saqlash' })

function server(routes: Record<string, unknown> = {}) {
  return fakeApi({
    'GET /api/customer/me': me(),
    'GET /api/customer/menus/5': customerMenu(),
    'GET /api/customer/addresses': [itPark, home],
    'GET /api/customer/location-request': { status: 'none', expiresAt: null, lat: null, lng: null },
    ...routes,
  })
}

/** Telegram's own button sends the form without the browser's `required`: the form has to say what is missing itself. */
describe("the customer's address form says which field is wrong", () => {
  beforeEach(() => {
    window.sessionStorage.clear()
    window.localStorage.clear()
  })

  it('without a name and a point both are said, the first one takes the focus, and nothing is sent', async () => {
    const user = userEvent.setup()
    const { api, calls } = server()
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: "Yangi manzil qo'shish" }))
    await user.type(await screen.findByLabelText(nameLabel), '   ')
    await user.click(save())

    const name = screen.getByLabelText(nameLabel)
    expect(name).toHaveAttribute('aria-invalid', 'true')
    expect(name).toHaveAccessibleDescription("To'ldiring")
    expect(name).toHaveFocus()
    expect(screen.getByText('Manzilni xaritada belgilang')).toBeInTheDocument()
    expect(calls.some((call) => call.method === 'POST')).toBe(false)

    await user.type(name, 'Uy')
    expect(name).not.toHaveAttribute('aria-invalid')
  })

  it('a field the server refuses is marked and takes the focus', async () => {
    const user = userEvent.setup()
    const { api } = server({
      'PUT /api/customer/addresses/30': () => {
        throw new ApiError(400, { errors: { landmark: ['At most 100 characters.'] } })
      },
    })
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Uy: tahrirlash' }))
    await screen.findByLabelText(nameLabel)
    await user.click(save())

    const landmark = await screen.findByRole('textbox', { name: "Mo'ljal", description: /100/ })
    expect(landmark).toHaveAttribute('aria-invalid', 'true')
    expect(landmark).toHaveFocus()
  })

  it('no field takes more than the server keeps', async () => {
    const user = userEvent.setup()
    const { api } = server()
    renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Uy: tahrirlash' }))

    // Address.MaxName, MaxText and MaxField.
    const limits = { [nameLabel]: 100, "Manzil (ko'cha, uy)": 300, Podyezd: 100, Qavat: 100, Xonadon: 100, "Mo'ljal": 100, 'Izoh (kuryer uchun)': 100 }
    for (const [label, limit] of Object.entries(limits)) {
      expect(await screen.findByLabelText(label), label).toHaveAttribute('maxlength', String(limit))
    }
  })
})

describe('a saved address is what every screen shows, also when nothing can be read after the save', () => {
  beforeEach(() => {
    window.sessionStorage.clear()
    window.localStorage.clear()
  })

  /** After the save the connection is gone: no list and no profile is read again. */
  function savedThenOffline(address: CustomerAddress) {
    let saved = false
    const online = <T,>(answer: T) => () => {
      if (saved) throw new NetworkError()
      return answer
    }
    return server({
      'GET /api/customer/me': online(me({ profile: { id: 9, address, canMessage: true, remindersEnabled: false } })),
      'GET /api/customer/addresses': online([itPark, address]),
      'PUT /api/customer/addresses/30': (body: unknown) => {
        saved = true
        return { ...address, ...(body as object) }
      },
    })
  }

  async function changeLandmark(user: ReturnType<typeof userEvent.setup>) {
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Uy: tahrirlash' }))
    const landmark = await screen.findByLabelText("Mo'ljal")
    await user.clear(landmark)
    await user.type(landmark, 'Korzinka yonida')
    await user.click(save())
  }

  it('the form opened again: the next save does not bring the old landmark back', async () => {
    const user = userEvent.setup()
    renderCustomer(savedThenOffline(home).api)
    await changeLandmark(user)

    await user.click(await screen.findByRole('button', { name: 'Uy: tahrirlash' }))
    expect(await screen.findByLabelText("Mo'ljal")).toHaveValue('Korzinka yonida')
  })

  it('the cart, when it is the usual address', async () => {
    const user = userEvent.setup()
    renderCustomer(savedThenOffline({ ...home, isDefault: true }).api)
    await changeLandmark(user)

    await user.click(await screen.findByRole('button', { name: 'Menyu' }))
    await user.click(await screen.findByRole('button', { name: "Plov: qo'shish" }))
    await user.click(screen.getByRole('button', { name: /Buyurtma berish/ }))
    expect(await screen.findByText(/Korzinka yonida/)).toBeInTheDocument()
  })
})
