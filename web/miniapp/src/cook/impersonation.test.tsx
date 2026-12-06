import { render, screen, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { StrictMode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { App } from '../App.tsx'
import { ApiError } from '../api/client.ts'
import type { CookSettings, CustomerDebtDetail, Group, MenuOrders, Order, PersonalAddress } from '../api/types.ts'
import { AuthProvider } from '../auth/AuthProvider.tsx'
import { setLanguage } from '../i18n/index.ts'
import { doneChecklist, menu, today } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'
import { endsOnUnauthorized, readOnlyApi } from './impersonation.ts'
import type { Impersonation } from './impersonation.ts'

// No WebGL here: an address form shows its map fallback at once.
vi.mock('../map/webgl.ts', () => ({ hasWebGL: () => false }))

// "Oshpaz nomidan kirish" (step 14): the admin panel opens `<MiniAppUrl>#imp=<code>` in a browser tab.

const json = (body: unknown, status = 200) => new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } })

const inThirtyMinutes = () => new Date(Date.now() + 30 * 60_000).toISOString()

const exchanged = (overrides: Record<string, unknown> = {}) => ({
  token: 'imp-jwt', expiresAt: inThirtyMinutes(), userId: 9, cookId: 2, cookName: 'Malika opa', canWrite: false, roles: ['cook'], ...overrides,
})

const settings = (language: 'uz' | 'ru'): CookSettings => ({
  displayName: 'Malika opa', photoUrl: null, district: null, workDays: [1, 2, 3, 4, 5], defaultDeadline: '11:00:00',
  defaultDeliveryFrom: null, defaultDeliveryTo: null, cardNumber: null, cardHolder: null, creditAllowed: false, creditBlock: false,
  language, notifyEachOrder: false, defaultDeliveryFee: 0, defaultDeliveryFeeSet: true, debtRemindersEnabled: false,
  subscription: { status: 'trial', trialEndsAt: null, planName: null, monthlyPrice: null, perOrderPrice: null },
  bot: { username: 'malika_bot', status: 'active', hasMainWebApp: true },
})

/** `fetch` answered from a table keyed "METHOD /path"; anything else is a 404. */
function stubFetch(routes: Record<string, () => Response>) {
  const fetchMock = vi.fn((input: RequestInfo | URL, init?: RequestInit) => {
    const handler = routes[`${init?.method ?? 'GET'} ${String(input)}`]
    return Promise.resolve(handler ? handler() : json({ code: 'not_found' }, 404))
  })
  vi.stubGlobal('fetch', fetchMock)
  return fetchMock
}

const cookRoutes = (language: 'uz' | 'ru' = 'uz') => ({
  'GET /api/cook/today': () => json(today()),
  'GET /api/cook/start': () => json(doneChecklist),
  'GET /api/cook/settings': () => json(settings(language)),
})

const callsTo = (fetchMock: ReturnType<typeof stubFetch>, url: string) => fetchMock.mock.calls.filter(([path]) => path === url)

function renderApp() {
  return render(
    <StrictMode>
      <AuthProvider>
        <App />
      </AuthProvider>
    </StrictMode>,
  )
}

