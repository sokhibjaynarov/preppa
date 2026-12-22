import { render } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'

const setParams = vi.fn()
const theme = vi.hoisted(() => {
  const themes = {
    dark: { bg_color: '#17212b', secondary_bg_color: '#232e3c', hint_color: '#708499', button_color: '#5288c1' },
    light: { bg_color: '#ffffff', secondary_bg_color: '#efeff4', hint_color: '#8e8e93', button_color: '#007aff' },
  }
  let current: Record<string, string> = themes.dark
  const listeners = new Set<() => void>()
  return {
    state: Object.assign(() => current, { sub: (listener: () => void) => listeners.add(listener) }),
    /** The user picks another theme in Telegram. */
    change(to: keyof typeof themes) {
      current = themes[to]
      for (const listener of listeners) listener()
    },
  }
})
vi.mock('@tma.js/sdk-react', () => ({
  init: vi.fn(),
  backButton: { isMounted: () => true, show: vi.fn(), hide: vi.fn(), onClick: vi.fn(() => () => {}), mount: vi.fn() },
  mainButton: { isMounted: () => true, setParams, onClick: vi.fn(() => () => {}), mount: vi.fn() },
  miniApp: { mount: vi.fn(), ready: vi.fn() },
  themeParams: { mount: vi.fn(), bindCssVars: vi.fn(), isDark: Object.assign(() => true, { sub: vi.fn() }), state: theme.state },
}))

const { startTelegram, useBackButton, useMainButton } = await import('./sdk.ts')

describe('Telegram theme', () => {
  it("marks Telegram's dark theme on <html>, so success and warning switch with Telegram, not with the OS", () => {
    document.documentElement.style.colorScheme = ''
    delete document.documentElement.dataset.scheme

    startTelegram()

    expect(document.documentElement.dataset.scheme).toBe('dark')
    expect(document.documentElement.style.colorScheme).toBe('dark')
  })

  it("puts readable colors over Telegram's own, and again when the theme changes", () => {
    const color = (name: string) => document.documentElement.style.getPropertyValue(`--color-${name}`)
    startTelegram()

    expect(color('tg-bg')).toBe('#17212b')
    expect(color('tg-hint')).toBe('#8f9faf')
    expect(color('success')).toBe('#4cd27a')

    theme.change('light')

    expect(color('tg-bg')).toBe('#ffffff')
    expect(color('tg-hint')).toBe('#636367')
    expect(color('tg-button')).toBe('#0071ed')
    expect(color('success')).toBe('#1a6c35')
  })
})

function Save({ loading }: { loading: boolean }) {
  useMainButton({ text: 'Saqlash', onClick: () => {}, loading })
  return null
}

describe("Telegram's MainButton", () => {
  beforeEach(() => setParams.mockClear())

  it('is disabled while the save is in flight, so a second tap does nothing', () => {
    const view = render(<Save loading={false} />)
    expect(setParams).toHaveBeenLastCalledWith(expect.objectContaining({ isEnabled: true, isLoaderVisible: false }))

    view.rerender(<Save loading />)

    expect(setParams).toHaveBeenLastCalledWith(expect.objectContaining({ isVisible: true, isEnabled: false, isLoaderVisible: true }))
  })
})

function Back({ onAvailable }: { onAvailable: (available: boolean) => void }) {
  onAvailable(useBackButton(() => {}))
  return null
}

describe("Telegram's BackButton", () => {
  it('reports that the native button is there, so the panel draws no back button of its own inside Telegram', () => {
    const available = vi.fn()
    render(<Back onAvailable={available} />)

    expect(available).toHaveBeenLastCalledWith(true)
  })
})
