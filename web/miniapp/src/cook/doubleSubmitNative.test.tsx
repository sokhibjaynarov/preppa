import { act, screen } from '@testing-library/react'
import userEvent from '@testing-library/user-event'
import { describe, expect, it, vi } from 'vitest'
import { plov } from '../test/fixtures.ts'
import { fakeApi } from '../test/fakeApi.ts'
import { renderCook } from '../test/renderCook.tsx'

// Inside Telegram: the native MainButton saves; its taps arrive as SDK callbacks, not DOM clicks.
const listeners: (() => void)[] = []
vi.mock('@tma.js/sdk-react', () => ({
  init: vi.fn(),
  retrieveRawInitData: () => undefined,
  retrieveLaunchParams: () => {
    throw new Error('outside Telegram')
  },
  backButton: { show: vi.fn(), hide: vi.fn(), onClick: vi.fn(() => () => {}), mount: vi.fn() },
  mainButton: {
    isMounted: () => true,
    setParams: vi.fn(),
    mount: vi.fn(),
    onClick: (listener: () => void) => {
      listeners.push(listener)
      return () => listeners.splice(listeners.indexOf(listener), 1)
    },
  },
  miniApp: { mount: vi.fn(), ready: vi.fn() },
  themeParams: { mount: vi.fn(), bindCssVars: vi.fn() },
}))

describe('Telegram MainButton double tap', () => {
  it('creates the dish once', async () => {
    const user = userEvent.setup()
    let release: () => void = () => {}
    const pending = new Promise((resolve) => {
      release = () => resolve(plov)
    })
    const { api, calls } = fakeApi({ 'GET /api/cook/dishes': [], 'POST /api/cook/dishes': () => pending, 'GET /api/cook/dishes/1': plov })

    renderCook(api, { name: 'dish' })
    await user.type(await screen.findByLabelText('Nomi'), 'Plov')
    await user.type(screen.getByLabelText("Narxi (so'm)"), '30000')
    act(() => {
      listeners.at(-1)?.()
      listeners.at(-1)?.()
    })
    await act(async () => release())

    expect(calls.filter((call) => call.method === 'POST')).toHaveLength(1)
  })
})
