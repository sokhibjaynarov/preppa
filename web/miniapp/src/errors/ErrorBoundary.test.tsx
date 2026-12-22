import { render, screen, waitFor } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { Suspense, lazy, useState } from 'react'
import type { ReactNode } from 'react'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

const native = vi.hoisted(() => ({ hideBack: vi.fn(), setMain: vi.fn() }))
vi.mock('@tma.js/sdk-react', () => ({
  retrieveLaunchParams: () => ({ tgWebAppData: { user: { language_code: 'uz' } } }),
  backButton: { hide: native.hideBack },
  mainButton: { setParams: native.setMain },
}))
// The dictionaries are what failed: every text of the app throws.
vi.mock('../i18n/index.ts', () => ({
  t: () => {
    throw new TypeError('no dictionary')
  },
  currentLanguage: () => {
    throw new TypeError('no language')
  },
}))

const { t } = await import('../i18n/index.ts')
const { ErrorBoundary } = await import('./ErrorBoundary.tsx')
const { reloadItself, watchChunks } = await import('./chunks.ts')
const { watchErrors } = await import('./report.ts')

const reload = vi.fn()
const fetchMock = vi.fn<typeof fetch>()
const kinds = () => fetchMock.mock.calls.map(([, init]) => (JSON.parse(init!.body as string) as { kind: string }).kind)

function Broken(): ReactNode {
  return t('loading')
}

let undo: (() => void)[] = []

beforeEach(() => {
  reload.mockReset()
  fetchMock.mockReset()
  fetchMock.mockResolvedValue(new Response(null, { status: 204 }))
  vi.stubGlobal('fetch', fetchMock)
  vi.spyOn(window.location, 'reload').mockImplementation(reload)
  // React writes every caught error to the console too.
  vi.spyOn(console, 'error').mockImplementation(() => {})
  undo = [watchChunks(), watchErrors('miniapp')]
})

afterEach(() => {
  for (const stop of undo) stop()
  document.documentElement.lang = 'uz'
  vi.restoreAllMocks()
  vi.unstubAllGlobals()
})

describe('the boundary around the whole app', () => {
  it.each([
    ['uz', 'Xatolik yuz berdi', 'Qayta yuklash'],
    ['ru', 'Произошла ошибка', 'Перезагрузить'],
    ['en', 'Something went wrong', 'Reload'],
    ['kk', 'Xatolik yuz berdi', 'Qayta yuklash'],
  ])('speaks the language known so far (%s) without the dictionaries', async (language, title, button) => {
    document.documentElement.lang = language
    render(
      <ErrorBoundary level="app">
        <Broken />
      </ErrorBoundary>,
    )

    expect(screen.getByRole('main')).toContainElement(screen.getByRole('heading', { level: 1, name: title }))
    expect(screen.getByRole('alert')).not.toBeEmptyDOMElement()
    await userEvent.click(screen.getByRole('button', { name: button }))
    expect(reload).toHaveBeenCalledTimes(1)
  })

  it("hides Telegram's own buttons: nobody listens to them any more", () => {
    render(
      <ErrorBoundary level="app">
        <Broken />
      </ErrorBoundary>,
    )
    expect(native.setMain).toHaveBeenCalledWith({ isVisible: false })
    expect(native.hideBack).toHaveBeenCalled()
  })

  it('reports the error once', () => {
    render(
      <ErrorBoundary level="app">
        <Broken />
      </ErrorBoundary>,
    )
    expect(kinds()).toEqual(['render'])
  })
})

function Tabs({ first }: { first: ReactNode }) {
  const [route, setRoute] = useState({ name: 'first' })
  return (
    <>
      <main>
        <ErrorBoundary level="screen" resetKey={route}>
          <Suspense fallback="…">{route.name === 'first' ? first : <p>second screen</p>}</Suspense>
        </ErrorBoundary>
      </main>
      <button onClick={() => setRoute({ name: 'second' })}>second</button>
      <button onClick={() => setRoute({ name: 'first' })}>first</button>
    </>
  )
}

describe('the boundary of one screen', () => {
  beforeEach(() => native.hideBack.mockClear())

  it('leaves the rest of the app, and another screen clears the error', async () => {
    render(<Tabs first={<Broken />} />)
    expect(screen.getByRole('heading', { level: 1, name: 'Xatolik yuz berdi' })).toBeInTheDocument()
    expect(screen.getAllByRole('main')).toHaveLength(1)
    // The app still answers Telegram's back button.
    expect(native.hideBack).not.toHaveBeenCalled()

    await userEvent.click(screen.getByRole('button', { name: 'second' }))
    expect(screen.getByText('second screen')).toBeInTheDocument()
    expect(screen.queryByRole('alert')).not.toBeInTheDocument()

    await userEvent.click(screen.getByRole('button', { name: 'first' }))
    expect(screen.getByRole('alert')).toBeInTheDocument()
  })

  /** A screen whose file is gone after a deploy: Vite tells the window, then the import rejects with the same error. */
  function goneScreen() {
    return lazy(() => {
      const error = new TypeError('Failed to fetch dynamically imported module: https://app.preppa.uz/assets/CartScreen-a1.js')
      window.dispatchEvent(Object.assign(new Event('vite:preloadError', { cancelable: true }), { payload: error }))
      return Promise.reject<{ default: () => ReactNode }>(error)
    })
  }

  it('reloads the page by itself when the file of a screen is gone, and says so meanwhile', async () => {
    const Gone = goneScreen()
    render(<Tabs first={<Gone />} />)

    await waitFor(() => expect(reload).toHaveBeenCalledTimes(1))
    expect(screen.getByRole('status')).toHaveTextContent('Yuklanmoqda…')
    expect(screen.queryByRole('button', { name: 'Qayta yuklash' })).not.toBeInTheDocument()
    expect(kinds()).toEqual(['chunk'])
  })

  it('offers "Qayta yuklash" when the page has already reloaded itself in this session', async () => {
    reloadItself()
    reload.mockClear()
    const Gone = goneScreen()
    render(<Tabs first={<Gone />} />)

    await userEvent.click(await screen.findByRole('button', { name: 'Qayta yuklash' }))
    expect(reload).toHaveBeenCalledTimes(1)
  })
})
