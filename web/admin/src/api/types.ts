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
  /** False for a cook made in the panel and not handed over yet ("Egasi yo‘q"). */
  hasOwner: boolean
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
  /** False for a cook made in the panel and not handed over yet ("Egasi yo‘q"). */
  hasOwner: boolean
}

/** Only what changed is sent; the `expected…` fields make the server refuse (409) when the cook moved meanwhile. */
export type UpdateCookRequest = {
  status?: CookStatus
  expectedStatus?: CookStatus
  planId?: number | null
  expectedPlanId?: number | null
  source?: string | null
  notes?: string | null
}

/** `expectedTrialEndsAt`: refused (409) when the trial's end moved meanwhile. */
export type ExtendTrialRequest = { days: number; expectedTrialEndsAt?: string }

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

/** An open invite in the owner's list: never the token or the link. */
export type ActiveInvite = {
  id: number
  type: 'cook' | 'admin' | 'cook_handover'
  createdByName: string
  createdAt: string
  expiresAt: string
  /** A handover link names its cook (cook handover PR2). */
  cookId?: number | null
  cookName?: string | null
}

export type ActiveInvitesResponse = { items: ActiveInvite[] }

/** "Oshpazga topshirish" (cook handover PR2): the last handover link of a cook, never its token or link. */
export type HandoverState = {
  state: 'none' | 'open' | 'expired' | 'used'
  inviteId: number | null
  createdByName: string | null
  createdAt: string | null
  expiresAt: string | null
  /** Masked for support. */
  expectedPhone: string | null
  usedAt: string | null
  usedByName: string | null
  usedByUsername: string | null
}

/** The link is in this answer only: the server never returns it again. */
export type HandoverLinkResponse = {
  inviteId: number
  link: string
  expiresAt: string
}

export type InviteResponse = {
  id: number
  type: ActiveInvite['type']
  link: string
  expiresAt: string
}

/** Notes are capped on the server (`AdminCookEdits.MaxNotesLength`). */
export const MAX_NOTES_LENGTH = 2000
export const MAX_TRIAL_EXTENSION_DAYS = 90

/** "Oshpaz yaratish": name (the future bot name, Telegram's limit) and district, as the API checks them. */
export const MAX_COOK_NAME_LENGTH = 64
export const MAX_COOK_DISTRICT_LENGTH = 64

export type CreateCookRequest = {
  /** The dialog's own: sent again after a lost answer, it gets the cook it made, not a second one. */
  clientRequestId: string
  name: string
  district: string
  photo: File | null
}

/* Step 11 billing (`InvoiceEndpoints`, `PlanEndpoints`, `BillingSettingsEndpoints`, `BillingReport`). Owner only. */

export const PAYMENT_METHODS = ['cash', 'card', 'click', 'payme'] as const
export type PaymentMethod = (typeof PAYMENT_METHODS)[number]

/** Step 19c: every way an invoice can be paid. The owner marks only PAYMENT_METHODS by hand; the apps also come from WLCM. */
export const INVOICE_METHODS = ['cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr'] as const
export type InvoiceMethod = (typeof INVOICE_METHODS)[number]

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
  method: InvoiceMethod | null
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
  method: InvoiceMethod | null
  cookStatus: CookStatus
}

export type CreatePlanRequest = {
  name: string
  monthlyPrice: number
  perOrderPrice: number
  trialDays: number
}

/** A new plan is on; an edit says whether it stays on. */
export type UpdatePlanRequest = CreatePlanRequest & { active: boolean }

