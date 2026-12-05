import { render, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { beforeEach, describe, expect, it, vi } from 'vitest'
import { fakeApi } from '../test/fakeApi.ts'

const telegram = vi.hoisted(() => ({ writeAccess: 'allowed' as string, opened: [] as string[] }))
vi.mock('@tma.js/sdk-react', () => ({
  requestWriteAccess: async () => telegram.writeAccess,
  openTelegramLink: (url: string) => {
    telegram.opened.push(url)
  },
}))

const { LocationFallback } = await import('../map/LocationFallback.tsx')
const { locationTiming } = await import('../map/loadMap.ts')

const none = { status: 'none', expiresAt: null, lat: null, lng: null }
const pending = { status: 'pending', expiresAt: '2099-01-01T00:00:00Z', lat: null, lng: null }
const received = { status: 'received', expiresAt: '2099-01-01T00:00:00Z', lat: 41.2875, lng: 69.2041 }

function setup(statuses: unknown[], canMessage = false, beforeOpen?: () => void) {
  let polls = 0
  const { api, calls } = fakeApi({
    'GET /api/customer/location-request': () => statuses[Math.min(polls++, statuses.length - 1)],
    'POST /api/customer/write-access': undefined,
    'POST /api/customer/location-request': pending,
  })
  const onPoint = vi.fn()
  render(
    <LocationFallback
      api={api}
      path="/api/customer/location-request"
      botUsername="malika_bot"
      canMessage={canMessage}
      onWriteAccess={() => api.post('/api/customer/write-access')}
      onPoint={onPoint}
      beforeOpen={beforeOpen}
    />,
  )
  return { calls, onPoint }
}

describe('map fallback: the location through the bot (SPEC "Zaxira yo\'l")', () => {
  beforeEach(() => {
    telegram.writeAccess = 'allowed'
    telegram.opened = []
    locationTiming.pollMs = 10
  })

  it("asks write access first, opens the request, opens the bot's chat, polls, and takes the point", async () => {
    const user = userEvent.setup()
    const { calls, onPoint } = setup([none, pending, pending, received])

    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))

    expect(await screen.findByText('Joylashuv olindi ✓')).toBeInTheDocument()
    expect(onPoint).toHaveBeenCalledWith({ lat: 41.2875, lng: 69.2041 })
    const order = calls.filter((call) => call.method === 'POST').map((call) => call.path)
    expect(order).toEqual(['/api/customer/write-access', '/api/customer/location-request'])
    expect(telegram.opened).toEqual(['https://t.me/malika_bot'])
  })

  it("lets the form save its typing right before the bot's chat opens", async () => {
    const user = userEvent.setup()
    const order: string[] = []
    setup([none, pending], true, () => order.push(`saved (opened so far: ${telegram.opened.length})`))

    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))
    await screen.findByText(/Joylashuvni yuborish/)
    expect(order[0]).toBe('saved (opened so far: 0)')
    expect(telegram.opened).toEqual(['https://t.me/malika_bot'])
  })

  it('skips write access when the bot may already write', async () => {
    const user = userEvent.setup()
    const { calls } = setup([none, received], true)

    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))

    expect(await screen.findByText('Joylashuv olindi ✓')).toBeInTheDocument()
    expect(calls.some((call) => call.path === '/api/customer/write-access')).toBe(false)
  })

  it('stops when the user does not let the bot write', async () => {
    const user = userEvent.setup()
    telegram.writeAccess = 'denied'
    const { calls } = setup([none])

    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))

    expect(await screen.findByText('Bot sizga yozishi uchun ruxsat bering.')).toBeInTheDocument()
    expect(calls.some((call) => call.method === 'POST')).toBe(false)
  })

  it('says when the 10-minute request expired, and lets the user ask again', async () => {
    const user = userEvent.setup()
    const { onPoint } = setup([none, { ...pending, status: 'expired' }], true)

    await user.click(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' }))

    expect(await screen.findByText("So'rov muddati o'tdi. Qaytadan yuboring.")).toBeInTheDocument()
    expect(screen.getByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).toBeInTheDocument()
    expect(onPoint).not.toHaveBeenCalled()
  })

  it('takes a location that arrived while the Mini App was closed (back through the bot button)', async () => {
    const { onPoint } = setup([received])

    expect(await screen.findByText('Joylashuv olindi ✓')).toBeInTheDocument()
    expect(onPoint).toHaveBeenCalledWith({ lat: 41.2875, lng: 69.2041 })
  })

  it('does not reuse an old point from a request that already expired (review)', async () => {
    const { onPoint } = setup([{ ...received, expiresAt: '2020-01-01T00:00:00Z' }])

    expect(await screen.findByRole('button', { name: 'Joylashuvni bot orqali yuborish' })).toBeInTheDocument()
    await new Promise((resolve) => setTimeout(resolve, 30))
    expect(onPoint).not.toHaveBeenCalled()
    expect(screen.queryByText('Joylashuv olindi ✓')).not.toBeInTheDocument()
  })
})
