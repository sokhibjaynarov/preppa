import type { CustomerDeliveryTerms } from '../api/customerTypes.ts'
import type { DeliveryPoint, DeliveryTerms, OrderFulfillment } from '../api/types.ts'
import { money } from '../format.ts'
import { currentLanguage, t } from '../i18n/index.ts'

// Step 19: the cook's delivery terms in the Mini App. `quote` is the client copy of the server's DeliveryRules.Quote
// (the shared cases in tests/fixtures/delivery-quote.json keep them the same): the cart shows what the order will cost,
// the server computes it again and freezes it on the order.

export type QuoteKind = 'free' | 'fee' | 'outside' | 'needs_point' | 'taxi' | 'pickup' | 'pickup_unavailable'

export type FreeReason = 'cook' | 'subtotal' | 'portions' | 'distance'

export type DeliveryQuote = {
  kind: QuoteKind
  /** What the order adds for delivery, whole so'm (0 for taxi: the driver is paid apart). */
  fee: number
  freeBy: FreeReason | null
  /** Taxi: the customer pays the driver. */
  customerPaysDriver: boolean
  /** The cook sends a taxi (taxi mode, not pickup). */
  taxi: boolean
  distanceKm: number | null
  fulfillment: OrderFulfillment
}

export type QuoteRequest = {
  pickup?: boolean
  /** Km from the kitchen, already rounded to 0.1 by the server; null without a point (or when the terms ignore distance). */
  distanceKm: number | null
  subtotal: number
  portions: number
  /** The cook's own fee for an address with no point (distance mode, the cook's order form). */
  manualFee?: number
}

const EARTH_RADIUS_KM = 6371.0088

/**
 * Straight-line km between two points, rounded to 0.1: the client copy of `DeliveryRules.DistanceKm` (shared distances in
 * the same file). Only for the cook's screens, which know the kitchen point: a customer gets the km from the server.
 */
export function kmBetween(from: DeliveryPoint, to: DeliveryPoint): number {
  const rad = (degrees: number) => (degrees * Math.PI) / 180
  const half = (degrees: number) => Math.sin(rad(degrees) / 2) ** 2
  const a = half(to.lat - from.lat) + Math.cos(rad(from.lat)) * Math.cos(rad(to.lat)) * half(to.lng - from.lng)
  return Math.round(2 * EARTH_RADIUS_KM * Math.asin(Math.min(1, Math.sqrt(a))) * 10) / 10
}

/** The server takes the order at this fee; any other kind it refuses, so there is no total to show either. */
export function isPriced(delivery: DeliveryQuote): boolean {
  return delivery.kind !== 'outside' && delivery.kind !== 'needs_point' && delivery.kind !== 'pickup_unavailable'
}

/** Km in whole tenths: comparisons and the per-km fee stay exact (no floating-point drift). */
const tenths = (km: number) => Math.round(km * 10)

/** To the nearest 100 so'm, half up; `amountTimesTen` is the amount × 10 (km are in tenths). */
const round100 = (amountTimesTen: number) => Math.round(amountTimesTen / 1000) * 100

export function quote(terms: CustomerDeliveryTerms, request: QuoteRequest): DeliveryQuote {
  const km = request.distanceKm
  if (request.pickup) {
    const kind: QuoteKind = terms.pickup ? 'pickup' : 'pickup_unavailable'
    return { kind, fee: 0, freeBy: null, customerPaysDriver: false, taxi: false, distanceKm: null, fulfillment: 'pickup' }
  }

  const taxi = terms.mode === 'taxi'
  const base = { freeBy: null, customerPaysDriver: false, taxi, distanceKm: km, fulfillment: (taxi ? 'taxi' : 'delivery') as OrderFulfillment }
  if (terms.mode === 'distance') {
    if (km === null) {
      return request.manualFee !== undefined ? { ...base, kind: 'fee', fee: request.manualFee } : { ...base, kind: 'needs_point', fee: 0 }
    }
    if (terms.maxRadiusKm !== null && tenths(km) > tenths(terms.maxRadiusKm)) return { ...base, kind: 'outside', fee: 0 }
  }

  if (terms.mode === 'free') return { ...base, kind: 'free', fee: 0, freeBy: 'cook' }

  const freeBy: FreeReason | null =
    terms.freeFromSubtotal !== null && request.subtotal >= terms.freeFromSubtotal
      ? 'subtotal'
      : terms.freeFromPortions !== null && request.portions >= terms.freeFromPortions
        ? 'portions'
        : terms.freeWithinKm !== null && km !== null && tenths(km) <= tenths(terms.freeWithinKm)
          ? 'distance'
          : null
  if (freeBy) return { ...base, kind: 'free', fee: 0, freeBy }

  switch (terms.mode) {
    case 'fixed':
      return { ...base, kind: 'fee', fee: terms.fixedFee }
    case 'distance':
      return { ...base, kind: 'fee', fee: round100(terms.baseFee * 10 + terms.perKmFee * tenths(km!)) }
    default:
      return { ...base, kind: 'taxi', fee: 0, customerPaysDriver: true }
  }
}