describe('Oshpaz nomidan kirish: the code in the URL', () => {
  beforeEach(() => window.history.replaceState(null, '', '/#imp=code-1'))

  afterEach(() => {
    vi.unstubAllGlobals()
    window.history.replaceState(null, '', '/')
    setLanguage(null)
  })

  it('boots without Telegram when #imp is present', async () => {
    const fetchMock = stubFetch({ 'POST /api/auth/impersonation/exchange': () => json(exchanged()), ...cookRoutes() })

    renderApp()

    expect(await screen.findByRole('navigation', { name: 'Oshpaz paneli' })).toBeInTheDocument()
    expect(screen.queryByText(/faqat Telegram ichida/)).not.toBeInTheDocument()
    expect(window.location.hash).toBe('')
    // The code works once: StrictMode's second effect run must not send it again.
    const exchanges = callsTo(fetchMock, '/api/auth/impersonation/exchange')
    expect(exchanges).toHaveLength(1)
    expect(JSON.parse(exchanges[0]![1]!.body as string)).toEqual({ code: 'code-1' })
    await vi.waitFor(() => expect(callsTo(fetchMock, '/api/cook/today').length).toBeGreaterThan(0))
    expect((callsTo(fetchMock, '/api/cook/today')[0]![1]!.headers as Record<string, string>).Authorization).toBe('Bearer imp-jwt')
  })

  it('shows the yellow banner with the cook name', async () => {
    stubFetch({ 'POST /api/auth/impersonation/exchange': () => json(exchanged()), ...cookRoutes() })

    renderApp()

    const banner = await screen.findByRole('note')
    expect(banner).toHaveTextContent("Siz Malika opa nomidan ko'ryapsiz")
    expect(banner).toHaveTextContent("Faqat ko'rish")
    expect(banner).toHaveTextContent('30 daqiqa qoldi')
    expect(banner).toHaveClass('bg-warning/20')
    expect(within(banner).getByRole('button', { name: 'Chiqish' })).toBeInTheDocument()
  })

  it("says so when the owner's session may write", async () => {
    stubFetch({ 'POST /api/auth/impersonation/exchange': () => json(exchanged({ canWrite: true })), ...cookRoutes() })

    renderApp()

    expect(await screen.findByRole('note')).toHaveTextContent("O'zgartirish yoqilgan")
  })

  it("speaks the cook's language from the cook's settings", async () => {
    stubFetch({ 'POST /api/auth/impersonation/exchange': () => json(exchanged()), ...cookRoutes('ru') })

    renderApp()

    await vi.waitFor(() => expect(screen.getByRole('note')).toHaveTextContent('Вы просматриваете от имени Malika opa'))
    expect(screen.getByRole('note')).toHaveTextContent('Только просмотр')
  })

  it('ended session shows "Sessiya tugadi"', async () => {
    stubFetch({
      'POST /api/auth/impersonation/exchange': () => json(exchanged()),
      ...cookRoutes(),
      'GET /api/cook/today': () => json({ code: 'impersonation_ended' }, 401),
    })

    renderApp()

    expect(await screen.findByText('Sessiya tugadi. Admin paneldan qayta kiring.')).toBeInTheDocument()
    expect(screen.queryByRole('navigation', { name: 'Oshpaz paneli' })).not.toBeInTheDocument()
  })

  it('any 401 during the session ends it, with or without a code', async () => {
    stubFetch({
      'POST /api/auth/impersonation/exchange': () => json(exchanged()),
      ...cookRoutes(),
      'GET /api/cook/today': () => new Response(null, { status: 401 }),
    })

    renderApp()

    expect(await screen.findByText('Sessiya tugadi. Admin paneldan qayta kiring.')).toBeInTheDocument()
  })

  it('"Chiqish" ends the session on the server and shows "Sessiya tugadi"', async () => {
    const user = userEvent.setup()
    const fetchMock = stubFetch({
      'POST /api/auth/impersonation/exchange': () => json(exchanged()),
      ...cookRoutes(),
      'POST /api/auth/impersonation/end': () => new Response(null, { status: 204 }),
    })

    renderApp()
    await user.click(await screen.findByRole('button', { name: 'Chiqish' }))

    expect(await screen.findByText('Sessiya tugadi. Admin paneldan qayta kiring.')).toBeInTheDocument()
    const ends = callsTo(fetchMock, '/api/auth/impersonation/end')
    expect(ends).toHaveLength(1)
    expect((ends[0]![1]!.headers as Record<string, string>).Authorization).toBe('Bearer imp-jwt')
  })

  it('ends the session when its time is up', async () => {
    stubFetch({ 'POST /api/auth/impersonation/exchange': () => json(exchanged({ expiresAt: new Date(Date.now() + 300).toISOString() })), ...cookRoutes() })

    renderApp()

    expect(await screen.findByRole('note')).toBeInTheDocument()
    expect(await screen.findByText('Sessiya tugadi. Admin paneldan qayta kiring.')).toBeInTheDocument()
  })

  it('a used or expired code says so', async () => {
    stubFetch({ 'POST /api/auth/impersonation/exchange': () => json({ code: 'invalid_code' }, 400) })

    renderApp()

    expect(await screen.findByRole('alert')).toHaveTextContent('Havola eskirgan yoki ishlatilgan. Admin paneldan qayta oching.')
  })
})

const readOnly: Impersonation = { cookName: 'Malika opa', canWrite: false, expiresAt: '2099-01-01T00:00:00Z', end: () => Promise.resolve() }
const writing: Impersonation = { ...readOnly, canWrite: true }

