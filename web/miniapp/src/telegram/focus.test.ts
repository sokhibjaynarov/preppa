import { focusManager } from '@tanstack/react-query'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'

type Listener = (event: { is_visible: boolean }) => void
const listeners = new Set<Listener>()
vi.mock('@tma.js/sdk-react', () => ({
  on: vi.fn((_type: string, listener: Listener) => {
    listeners.add(listener)
    return () => listeners.delete(listener)
  }),
}))

const { watchAppFocus } = await import('./focus.ts')

function telegram(isVisible: boolean) {
  for (const listener of [...listeners]) listener({ is_visible: isVisible })
}

function setDocumentVisibility(state: 'visible' | 'hidden') {
  Object.defineProperty(document, 'visibilityState', { configurable: true, get: () => state })
  document.dispatchEvent(new Event('visibilitychange'))
}

describe('watchAppFocus', () => {
  let stop: () => void

  beforeEach(() => {
    setDocumentVisibility('visible')
    stop = watchAppFocus()
  })
  afterEach(() => {
    stop()
    setDocumentVisibility('visible')
    focusManager.setEventListener(() => () => {})
    focusManager.setFocused(undefined)
    listeners.clear()
  })

  it("follows Telegram's visibility_changed: a minimized Mini App is not focused", () => {
    expect(listeners.size).toBe(1)

    telegram(false)
    expect(focusManager.isFocused()).toBe(false)

    telegram(true)
    expect(focusManager.isFocused()).toBe(true)
  })

  it('also follows the document: hidden tab is not focused, and a visible document does not override a minimized app', () => {
    setDocumentVisibility('hidden')
    expect(focusManager.isFocused()).toBe(false)
    setDocumentVisibility('visible')
    expect(focusManager.isFocused()).toBe(true)

    telegram(false)
    setDocumentVisibility('visible')
    expect(focusManager.isFocused()).toBe(false)
  })

  it('removes every listener on cleanup', () => {
    stop()
    expect(listeners.size).toBe(0)

    focusManager.setFocused(true)
    telegram(false)
    setDocumentVisibility('hidden')
    expect(focusManager.isFocused()).toBe(true)
  })
})
