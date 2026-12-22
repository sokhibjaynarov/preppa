import { render, screen } from '@testing-library/react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { LANGUAGE_STORAGE_KEY, reloadSavedLanguage } from '../i18n/language.ts'
import { ErrorBoundary } from './ErrorBoundary.tsx'
import { installGlobalHandlers, RELOAD_KEY } from './globalHandlers.ts'
import { MAX_REPORTS, reportError, resetReports } from './report.ts'
import { RootFallback } from './RootFallback.tsx'
import { routePattern } from './routePattern.ts'
import { scrub } from './scrub.ts'

const reports: Record<string, string>[] = []

beforeEach(() => {
  reports.length = 0
  resetReports()
  vi.stubGlobal(
    'fetch',
    vi.fn(async (_url: string, init: RequestInit) => {
      reports.push(JSON.parse(String(init.body)) as Record<string, string>)
      return new Response(null, { status: 204 })
    }),
  )
})

afterEach(() => vi.restoreAllMocks())

describe('scrub', () => {
  it('keeps only the asset name of a URL, with its line and column', () => {
    expect(scrub('at f (https://admin.example.uz/assets/index-Ab12.js:12:34)', 4000)).toBe('at f (index-Ab12.js:12:34)')
    expect(scrub('see https://admin.example.uz/cooks/5?q=Aziz#x', 300)).toBe('see [url]')
  })

  it('removes tokens, query strings, phones, long numbers and quoted data', () => {
    expect(scrub('GET /api/admin/cooks?q=Aziz failed', 300)).toBe('GET /api/admin/cooks failed')
    expect(scrub('/c/s3cretToken', 300)).toBe('/c/:token')
    expect(scrub('call +998 90 123 45 67 or 998901234567', 300)).toBe('call # or #')
    expect(scrub('bearer eyJhbGciOi.eyJzdWIiOi.c2lnbmF0dXJl', 300)).toBe('bearer [token]')
    expect(scrub('bot 123456789:AAHfiqksKZ8abcdefghijklmnopqrstuvwx', 300)).toBe('bot [token]')
    expect(scrub(`Unexpected token 'D', "Dilnoza opa 90"... is not valid JSON`, 300)).not.toContain('Dilnoza')
  })

  it('cuts to the limit', () => {
    expect(scrub('a '.repeat(400), 300)).toHaveLength(300)
  })
})

describe('routePattern', () => {
  it('never returns the real path', () => {
    expect(routePattern('/cooks/5')).toBe('/cooks/:id')
    expect(routePattern('/orders/')).toBe('/orders')
    expect(routePattern('/anything/typed')).toBe('*')
  })
})

describe('reportError', () => {
  it('sends the contract fields once per message, at most five times', () => {
    window.history.pushState({}, '', '/cooks/7?tab=bot')
    reportError('render', new Error('boom'))
    reportError('render', new Error('boom'))
    for (let index = 0; index < 10; index++) reportError('error', new Error(`other ${index}`))

    expect(reports).toHaveLength(MAX_REPORTS)
    expect(reports[0]).toMatchObject({ app: 'admin', kind: 'render', message: 'Error: boom', route: '/cooks/:id' })
  })
})

describe('a chunk that cannot be loaded', () => {
  it('reloads once and then leaves the error on screen', () => {
    const reload = vi.fn()
    sessionStorage.removeItem(RELOAD_KEY)
    const remove = installGlobalHandlers(reload)

    window.dispatchEvent(new Event('vite:preloadError'))
    window.dispatchEvent(new Event('vite:preloadError'))
    remove()

    expect(reload).toHaveBeenCalledTimes(1)
    expect(reports[0]).toMatchObject({ kind: 'chunk' })
  })
})

describe('root error boundary', () => {
  it.each([
    ['uz', 'Qayta yuklash'],
    ['ru', 'Перезагрузить'],
    ['en', 'Reload'],
  ])('offers a reload button in the saved language (%s)', (language, label) => {
    localStorage.setItem(LANGUAGE_STORAGE_KEY, language)
    reloadSavedLanguage()
    vi.spyOn(console, 'error').mockImplementation(() => undefined)
    function Broken(): never {
      throw new Error('broken render')
    }

    render(
      <ErrorBoundary fallback={<RootFallback />}>
        <Broken />
      </ErrorBoundary>,
    )

    expect(screen.getByRole('button', { name: label })).toBeInTheDocument()
    expect(reports[0]).toMatchObject({ kind: 'render' })
  })
})
