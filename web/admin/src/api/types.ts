/** Shapes of the admin API (`src/Api/Admin/*.cs`): camelCase, enums as snake_case, money in whole so'm. */

export const COOK_STATUSES = ['trial', 'active', 'past_due', 'suspended', 'churned'] as const
export type CookStatus = (typeof COOK_STATUSES)[number]

export const ACTIVITIES = ['weekly_active', 'at_risk', 'inactive'] as const
export type Activity = (typeof ACTIVITIES)[number]

export const COOK_SORTS = [
  'name',
  'status',
  'trial_ends_at',
  'orders_7_days',
  'last_activity',
  'streak',
  'debt',
] as const
export type CookSort = (typeof COOK_SORTS)[number]
export type SortDir = 'asc' | 'desc'

export type MenuStatus = 'draft' | 'scheduled' | 'open' | 'closed' | 'delivered' | 'cancelled'

export type AttentionKind = 'no_menu' | 'trial_ending' | 'payment_overdue' | 'bot_removed' | 'errors'

export type DashboardKpis = {
  activeToday: number
  activeWeek: number
  cooks: number
  ordersToday: number
  gmvToday: number
  mrr: number
  trials: number
  overdueCooks: number
  overdueAmount: number
}

export type PlatformDay = {
  date: string
  orders: number
  gmv: number
  activeCooks: number
}

export type AttentionItem = {
  kind: AttentionKind
  cookId: number | null
  cookName: string | null
  days?: number | null
  amount?: number | null
  group?: string | null
  count?: number | null
  at?: string | null
}

export type DashboardResponse = {
  kpis: DashboardKpis
  days: PlatformDay[]
  attention: AttentionItem[]
}

export type CookListItem = {
  id: number
  name: string
  phone: string | null
  district: string | null
  status: CookStatus
  planId: number | null
  planName: string | null
  trialEndsAt: string | null
  source: string | null
  orders7Days: number
  lastActivity: string | null
  activeStreak: number
  platformDebt: number
  weeklyActive: boolean
  missedMenuDays: number
}

export type CookListResponse = {
  items: CookListItem[]
  sources: string[]
}

export type CookListQuery = {
  status?: CookStatus
  planId?: number
  activity?: Activity
  source?: string
  q?: string
  sort?: CookSort
  dir?: SortDir
}

export type Plan = {
  id: number
  name: string
  monthlyPrice: number
  perOrderPrice: number
  trialDays: number
  active: boolean
  /** Cooks on this plan (`PlanEndpoints`). */
  cooks: number
}

export type CookDetail = {
  id: number
  name: string
  phone: string | null
  district: string | null
  status: CookStatus
  planId: number | null
  planName: string | null
  trialEndsAt: string | null
  source: string | null
  notes: string | null
  createdAt: string
  photoUrl: string | null
  telegramUsername: string | null
  botUsername: string | null
  lastActivity: string | null
  orders7Days: number
  activeStreak: number
  platformDebt: number
  /** `https://t.me/<username>`, the owner's `https://t.me/+<phone>`, or null (support, no username). */
  telegramLink: string | null
}

export type UpdateCookRequest = {
  status: CookStatus
  planId: number | null
  source: string | null
  notes: string | null
}

export type ActivityDay = {
  date: string
  orders: number
  gmv: number
  menuPublished: boolean
  active: boolean
}

export type ActivityMenu = {
  id: number
  date: string
  status: MenuStatus
  orders: number
  gmv: number
}

export type TopDish = {
  name: string
  qty: number
  revenue: number
}

export type CookActivityResponse = {
  days: ActivityDay[]
  menus: ActivityMenu[]
  orders: number
  gmv: number
  averageCheck: number
  uniqueCustomers: number
  topDishes: TopDish[]
}

export type InviteResponse = {
  id: number
  type: 'cook' | 'admin'
  link: string
  expiresAt: string
}

/** Notes are capped on the server (`AdminCookEndpoints.MaxNotesLength`). */
export const MAX_NOTES_LENGTH = 2000
export const MAX_TRIAL_EXTENSION_DAYS = 90

/* Step 11 billing (`InvoiceEndpoints`, `PlanEndpoints`, `BillingSettingsEndpoints`, `BillingReport`). Owner only. */

export const PAYMENT_METHODS = ['cash', 'card', 'click', 'payme'] as const
export type PaymentMethod = (typeof PAYMENT_METHODS)[number]

export type InvoiceStatus = 'pending' | 'paid' | 'cancelled'

/** The list filter: `overdue` is pending past its due time. */
export const INVOICE_FILTERS = ['pending', 'overdue', 'paid', 'cancelled'] as const
export type InvoiceFilter = (typeof INVOICE_FILTERS)[number]

export type InvoiceListItem = {
  id: number
  cookId: number
  cookName: string
  cookStatus: CookStatus
  /** `yyyy-MM-dd`, the billed month's first day. */
  periodStart: string
  /** `yyyy-MM-dd`, the next month's first day (exclusive). */
  periodEnd: string
  amount: number
  monthlyPrice: number
  perOrderPrice: number
  orderCount: number
  status: InvoiceStatus
  overdue: boolean
  dueAt: string
  paidAt: string | null
  method: PaymentMethod | null
  createdAt: string
}

export type InvoiceListResponse = {
  items: InvoiceListItem[]
  total: number
  page: number
  pageSize: number
}

export type InvoiceListQuery = {
  status?: InvoiceFilter
  /** `yyyy-MM`. */
  period?: string
  cookId?: number
  page?: number
}

export type InvoiceActionResponse = {
  id: number
  cookId: number
  amount: number
  status: InvoiceStatus
  paidAt: string | null
  method: PaymentMethod | null
  cookStatus: CookStatus
}

export type PlanRequest = {
  name: string
  monthlyPrice: number
  perOrderPrice: number
  trialDays: number
  active?: boolean
}

export type BillingSettings = {
  cardNumber: string | null
  cardHolder: string | null
  dueDays: number
}

export type BillingReportMonth = { month: string; received: number; billed: number }

export type BillingDebtor = {
  cookId: number
  cookName: string
  cookStatus: CookStatus
  amount: number
  invoices: number
  oldestDueAt: string
}

export type BillingReportResponse = {
  months: BillingReportMonth[]
  expected: number
  arrears: number
  debtors: BillingDebtor[]
}

/** Server limits (`PlanRules`, `BillingRules`, `InvoiceEndpoints`). */
export const MAX_PLAN_NAME_LENGTH = 64
export const MAX_MONTHLY_PRICE = 10_000_000
export const MAX_PER_ORDER_PRICE = 100_000
export const MAX_PLAN_TRIAL_DAYS = 90
export const MAX_DUE_DAYS = 60
export const MAX_CANCEL_REASON_LENGTH = 500
export const MAX_CARD_HOLDER_LENGTH = 64
