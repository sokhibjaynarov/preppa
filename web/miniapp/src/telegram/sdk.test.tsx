import { render } from '@testing-library/react'
import { beforeEach, describe, expect, it, vi } from 'vitest'

const setParams = vi.fn()
vi.mock('@tma.js/sdk-react', () => ({
  init: vi.fn(),
  backButton: { show: vi.fn(), hide: vi.fn(), onClick: vi.fn(() => () => {}), mount: vi.fn() },
  mainButton: { isMounted: () => true, setParams, onClick: vi.fn(() => () => {}), mount: vi.fn() },
  miniApp: { mount: vi.fn(), ready: vi.fn() },
  themeParams: { mount: vi.fn(), bindCssVars: vi.fn(), isDark: Object.assign(() => true, { sub: vi.fn() }) },
}))

const { startTelegram, useMainButton } = await import('./sdk.ts')

describe('Telegram theme', () => {
  it("follows Telegram's dark theme in color-scheme, so light-dark() colors switch with it", () => {
    document.documentElement.style.colorScheme = ''

    startTelegram()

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
