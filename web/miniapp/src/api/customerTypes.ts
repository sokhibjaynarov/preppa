// Shapes of the customer API (src/Api/Customers/CustomerContracts.cs). Enum values are the database's snake_case text.

import type {
  AddressFields,
  AddressKind,
  AddressSnapshot,
  BonusProgress,
  DishCategory,
  Language,
  MenuItemKind,
  MenuSellMode,
  MenuStatus,
  OrderStatus,
  PaymentMethod,
  SetComponent,
} from './types.ts'

/**
 * An address as the customer sees it: their own personal one or a shared one they may use (never its contact person).
 * `deliveryFee`: the shared address's own fee, or the cook's default fee for a personal one.
 */
export type CustomerAddress = AddressFields & { id: number; kind: AddressKind; deliveryFee: number; isDefault: boolean; hasBonuses: boolean }

/** A personal address from the form; `clientRequestId` makes a second "Saqlash" create nothing new. */
export type CustomerAddressInput = AddressFields & { clientRequestId?: string }

/** `remindersEnabled`: the deadline reminder; `debtRemindersEnabled`: the cook's weekly debt reminder may reach the customer. */
export type CustomerProfile = { id: number; address: CustomerAddress | null; canMessage: boolean; remindersEnabled: boolean; debtRemindersEnabled: boolean }

export type CustomerMe = {
  /**
   * `botUsername`: the cook's bot, whose chat the map fallback opens. `debtRemindersEnabled`: the cook sends the weekly
   * debt reminder (the profile shows its switch only then). `card`: where a card transfer goes (step 16); null: the cook
   * set no card, so "Karta" is not offered.
   */
  cook: {
    name: string
    photoUrl: string | null
    creditAllowed: boolean
    botUsername: string | null
    debtRemindersEnabled: boolean
    card?: PaymentCard | null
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
  debtRemindersEnabled?: boolean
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
}

export type CustomerAddressProgress = { addressId: number; name: string; floor: string | null; orders: number; bonuses: BonusProgress[] }

export type CustomerMenu = {
  id: number
  date: string
  deadlineAt: string
  deliveryFrom: string | null
  deliveryTo: string | null
  status: MenuStatus
  acceptingOrders: boolean
  items: CustomerMenuItem[]
  progress: CustomerAddressProgress | null
  myOrderId: number | null
  sellMode?: MenuSellMode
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
}

export type CustomerOrder = {
  id: number
  menuId: number
  menuDate: string
  deadlineAt: string
  status: OrderStatus
  editable: boolean
  addressId: number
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
}

export type CustomerPlacedOrder = { order: CustomerOrder; creditLimitExceeded: boolean }

export type CustomerOrdersPage = { orders: CustomerOrder[]; nextBefore: number | null }

export type CustomerBalance = {
  debt: number
  ledgerBalance: number
  openCreditOrders: number
  creditLimit: number | null
  card: PaymentCard | null
}

export type OrderLineInput = { menuItemId: number; qty: number }
