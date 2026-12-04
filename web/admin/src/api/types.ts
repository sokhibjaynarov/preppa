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
