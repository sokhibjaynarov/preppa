import type { BroadcastAudience } from '../../api/types.ts'

/** A draft as the server has it. */
export type SavedDraft = { id: number; recipientCount: number; text: string; audience: BroadcastAudience }

/** A typed text the server does not have; `saved`: the draft it is an edit of. */
type UnsentText = { text: string; audience: BroadcastAudience; saved: SavedDraft | null }
type KeptText = UnsentText & { userId: number }

const STORAGE_KEY = 'preppa.admin.broadcast'

/**
 * A typed text outlives its page: a switch of the language draws every page anew, and so does signing in again when the
 * session has ended. In this tab only, for the admin who typed it, until it is saved or given up.
 */
export function keepUnsentText(userId: number, unsent: UnsentText | null): void {
  try {
    if (unsent === null) sessionStorage.removeItem(STORAGE_KEY)
    else sessionStorage.setItem(STORAGE_KEY, JSON.stringify({ userId, ...unsent } satisfies KeptText))
  } catch {
    // Storage unavailable: the text lives as long as its page.
  }
}

export function readUnsentText(userId: number): UnsentText | null {
  try {
    const kept = JSON.parse(sessionStorage.getItem(STORAGE_KEY) ?? 'null') as KeptText | null
    return kept?.userId === userId ? kept : null
  } catch {
    return null
  }
}