export type BillingSettings = {
  cardNumber: string | null
  cardHolder: string | null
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

export type CookBotStatus = 'active' | 'token_revoked' | 'disabled'
export type BotSetupStepKind =
  | 'webhook'
  | 'name'
  | 'description'
  | 'short_description'
  | 'photo'
  | 'commands'
  | 'menu_button'
  | 'settings'
export type GroupBotStatus = 'member' | 'administrator' | 'restricted' | 'left' | 'kicked'
export type MenuPostStatus = 'pending' | 'posted' | 'failed'

/** `webhook_checks`: the latest `getWebhookInfo` result of one bot (also used by the monitoring page). */
export type WebhookCheck = {
  botId: number
  checkedAt: string
  pendingUpdateCount: number
  lastErrorAt: string | null
  lastErrorMessage: string | null
  urlMatches: boolean
  checkError: string | null
}

export type BotError = {
  createdAt: string
  cookId: number | null
  cookName: string | null
  botId: number
  chatId: number | null
  method: string
  errorCode: number | null
  description: string | null
}

export type BotErrorsResponse = { items: BotError[]; total: number }

export type BotErrorsQuery = {
  cookId?: number
  errorCode?: number
  from?: string
  to?: string
  page?: number
}

export type WebhookMonitor = WebhookCheck & {
  botUsername: string | null
  cookId: number | null
  cookName: string | null
}

export type RecurringJob = {
  id: string
  cron: string | null
  lastRunAt: string | null
  lastState: string | null
  nextRunAt: string | null
  lastError: string | null
}

/** The bots' message queue: what waits, since when, and what was given up in the last 24 hours. */
export type OutboxState = { pending: number; oldestPendingAt: string | null; failedLastDay: number }

export type MonitoringResponse = {
  webhooks: WebhookMonitor[]
  outbox: OutboxState
  jobs: { available: boolean; items: RecurringJob[] }
}

export type BotSetupStep = { kind: BotSetupStepKind; done: boolean; lastError: string | null }

export type CookBot = {
  username: string
  status: CookBotStatus
  hasMainWebApp: boolean | null
  setupSteps: BotSetupStep[]
  webhook: WebhookCheck | null
}

export type CookGroup = {
  id: number
  title: string
  memberCount: number | null
  botStatus: GroupBotStatus
  botRemovedAt: string | null
  linkedAt: string
  addressCount: number
  lastPost: { status: MenuPostStatus; postedAt: string | null; error: string | null } | null
}

export type CookBotResponse = { bot: CookBot | null; groups: CookGroup[] }

/** From a visit of the cook's public site to an order, over 30 days; the first three are an estimate. */
export type SiteFunnel = { visits: number; carts: number; cartsOpened: number; orders: number }

/** The cook's public site (21-qadam). `hostSuffix` null: this server has no sites; `slug` null: the cook has made none. */
export type CookSite = {
  hostSuffix: string | null
  slug: string | null
  suggestion: string | null
  url: string | null
  enabled: boolean
  about: string | null
  instagram: string | null
  updatedAt: string | null
  oldSlugs: string[]
  funnel: SiteFunnel
}

/** `expected…`: what the owner was looking at; when the site is no longer that, nothing is saved (409 `site_changed`). */
export type CookSiteUpdate = { slug: string; enabled: boolean; reason: string; expectedSlug: string | null; expectedEnabled: boolean }

export type CookSharedAddress = {
  id: number
  name: string
  active: boolean
  addressText: string | null
  contactName: string | null
  contactPhone: string | null
  orders: number
  menus: number
}

/** Personal addresses arrive only as two numbers. */
export type CookAddressesResponse = {
  days: number
  shared: CookSharedAddress[]
  personalCount: number
  personalOrders: number
}

export type AuditActorType = 'owner' | 'support' | 'cook' | 'courier' | 'system'

export type AuditEntry = {
  id: number
  createdAt: string
  actorType: AuditActorType
  actorName: string | null
  courierName: string | null
  cookId: number | null
  cookName: string | null
  impersonating: boolean
  action: string
  entity: string | null
  entityId: string | null
  reason: string | null
  before: unknown
  after: unknown
}

export type AuditResponse = { items: AuditEntry[]; total: number }

export type AuditQuery = {
  cookId?: number
  action?: string
  from?: string
  to?: string
  page?: number
}
/* Step 14: the platform-wide orders list (`AdminOrderEndpoints`). */

export const ORDER_STATUSES = ['accepted', 'preparing', 'on_the_way', 'delivered', 'cancelled'] as const
export type OrderStatus = (typeof ORDER_STATUSES)[number]
export const ORDER_PAID_FILTERS = ['paid', 'unpaid'] as const
export type OrderPaidStatus = (typeof ORDER_PAID_FILTERS)[number]
export const ORDER_ADDRESS_KINDS = ['shared', 'personal', 'pickup'] as const
export type OrderAddressKind = (typeof ORDER_ADDRESS_KINDS)[number]
export type OrderPaymentMethod = 'cash' | 'card'

export type AdminOrder = {
  id: number
  menuDate: string
  cookId: number
  cookName: string
  addressKind: OrderAddressKind
  /** Only a shared address has a name; a personal one never reaches the panel. */
  addressName: string | null
  customerName: string
  total: number
  status: OrderStatus
  paidStatus: OrderPaidStatus
  paymentMethod: OrderPaymentMethod
}

export type AdminOrdersResponse = { items: AdminOrder[]; total: number; sum: number }

/** `AdminOrderEndpoints.MaxDays`: the longest range of menu dates, both ends counted. */
export const MAX_ORDER_DAYS = 92

export type AdminOrdersQuery = {
  from: string
  to: string
  cookId?: number
  status?: OrderStatus
  paid?: OrderPaidStatus
  addressKind?: OrderAddressKind
  page?: number
}

/* Step 14: the owner's broadcast to cooks (`BroadcastEndpoints`). */

export const BROADCAST_AUDIENCES = ['all', 'active', 'trial', 'debtor'] as const
export type BroadcastAudience = (typeof BROADCAST_AUDIENCES)[number]
export type BroadcastStatus = 'draft' | 'sending' | 'sent'
export const MAX_BROADCAST_LENGTH = 4096

export type Broadcast = {
  id: number
  text: string
  audience: BroadcastAudience
  status: BroadcastStatus
  recipientCount: number
  /** The current text was sent to the owner as a test. */
  tested: boolean
  testedAt: string | null
  createdAt: string
  startedAt: string | null
  sent: number
  failed: number
  pending: number
}

export type BroadcastRequest = { text: string; audience: BroadcastAudience }
export type BroadcastSaved = { id: number; recipientCount: number }

/* Step 14: the Settings page (`PlatformSettingsEndpoints`, `AdminUserEndpoints`, `MessageTemplateEndpoints`). */

export const MAX_TRIAL_DAYS = 90
export const MAX_TEMPLATE_LENGTH = 4096

export type PlatformSettings = {
  trialDays: number
  invoiceDueDays: number
  /** Tashkent time, `HH:mm`. */
  nightlyReportTime: string
  /** ISO weekdays, 1 = Monday … 7 = Sunday. */
  defaultWorkDays: number[]
}

export type AdminUser = {
  id: number
  name: string
  username: string | null
  role: 'owner' | 'support'
  createdAt: string
  isSelf: boolean
}

export type AdminUsersResponse = { items: AdminUser[] }

export type TemplateLang = 'uz' | 'ru' | 'en'

export type MessageTemplate = { key: string; lang: TemplateLang; text: string; defaultText?: string | null; isDefault?: boolean }
export type MessageTemplatesResponse = { items: MessageTemplate[] }
export type MessageTemplateRequest = Pick<MessageTemplate, 'key' | 'lang' | 'text'>