const writes = (calls: { method: string }[]) => calls.filter((call) => call.method !== 'GET')

describe('Oshpaz nomidan kirish: the cook panel', () => {
  afterEach(() => setLanguage(null))

  it('read-only: save shows a notice and sends nothing', async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [] })

    renderCook(api, { name: 'dish' }, { impersonation: readOnly })
    await user.type(await screen.findByLabelText('Nomi'), 'Plov')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '30000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    expect(await screen.findByRole('alert')).toHaveTextContent("Faqat ko'rish rejimi")
    expect(writes(calls)).toEqual([])
  })

  it("the owner's write session saves as the cook would", async () => {
    const user = userEvent.setup()
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [], 'POST /api/cook/dishes': { id: 9 } })

    renderCook(api, { name: 'dish' }, { impersonation: writing })
    await user.type(await screen.findByLabelText('Nomi'), 'Plov')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '30000')
    await user.click(screen.getByRole('button', { name: 'Saqlash' }))

    await vi.waitFor(() => expect(writes(calls)).toHaveLength(1))
  })

  it('hides "Mijoz ko\'rinishi" during impersonation', async () => {
    const { api, calls } = fakeApi({})

    renderCook(api, { name: 'more' }, { impersonation: writing, onCustomerPreview: vi.fn() })

    expect(await screen.findByRole('button', { name: 'Manzillar' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Mijoz ko'rinishi" })).not.toBeInTheDocument()
    expect(calls.filter((call) => call.path.startsWith('/api/auth'))).toEqual([])
  })

  it('neither fetches nor shows the group link', async () => {
    const group: Group = {
      id: 7, chatId: -1, title: 'IT Park tushlik', memberCount: 12, botStatus: 'member', linked: true,
      linkedAt: '2026-12-01T00:00:00Z', botRemovedAt: null, language: 'uz', addressIds: [],
    }
    const { api, calls } = fakeApi({ 'GET /api/cook/groups': [group], 'GET /api/cook/group-link': { link: 'https://t.me/malika_bot?startgroup=g_abc' } })

    renderCook(api, { name: 'groups' }, { impersonation: writing })

    expect(await screen.findByRole('button', { name: 'IT Park tushlik' })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: "Botni guruhga qo'shish" })).not.toBeInTheDocument()
    expect(calls.filter((call) => call.path.includes('group-link'))).toEqual([])
  })

  it("offers no location request through the cook's bot when the map is missing", async () => {
    const { api, calls } = fakeApi({ 'GET /api/cook/settings': settings('uz') })

    renderCook(api, { name: 'address' }, { impersonation: writing })

    expect(await screen.findByText('Oshpaz nomidan kirishda bu amal mumkin emas.')).toBeInTheDocument()
    expect(calls.filter((call) => call.path.includes('location-request'))).toEqual([])
  })

  it("hides the statement message to the customer and shows a hidden personal address as 'Shaxsiy manzil'", async () => {
    const hidden = {
      id: 9, cookCustomerId: 4, name: null, lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null,
      landmark: null, note: null, active: true, hidden: true,
    } satisfies PersonalAddress
    const card: CustomerDebtDetail = {
      id: 4, firstName: 'Aziza', phone: '+998 90 *** ** 67', managedByCook: true, canMessage: true, debtRemindersEnabled: true, creditLimit: null, debt: 0,
      ledgerBalance: 0, openCreditOrders: 0, unpaidOrders: [], openOrders: [], payments: [], addresses: [hidden],
    }
    const { api } = fakeApi({ 'GET /api/cook/customers/4/debt': card })

    renderCook(api, { name: 'customer', id: 4 }, { impersonation: writing })

    const addresses = await screen.findByRole('list', { name: 'Manzillari' })
    expect(addresses).toHaveTextContent('Shaxsiy manzil')
    expect(screen.queryByRole('button', { name: 'Hisob-kitob yuborish' })).not.toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Matnni nusxalash' })).toBeInTheDocument()
  })

  it("the order form offers no new personal address and names a hidden one 'Shaxsiy manzil'", async () => {
    const user = userEvent.setup()
    const hidden = {
      id: 40, cookCustomerId: 22, name: null, lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null,
      landmark: null, note: null, active: true, hidden: true,
    } satisfies PersonalAddress
    const { api } = fakeApi({
      'GET /api/cook/menus/5': menu({ status: 'open', deadlineAt: '2099-01-01T06:00:00Z' }),
      'GET /api/cook/customers': [{ id: 22, userId: 2, firstName: 'Jasur', phone: '+998 90 *** ** 44', addressId: null, managedByCook: true }],
      'GET /api/cook/addresses': [],
      'GET /api/cook/customers/22/addresses': [hidden],
    })

    renderCook(api, { name: 'order-new', menuId: 5 }, { impersonation: writing })
    await user.selectOptions(await screen.findByLabelText('Mijoz'), '22')

    expect(await screen.findByRole('option', { name: 'Shaxsiy manzil' })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Mijozga manzil qo'shish" })).not.toBeInTheDocument()
  })

  it("lists an order to a hidden personal address as 'Shaxsiy manzil'", async () => {
    const order: Order = {
      id: 31, menuId: 5, customerId: 22, customerName: 'Aziza', customerPhone: null, addressId: 40, addressName: null,
      address: { kind: 'personal', name: null, lat: null, lng: null, addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null, hidden: true },
      status: 'accepted', items: [{ menuItemId: 11, name: 'Plov', qty: 1, unitPrice: 30000, lineTotal: 30000 }], subtotal: 30000,
      deliveryFee: 0, discount: 0, total: 30000, paymentMethod: 'cash', paidStatus: 'unpaid', comment: null, createdAt: '2026-12-05T04:00:00Z', paid: 0,
    }
    const orders: MenuOrders = {
      orders: [order],
      dishes: [{ menuItemId: 11, name: 'Plov', qty: 1 }],
      addresses: [{ addressId: 40, name: 'Aziza', orders: 1, total: 30000, hidden: true }],
    }
    const { api } = fakeApi({ 'GET /api/cook/menus/5/orders': orders, 'GET /api/cook/menus/5': menu({ status: 'open' }) })

    renderCook(api, { name: 'orders', menuId: 5 }, { impersonation: writing })

    expect(await screen.findByText("Aziza (Shaxsiy manzil): 1 ta, 30 000 so'm")).toBeInTheDocument()
    expect(screen.getByText(/^Shaxsiy manzil · Plov × 1/)).toBeInTheDocument()
  })
})

