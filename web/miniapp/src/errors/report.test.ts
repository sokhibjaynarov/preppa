import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { NetworkError } from '../api/client.ts'
import { reportError, setErrorRoute, watchErrors } from './report.ts'

const fetchMock = vi.fn<typeof fetch>()
let stop: () => void

const sent = () => fetchMock.mock.calls.map(([, init]) => JSON.parse(init!.body as string) as Record<string, string>)

function uncaught(error: unknown, message = '') {
  window.dispatchEvent(Object.assign(new Event('error'), { error, message }))
}

function unhandled(reason: unknown) {
  window.dispatchEvent(Object.assign(new Event('unhandledrejection'), { reason }))
}

describe('error reports', () => {
  beforeEach(() => {
    fetchMock.mockReset()
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }))
    vi.stubGlobal('fetch', fetchMock)
    stop = watchErrors('miniapp')
  })

  afterEach(() => {
    stop()
    setErrorRoute(undefined)
    vi.unstubAllGlobals()
  })

  it('posts what failed and where, with no credentials and no page address', () => {
    setErrorRoute('/customer/cart')
    reportError('render', new TypeError("Cannot read properties of undefined (reading 'name')"))

    const [path, init] = fetchMock.mock.calls[0]!
    expect(path).toBe('/api/client-errors')
    expect(init).toMatchObject({ method: 'POST', keepalive: true, credentials: 'omit', referrerPolicy: 'no-referrer' })
    expect(init!.headers).toEqual({ 'Content-Type': 'application/json' })
    expect(sent()[0]).toMatchObject({
      app: 'miniapp',
      kind: 'render',
      message: "TypeError: Cannot read properties of undefined (reading 'name')",
      route: '/customer/cart',
    })
    expect(Object.keys(sent()[0]!).sort()).toEqual(['app', 'kind', 'message', 'route', 'stack'])
  })

  it('hears errors nobody caught: window.onerror and unhandled rejections', () => {
    uncaught(new RangeError('too deep'))
    uncaught(null, 'Uncaught SyntaxError: bad')
    unhandled(new Error('lost promise'))
    unhandled('a plain reason')
    unhandled({ name: 'Aziz' })

    expect(sent().map(({ kind, message }) => [kind, message])).toEqual([
      ['error', 'RangeError: too deep'],
      ['error', 'Uncaught SyntaxError: bad'],
      ['unhandledrejection', 'Error: lost promise'],
      ['unhandledrejection', 'a plain reason'],
      ['unhandledrejection', 'Object'],
    ])
  })

  it('scrubs the message and the stack and keeps the limits of the contract', () => {
    const token = 'AbCdEfGhIjKlMnOpQrStUvWxYz012-_9'
    const error = new Error(`Cannot open https://app.preppa.uz/c/${token} for +998901234567 ${'long '.repeat(200)}`)
    error.stack = `Error: x\n    at a (https://app.preppa.uz/c/${token}:1:1)\n${'    at b (https://app.preppa.uz/assets/index-DvtukE44.js:1:2)\n'.repeat(300)}`
    reportError('error', error)

    const report = sent()[0]!
    expect(JSON.stringify(report)).not.toMatch(new RegExp(`${token}|998901234567|https:`))
    expect(report.message!.length).toBeLessThanOrEqual(300)
    expect(report.stack!.length).toBeLessThanOrEqual(4000)
    expect(report.stack).toContain('at b (index-DvtukE44.js:1:2)')
  })

  it('sends at most 5 a page load and never the same message twice', () => {
    for (let i = 0; i < 3; i++) reportError('render', new Error('same'))
    expect(fetchMock).toHaveBeenCalledTimes(1)
    for (let i = 0; i < 9; i++) reportError('error', new Error(`other ${i}`))
    expect(fetchMock).toHaveBeenCalledTimes(5)
  })

  it('never retries and never fails itself, whatever the answer', async () => {
    fetchMock.mockRejectedValueOnce(new TypeError('offline')).mockImplementationOnce(() => {
      throw new Error('blocked')
    })
    reportError('error', new Error('one'))
    expect(() => reportError('error', new Error('two'))).not.toThrow()
    await Promise.resolve()
    expect(fetchMock).toHaveBeenCalledTimes(2)
    // An unhandled rejection of the report itself would show up here as a third report.
  })

  it('says nothing about what is no bug: no connection, a request taken back, the ResizeObserver notice, a foreign script', () => {
    unhandled(new NetworkError())
    unhandled(new DOMException('Aborted', 'AbortError'))
    uncaught(null, 'ResizeObserver loop completed with undelivered notifications.')
    uncaught(null, 'Script error.')
    expect(fetchMock).not.toHaveBeenCalled()
  })

  it("names the courier's page, and stops when told to", () => {
    stop()
    stop = watchErrors('courier')
    setErrorRoute('/c/:token')
    reportError('error', new Error('x'))
    expect(sent()[0]).toMatchObject({ app: 'courier', route: '/c/:token' })

    stop()
    reportError('error', new Error('y'))
    uncaught(new Error('z'))
    expect(fetchMock).toHaveBeenCalledTimes(1)
  })
})
