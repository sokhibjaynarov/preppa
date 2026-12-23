import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, render, screen, waitFor, within } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import type { ApiClient } from '../api/client.ts'
import { setLanguage } from '../i18n/index.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { CourierPage } from './CourierPage.tsx'
import type { CourierPageData } from './types.ts'

const languageKey = 'preppa.courier.language'

beforeEach(() => localStorage.clear())
afterEach(() => {
  vi.restoreAllMocks()
  setLanguage(null)
})

function page(overrides: Partial<CourierPageData> = {}): CourierPageData {
  return {
    language: 'uz',
    cookName: 'Malika opa',
    courierName: 'Jasur',
    menuDate: '2026-12-05',
    expiresAt: '2026-12-06T10:00:00Z',
    started: false,
    stops: [
      {
        addressId: 11, kind: 'shared', name: 'IT Park', lat: 41.3111, lng: 69.2797, addressText: "Mirzo Ulug'bek 1", entrance: '2',
        floor: '3', apartment: null, landmark: 'Makro', note: 'Domofon 12', contactName: 'Kotiba Zuhra', phone: '+998909998877', cash: 35_000,
        orders: [
          { id: 101, customerName: 'Dilnoza', lines: [{ name: 'Plov', qty: 1 }], status: 'preparing', cash: true, remaining: 35_000, marked: null },
          { id: 102, customerName: 'Sardor', lines: [{ name: 'Salat', qty: 2 }], status: 'preparing', cash: false, remaining: 0, marked: null },
        ],
      },
      {
        addressId: 12, kind: 'personal', name: 'Uy', lat: null, lng: null, addressText: 'Yunusobod 4, 12-uy', entrance: null, floor: null,
        apartment: '7', landmark: null, note: null, contactName: 'Bobur', phone: null, cash: 0,
        orders: [{ id: 103, customerName: 'Bobur', lines: [{ name: 'Plov', qty: 2 }], status: 'on_the_way', cash: true, remaining: 0, marked: 20_000 }],
      },
    ],
    ...overrides,
  }
}

function renderPage(api: ApiClient) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false }, mutations: { retry: false } } })
  const view = render(
    <QueryClientProvider client={client}>
      <CourierPage api={api} />
    </QueryClientProvider>,
  )
  /** A background refresh, as when the courier comes back from the navigator. */
  const refresh = () => act(() => client.refetchQueries({ queryKey: ['courier', 'page'] }))
  return { ...view, refresh }
}

const stop = (name: RegExp) => screen.getByRole('region', { name })

