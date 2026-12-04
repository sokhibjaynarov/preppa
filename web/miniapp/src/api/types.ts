// Shapes of the cook API (src/Api/Cooks). Enum values are the database's snake_case text.

export type DishCategory = 'first_course' | 'second_course' | 'salad' | 'drink' | 'dessert'
export const dishCategories: DishCategory[] = ['first_course', 'second_course', 'salad', 'drink', 'dessert']

export type Dish = {
  id: number
  name: string
  description: string | null
  category: DishCategory
  price: number
  defaultLimit: number | null
  archived: boolean
  photoUrl: string | null
}

export type DishInput = Pick<Dish, 'name' | 'description' | 'category' | 'price' | 'defaultLimit'>

export type MenuStatus = 'draft' | 'scheduled' | 'open' | 'closed' | 'delivered' | 'cancelled'
export type MenuPostStatus = 'pending' | 'posted' | 'failed'

export type MenuItem = {
  id: number
  dishId: number
  name: string
  category: DishCategory
  photoUrl: string | null
  price: number
  portionLimit: number | null
  soldCount: number
  soldOut: boolean
}

export type MenuPost = { groupId: number; title: string; status: MenuPostStatus; error: string | null }

export type Menu = {
  id: number
  date: string
  deadlineAt: string
  deliveryFrom: string | null
  deliveryTo: string | null
  status: MenuStatus
  publishAt: string | null
  items: MenuItem[]
  posts: MenuPost[]
}

export type MenuItemInput = { dishId: number; price: number; portionLimit: number | null }

/** Times are Asia/Tashkent wall clock, "HH:mm". */
export type MenuInput = {
  date: string
  deadline: string
  deliveryFrom: string | null
  deliveryTo: string | null
  items: MenuItemInput[]
}

export type CopiedMenu = { menu: Menu; groupIds: number[] }

export type Office = {
  id: number
  name: string
  address: string | null
  lat: number | null
  lng: number | null
  floorNote: string | null
  contactName: string | null
  contactPhone: string | null
  deliveryFee: number
  active: boolean
}

export type OfficeInput = Omit<Office, 'id' | 'active'>

export type BonusType = 'free_delivery' | 'gift' | 'discount'

export type BonusRule = {
  id: number
  officeId: number | null
  type: BonusType
  threshold: number
  giftText: string | null
  discountPercent: number | null
  active: boolean
}

export type BonusRuleInput = Omit<BonusRule, 'id'>

export type Language = 'uz' | 'ru'

export type Group = {
  id: number
  chatId: number
  title: string
  memberCount: number | null
  botStatus: 'member' | 'administrator' | 'restricted' | 'left' | 'kicked'
  linked: boolean
  linkedAt: string
  botRemovedAt: string | null
  language: Language
  officeIds: number[]
}

export type Customer = { id: number; userId: number; firstName: string; phone: string | null; officeId: number | null }

export type PaymentMethod = 'cash' | 'card' | 'credit'
export type OrderStatus = 'accepted' | 'preparing' | 'on_the_way' | 'delivered' | 'cancelled'

export type OrderItem = { menuItemId: number; name: string; qty: number; unitPrice: number; lineTotal: number }

export type Order = {
  id: number
  menuId: number
  customerId: number
  customerName: string
  customerPhone: string | null
  officeId: number
  officeName: string
  status: OrderStatus
  items: OrderItem[]
  subtotal: number
  deliveryFee: number
  discount: number
  total: number
  paymentMethod: PaymentMethod
  paidStatus: 'unpaid' | 'paid'
  comment: string | null
  createdAt: string
}

export type PlacedOrder = { order: Order; creditLimitExceeded: boolean }

export type MenuOrders = {
  orders: Order[]
  dishes: { menuItemId: number; name: string; qty: number }[]
  offices: { officeId: number; name: string; orders: number; total: number }[]
}

export type BonusProgress = {
  ruleId: number
  type: BonusType
  threshold: number
  reached: boolean
  remaining: number
  giftText: string | null
  discountPercent: number | null
}

export type Today = {
  date: string
  menu: Menu | null
  orders: number
  total: number
  offices: { officeId: number; name: string; orders: number; bonuses: BonusProgress[] }[]
}

export type StartChecklist = {
  botReady: boolean
  botUsername: string | null
  mainMiniApp: boolean
  groupLinkCreated: boolean
  groups: number
  offices: number
  dishes: number
  menuCreated: boolean
}

export type CookSettings = {
  displayName: string
  photoUrl: string | null
  district: string | null
  workDays: number[]
  defaultDeadline: string | null
  defaultDeliveryFrom: string | null
  defaultDeliveryTo: string | null
  cardNumber: string | null
  cardHolder: string | null
  creditAllowed: boolean
  creditBlock: boolean
  language: Language
  /** The platform bot tells the cook about every new order (else only the deadline summary). */
  notifyEachOrder: boolean
  subscription: {
    status: string
    trialEndsAt: string | null
    planName: string | null
    monthlyPrice: number | null
    perOrderPrice: number | null
  }
  bot: { username: string; status: string; hasMainWebApp: boolean } | null
}

export type CookSettingsInput = Pick<
  CookSettings,
  'workDays' | 'defaultDeadline' | 'defaultDeliveryFrom' | 'defaultDeliveryTo' | 'cardNumber' | 'cardHolder' | 'creditAllowed' | 'creditBlock' | 'language' | 'notifyEachOrder'
>

export type SummaryLine = { menuItemId: number; name: string; qty: number }

export type SummaryOrder = {
  orderId: number
  customerName: string
  items: SummaryLine[]
  comment: string | null
  gifts: string[]
  total: number
  paymentMethod: PaymentMethod
  paidStatus: 'unpaid' | 'paid'
  /** Added by the cook after the close. */
  late: boolean
}

export type SummaryOffice = {
  officeId: number
  name: string
  address: string | null
  floorNote: string | null
  contactName: string | null
  contactPhone: string | null
  orders: number
  total: number
  /** Unpaid cash orders: what the courier collects here. */
  cash: number
  packing: SummaryOrder[]
}

/** The deadline summary (SPEC "Oshpaz paneli" 6): final once the menu closed, else the current state. */
export type MenuSummary = {
  menuId: number
  date: string
  status: MenuStatus
  final: boolean
  orders: number
  total: number
  kitchen: SummaryLine[]
  offices: SummaryOffice[]
}

export type MarkedPaid = { paidOrderIds: number[] }
