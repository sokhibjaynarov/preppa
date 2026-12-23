import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type * as Api from '../api/contract.generated.ts'
import { App } from '../App.tsx'
import { AuthContext } from '../auth/useAuth.ts'
import { setLanguage } from '../i18n/index.ts'
import { customerMenu, itPark, me, menuDays } from '../test/customerFixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCustomer } from '../test/renderCustomer.tsx'

const sdk = vi.hoisted(() => ({ close: vi.fn() }))
vi.mock('@tma.js/sdk-react', async (original) => ({ ...(await original<object>()), miniApp: { close: sdk.close } }))

const button = "Ma'lumotlarimni o'chirish"
const settled: Api.ForgetState = { cooks: ['Dilnoza', 'Malika opa'], blockers: [] }
const open: Api.ForgetState = {
  cooks: ['Dilnoza', 'Malika opa'],
  blockers: [
    { cook: 'Dilnoza', kind: 'order', amount: null, date: '2026-12-24' },
    { cook: 'Malika opa', kind: 'unpaid', amount: 45_000, date: null },
    { cook: 'Malika opa', kind: 'courier_cash', amount: 35_000, date: null },
    { cook: 'Malika opa', kind: 'receipt', amount: null, date: '2026-12-22' },
  ],
}
const openInWords = [
  'Dilnoza: 24.12.2026 kungi buyurtma hali topshirilmagan',
  "Malika opa: 45 000 so'm to'lanmagan",
  "Malika opa: kuryer olgan 35 000 so'm hali tasdiqlanmagan",
  'Malika opa: 22.12.2026 kungi buyurtma cheki hali tekshirilmagan',
]

const routes = {
  'GET /api/customer/me': me(),
  'GET /api/customer/menus/available': menuDays(),
  'GET /api/customer/menus/5': customerMenu(),
  'GET /api/customer/addresses': [itPark],
}

/** Opens the profile and presses the button at its end. */
async function press(user: ReturnType<typeof userEvent.setup>) {
  await user.click(await screen.findByRole('button', { name: 'Profil' }))
  await user.click(await screen.findByRole('button', { name: button }))
}