describe('courier page', () => {
  it('shows every stop with its details, navigator links, phone, customers, dishes and cash', async () => {
    const { api } = fakeApi({ 'GET /api/courier/page': page(), 'GET /api/maps/config': { styleUrl: null } })
    renderPage(api)

    const itPark = await screen.findByRole('region', { name: /1\. IT Park/ })
    expect(within(itPark).getByText(/Mirzo Ulug'bek 1, kirish 2, 3-qavat, mo'ljal: Makro/)).toBeInTheDocument()
    expect(within(itPark).getByText('Domofon 12')).toBeInTheDocument()
    expect(within(itPark).getByRole('link', { name: "Yandex Navigator'da ochish" })).toHaveAttribute(
      'href', 'yandexnavi://build_route_on_map?lat_to=41.3111&lon_to=69.2797')
    const google = within(itPark).getByRole('link', { name: "Google Maps'da ochish" })
    expect(google).toHaveAttribute('href', 'https://www.google.com/maps/dir/?api=1&destination=41.3111%2C69.2797')
    expect(google).toHaveAttribute('rel', 'noopener noreferrer')
    expect(within(itPark).getByRole('link', { name: /Kotiba Zuhra/ })).toHaveAttribute('href', 'tel:+998909998877')
    expect(within(itPark).getByText("Olinadigan naqd: 35 000 so'm")).toBeInTheDocument()
    expect(within(itPark).getByText('Plov × 1')).toBeInTheDocument()
    expect(within(itPark).getByText("Naqd yo'q")).toBeInTheDocument()

    const home = stop(/2\. Bobur \(Uy\)/)
    expect(within(home).getByRole('link', { name: 'Yandex xaritada qidirish' })).toHaveAttribute(
      'href', 'https://yandex.ru/maps/?text=Yunusobod%204%2C%2012-uy&ll=69.240562,41.311081&z=12')
    expect(within(home).getByRole('link', { name: 'Google xaritada qidirish' })).toHaveAttribute(
      'href', 'https://www.google.com/maps/search/?api=1&query=Yunusobod%204%2C%2012-uy')
    expect(within(home).queryByRole('link', { name: /tel|Bobur/ })).not.toBeInTheDocument()
    expect(within(home).getByText("Siz belgilagan: 20 000 so'm (tasdiqlanmagan)")).toBeInTheDocument()
    expect(within(home).getByText("Yo'lda")).toBeInTheDocument()
  })

  it('every button and link is a 44 px tap target', async () => {
    const { api } = fakeApi({ 'GET /api/courier/page': page(), 'GET /api/maps/config': { styleUrl: null } })
    renderPage(api)
    await screen.findByRole('region', { name: /1\. IT Park/ })

    for (const control of [...screen.getAllByRole('button'), ...screen.getAllByRole('link')]) {
      expect(control.className, control.textContent ?? '').toMatch(/min-h-11/)
    }
  })

  it('an unknown, expired or revoked link: one message, no reason and no retry', async () => {
    const { api } = fakeApi({ 'GET /api/courier/page': () => { throw new ApiError(404, { code: 'courier_link_unavailable' }) } })
    renderPage(api)

    expect(await screen.findByText("Havola amal qilmaydi, oshpazdan yangisini so'rang")).toBeInTheDocument()
    expect(screen.queryByRole('button')).not.toBeInTheDocument()
  })

  it('speaks the cook’s language', async () => {
    const { api } = fakeApi({ 'GET /api/courier/page': page({ language: 'ru' }), 'GET /api/maps/config': { styleUrl: null } })
    renderPage(api)

    expect(await screen.findByRole('button', { name: 'Я выехал' })).toBeInTheDocument()
  })

  it('"Yo\'lga chiqdim" once, then shows "Yo\'lda"', async () => {
    const { api, calls } = fakeApi({
      'GET /api/courier/page': page(),
      'GET /api/maps/config': { styleUrl: null },
      'POST /api/courier/depart': page({ started: true }),
    })
    renderPage(api)

    await userEvent.click(await screen.findByRole('button', { name: "Yo'lga chiqdim" }))

    expect(await screen.findByText("Siz yo'ldasiz")).toBeInTheDocument()
    expect(screen.queryByRole('button', { name: "Yo'lga chiqdim" })).not.toBeInTheDocument()
    expect(calls.filter((call) => call.path === '/api/courier/depart')).toHaveLength(1)
  })

  it('"Yetkazildi" for one order, and for the whole stop after a confirmation', async () => {
    const { api, calls } = fakeApi({
      'GET /api/courier/page': page(),
      'GET /api/maps/config': { styleUrl: null },
      'POST /api/courier/deliver': page(),
    })
    renderPage(api)
    const itPark = await screen.findByRole('region', { name: /1\. IT Park/ })

    await userEvent.click(within(itPark).getByRole('button', { name: 'Yetkazildi: Dilnoza' }))
    await waitFor(() => expect(calls.at(-1)).toEqual({ method: 'POST', path: '/api/courier/deliver', body: { orderIds: [101] } }))

    await userEvent.click(within(itPark).getByRole('button', { name: 'Butun manzil yetkazildi' }))
    await userEvent.click(within(itPark).getByRole('button', { name: 'Ha, hammasi yetkazildi' }))
    await waitFor(() => expect(calls.at(-1)).toEqual({ method: 'POST', path: '/api/courier/deliver', body: { addressId: 11 } }))
  })

  it('cash: the amount left by default; a retry after a network error sends the same request id', async () => {
    let failures = 1
    const { api, calls } = fakeApi({
      'GET /api/courier/page': page(),
      'GET /api/maps/config': { styleUrl: null },
      'POST /api/courier/cash': () => {
        if (failures-- > 0) throw new NetworkError()
        return page()
      },
    })
    renderPage(api)
    const itPark = await screen.findByRole('region', { name: /1\. IT Park/ })

    const amount = within(itPark).getByLabelText('Dilnoza: olingan summa')
    expect(amount).toHaveValue('35 000')
    await userEvent.clear(amount)
    await userEvent.type(amount, '30000')
    await userEvent.click(within(itPark).getByRole('button', { name: 'Naqd oldim: Dilnoza' }))
    await userEvent.click(await within(itPark).findByRole('button', { name: 'Qaytadan urinish' }))

    await waitFor(() => expect(calls.filter((call) => call.path === '/api/courier/cash')).toHaveLength(2))
    const [first, second] = calls.filter((call) => call.path === '/api/courier/cash') as { body: { orderId: number; amount: number; clientRequestId: string } }[]
    expect(first!.body).toMatchObject({ orderId: 101, amount: 30_000 })
    expect(second!.body.clientRequestId).toBe(first!.body.clientRequestId)
  })

  it.each(['', 'abc', '0', '-5'])('cash: an amount that is none (%j) is told under its field, and nothing is sent', async (typed) => {
    const { api, calls } = fakeApi({ 'GET /api/courier/page': page(), 'GET /api/maps/config': { styleUrl: null } })
    renderPage(api)
    const amount = await screen.findByLabelText('Dilnoza: olingan summa')

    await userEvent.clear(amount)
    if (typed) await userEvent.type(amount, typed)
    await userEvent.click(screen.getByRole('button', { name: 'Naqd oldim: Dilnoza' }))

    expect(amount).toHaveAccessibleDescription("Summa 0 dan katta butun son bo'lsin")
    expect(amount).toBeInvalid()
    expect(amount).toHaveFocus()
    expect(calls.filter((call) => call.method === 'POST')).toEqual([])
  })

  it('cash: an amount typed with a thousands separator', async () => {
    const { api, calls } = fakeApi({ 'GET /api/courier/page': page(), 'GET /api/maps/config': { styleUrl: null }, 'POST /api/courier/cash': page() })
    renderPage(api)
    const amount = await screen.findByLabelText('Dilnoza: olingan summa')

    await userEvent.clear(amount)
    await userEvent.type(amount, '25.000')
    await userEvent.click(screen.getByRole('button', { name: 'Naqd oldim: Dilnoza' }))

    await waitFor(() => expect(calls.at(-1)).toMatchObject({ path: '/api/courier/cash', body: { orderId: 101, amount: 25_000 } }))
  })

  it('a refusal is shown in words', async () => {
    const { api } = fakeApi({
      'GET /api/courier/page': page(),
      'GET /api/maps/config': { styleUrl: null },
      'POST /api/courier/cash': () => { throw new ApiError(409, { code: 'courier_cash_exceeds_remaining', remaining: 35_000 }) },
    })
    renderPage(api)
    const itPark = await screen.findByRole('region', { name: /1\. IT Park/ })

    await userEvent.click(within(itPark).getByRole('button', { name: 'Naqd oldim: Dilnoza' }))

    expect(await within(itPark).findByText("Summa qoldiqdan ko'p")).toBeInTheDocument()
  })

  describe('an action the server did not do', () => {
    /** `now`: the page as it is by the time the courier presses "Naqd oldim"; the first press gets `failure`. */
    const press = async (now: CourierPageData, failure: Error) => {
      let pressed = false
      const { api, calls } = fakeApi({
        'GET /api/courier/page': () => (pressed ? now : page()),
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/cash': () => {
          if (pressed) return now
          pressed = true
          throw failure
        },
      })
      renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })
      const take = () => userEvent.click(screen.getByRole('button', { name: 'Naqd oldim: Dilnoza' }))
      await take()
      const pageReads = () => calls.filter((call) => call.path === '/api/courier/page').length
      const sums = () => calls.filter((call) => call.path === '/api/courier/cash').map((call) => (call.body as { amount: number }).amount)
      return { take, pageReads, sums }
    }
    const [itPark, bobur] = page().stops as [CourierPageData['stops'][number], CourierPageData['stops'][number]]
    const lowered = page({ stops: [{ ...itPark, cash: 20_000, orders: [{ ...itPark.orders[0]!, remaining: 20_000 }] }, bobur] })

    it('because the cook changed the order meanwhile: what is left now is on the page, and the refused sum is not offered again', async () => {
      const { take, sums } = await press(lowered, new ApiError(409, { code: 'courier_cash_exceeds_remaining', remaining: 20_000 }))

      expect(await screen.findByText("Olinadigan naqd: 20 000 so'm")).toBeInTheDocument()
      expect(within(stop(/1\. IT Park/)).getByRole('alert')).toHaveTextContent("Summa qoldiqdan ko'p")
      expect(screen.getByLabelText('Dilnoza: olingan summa')).toHaveValue('20 000')
      expect(screen.queryByRole('button', { name: 'Qaytadan urinish' })).not.toBeInTheDocument()

      await take()
      expect(sums()).toEqual([35_000, 20_000])
    })

    it('because the order is cancelled, and its stop is gone with it: the reason stays on the page', async () => {
      await press(page({ stops: [bobur] }), new ApiError(409, { code: 'courier_nothing_owed' }))

      await waitFor(() => expect(screen.queryByRole('region', { name: /IT Park/ })).not.toBeInTheDocument())
      expect(screen.getByRole('alert')).toHaveTextContent("Bu buyurtma uchun olinadigan pul qolmagan")
    })

    it.each([['no answer', new NetworkError()], ['a server error', new ApiError(500, {})]])('%s: the same request can be sent again', async (_, failure) => {
      const { pageReads } = await press(page(), failure)

      expect(await screen.findByRole('button', { name: 'Qaytadan urinish' })).toBeInTheDocument()
      expect(pageReads()).toBe(1)
    })
  })

  it('"Manzildagi hammasini oldim": the full amount left on every cash order of the stop, one request id each, kept on a retry', async () => {
    const two = page({
      stops: [{
        ...page().stops[0]!,
        cash: 47_000,
        orders: [
          { id: 101, customerName: 'Dilnoza', lines: [{ name: 'Plov', qty: 1 }], status: 'preparing', cash: true, remaining: 35_000, marked: null },
          { id: 104, customerName: 'Kamola', lines: [{ name: 'Somsa', qty: 1 }], status: 'preparing', cash: true, remaining: 12_000, marked: null },
          { id: 102, customerName: 'Sardor', lines: [{ name: 'Salat', qty: 2 }], status: 'preparing', cash: false, remaining: 0, marked: null },
        ],
      }],
    })
    let fail = true
    const { api, calls } = fakeApi({
      'GET /api/courier/page': two,
      'GET /api/maps/config': { styleUrl: null },
      'POST /api/courier/cash': (body: unknown) => {
        if ((body as { orderId: number }).orderId === 104 && fail) {
          fail = false
          throw new NetworkError()
        }
        return two
      },
    })
    renderPage(api)
    const itPark = await screen.findByRole('region', { name: /1\. IT Park/ })

    await userEvent.click(within(itPark).getByRole('button', { name: 'Manzildagi hammasini oldim' }))
    await userEvent.click(await within(itPark).findByRole('button', { name: 'Qaytadan urinish' }))

    await waitFor(() => expect(calls.filter((call) => call.path === '/api/courier/cash')).toHaveLength(4))
    const sent = calls.filter((call) => call.path === '/api/courier/cash').map((call) => call.body as { orderId: number; amount: number; clientRequestId: string })
    expect(sent.map(({ orderId, amount }) => [orderId, amount])).toEqual([[101, 35_000], [104, 12_000], [101, 35_000], [104, 12_000]])
    expect(sent[2]!.clientRequestId).toBe(sent[0]!.clientRequestId)
    expect(sent[3]!.clientRequestId).toBe(sent[1]!.clientRequestId)
    expect(sent[0]!.clientRequestId).not.toBe(sent[1]!.clientRequestId)
  })

  describe('cash taken in parts', () => {
    const withOrder = (change: Partial<CourierPageData['stops'][number]['orders'][number]>) => {
      const next = page()
      Object.assign(next.stops[0]!.orders[0]!, { remaining: 60_000 }, change)
      return next
    }
    const amountOf = () => within(stop(/1\. IT Park/)).getByLabelText('Dilnoza: olingan summa')
    const take = async (sum?: string) => {
      if (sum) {
        await userEvent.clear(amountOf())
        await userEvent.type(amountOf(), sum)
      }
      await userEvent.click(screen.getByRole('button', { name: 'Naqd oldim: Dilnoza' }))
    }
    const idsOf = (calls: { path: string; body?: unknown }[]) =>
      calls.filter((call) => call.path === '/api/courier/cash').map((call) => (call.body as { clientRequestId: string }).clientRequestId)

    it('the next part of the same sum is a new request once the cook confirmed the first one', async () => {
      let shown = withOrder({})
      const { api, calls } = fakeApi({
        'GET /api/courier/page': () => shown,
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/cash': () => (shown = withOrder({ remaining: shown.stops[0]!.orders[0]!.remaining, marked: 30_000 })),
      })
      const { refresh } = renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })

      await take('30000')
      await screen.findByText("Siz belgilagan: 30 000 so'm (tasdiqlanmagan)")
      shown = withOrder({ remaining: 30_000 })
      await refresh()
      await take()
      await waitFor(() => expect(idsOf(calls)).toHaveLength(2))

      // The order grew by the same sum after both parts were confirmed.
      shown = withOrder({ remaining: 30_000 })
      await refresh()
      await take()
      await waitFor(() => expect(idsOf(calls)).toHaveLength(3))

      expect(new Set(idsOf(calls)).size).toBe(3)
    })

    it('pressed again after a lost answer it is still the same request, not a second payment', async () => {
      let lost = false
      const { api, calls } = fakeApi({
        'GET /api/courier/page': withOrder({}),
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/cash': () => {
          if (lost) return withOrder({ marked: 30_000 })
          lost = true
          throw new NetworkError()
        },
      })
      renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })

      await take('30000')
      await screen.findByRole('button', { name: 'Qaytadan urinish' })
      await take()

      await screen.findByText("Siz belgilagan: 30 000 so'm (tasdiqlanmagan)")
      expect(idsOf(calls)).toHaveLength(2)
      expect(new Set(idsOf(calls)).size).toBe(1)
    })

    it('a part whose answer was lost, confirmed meanwhile: the next part of the same sum is a new request', async () => {
      let shown = withOrder({})
      const { api, calls } = fakeApi({
        'GET /api/courier/page': () => shown,
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/cash': () => {
          throw new NetworkError()
        },
      })
      const { refresh } = renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })

      await take('30000')
      await screen.findByRole('button', { name: 'Qaytadan urinish' })
      shown = withOrder({ remaining: 30_000 })
      await refresh()
      await take()

      await waitFor(() => expect(idsOf(calls)).toHaveLength(2))
      expect(new Set(idsOf(calls)).size).toBe(2)
    })

    it('the field shows what is left, not the part typed before the cook confirmed it', async () => {
      let shown = withOrder({})
      const { api } = fakeApi({
        'GET /api/courier/page': () => shown,
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/cash': () => (shown = withOrder({ marked: 20_000 })),
      })
      const { refresh } = renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })

      await take('20000')
      await waitFor(() => expect(amountOf()).toHaveValue('20 000'))
      shown = withOrder({ remaining: 40_000 })
      await refresh()

      await waitFor(() => expect(amountOf()).toHaveValue('40 000'))
    })
  })

  describe('a background refresh', () => {
    const offline = () => {
      throw new NetworkError()
    }
    const withOrder = (change: Partial<CourierPageData['stops'][number]['orders'][number]>) => {
      const next = page()
      Object.assign(next.stops[0]!.orders[0]!, change)
      return next
    }
    const amountOf = () => within(stop(/1\. IT Park/)).getByLabelText('Dilnoza: olingan summa')

    it('that fails keeps the stops, the phone and the typed amount, and says so with a retry', async () => {
      let answer: () => CourierPageData = page
      const { api } = fakeApi({ 'GET /api/courier/page': () => answer(), 'GET /api/maps/config': { styleUrl: null } })
      const { refresh } = renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })
      await userEvent.clear(amountOf())
      await userEvent.type(amountOf(), '20000')

      answer = offline
      await refresh()

      expect(await screen.findByText("Ma'lumot yangilanmadi")).toBeInTheDocument()
      expect(screen.queryByRole('alert')).not.toBeInTheDocument()
      expect(within(stop(/1\. IT Park/)).getByRole('link', { name: /Kotiba Zuhra/ })).toBeInTheDocument()
      expect(amountOf()).toHaveValue('20000')

      // The cook changed the order meanwhile: the money already counted stays as typed.
      answer = () => withOrder({ remaining: 40_000 })
      await userEvent.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))
      await waitFor(() => expect(screen.queryByText("Ma'lumot yangilanmadi")).not.toBeInTheDocument())
      expect(amountOf()).toHaveValue('20000')
    })

    it('updates an amount nobody typed', async () => {
      let answer: () => CourierPageData = page
      const { api } = fakeApi({ 'GET /api/courier/page': () => answer(), 'GET /api/maps/config': { styleUrl: null } })
      const { refresh } = renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })
      expect(amountOf()).toHaveValue('35 000')

      answer = () => withOrder({ remaining: 40_000 })
      await refresh()

      await waitFor(() => expect(amountOf()).toHaveValue('40 000'))
    })

    it('shows the amount the server marked once it did', async () => {
      const { api } = fakeApi({
        'GET /api/courier/page': page(),
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/cash': withOrder({ marked: 20_000 }),
      })
      renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })
      await userEvent.clear(amountOf())
      await userEvent.type(amountOf(), '20000')
      await userEvent.click(screen.getByRole('button', { name: 'Naqd oldim: Dilnoza' }))

      await waitFor(() => expect(amountOf()).toHaveValue('20 000'))
    })

    it('that fails before anything was loaded: the error screen with a retry', async () => {
      let answer: () => CourierPageData = offline
      const { api } = fakeApi({ 'GET /api/courier/page': () => answer(), 'GET /api/maps/config': { styleUrl: null } })
      renderPage(api)

      await screen.findByRole('alert', {}, { timeout: 5000 })
      answer = page
      await userEvent.click(screen.getByRole('button', { name: 'Qaytadan urinish' }))
      expect(await screen.findByRole('region', { name: /1\. IT Park/ })).toBeInTheDocument()
    }, 10_000)

    it('that finds the link closed takes the page away', async () => {
      let answer: () => CourierPageData = page
      const { api } = fakeApi({ 'GET /api/courier/page': () => answer(), 'GET /api/maps/config': { styleUrl: null } })
      const { refresh } = renderPage(api)
      await screen.findByRole('region', { name: /1\. IT Park/ })

      answer = () => {
        throw new ApiError(404, { code: 'courier_link_unavailable' })
      }
      await refresh()

      expect(await screen.findByText("Havola amal qilmaydi, oshpazdan yangisini so'rang")).toBeInTheDocument()
      expect(screen.queryByRole('link')).not.toBeInTheDocument()
      expect(screen.queryByRole('button')).not.toBeInTheDocument()
    })
  })

  describe('language switcher', () => {
    const load = (language: 'uz' | 'ru' | 'en') => fakeApi({ 'GET /api/courier/page': page({ language }), 'GET /api/maps/config': { styleUrl: null } })

    it('starts in the cook’s language, with the matching option checked', async () => {
      renderPage(load('ru').api)

      expect(await screen.findByRole('button', { name: 'Я выехал' })).toBeInTheDocument()
      const group = screen.getByRole('radiogroup')
      expect(within(group).getByRole('radio', { name: 'Рус' })).toBeChecked()
      expect(within(group).getByRole('radio', { name: "O'z" })).not.toBeChecked()
    })

    it('switching changes the page texts and saves the choice', async () => {
      renderPage(load('uz').api)
      await userEvent.click(await screen.findByRole('radio', { name: 'Рус' }))

      expect(await screen.findByRole('button', { name: 'Я выехал' })).toBeInTheDocument()
      expect(screen.queryByRole('button', { name: "Yo'lga chiqdim" })).not.toBeInTheDocument()
      expect(localStorage.getItem(languageKey)).toBe('ru')
    })

    it('a saved choice wins over the cook’s language on the next open', async () => {
      localStorage.setItem(languageKey, 'uz')
      renderPage(load('ru').api)

      expect(await screen.findByRole('button', { name: "Yo'lga chiqdim" })).toBeInTheDocument()
      expect(screen.getByRole('radio', { name: "O'z" })).toBeChecked()
    })

    it('offers English too, and a saved English choice opens the page in English', async () => {
      localStorage.setItem(languageKey, 'en')
      renderPage(load('uz').api)

      expect(await screen.findByRole('button', { name: "I'm on my way" })).toBeInTheDocument()
      const group = screen.getByRole('radiogroup')
      expect(within(group).getAllByRole('radio').map((radio) => radio.closest('label')?.textContent)).toEqual(["O'z", 'Рус', 'Eng'])
      expect(within(group).getByRole('radio', { name: 'Eng' })).toBeChecked()
    })

    it('starts in English when the cook works in English', async () => {
      renderPage(load('en').api)

      expect(await screen.findByRole('button', { name: "I'm on my way" })).toBeInTheDocument()
    })

    it('ignores a saved value that is not a language', async () => {
      localStorage.setItem(languageKey, 'de')
      renderPage(load('ru').api)

      expect(await screen.findByRole('button', { name: 'Я выехал' })).toBeInTheDocument()
    })

    it('a switch survives a page refresh from an action', async () => {
      const { api } = fakeApi({
        'GET /api/courier/page': page({ language: 'uz' }),
        'GET /api/maps/config': { styleUrl: null },
        'POST /api/courier/depart': page({ language: 'uz', started: true }),
      })
      renderPage(api)
      await userEvent.click(await screen.findByRole('radio', { name: 'Рус' }))
      await userEvent.click(await screen.findByRole('button', { name: 'Я выехал' }))

      expect(await screen.findByText('Вы в пути')).toBeInTheDocument()
    })

    it('works when localStorage throws on read and on write', async () => {
      vi.spyOn(Storage.prototype, 'getItem').mockImplementation(() => { throw new Error('denied') })
      vi.spyOn(Storage.prototype, 'setItem').mockImplementation(() => { throw new Error('denied') })
      renderPage(load('uz').api)
      await userEvent.click(await screen.findByRole('radio', { name: 'Рус' }))

      expect(await screen.findByRole('button', { name: 'Я выехал' })).toBeInTheDocument()
    })

    it('never keeps the courier token in the storage key or value', async () => {
      renderPage(load('uz').api)
      await userEvent.click(await screen.findByRole('radio', { name: 'Рус' }))

      expect(Object.keys(localStorage)).toEqual([languageKey])
      expect(localStorage.getItem(languageKey)).toBe('ru')
    })

    it('each option is a 44 px tap target', async () => {
      renderPage(load('uz').api)
      await screen.findByRole('radiogroup')

      for (const radio of screen.getAllByRole('radio')) {
        expect(radio.closest('label')?.className).toMatch(/min-h-11/)
      }
    })
  })
})
