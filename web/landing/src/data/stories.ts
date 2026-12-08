import type { CookStory } from '../lib/proof.ts'

/**
 * Real words of the first cooks. Empty on purpose: the "Proof" section stays out of the page until a cook
 * agrees to be quoted. Add one entry per cook, with `approved: true` only after their OK:
 *
 *   { name: '…', place: '…', quote: { uz: '…', ru: '…', en: '…' }, photo: '/cooks/….webp', approved: true }
 */
export const cookStories: readonly CookStory[] = []
