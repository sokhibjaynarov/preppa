// Shapes of the customer API (src/Api/Customers/CustomerContracts.cs). Enum values are the database's snake_case text.

import type {
  AddressFields,
  AddressKind,
  AddressSnapshot,
  DeliveryMode,
  DeliveryPoint,
  DishCategory,
  Language,
  MenuItemKind,
  MenuSellMode,
  MenuStatus,
  OrderFulfillment,
  OrderStatus,
  PaymentMethod,
  SetComponent,
} from './types.ts'

/**
 * An address as the customer sees it: their own personal one or a shared one they may use (never its contact person).
 * `distanceKm`: straight-line km from the kitchen (0.1 km), only when the cook's terms use distance; the cart quotes the
 * fee from it, the same way the server does.
 */
export type CustomerAddress = AddressFields & { id: number; kind: AddressKind; isDefault: boolean; distanceKm?: number | null }

/** Where to pick an order up (shown only when the cook turned pickup on). */
export type CustomerPickup = { text: string; landmark: string | null; note: string | null; point: DeliveryPoint | null }

/**
 * Step 19: the cook's delivery terms as a customer sees them (never the kitchen point). Fees outside the mode are 0, the
 * radius is set only in distance mode, `pickup` is null when the cook does not offer it.
 */
export type CustomerDeliveryTerms = {
  mode: DeliveryMode
  fixedFee: number
  baseFee: number
  perKmFee: number
  maxRadiusKm: number | null
  freeFromSubtotal: number | null
  freeFromPortions: number | null
  freeWithinKm: number | null
  pickup: CustomerPickup | null
}

/** A personal address from the form; `clientRequestId` makes a second "Saqlash" create nothing new. */
export type CustomerAddressInput = AddressFields & { clientRequestId?: string }

/** `remindersEnabled`: the deadline reminder. */
export type CustomerProfile = { id: number; address: CustomerAddress | null; canMessage: boolean; remindersEnabled: boolean }

export type CustomerMe = {
  /**
   * `botUsername`: the cook's bot, whose chat the map fallback opens. `card`: where a card transfer goes (step 16); null:
   * the cook set no card, so "Karta" is not offered.
   */
  cook: {
    name: string
    photoUrl: string | null
    botUsername: string | null
    card?: PaymentCard | null
    /** Step 19: the delivery terms, the same for every address. */
    delivery?: CustomerDeliveryTerms | null
  }
  user: { firstName: string; phone: string | null; language: Language }
  phoneVerified: boolean
  profile: CustomerProfile | null
  /** The cook's read-only "customer view" session. */
  isPreview: boolean
}

export type CustomerProfilePatch = {
  firstName?: string
  language?: Language
  remindersEnabled?: boolean
  addressId?: number
  group?: string
}

/** One dish of a set on the customer's menu (step 17), with its count in one set. */
export type CustomerSetComponent = { dishId: number; name: string; category: DishCategory; qty: number; photoUrl: string | null }

/**
 * A dish or (step 17) a set on the customer's menu. A set has no dish or category; `remaining` is what the shared portion
 * pool allows; `saving` is set only when positive; `soldOutReason` says why a set ran out (`set` or the dish's name).
 */
export type CustomerMenuItem = {
  id: number
  dishId: number | null
  kind?: MenuItemKind
  setId?: number | null
  name: string
  description: string | null
  category: DishCategory | null
  photoUrl: string | null
  price: number
  remaining: number | null
  soldOut: boolean
  components?: CustomerSetComponent[] | null
  separateSum?: number | null
  saving?: number | null
  soldOutReason?: string | null
  /** Cook bonuses given free with each portion (names, in the cook's order). */
  bonuses?: string[] | null
}

export type CustomerMenu = {
  id: number
  date: string
  deadlineAt: string
  deliveryFrom: string | null
  deliveryTo: string | null
  status: MenuStatus
  acceptingOrders: boolean
  items: CustomerMenuItem[]
  myOrderId: number | null
  sellMode?: MenuSellMode
}

/** One day chip of the menu screen (`GET /api/customer/menus/available`). */
export type CustomerMenuDay = {
  id: number
  date: string
  status: MenuStatus
  deadlineAt: string
  acceptingOrders: boolean
  /** The customer's own live order of that menu: the chip's check mark. */
  myOrderId: number | null
}

export type CustomerMenuDays = {
  /** Tashkent date by the server's clock: "Bugun" / "Ertaga" are counted from it, not from the phone's clock. */
  today: string
  menus: CustomerMenuDay[]
}

/** A dish of "Barcha taomlar" (`GET /api/customer/dishes`): read-only, it cannot be ordered outside a menu. */
export type CustomerDish = {
  id: number
  name: string
  description: string | null
  category: DishCategory
  photoUrl: string | null
  price: number
}

export type CustomerOrderItem = {
  menuItemId: number
  dishId: number | null
  name: string
  qty: number
  unitPrice: number
  lineTotal: number
  kind?: MenuItemKind
  setId?: number | null
  components?: SetComponent[] | null
  /** Cook bonuses: the order's copy, one each per portion. */
  bonuses?: string[] | null
}

/** The cook's card (step 16): 16 digits, the holder's name and the bank as the cook wrote them. */
export type PaymentCard = { number: string; holder: string | null; bank?: string | null }

export type ReceiptStatus = 'pending' | 'confirmed' | 'rejected'

/** A card receipt the customer sent; `cardLast4`: the card it was sent for. */
export type CustomerReceipt = {
  id: number
  status: ReceiptStatus
  amountAtUpload: number
  cardLast4: string | null
  cardHolder: string | null
  rejectReason: string | null
  createdAt: string
  decidedAt: string | null
  /** Turned down by the system (the order was cancelled or moved off card), not by the cook. */
  rejectedBySystem?: boolean
}

export type CustomerOrder = {
  id: number
  menuId: number
  menuDate: string
  deadlineAt: string
  status: OrderStatus
  editable: boolean
  /** Null on a pickup order (`address` is then the pickup place's copy). */
  addressId: number | null
  addressName: string
  address: AddressSnapshot
  items: CustomerOrderItem[]
  subtotal: number
  deliveryFee: number
  discount: number
  total: number
  paymentMethod: PaymentMethod
  paidStatus: 'unpaid' | 'paid'
  comment: string | null
  createdAt: string
  /** Step 16: the receipts sent for this order, newest first. */
  receipts?: CustomerReceipt[]
  /** Receipts that may still be sent (5 per order). */
  receiptAttemptsLeft?: number
  /** Step 19: courier, taxi or pickup. */
  fulfillment: OrderFulfillment
  deliveryKm: number | null
  /** Taxi: the customer pays the driver (not in the total). */
  customerPaysDriver: boolean
  /** Pickup: when the cook said it is ready. */
  readyAt: string | null
  /** Changes with everything an edit can change; an edit sends back the one its cart was filled from (409 `order_changed`). */
  version?: string | null
}

export type CustomerPlacedOrder = { order: CustomerOrder }

export type CustomerOrdersPage = { orders: CustomerOrder[]; nextBefore: number | null }

/** `debt`: what the customer still has to pay; cash a courier already took counts as paid (owner, 2026-12-08). */
export type CustomerBalance = {
  debt: number
  card: PaymentCard | null
}

export type OrderLineInput = { menuItemId: number; qty: number }
