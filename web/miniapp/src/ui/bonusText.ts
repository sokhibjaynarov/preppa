import type { BonusCount } from '../api/types.ts'

/** Cook bonuses (2026-12-16): counting and wording shared by the cook and customer screens. */

/** Each bonus × the portions of the lines that carry it, in first-seen order. */
export function countBonuses(lines: { qty: number; bonuses?: string[] | null }[]): BonusCount[] {
  const counts = new Map<string, number>()
  for (const line of lines) for (const name of line.bonuses ?? []) counts.set(name, (counts.get(name) ?? 0) + line.qty)
  return [...counts].map(([name, qty]) => ({ name, qty }))
}

export const countsText = (counts: BonusCount[]) => counts.map((count) => `${count.name} × ${count.qty}`).join(', ')

/** The bonuses every row shares, when all rows have the same non-empty list; else null. */
export function commonBonuses(rows: { bonuses?: string[] | null }[]): string[] | null {
  if (rows.length === 0) return null
  const first = (rows[0]!.bonuses ?? []).join('\u0000')
  if (first === '' || rows.some((row) => (row.bonuses ?? []).join('\u0000') !== first)) return null
  return rows[0]!.bonuses!
}
