import { readFileSync } from 'node:fs'
import { act, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

const broken = vi.hoisted(() => ({ theme: false, app: false }))
vi.mock('./telegram/sdk.ts', async (original) => {
  const sdk = await original<typeof import('./telegram/sdk.ts')>()
  return {
    ...sdk,
    startTelegram: () => {
      if (broken.theme) throw new Error('no theme')
    },
  }
})
vi.mock('./App.tsx', () => ({
  App: () => {
    if (broken.app) throw new Error('broken app')
    return <p>the app</p>
  },
}))

const fetchMock = vi.fn<typeof fetch>()
const reports = () =>
  fetchMock.mock.calls.filter(([path]) => path === '/api/client-errors').map(([, init]) => JSON.parse(init!.body as string) as Record<string, string>)

async function start(url = '/', page = '<div id="root"></div>') {
  window.history.replaceState(null, '', url)
  document.body.innerHTML = page
  vi.resetModules()
  await act(async () => {
    await import('./main.tsx')
  })
}

describe('the start of the page', () => {
  beforeEach(() => {
    broken.theme = false
    broken.app = false
    fetchMock.mockReset()
    fetchMock.mockImplementation(() => Promise.resolve(new Response(JSON.stringify({ code: 'courier_link_unavailable' }), { status: 404 })))
    vi.stubGlobal('fetch', fetchMock)
    vi.spyOn(console, 'error').mockImplementation(() => {})
  })

  afterEach(() => {
    document.body.innerHTML = ''
    window.history.replaceState(null, '', '/')
    vi.restoreAllMocks()
    vi.unstubAllGlobals()
  })

  it('opens the app even when the Telegram theme fails, and reports it', async () => {
    broken.theme = true
    await start()
    expect(await screen.findByText('the app')).toBeInTheDocument()
    expect(reports()).toEqual([expect.objectContaining({ app: 'miniapp', kind: 'error', message: 'Error: no theme' })])
  })

  it('the page says what to do when its script never comes, in each language, and the app takes those words away', async () => {
    const page = /<div id="root">[\s\S]*<\/div>/.exec(readFileSync(`${process.cwd()}/index.html`, 'utf8'))![0]
    document.body.innerHTML = page
    for (const words of ["Ochilmasa, yopib, qaytadan oching", 'Если не открывается, закройте и откройте снова', "If it doesn't open, close it and open it again"]) {
      expect(screen.getByText(new RegExp(words))).toBeInTheDocument()
    }
    // A reload there would lose Telegram's launch data, and with it the sign-in.
    expect(document.querySelector('a, button')).toBeNull()

    await start('/', page)
    expect(await screen.findByText('the app')).toBeInTheDocument()
    expect(document.getElementById('root')).toHaveTextContent(/^the app$/)
  })

  it('never leaves a blank page: a broken app shows the way out', async () => {
    broken.app = true
    await start()
    expect(await screen.findByRole('button', { name: 'Qayta yuklash' })).toBeInTheDocument()
    expect(reports()).toEqual([expect.objectContaining({ app: 'miniapp', kind: 'render', message: 'Error: broken app' })])
  })

  it("names the courier's page in a report, never its link", async () => {
    const token = 'AbCdEfGhIjKlMnOpQrStUvWxYz012-_9'
    await start(`/c/${token}`)
    window.dispatchEvent(Object.assign(new Event('error'), { error: new Error(`at ${window.location.href}`), message: '' }))
    // The page loads of the tests above still listen (each `start` is a new page load in one window).
    expect(reports().filter((report) => report.app === 'courier')).toEqual([
      expect.objectContaining({ kind: 'error', message: 'Error: at /c/:token', route: '/c/:token' }),
    ])
    expect(JSON.stringify(reports())).not.toContain(token)
  })
})
