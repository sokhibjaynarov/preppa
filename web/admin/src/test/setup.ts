import '@testing-library/jest-dom/vitest'
import { cleanup, configure } from '@testing-library/react'
import { afterEach, vi } from 'vitest'
import { LANGUAGE_STORAGE_KEY, reloadSavedLanguage } from '../i18n/language.ts'

// Pages are lazy modules: the first test of a file waits for their first transform.
configure({ asyncUtilTimeout: 5000 })

// Setup hooks run after the test files' own: unmount first, so no query refetches
// through the real fetch once the stub is gone.
afterEach(() => {
  cleanup()
  vi.unstubAllGlobals()
  sessionStorage.clear()
  // A test that switches the panel's language must not leave it for the next one.
  localStorage.removeItem(LANGUAGE_STORAGE_KEY)
  reloadSavedLanguage()
})
