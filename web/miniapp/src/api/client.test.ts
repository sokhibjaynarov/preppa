import { describe, expect, it, vi } from 'vitest'
import { ApiError, NetworkError, createApiClient, uploadTimeoutMs } from './client.ts'

function respond(status: number, body?: unknown) {
  return vi.fn<typeof fetch>().mockResolvedValue(
    new Response(body === undefined ? null : JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } }),
  )
}

describe('createApiClient', () => {
  it('sends the bearer token and JSON body', async () => {
    const fetchMock = respond(200, { id: 7 })
    const api = createApiClient('tok', fetchMock)

    const result = await api.post<{ id: number }>('/api/cook/dishes', { name: 'Plov' })

    expect(result).toEqual({ id: 7 })
    const [path, init] = fetchMock.mock.calls[0]!
    expect(path).toBe('/api/cook/dishes')
    expect(init?.method).toBe('POST')
    const headers = init!.headers as Record<string, string>
    expect(headers.Authorization).toBe('Bearer tok')
    expect(headers['Content-Type']).toBe('application/json')
    expect(init?.body).toBe('{"name":"Plov"}')
  })

  it('turns a ProblemDetails refusal into ApiError with its code and extensions', async () => {
    const api = createApiClient('tok', respond(409, { status: 409, code: 'already_ordered', existingOrderId: 42 }))

    const error = await api.post('/api/cook/menus/1/orders', {}).catch((e: unknown) => e)

    expect(error).toBeInstanceOf(ApiError)
    expect((error as ApiError).status).toBe(409)
    expect((error as ApiError).code).toBe('already_ordered')
    expect((error as ApiError).body.existingOrderId).toBe(42)
  })

  it('exposes validation field errors', async () => {
    const api = createApiClient('tok', respond(400, { errors: { name: ['1–100 characters.'] } }))

    const error = (await api.put('/api/cook/dishes/1', {}).catch((e: unknown) => e)) as ApiError

    expect(error.code).toBeNull()
    expect(error.fieldErrors).toEqual({ name: ['1–100 characters.'] })
  })

  it('returns undefined for 204', async () => {
    const api = createApiClient('tok', respond(204))

    await expect(api.delete('/api/cook/menus/1/items/2')).resolves.toBeUndefined()
  })

  it('reports a failed connection as NetworkError', async () => {
    const api = createApiClient('tok', vi.fn<typeof fetch>().mockRejectedValue(new TypeError('Failed to fetch')))

    await expect(api.get('/api/cook/today')).rejects.toBeInstanceOf(NetworkError)
  })

  it('uploads a file as multipart field "file" without a JSON content type', async () => {
    const fetchMock = respond(200, { photoUrl: 'https://img/x.webp' })
    const api = createApiClient('tok', fetchMock)
    const file = new File([new Uint8Array([1, 2, 3])], 'photo.jpg', { type: 'image/jpeg' })

    await api.upload('/api/cook/photo', file)

    const init = fetchMock.mock.calls[0]![1]!
    expect(init.method).toBe('PUT')
    expect(init.body).toBeInstanceOf(FormData)
    expect((init.body as FormData).get('file')).toBeInstanceOf(File)
    expect((init.headers as Record<string, string>)['Content-Type']).toBeUndefined()
  })

  it('posts a multipart form as it is', async () => {
    const fetchMock = respond(201, { id: 3 })
    const api = createApiClient('tok', fetchMock)
    const form = new FormData()
    form.append('clientRequestId', 'r1')

    expect(await api.postForm('/api/customer/orders/40/receipts', form)).toEqual({ id: 3 })
    const init = fetchMock.mock.calls[0]![1]!
    expect(init.method).toBe('POST')
    expect(init.body).toBe(form)
    expect((init.headers as Record<string, string>)['Content-Type']).toBeUndefined()
  })

  it('gives up on a multipart upload with no answer after uploadTimeoutMs, as a network error', async () => {
    vi.useFakeTimers()
    try {
      const fetchMock = vi.fn<typeof fetch>((_path, init) => new Promise<Response>((_resolve, reject) => {
        init?.signal?.addEventListener('abort', () => reject(new DOMException('Aborted', 'AbortError')))
      }))
      const api = createApiClient('tok', fetchMock)
      const sent = api.postForm('/api/customer/orders/40/receipts', new FormData())
      const outcome = expect(sent).rejects.toBeInstanceOf(NetworkError)
      await vi.advanceTimersByTimeAsync(uploadTimeoutMs - 1)
      expect(fetchMock.mock.calls[0]![1]!.signal!.aborted).toBe(false)
      await vi.advanceTimersByTimeAsync(1)
      await outcome
    } finally {
      vi.useRealTimers()
    }
  })

  it('reads a binary answer with the token, never from the browser cache, and turns a refusal into ApiError', async () => {
    const fetchMock = vi.fn<typeof fetch>().mockResolvedValue(new Response(new Blob(['img'], { type: 'image/webp' }), { status: 200 }))
    const api = createApiClient('tok', fetchMock)
    const blob = await api.blob('/api/cook/orders/1/receipts/2/image')
    expect(await blob.text()).toBe('img')
    const init = fetchMock.mock.calls[0]![1]!
    expect(init.cache).toBe('no-store')
    expect((init.headers as Record<string, string>).Authorization).toBe('Bearer tok')

    const refusing = createApiClient('tok', respond(503, { code: 'receipts_unavailable' }))
    await expect(refusing.blob('/x')).rejects.toMatchObject({ status: 503, code: 'receipts_unavailable' })
  })
})
