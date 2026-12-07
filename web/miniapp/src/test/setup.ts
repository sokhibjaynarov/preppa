import '@testing-library/jest-dom/vitest'
import { cleanup } from '@testing-library/react'
import { afterEach, vi } from 'vitest'

afterEach(() => {
  cleanup()
  // The customer app keeps carts and the group ref in sessionStorage: no test sees another's.
  window.sessionStorage.clear()
})

// Outside Telegram: every SDK call throws, so screens render their own buttons instead of Telegram's.
vi.mock('@tma.js/sdk-react', () => {
  const outside = () => {
    throw new Error('outside Telegram')
  }
  const feature = new Proxy({}, { get: () => outside })
  return {
    init: outside,
    retrieveRawInitData: () => undefined,
    retrieveLaunchParams: outside,
    backButton: feature,
    hapticFeedback: feature,
    mainButton: feature,
    miniApp: feature,
    themeParams: feature,
    viewport: feature,
  }
})
