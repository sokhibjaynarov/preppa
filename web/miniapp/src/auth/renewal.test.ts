import { describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError } from '../api/client.ts'
import { renewableToken, renewingClient } from './renewal.ts'
import type { Renewal } from './renewal.ts'

/** The server: answers 200 to `valid`, 401 (with `code`) to any other token. */
function server(valid: () => string, code?: string) {
  return vi.fn<typeof fetch>((_path, init) => {
    const sent = (init!.headers as Record<string, string>).Authorization
    return Promise.resolve(
      sent === `Bearer ${valid()}` ? new Response(JSON.stringify({ sent }), { status: 200 }) : new Response(JSON.stringify(code ? { code } : {}), { status: 401 }),
    )
  })
}

function setUp(again: () => Promise<Renewal>, fetchMock: typeof fetch) {
  const renewals = vi.fn(again)
  const onOver = vi.fn<(error: ApiError) => void>()
  const api = renewingClient(renewableToken('old', renewals), onOver, fetchMock)
  return { api, renewals, onOver }
}

describe('a session that renews itself after a 401', () => {
  it('parallel requests wait for one renewal, and each is repeated once with the new token', async () => {
    const fetchMock = server(() => 'new')
    let answer = (_renewal: Renewal) => {}
    const { api, renewals, onOver } = setUp(() => new Promise((resolve) => { answer = resolve }), fetchMock)

    const all = Promise.all([api.get('/a'), api.get('/b'), api.post('/c', { x: 1 })])
    await vi.waitFor(() => expect(renewals).toHaveBeenCalledTimes(1))
    await new Promise((resolve) => setTimeout(resolve))
    expect(fetchMock).toHaveBeenCalledTimes(3)
    answer({ token: 'new' })

    expect(await all).toEqual([{ sent: 'Bearer new' }, { sent: 'Bearer new' }, { sent: 'Bearer new' }])
    expect(renewals).toHaveBeenCalledTimes(1)
    expect(fetchMock).toHaveBeenCalledTimes(6)
    expect(fetchMock.mock.calls.filter(([path]) => path === '/c').map(([, init]) => init!.body)).toEqual(['{"x":1}', '{"x":1}'])
    expect(onOver).not.toHaveBeenCalled()

    // The new token stays: no 401, no renewal.
    await api.get('/d')
    expect(fetchMock).toHaveBeenCalledTimes(7)
  })

  it('a request refused with the old token after the renewal is repeated without another one', async () => {
    let late = (_response: Response) => {}
    const fetchMock = vi.fn<typeof fetch>((path, init) => {
      const token = (init!.headers as Record<string, string>).Authorization
      if (path === '/late' && token === 'Bearer old') return new Promise((resolve) => { late = resolve })
      return Promise.resolve(new Response('{}', { status: token === 'Bearer new' ? 200 : 401 }))
    })
    const { api, renewals } = setUp(() => Promise.resolve({ token: 'new' }), fetchMock)

    const slow = api.get('/late')
    await api.get('/a')
    late(new Response('{}', { status: 401 }))
    await expect(slow).resolves.toEqual({})
    expect(renewals).toHaveBeenCalledTimes(1)
  })

  it('sends a form, a file and a binary request again as they were', async () => {
    const fetchMock = server(() => 'new')
    const { api } = setUp(() => Promise.resolve({ token: 'new' }), fetchMock)
    const form = new FormData()
    form.append('clientRequestId', 'r1')

    await api.postForm('/receipts', form)
    expect(fetchMock.mock.calls.map(([, init]) => init!.body)).toEqual([form, form])
    expect(await (await api.blob('/image')).text()).toContain('Bearer new')
  })

  it('does not go round in circles: a 401 of the new token is the answer, and the session is not over', async () => {
    const fetchMock = vi.fn<typeof fetch>(() => Promise.resolve(new Response('{}', { status: 401 })))
    const { api, renewals, onOver } = setUp(() => Promise.resolve({ token: 'new' }), fetchMock)

    await expect(api.get('/a')).rejects.toMatchObject({ status: 401 })
    expect(fetchMock).toHaveBeenCalledTimes(2)
    expect(renewals).toHaveBeenCalledTimes(1)
    expect(onOver).not.toHaveBeenCalled()
  })

  it('a refused renewal ends the session, with the answer that started it', async () => {
    const { api, onOver } = setUp(() => Promise.resolve('refused' as const), server(() => 'none', 'cook_owner_changed'))

    await expect(api.get('/a')).rejects.toMatchObject({ status: 401, code: 'cook_owner_changed' })
    expect(onOver).toHaveBeenCalledTimes(1)
    expect(onOver.mock.calls[0]![0].code).toBe('cook_owner_changed')
  })

  it('no connection while renewing: the request says so, the session stays and the next request tries again', async () => {
    let online = false
    const { api, renewals, onOver } = setUp(() => (online ? Promise.resolve({ token: 'new' }) : Promise.reject(new NetworkError())), server(() => 'new'))

    await expect(api.get('/a')).rejects.toBeInstanceOf(NetworkError)
    expect(onOver).not.toHaveBeenCalled()
    online = true
    await expect(api.get('/a')).resolves.toEqual({ sent: 'Bearer new' })
    expect(renewals).toHaveBeenCalledTimes(2)
  })

  it('no connection after a 401 that already said the session is over (a code): it is over', async () => {
    const { api, onOver } = setUp(() => Promise.reject(new NetworkError()), server(() => 'none', 'cook_owner_changed'))
    await expect(api.get('/a')).rejects.toMatchObject({ code: 'cook_owner_changed' })
    expect(onOver).toHaveBeenCalledTimes(1)
  })

  it('does not sign in again somebody whose data is erased: that would store them anew', async () => {
    const { api, renewals, onOver } = setUp(() => Promise.resolve({ token: 'new' }), server(() => 'new', 'session_ended'))

    await expect(api.get('/a')).rejects.toMatchObject({ status: 401, code: 'session_ended' })
    expect(renewals).not.toHaveBeenCalled()
    expect(onOver).toHaveBeenCalledTimes(1)
    expect(onOver.mock.calls[0]![0].code).toBe('session_ended')
  })

  it.each([403, 404, 409, 429, 500])('leaves a %s alone', async (status) => {
    const { api, renewals } = setUp(() => Promise.resolve({ token: 'new' }), vi.fn<typeof fetch>(() => Promise.resolve(new Response('{}', { status }))))
    await expect(api.get('/a')).rejects.toMatchObject({ status })
    expect(renewals).not.toHaveBeenCalled()
  })
})
