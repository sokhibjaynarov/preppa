export type IsoDate = `${number}${number}${number}${number}-${number}${number}-${number}${number}`

/** A real calendar date `yyyy-MM-dd`; anything else from the URL is ignored. */
export function urlDate(value: string | null): IsoDate | undefined {
  if (value === null || !/^\d{4}-\d{2}-\d{2}$/.test(value)) return undefined
  const date = new Date(`${value}T00:00:00Z`)
  return !Number.isNaN(date.getTime()) && date.toISOString().startsWith(value) ? (value as IsoDate) : undefined
}

export function urlNumber(value: string | null): number | undefined {
  const number = Number(value)
  return value !== null && Number.isSafeInteger(number) && number > 0 ? number : undefined
}

export function urlChoice<T extends string>(values: readonly T[], value: string | null): T | undefined {
  return values.find((candidate) => candidate === value)
}