describe('"Ma\'lumotlarimni o\'chirish" in the profile', () => {
  afterEach(() => setLanguage(null))

  it('names every cook in the question and starts on "Yo\'q", which changes nothing', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ ...routes, 'GET /api/customer/forget': settled })
    renderCustomer(api)
    await press(user)

    const question = await screen.findByRole('group', { name: button })
    expect(question).toHaveTextContent(
      "Quyidagi oshpazlardagi ma'lumotlaringiz o'chiriladi: Dilnoza, Malika opa. Buyurtmalar tarixi oshpazda ismsiz, summalari bilan qoladi. Qaytarib bo'lmaydi.",
    )
    const no = within(question).getByRole('button', { name: "Yo'q" })
    expect(no).toHaveFocus()
    await user.click(no)

    expect(screen.getByRole('button', { name: button })).toHaveFocus()
    expect(calls.filter((call) => call.method !== 'GET')).toEqual([])
  })

  it('says what is still open, cook by cook, instead of the question, and looks again at the next press', async () => {
    const user = userEvent.setup()
    let state = open
    const { api } = fakeApi({ ...routes, 'GET /api/customer/forget': () => state })
    renderCustomer(api)
    await press(user)

    const alert = await screen.findByRole('alert')
    expect(alert).toHaveTextContent("Ma'lumotni hozircha o'chirib bo'lmaydi: avval ochiq ishlar yakunlanishi kerak")
    expect(within(alert).getAllByRole('listitem').map((item) => item.textContent)).toEqual(openInWords)
    expect(screen.queryByRole('group', { name: button })).not.toBeInTheDocument()

    state = settled
    await user.click(screen.getByRole('button', { name: button }))
    expect(await screen.findByRole('group', { name: button })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('shows what opened after the question was asked', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      ...routes,
      'GET /api/customer/forget': settled,
      'POST /api/customer/forget': () => {
        throw new ApiError(409, { code: 'forget_blocked', ...open })
      },
    })
    renderCustomer(api)
    await press(user)
    await user.click(await screen.findByRole('button', { name: "Ha, o'chirish" }))

    const alert = await screen.findByRole('alert')
    expect(within(alert).getAllByRole('listitem').map((item) => item.textContent)).toEqual(openInWords)
    expect(screen.queryByRole('group', { name: button })).not.toBeInTheDocument()

    // Settled meanwhile: the refusal is not what the next press shows.
    await user.click(screen.getByRole('button', { name: button }))
    expect(await screen.findByRole('group', { name: button })).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()
  })

  it('keeps the question when the answer did not come', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      ...routes,
      'GET /api/customer/forget': settled,
      'POST /api/customer/forget': () => {
        throw new NetworkError()
      },
    })
    renderCustomer(api)
    await press(user)
    await user.click(await screen.findByRole('button', { name: "Ha, o'chirish" }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Server bilan aloqa yo'q")
    expect(screen.getByRole('group', { name: button })).toBeInTheDocument()
  })

  it('"Yo\'q" after a lost answer closes the question and its error; while the answer is awaited it is too late', async () => {
    const user = userEvent.setup()
    let fail = (_error: Error) => {}
    const { api, calls } = fakeApi({
      ...routes,
      'GET /api/customer/forget': settled,
      'POST /api/customer/forget': () => new Promise((_, reject) => { fail = reject }),
    })
    renderCustomer(api)
    await press(user)
    await user.click(await screen.findByRole('button', { name: "Ha, o'chirish" }))
    await user.click(screen.getByRole('button', { name: "Yo'q" }))
    expect(screen.getByRole('group', { name: button })).toBeInTheDocument()

    await act(async () => fail(new NetworkError()))
    expect(await screen.findByRole('alert')).toBeInTheDocument()
    await user.click(screen.getByRole('button', { name: "Yo'q" }))
    expect(screen.queryByRole('group', { name: button })).not.toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    // And the next "Ha" is sent.
    await user.click(screen.getByRole('button', { name: button }))
    await user.click(await screen.findByRole('button', { name: "Ha, o'chirish" }))
    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(2)
  })

  it('says so when the question itself cannot be asked', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({
      ...routes,
      'GET /api/customer/forget': () => {
        throw new NetworkError()
      },
    })
    renderCustomer(api)
    await press(user)

    expect(await screen.findByRole('alert')).toHaveTextContent("Server bilan aloqa yo'q")
    expect(screen.getByRole('button', { name: button })).toBeEnabled()
  })

  it('asks somebody who is no cook\'s customer yet without a list of cooks', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ ...routes, 'GET /api/customer/me': me({ profile: null, phoneVerified: false }), 'GET /api/customer/forget': { cooks: [], blockers: [] } })
    renderCustomer(api)
    await press(user)

    const question = await screen.findByRole('group', { name: button })
    expect(question).toHaveTextContent(/^Ma'lumotlarimni o'chirish\? Buyurtmalar tarixi/)
  })

  it('speaks Russian and English too', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ ...routes, 'GET /api/customer/me': me({ user: { firstName: 'Aziz', phone: null, language: 'ru' } }), 'GET /api/customer/forget': open })
    const view = renderCustomer(api)
    await user.click(await screen.findByRole('button', { name: 'Профиль' }))
    await user.click(await screen.findByRole('button', { name: 'Удалить мои данные' }))
    expect(within(await screen.findByRole('alert')).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Dilnoza: заказ на 24.12.2026 ещё не выдан',
      'Malika opa: не оплачено 45 000 сум',
      'Malika opa: курьер получил 35 000 сум, это ещё не подтверждено',
      'Malika opa: чек за заказ на 22.12.2026 ещё не проверен',
    ])
    view.unmount()

    const english = fakeApi({ ...routes, 'GET /api/customer/me': me({ user: { firstName: 'Aziz', phone: null, language: 'en' } }), 'GET /api/customer/forget': open })
    renderCustomer(english.api)
    await user.click(await screen.findByRole('button', { name: 'Profile' }))
    await user.click(await screen.findByRole('button', { name: 'Delete my data' }))
    expect(within(await screen.findByRole('alert')).getAllByRole('listitem').map((item) => item.textContent)).toEqual([
      'Dilnoza: the order for 24.12.2026 is not handed over yet',
      'Malika opa: 45,000 UZS not paid',
      'Malika opa: the courier took 35,000 UZS, not confirmed yet',
      'Malika opa: the receipt for the order of 22.12.2026 is not checked yet',
    ])
  })

  it("is not in the cook's own view of the customer app", async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ ...routes, 'GET /api/customer/me': me({ isPreview: true, profile: null, phoneVerified: false }) })
    renderCustomer(api, {}, { preview: true })

    await user.click(await screen.findByRole('button', { name: 'Profil' }))
    expect(await screen.findByLabelText('Til')).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: button })).not.toBeInTheDocument()
  })
})

