import { describe, expect, it } from 'vitest'
import type { Order } from '../api/types.ts'
import { cookTerms } from '../test/fixtures.ts'
import { orderDelivery, orderKm } from './orderDelivery.ts'
import type { OrderDraft } from './orderDelivery.ts'

const kitchen = { lat: 41.3111, lng: 69.2797 }
const itPark = { lat: 41.3385, lng: 69.3342 } // 5.5 km from the kitchen
const chorsu = { lat: 41.3262, lng: 69.2385 } // 3.8 km
const noPoint = { lat: null, lng: null }
const byKm = cookTerms({ mode: 'distance', baseFee: 10_000, perKmFee: 2_000, kitchen })
const withPickup = { enabled: true, text: 'Amir Temur 12', landmark: null, note: null, point: null }

const blank = { addressText: null, entrance: null, floor: null, apartment: null, landmark: null, note: null }
const order = (overrides: Partial<Order> = {}): Order => ({
  id: 31, menuId: 5, customerId: 21, customerName: 'Dilnoza', customerPhone: null, addressId: 3, addressName: 'IT Park',
  address: { kind: 'shared', name: 'IT Park', ...itPark, ...blank },
  status: 'accepted', items: [{ menuItemId: 11, name: 'Plov', qty: 2, unitPrice: 30_000, lineTotal: 60_000 }],
  subtotal: 60_000, deliveryFee: 7_000, discount: 0, total: 67_000, paymentMethod: 'cash', paidStatus: 'unpaid', comment: null,
  createdAt: '2026-12-05T04:00:00Z', paid: 0, fulfillment: 'delivery', deliveryKm: null, customerPaysDriver: false, readyAt: null,
  ...overrides,
})

/** The form as it opens on `order()`: nothing changed yet. */
const draft = (overrides: Partial<OrderDraft> = {}): OrderDraft => ({
  pickup: false, addressId: 3, place: itPark, lines: [{ menuItemId: 11, qty: 2 }], subtotal: 60_000, typedFee: null, ...overrides,
})
const three = { lines: [{ menuItemId: 11, qty: 3 }], subtotal: 90_000 }

