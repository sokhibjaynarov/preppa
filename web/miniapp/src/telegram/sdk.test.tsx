import { render } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'

const setParams = vi.fn()
vi.mock('@tma.js/sdk-react', () => ({
  init: vi.fn(),
  backButton: { isMounted: () => true, show: vi.fn(), hide: vi.fn(), onClick: vi.fn(() => () => {}), mount: vi.fn() },
  mainButton: { isMounted: () => true, setParams, onClick: vi.fn(() => () => {}), mount: vi.fn() },
  miniApp: { mount: vi.fn(), ready: vi.fn() },
  themeParams: { mount: vi.fn(), bindCssVars: vi.fn(), isDark: Object.assign(() => true, { sub: vi.fn() }) },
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
