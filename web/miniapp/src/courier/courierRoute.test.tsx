import { render, screen, waitFor } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { Root } from '../Root.tsx'
import { setLanguage } from '../i18n/index.ts'
import { courierToken } from './route.ts'

const token = 'AbCdEfGhIjKlMnOpQrStUvWxYz012-_9'

afterEach(() => {
  vi.unstubAllGlobals()
  setLanguage(null)
})

// Step 13 decisions 1, 2, 4: the courier's page opens outside Telegram, from /c/<token> or the ?c= fallback.
describe('courier route', () => {
  it.each([
    [`/c/${token}`, '', token],
    [`/c/${token}/`, '', token],
    [`/app/c/${token}`, '', token],
    ['/', `?c=${token}`, token],
    ['/c/short', '', null],
    ['/', '', null],
    ['/', '?b=12', null],
    [`/x/${token}`, '', null],
  ])('%s%s → %s', (pathname, search, expected) => {
    expect(courierToken({ pathname, search })).toBe(expected)
  })

  it('opens without Telegram sign-in, sends the token only in X-Courier-Token, stores nothing', async () => {
    const fetch = vi.fn((path: string, init?: RequestInit) => {
      void path
      void init
      return Promise.resolve(new Response(JSON.stringify({ code: 'courier_link_unavailable' }), { status: 404 }))
    })
    vi.stubGlobal('fetch', fetch)

    render(<Root location={{ pathname: `/c/${token}`, search: '' }} />)

    expect(await screen.findByText("Havola amal qilmaydi, oshpazdan yangisini so'rang")).toBeInTheDocument()
    expect(screen.queryByText(/faqat Telegram ichida/)).not.toBeInTheDocument()
    expect(screen.queryByRole('button', { name: 'Qaytadan urinish' })).not.toBeInTheDocument()
    await waitFor(() => expect(fetch).toHaveBeenCalled())
    for (const [path, init] of fetch.mock.calls) {
      expect(path).not.toContain(token)
      const headers = (init?.headers ?? {}) as Record<string, string>
      expect(headers['X-Courier-Token']).toBe(token)
      expect(headers.Authorization).toBeUndefined()
    }

    expect(fetch.mock.calls[0]![0]).toBe('/api/courier/page')
    expect(JSON.stringify({ ...window.localStorage })).not.toContain(token)
    expect(JSON.stringify({ ...window.sessionStorage })).not.toContain(token)
  })

  it('any other path is the Telegram app as before', () => {
    render(<Root location={{ pathname: '/', search: '' }} />)
    expect(screen.getByRole('heading', { level: 1, name: 'Oshpazim' })).toBeInTheDocument()
  })
})