describe('the app after the data is erased', () => {
  afterEach(() => {
    vi.useRealTimers()
    vi.unstubAllGlobals()
    sdk.close.mockClear()
    window.localStorage.clear()
  })

  /** The whole app with a signed-in customer; `renew` would sign them in again, as somebody new. */
  function openApp(answers: Record<string, () => Response>) {
    window.history.replaceState(null, '', '/?b=42&m=5')
    const requests: string[] = []
    const all: Record<string, () => Response> = { ...Object.fromEntries(Object.entries(routes).map(([key, value]) => [key, () => Response.json(value)])), ...answers }
    vi.stubGlobal(
      'fetch',
      vi.fn((path: string, init?: RequestInit) => {
        const key = `${init?.method ?? 'GET'} ${path}`
        requests.push(key)
        return Promise.resolve(all[key]?.() ?? new Response('{}', { status: 404 }))
      }),
    )
    const renew = vi.fn(async () => ({ token: 'somebody-new' }))
    const session = { token: 't', expiresAt: '2099-01-01T00:00:00Z', userId: 1, cookId: 2, roles: ['customer' as const] }
    render(
      <AuthContext value={{ status: 'ready', session, renew }}>
        <App />
      </AuthContext>,
    )
    return { requests, renew }
  }

  const ended = () => Response.json({ code: 'session_ended' }, { status: 401 })

  it('says so, with a button that closes it, and asks the server nothing more', async () => {
    vi.useFakeTimers({ shouldAdvanceTime: true })
    const user = userEvent.setup({ advanceTimers: vi.advanceTimersByTime })
    window.sessionStorage.setItem('preppa.cart.42.5', '{"comment":"eshik oldida kutaman"}')
    window.localStorage.setItem('preppa.addressDraft.customer', '{"values":{"addressText":"Navoiy 12"}}')
    let erased = false
    const { requests, renew } = openApp({
      'GET /api/customer/forget': () => Response.json(settled),
      'POST /api/customer/forget': () => {
        erased = true
        return new Response(null, { status: 204 })
      },
      'GET /api/customer/menus/5': () => (erased ? ended() : Response.json(customerMenu())),
    })
    await press(user)
    await user.click(await screen.findByRole('button', { name: "Ha, o'chirish" }))

    const title = await screen.findByRole('heading', { level: 1, name: "Ma'lumotlaringiz o'chirildi" })
    expect(title).toHaveFocus()
    expect(screen.getAllByRole('button').map((item) => item.textContent)).toEqual(['Yopish'])
    expect(screen.queryByRole('navigation')).not.toBeInTheDocument()

    // Half an hour, and the person looks at the app again: no menu, no profile, no new sign-in.
    await act(async () => {
      await vi.advanceTimersByTimeAsync(30 * 60_000)
      document.dispatchEvent(new Event('visibilitychange'))
      window.dispatchEvent(new Event('focus'))
      await vi.advanceTimersByTimeAsync(60_000)
    })
    expect(requests.at(-1)).toBe('POST /api/customer/forget')
    expect(requests.filter((request) => request === 'POST /api/customer/forget')).toHaveLength(1)
    expect(renew).not.toHaveBeenCalled()
    // Nor does the phone keep the cart's comment or the address that was being typed.
    expect([window.sessionStorage.length, window.localStorage.length]).toEqual([0, 0])

    await user.click(screen.getByRole('button', { name: 'Yopish' }))
    expect(sdk.close).toHaveBeenCalledTimes(1)
  })

  it('ends the same way when the first answer was lost, or they did it in another app', async () => {
    const user = userEvent.setup()
    let tries = 0
    const { renew } = openApp({
      'GET /api/customer/forget': () => Response.json(settled),
      'POST /api/customer/forget': () => {
        tries += 1
        if (tries === 1) throw new TypeError('connection lost')
        return ended()
      },
    })
    await press(user)
    await user.click(await screen.findByRole('button', { name: "Ha, o'chirish" }))
    expect(await screen.findByRole('alert')).toHaveTextContent("Server bilan aloqa yo'q")
    await user.click(screen.getByRole('button', { name: "Ha, o'chirish" }))

    expect(await screen.findByRole('heading', { name: "Ma'lumotlaringiz o'chirildi" })).toBeInTheDocument()
    expect(renew).not.toHaveBeenCalled()
  })

  it('any request of the erased person ends the app, without signing them in again', async () => {
    const { requests, renew } = openApp({ 'GET /api/customer/me': ended })

    expect(await screen.findByRole('heading', { name: "Ma'lumotlaringiz o'chirildi" })).toBeInTheDocument()
    await waitFor(() => expect(requests).toContain('GET /api/customer/me'))
    expect(renew).not.toHaveBeenCalled()
  })
})
