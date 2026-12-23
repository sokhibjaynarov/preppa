import { useEffect } from 'react'
import { readSession, writeSession } from '../customer/storage.ts'

/**
 * A form's typing (an address, the cook's delivery terms), kept while the user is in the bot's chat (the map fallback):
 * Telegram may close the Mini App when the chat opens, and the form must come back as it was. One draft per role; written
 * only right before the chat opens, read when the form opens again, cleared once that form is saved or left. It also lives
 * in localStorage (a closed Mini App opens in a new webview, which has a fresh sessionStorage), for 30 minutes at most.
 */
const TTL_MS = 30 * 60_000

/** Which form's typing: the cook's address or delivery terms, or the customer's address. */
type Role = 'cook' | 'customer' | 'delivery'

type Stored = { addressId: number | null; values: Record<string, string>; savedAt: number }

const key = (role: Role) => `preppa.addressDraft.${role}`

function readLocal(name: string): string | null {
  try {
    return window.localStorage.getItem(name)
  } catch {
    return null
  }
}

function writeLocal(name: string, value: string | null): void {
  try {
    if (value === null) window.localStorage.removeItem(name)
    else window.localStorage.setItem(name, value)
  } catch {
    // Not stored: the draft is only in sessionStorage, or nowhere.
  }
}

export function saveDraft(role: Role, addressId: number | null, values: Record<string, string>): void {
  const json = JSON.stringify({ addressId, values, savedAt: Date.now() } satisfies Stored)
  writeSession(key(role), json)
  writeLocal(key(role), json)
}

/** The draft of this form (`addressId` null: a new address); without `addressId` argument: whichever form was left. */
export function peekDraft(role: Role, addressId?: number | null): { addressId: number | null; values: Record<string, string> } | null {
  const raw = readSession(key(role)) ?? readLocal(key(role))
  if (!raw) return null
  try {
    const draft = JSON.parse(raw) as Stored
    if (Date.now() - draft.savedAt > TTL_MS) return null
    if (addressId !== undefined && draft.addressId !== addressId) return null
    return { addressId: draft.addressId, values: draft.values }
  } catch {
    return null
  }
}

export function clearDraft(role: Role): void {
  writeSession(key(role), null)
  writeLocal(key(role), null)
}

/**
 * The draft a form opened with comes back once. It goes when that form is left, not when it is read: the app draws every
 * screen a second time once it knows the user's own language, and the form must find its draft then too.
 */
export function useDraftUntilLeft(role: Role, draft: object | null): void {
  useEffect(() => (draft ? () => clearDraft(role) : undefined), [role, draft])
}