/** Km as the language writes them: "3,2" (Uzbek, Russian), "3.2" (English); `exact` keeps one decimal ("9,0"). */
export function km(value: number, exact = false): string {
  const text = exact || !Number.isInteger(value) ? value.toFixed(1) : String(value)
  return currentLanguage() === 'en' ? text : text.replace('.', ',')
}

/** The terms as a customer sees them (the server's CustomerDeliveryTerms.Of): the cook screen's preview uses it. */
export function customerView(terms: DeliveryTerms): CustomerDeliveryTerms {
  const pickupText = terms.pickup.text?.trim()
  return {
    mode: terms.mode,
    fixedFee: terms.mode === 'fixed' ? terms.fixedFee : 0,
    baseFee: terms.mode === 'distance' ? terms.baseFee : 0,
    perKmFee: terms.mode === 'distance' ? terms.perKmFee : 0,
    maxRadiusKm: terms.mode === 'distance' ? terms.maxRadiusKm : null,
    freeFromSubtotal: terms.freeFromSubtotal,
    freeFromPortions: terms.freeFromPortions,
    freeWithinKm: terms.freeWithinKm,
    pickup:
      terms.pickup.enabled && pickupText
        ? { text: pickupText, landmark: terms.pickup.landmark, note: terms.pickup.note, point: terms.pickup.point }
        : null,
  }
}

/** An amount for a text that does not name the currency itself: "8 000 so'm", "8,000 UZS". */
const sum = (amount: number) => t('sum', { sum: money(amount) })

/** What the sentences need: a cook's public site only says that there is a pickup, not where. */
type ShownTerms = Omit<CustomerDeliveryTerms, 'pickup'> & { pickup: unknown }

/** The free conditions joined by "yoki" ("100 000 so'mdan yoki 2 km ichida"); null without one or in free mode. */
function freeConditions(terms: ShownTerms): string | null {
  if (terms.mode === 'free') return null
  const parts = [
    terms.freeFromSubtotal !== null ? t('deliveryFreeFromSum', { sum: sum(terms.freeFromSubtotal) }) : null,
    terms.freeFromPortions !== null ? t('deliveryFreeFromPortions', { portions: String(terms.freeFromPortions) }) : null,
    terms.freeWithinKm !== null ? t('deliveryFreeWithinKm', { km: km(terms.freeWithinKm) }) : null,
  ].filter((part): part is string => part !== null)
  if (parts.length === 0) return null
  const joined = parts.join(t('deliveryOr'))
  return t('deliveryFreeLine', { conditions: joined.charAt(0).toUpperCase() + joined.slice(1) })
}

/** The terms in plain sentences, one per line: the customer's menu card (C1) and the cook's preview (K1, K2). */
export function summaryLines(terms: ShownTerms): string[] {
  const lines: string[] = []
  switch (terms.mode) {
    case 'free':
      lines.push(t('deliveryLineFree'))
      break
    case 'fixed':
      lines.push(t('deliveryLineFixed', { sum: sum(terms.fixedFee) }))
      break
    case 'distance':
      lines.push(t('deliveryLineDistance', { base: sum(terms.baseFee), perKm: sum(terms.perKmFee) }))
      if (terms.maxRadiusKm !== null) lines.push(t('deliveryLineRadius', { km: km(terms.maxRadiusKm) }))
      break
    case 'taxi':
      lines.push(t('deliveryLineTaxi'))
      break
  }
  const free = freeConditions(terms)
  if (free) lines.push(free)
  if (terms.pickup) lines.push(t('deliveryLinePickup'))
  return lines
}

/**
 * What is left to free delivery by the portions or subtotal condition, whichever is nearer (portions on a tie); null
 * when a condition is met already, when there is none, or in free mode.
 */
export function freeHint(
  terms: CustomerDeliveryTerms,
  subtotal: number,
  portions: number,
): { portions: number | null; sum: number | null; progress: number; target: number } | null {
  if (terms.mode === 'free') return null
  const byPortions = terms.freeFromPortions
  const bySum = terms.freeFromSubtotal
  if (byPortions === null && bySum === null) return null
  if ((byPortions !== null && portions >= byPortions) || (bySum !== null && subtotal >= bySum)) return null
  const portionsLeft = byPortions !== null ? byPortions - portions : null
  const sumLeft = bySum !== null ? bySum - subtotal : null
  const portionsRatio = byPortions !== null ? portions / byPortions : -1
  const sumRatio = bySum !== null ? subtotal / bySum : -1
  return portionsRatio >= sumRatio
    ? { portions: portionsLeft, sum: sumLeft, progress: portions, target: byPortions! }
    : { portions: portionsLeft, sum: sumLeft, progress: subtotal, target: bySum! }
}

