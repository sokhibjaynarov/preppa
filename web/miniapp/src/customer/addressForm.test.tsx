import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { CustomerAddress } from '../api/customerTypes.ts'
import { customerMenu, home, itPark, me } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'
import { customerKeys } from './queries.ts'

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

describe('the address was taken off on another device while its form is open', () => {
  /** The form of "Uy" with something typed; `takeOff`: the address is no longer the customer's. */
  async function typing(user: ReturnType<typeof userEvent.setup>) {
    let list: CustomerAddress[] = [itPark, home]
    const { api, calls } = server({
      'GET /api/customer/addresses': () => list,
      'PUT /api/customer/addresses/30': () => {
        throw new ApiError(404, {})
      },
      'POST /api/customer/addresses': (body: unknown) => ({ ...home, id: 31, ...(body as object) }),
    })
    const { client } = renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    await user.click(await screen.findByRole('button', { name: 'Uy: tahrirlash' }))
    await user.type(await screen.findByLabelText("Mo'ljal"), ', 2-eshik')
    return { client, calls, takeOff: () => (list = [itPark]) }
  }

  const words = "Bu manzil o'chirilgan. Saqlasangiz, yangi manzil bo'lib qo'shiladi."

  const savedAsNew = async (user: ReturnType<typeof userEvent.setup>, calls: { method: string; body?: unknown }[]) => {
    expect(screen.getByRole('alert')).toHaveTextContent(words)
    expect(screen.getByLabelText("Mo'ljal")).toHaveValue('Makro yonida, 2-eshik')
    await user.click(save())
    expect(await screen.findByRole('heading', { name: 'Profil' })).toBeInTheDocument()
    expect(calls.filter((call) => call.method === 'POST').map((call) => call.body)).toMatchObject([
      { name: 'Uy', landmark: 'Makro yonida, 2-eshik', lat: home.lat, lng: home.lng, clientRequestId: expect.any(String) },
    ])
  }

  it('the list says so: the typing stays, and the save makes a new address of it', async () => {
    const user = userEvent.setup()
    const { client, calls, takeOff } = await typing(user)
    takeOff()
    await act(() => client.refetchQueries({ queryKey: customerKeys.allAddresses }))

    expect(await screen.findByRole('heading', { name: 'Yangi manzil' })).toBeInTheDocument()
    await savedAsNew(user, calls)
    expect(calls.some((call) => call.method === 'PUT')).toBe(false)
  })

  it('the save says so: the same words, and the next try is not refused again', async () => {
    const user = userEvent.setup()
    const { calls, takeOff } = await typing(user)
    takeOff()
    await user.click(save())

    expect(await screen.findByRole('heading', { name: 'Yangi manzil' })).toBeInTheDocument()
    await savedAsNew(user, calls)
    expect(calls.filter((call) => call.method === 'PUT')).toHaveLength(1)
  })
})
