import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { clearDraft, peekDraft, saveDraft } from './formDraft.ts'

describe('address form draft (kept while the bot chat is open)', () => {
  beforeEach(() => {
    window.sessionStorage.clear()
    window.localStorage.clear()
  })
  afterEach(() => vi.useRealTimers())

  it('comes back for the same form, once cleared it is gone', () => {
    saveDraft('cook', null, { name: 'IT Park', addressText: 'Universitet 7' })
    expect(peekDraft('cook', null)).toEqual({ addressId: null, values: { name: 'IT Park', addressText: 'Universitet 7' } })
    clearDraft('cook')
    expect(peekDraft('cook', null)).toBeNull()
  })

  it('is for one form only: another address, or the other role, does not get it', () => {
    saveDraft('customer', 12, { name: 'Uy' })
    expect(peekDraft('customer', null)).toBeNull()
    expect(peekDraft('customer', 13)).toBeNull()
    expect(peekDraft('cook', 12)).toBeNull()
    expect(peekDraft('customer', 12)?.values).toEqual({ name: 'Uy' })
  })

  it('also survives a new webview (Telegram may close the Mini App to open the chat): localStorage copy', () => {
    saveDraft('customer', null, { name: 'Ish' })
    window.sessionStorage.clear()
    expect(peekDraft('customer', null)?.values).toEqual({ name: 'Ish' })
  })

  it('expires after 30 minutes', () => {
    vi.useFakeTimers()
    saveDraft('customer', null, { name: 'Ish' })
    vi.advanceTimersByTime(31 * 60_000)
    expect(peekDraft('customer', null)).toBeNull()
  })

  it('which form was left (to reopen it on return) is known without knowing the address', () => {
    saveDraft('cook', 7, { name: 'Bank' })
    expect(peekDraft('cook')?.addressId).toBe(7)
  })
})
