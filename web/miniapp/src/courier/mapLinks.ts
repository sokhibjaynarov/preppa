// Step 13: links from the courier page to the navigators, only in their documented forms (decisions 5–7, checked
// 2026-12-05). Google: maps/dir and maps/search with api=1 (no key). Yandex Navigator: build_route_on_map without
// client/signature (decision 5: tested by hand; a key comes later if Navigator limits it). Yandex search:
// yandex.ru/maps with text, ll (Tashkent's centre, longitude first) and z (decision 6).

/** Google's documented limit for a Maps URL; a long address text is cut to keep the link within it. */
export const MAX_URL_LENGTH = 2048

/** Tashkent's centre as Yandex's `ll` wants it: longitude,latitude. */
const TASHKENT_LL = '69.240562,41.311081'

/** A coordinate with a decimal point (Number#toString does not follow the locale), at most 6 decimals, no exponent. */
function coordinate(value: number): string {
  return String(Number(value.toFixed(6)))
}

function point(lat: number | null | undefined, lng: number | null | undefined): [string, string] | null {
  if (typeof lat !== 'number' || typeof lng !== 'number') return null
  if (!Number.isFinite(lat) || !Number.isFinite(lng) || Math.abs(lat) > 90 || Math.abs(lng) > 180) return null
  return [coordinate(lat), coordinate(lng)]
}

/** `before + encoded text + after`, the text cut by whole characters so the URL fits {@link MAX_URL_LENGTH}. */
function withText(before: string, text: string | null | undefined, after = ''): string | null {
  const trimmed = text?.trim()
  if (!trimmed) return null
  const room = MAX_URL_LENGTH - before.length - after.length
  let encoded = ''
  for (const character of trimmed) {
    const next = encodeURIComponent(character)
    if (encoded.length + next.length > room) break
    encoded += next
  }

  return before + encoded + after
}

export function googleDirectionsUrl(lat: number | null | undefined, lng: number | null | undefined): string | null {
  const at = point(lat, lng)
  return at ? `https://www.google.com/maps/dir/?api=1&destination=${at[0]}%2C${at[1]}` : null
}

export function yandexNaviUrl(lat: number | null | undefined, lng: number | null | undefined): string | null {
  const at = point(lat, lng)
  return at ? `yandexnavi://build_route_on_map?lat_to=${at[0]}&lon_to=${at[1]}` : null
}

export function googleSearchUrl(text: string | null | undefined): string | null {
  return withText('https://www.google.com/maps/search/?api=1&query=', text)
}

export function yandexSearchUrl(text: string | null | undefined): string | null {
  return withText('https://yandex.ru/maps/?text=', text, `&ll=${TASHKENT_LL}&z=12`)
}
