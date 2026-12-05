import { afterEach, describe, expect, it } from 'vitest'
import { readImpersonationCode } from './launchParams.ts'

describe('readImpersonationCode (#imp=, "Oshpaz nomidan kirish")', () => {
  afterEach(() => window.history.replaceState(null, '', '/'))

  it('returns the code and removes it from the URL, so it is not left in the address bar or history', () => {
    window.history.replaceState(null, '', '/?x=1#imp=Abc-123_z')

    expect(readImpersonationCode()).toBe('Abc-123_z')
    expect(window.location.hash).toBe('')
    expect(window.location.search).toBe('?x=1')
    expect(window.location.href).not.toContain('Abc-123_z')
  })

  it('keeps the rest of the fragment', () => {
    window.history.replaceState(null, '', '/#imp=abc&tgWebAppVersion=8.0')

    expect(readImpersonationCode()).toBe('abc')
    expect(window.location.hash).toBe('#tgWebAppVersion=8.0')
  })

  it('is null without #imp and leaves the URL alone (a Telegram launch)', () => {
    window.history.replaceState(null, '', '/?b=42#tgWebAppData=x')

    expect(readImpersonationCode()).toBeNull()
    expect(window.location.hash).toBe('#tgWebAppData=x')
  })

  it('reads the code once: a second read finds nothing', () => {
    window.history.replaceState(null, '', '/#imp=abc')

    expect(readImpersonationCode()).toBe('abc')
    expect(readImpersonationCode()).toBeNull()
  })

  it('returns an empty code as empty (an invalid link, not a Telegram launch)', () => {
    window.history.replaceState(null, '', '/#imp=')

    expect(readImpersonationCode()).toBe('')
    expect(window.location.hash).toBe('')
  })
})
