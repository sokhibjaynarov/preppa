// Shapes of the customer API (src/Api/Customers/CustomerContracts.cs). Enum values are the database's snake_case text.

import type { BonusProgress, DishCategory, Language, MenuStatus, OrderStatus, PaymentMethod } from './types.ts'

export type CustomerOffice = { id: number; name: string; address: string | null; floorNote: string | null; deliveryFee: number }

export type CustomerProfile = { id: number; office: CustomerOffice | null; canMessage: boolean; remindersEnabled: boolean }

export type CustomerMe = {
  cook: { name: string; photoUrl: string | null; creditAllowed: boolean }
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
  officeId?: number
  group?: string
}

export type CustomerMenuItem = {
  id: number
  dishId: number
  name: string
  description: string | null
  category: DishCategory
  photoUrl: string | null
  price: number
  remaining: number | null
  soldOut: boolean
}

export type CustomerOfficeProgress = { officeId: number; name: string; floorNote: string | null; orders: number; bonuses: BonusProgress[] }

export type CustomerMenu = {
  id: number
  date: string
  deadlineAt: string
  deliveryFrom: string | null
  deliveryTo: string | null
  status: MenuStatus
  acceptingOrders: boolean
  items: CustomerMenuItem[]
  progress: CustomerOfficeProgress | null
  myOrderId: number | null
}

export type CustomerOrderItem = { menuItemId: number; dishId: number; name: string; qty: number; unitPrice: number; lineTotal: number }

export type CustomerOrder = {
  id: number
  menuId: number
  menuDate: string
  deadlineAt: string
  status: OrderStatus
  editable: boolean
  officeId: number
  officeName: string
  items: CustomerOrderItem[]
  subtotal: number
  deliveryFee: number
  discount: number
  total: number
  paymentMethod: PaymentMethod
  paidStatus: 'unpaid' | 'paid'
  comment: string | null
  createdAt: string
}

export type CustomerPlacedOrder = { order: CustomerOrder; creditLimitExceeded: boolean }

export type CustomerOrdersPage = { orders: CustomerOrder[]; nextBefore: number | null }

export type CustomerBalance = {
  debt: number
  ledgerBalance: number
  openCreditOrders: number
  creditLimit: number | null
  card: { number: string; holder: string | null } | null
}

export type OrderLineInput = { menuItemId: number; qty: number }