describe('orderDelivery: the fee the server will write (OrderChangeRules, OrderDelivery)', () => {
  it("a new order is priced by today's terms", () => {
    expect(orderDelivery(cookTerms(), draft())).toMatchObject({ kind: 'fee', fee: 5_000 })
    expect(orderDelivery(byKm, draft())).toMatchObject({ kind: 'fee', fee: 21_000, distanceKm: 5.5 })
    expect(orderDelivery({ ...byKm, maxRadiusKm: 5 }, draft())).toMatchObject({ kind: 'outside' })
    expect(orderDelivery({ ...byKm, freeFromPortions: 2 }, draft())).toMatchObject({ kind: 'free', fee: 0 })
    expect(orderDelivery(cookTerms({ mode: 'taxi' }), draft())).toMatchObject({ kind: 'taxi', fee: 0, customerPaysDriver: true })
  })

  it('the free distance works for a fixed fee too', () => {
    const nearFree = cookTerms({ kitchen, freeWithinKm: 4 })
    expect(orderDelivery(nearFree, draft({ place: chorsu }))).toMatchObject({ kind: 'free' })
    expect(orderDelivery(nearFree, draft())).toMatchObject({ kind: 'fee', fee: 5_000 })
  })

  it('without a map point the fee is the typed one, and unknown until it is typed', () => {
    expect(orderDelivery(byKm, draft({ place: noPoint }))).toMatchObject({ kind: 'needs_point' })
    expect(orderDelivery(byKm, draft({ place: noPoint, typedFee: 12_000 }))).toMatchObject({ kind: 'fee', fee: 12_000, distanceKm: null })
    expect(orderDelivery(byKm, draft({ addressId: null, place: null }))).toMatchObject({ kind: 'needs_point' })
    // Only distance terms take a typed fee.
    expect(orderDelivery(cookTerms(), draft({ place: noPoint, typedFee: 12_000 }))).toMatchObject({ kind: 'fee', fee: 5_000 })
  })

  it('an order keeps its fee until something that moves it changes', () => {
    for (const terms of [cookTerms(), byKm]) expect(orderDelivery(terms, draft(), order())).toMatchObject({ kind: 'fee', fee: 7_000 })
    expect(orderDelivery(cookTerms(), draft(three), order())).toMatchObject({ kind: 'fee', fee: 5_000 })
    expect(orderDelivery(cookTerms(), draft({ addressId: 4, place: chorsu }), order())).toMatchObject({ kind: 'fee', fee: 5_000 })
    expect(orderDelivery(cookTerms({ pickup: withPickup }), draft({ pickup: true, addressId: null, place: null }), order())).toMatchObject({ kind: 'pickup', fee: 0 })
  })

  it('a typed fee is a new one only where the fee is typed', () => {
    const unmarked = order({ address: { kind: 'personal', name: 'Uy', ...noPoint, ...blank } })
    expect(orderDelivery(byKm, draft({ place: noPoint, typedFee: 7_000 }), unmarked)).toMatchObject({ kind: 'fee', fee: 7_000 })
    expect(orderDelivery(byKm, draft({ place: noPoint, typedFee: 9_000 }), unmarked)).toMatchObject({ kind: 'fee', fee: 9_000 })
    expect(orderDelivery(byKm, draft({ place: noPoint }), unmarked)).toMatchObject({ kind: 'needs_point' })
    expect(orderDelivery(byKm, draft({ typedFee: 9_000 }), order())).toMatchObject({ kind: 'fee', fee: 7_000 })
  })

  it('after the close the fee stays whatever changes', () => {
    expect(orderDelivery(cookTerms(), draft(three), order(), true)).toMatchObject({ kind: 'fee', fee: 7_000 })
  })

  it('a frozen delivery reads as it was placed: free, by taxi, picked up', () => {
    expect(orderDelivery(cookTerms(), draft(), order({ deliveryFee: 0 }))).toMatchObject({ kind: 'free' })
    expect(orderDelivery(cookTerms(), draft(), order({ deliveryFee: 0, fulfillment: 'taxi', customerPaysDriver: true }))).toMatchObject({ kind: 'taxi', taxi: true })
    expect(orderDelivery(cookTerms(), draft(), order({ deliveryFee: 0, fulfillment: 'taxi' }))).toMatchObject({ kind: 'free', taxi: true })
    // The cook has stopped offering pickup since: an unchanged order stays one.
    const pickedUp = order({ deliveryFee: 0, fulfillment: 'pickup', addressId: null })
    expect(orderDelivery(cookTerms(), draft({ pickup: true, addressId: null, place: null }), pickedUp)).toMatchObject({ kind: 'pickup' })
    expect(orderDelivery(cookTerms(), draft({ pickup: true, addressId: null, place: null, ...three }), pickedUp)).toMatchObject({ kind: 'pickup_unavailable' })
  })

  it("an address hidden from an admin: the order's own km, else only the server can tell", () => {
    const hidden = { ...noPoint, hidden: true }
    const placed = order({ address: { kind: 'personal', name: null, ...noPoint, ...blank, hidden: true }, deliveryKm: 3.2 })
    expect(orderDelivery(byKm, draft({ place: hidden, ...three }), placed)).toMatchObject({ kind: 'fee', fee: 16_400 })
    expect(orderDelivery(byKm, draft({ place: hidden, ...three }), { ...placed, deliveryKm: null })).toBeNull()
    expect(orderDelivery(byKm, draft({ place: hidden, addressId: 30 }), placed)).toBeNull()
    expect(orderDelivery(byKm, draft({ place: hidden }))).toBeNull()
    // A fixed fee needs no distance, hidden or not.
    expect(orderDelivery(cookTerms(), draft({ place: hidden }))).toMatchObject({ kind: 'fee', fee: 5_000 })
    expect(orderKm(cookTerms(), draft({ place: hidden }))).toBeNull()
  })
})
