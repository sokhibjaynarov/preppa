/** Cook side of the courier link (step 13): GET /api/cook/menus/{id}/courier-links and the actions on it. */
export type CourierLinkState = 'active' | 'expired' | 'revoked'

export type CookCourierAddress = {
  id: number
  kind: 'shared' | 'personal'
  /** "IT Park", or "Aziz (Uy)" for a personal address; only "Aziz" when `hidden`. */
  title: string
  orders: number
  cash: number
  /** The live link the stop is on; null when no courier carries it yet. */
  linkId: number | null
  /** A personal address hidden from an admin acting as the cook (step 14): shown as "Aziz (Shaxsiy manzil)". */
  hidden: boolean
}

export type CookCourierPayment = {
  id: number
  orderId: number
  addressId: number
  customerName: string
  amount: number
  status: 'pending' | 'confirmed'
  createdAt: string
}

export type CookCourierLink = {
  id: number
  courierName: string | null
  state: CourierLinkState
  /** Only a live link has one, and never for an admin acting as the cook (step 14). */
  url: string | null
  addressIds: number[]
  createdAt: string
  expiresAt: string
  startedAt: string | null
  /** "Olinishi kerak": still owed on the link's live cash orders plus what its courier already handed over (confirmed). */
  expected: number
  marked: number
  pending: number
  confirmed: number
  /** expected − marked. */
  difference: number
  /** Paid on those cash orders without the courier (the cook's own "To'landi"). */
  cookMarked: number
  payments: CookCourierPayment[]
}

export type CookCourierLinks = { addresses: CookCourierAddress[]; links: CookCourierLink[] }

export type CourierConfirmAll = { results: { paymentId: number; code: string | null; maxAmount: number | null }[] }
