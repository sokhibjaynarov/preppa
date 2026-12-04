import '@testing-library/jest-dom/vitest'
import { cleanup, configure } from '@testing-library/react'
import { afterEach, vi } from 'vitest'

// Pages are lazy modules: the first test of a file waits for their first transform.
configure({ asyncUtilTimeout: 5000 })

// Setup hooks run after the test files' own: unmount first, so no query refetches
// through the real fetch once the stub is gone.
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  sessionStorage.clear()
})
