import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { readImpersonationCode } from '../auth/launchParams.ts'
import { isChunkError, keepOneTimePage, reloadItself, reloadPage, watchChunks } from './chunks.ts'

const reload = vi.fn()
let stop: () => void

/** What Vite's preload helper does when a lazy file does not load: tells the window, then rejects the import with it. */
function failedImport(): Error {
  const error = new TypeError('Importing a module script failed.')
  const event = Object.assign(new Event('vite:preloadError', { cancelable: true }), { payload: error })
  expect(window.dispatchEvent(event), 'the import must still reject: the boundary shows the failure').toBe(true)
  return error
}

describe('a lazy file that does not load', () => {
  beforeEach(() => {
    reload.mockReset()
    vi.spyOn(window.location, 'reload').mockImplementation(reload)
    stop = watchChunks()
  })

  afterEach(() => {
    stop()
    keepOneTimePage(false)
    vi.restoreAllMocks()
    window.history.replaceState(null, '', '/')
  })

  it('is known by the error itself, whatever the browser calls it', () => {
    const error = failedImport()
    expect(isChunkError(error)).toBe(true)
    expect(isChunkError(new TypeError('Importing a module script failed.'))).toBe(false)
    expect(isChunkError('text')).toBe(false)
    expect(isChunkError(null)).toBe(false)
  })

  it('reloads the page by itself once a session, then never again', () => {
    expect(reloadItself()).toBe(true)
    expect(reload).toHaveBeenCalledTimes(1)
    // The page after the reload is a new load of the same session: sessionStorage remembers.
    expect(reloadItself()).toBe(false)
    expect(reload).toHaveBeenCalledTimes(1)
  })

  it('does not reload by itself without sessionStorage: nothing would stop a loop', () => {
    const storage = vi.spyOn(window, 'sessionStorage', 'get').mockImplementation(() => {
      throw new DOMException('denied', 'SecurityError')
    })
    expect(reloadItself()).toBe(false)
    expect(reload).not.toHaveBeenCalled()
    storage.mockRestore()
  })

  it("does not reload by itself while the phone is offline: the browser's own error page would replace the app", () => {
    const online = vi.spyOn(window.navigator, 'onLine', 'get').mockReturnValue(false)
    expect(reloadItself()).toBe(false)
    expect(reload).not.toHaveBeenCalled()
    online.mockReturnValue(true)
    expect(reloadItself()).toBe(true)
  })

  it('keeps a page opened by a one-time link; reloaded by hand it says the link is used', () => {
    window.history.replaceState(null, '', '/?x=1')
    keepOneTimePage()
    expect(reloadItself()).toBe(false)
    expect(reload).not.toHaveBeenCalled()
    reloadPage()
    expect(reload).toHaveBeenCalledTimes(1)
    expect(window.location.hash).toBe('#imp=')
    expect(window.location.search).toBe('?x=1')
  })

  it('knows the page of "Oshpaz nomidan kirish" as such a page, and a Telegram launch as an ordinary one', () => {
    window.history.replaceState(null, '', '/#imp=code-1')
    expect(readImpersonationCode()).toBe('code-1')
    expect(reloadItself()).toBe(false)

    keepOneTimePage(false)
    window.history.replaceState(null, '', '/?b=42#tgWebAppData=x')
    expect(readImpersonationCode()).toBeNull()
    expect(reloadItself()).toBe(true)
  })

  it('leaves the address alone otherwise: the bot, the launch parameters and the courier link are in it', () => {
    window.history.replaceState(null, '', '/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9?b=42#tgWebAppData=x')
    reloadPage()
    expect(reload).toHaveBeenCalledTimes(1)
    expect(window.location.pathname + window.location.search + window.location.hash).toBe('/c/AbCdEfGhIjKlMnOpQrStUvWxYz012-_9?b=42#tgWebAppData=x')
  })
})