describe('In-page back button', () => {
  it('in-page back button when Telegram BackButton is unavailable', async () => {
    const user = userEvent.setup()
    const { api } = fakeApi({ 'GET /api/cook/addresses': [] })

    renderCook(api, [{ name: 'more' }, { name: 'addresses' }])
    await user.click(await screen.findByRole('button', { name: 'Orqaga' }))

    expect(await screen.findByRole('heading', { level: 1, name: "Ko'proq" })).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Orqaga' })).not.toBeInTheDocument()
  })
})

describe('Session guards on the API client', () => {
  it('a read-only session refuses every write without sending it; reads go through', async () => {
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [] })
    const guarded = readOnlyApi(api)

    await expect(guarded.get('/api/cook/dishes')).resolves.toEqual([])
    for (const write of [
      () => guarded.post('/api/cook/dishes', {}),
      () => guarded.put('/api/cook/dishes/1', {}),
      () => guarded.patch('/api/cook/settings', {}),
      () => guarded.delete('/api/cook/dishes/1'),
      () => guarded.upload('/api/cook/photo', new File(['x'], 'a.jpg')),
    ]) {
      await expect(write()).rejects.toMatchObject({ status: 403, code: 'impersonation_read_only' })
    }
    expect(writes(calls)).toEqual([])
  })

  it('any 401 ends the session; other refusals pass through', async () => {
    const ended = vi.fn()
    const { api } = fakeApi({
      'GET /api/cook/today': () => {
        throw new ApiError(401, {})
      },
      'POST /api/cook/dishes': () => {
        throw new ApiError(403, { code: 'impersonation_read_only' })
      },
    })
    const guarded = endsOnUnauthorized(api, ended)

    await expect(guarded.post('/api/cook/dishes', {})).rejects.toMatchObject({ status: 403 })
    expect(ended).not.toHaveBeenCalled()
    await expect(guarded.get('/api/cook/today')).rejects.toMatchObject({ status: 401 })
    expect(ended).toHaveBeenCalledTimes(1)
  })
})
