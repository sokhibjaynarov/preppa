// Written by `npm run contract` from web/contract/openapi.json: do not edit. If a type is wrong here, its C# record is.

export type ActiveInviteDto = {
  cookId: number | null
  cookName: string | null
  createdAt: string // date-time
  createdByName: string
  expiresAt: string // date-time
  id: number
  type: InviteType
}

export type ActiveInviteList = {
  items: ActiveInviteDto[]
}

export type ActivityDay = {
  active: boolean
  date: string // date
  gmv: number
  menuPublished: boolean
  orders: number
}

export type ActivityMenu = {
  date: string // date
  gmv: number
  id: number
  orders: number
  status: MenuStatus
}

export type AdminCookSiteRequest = {
  enabled: boolean
  expectedEnabled: boolean
  expectedSlug?: string | null
  reason?: string | null
  slug?: string | null
}

export type AdminCookSiteResponse = {
  about: string | null
  enabled: boolean
  funnel: SiteFunnel
  hostSuffix: string | null
  instagram: string | null
  oldSlugs: string[]
  slug: string | null
  suggestion: string | null
  updatedAt: string | null // date-time
  url: string | null
}

export type AdminLoginResponse = {
  expiresAt: string // date-time
  role: string
  token: string
  userId: number
}

export type AdminOrderDto = {
  addressKind: OrderAddressKind
  addressName: string | null
  cookId: number
  cookName: string
  customerName: string
  id: number
  menuDate: string
  paidStatus: PaidStatus
  paymentMethod: OrderPaymentMethod
  status: OrderStatus
  total: number
}

export type AdminOrderPage = {
  items: AdminOrderDto[]
  sum: number
  total: number
}

export type AdminRole = 'owner' | 'support'

export type AdminRoleRequest = {
  role?: string | null
}

export type AdminUserDto = {
  createdAt: string // date-time
  id: number
  isSelf: boolean
  name: string
  role: AdminRole
  username: string | null
}

export type AdminUserList = {
  items: AdminUserDto[]
}

export type AttentionItem = {
  amount: number | null
  at: string | null // date-time
  cookId: number | null
  cookName: string | null
  count: number | null
  days: number | null
  group: string | null
  kind: AttentionKind
}

export type AttentionKind = 'bot_removed' | 'errors' | 'no_menu' | 'payment_overdue' | 'trial_ending'

export type AuditActorType = 'cook' | 'courier' | 'owner' | 'support' | 'system'

export type AuditItemDto = {
  action: string
  actorName: string | null
  actorType: AuditActorType
  after: unknown
  before: unknown
  cookId: number | null
  cookName: string | null
  courierName: string | null
  createdAt: string // date-time
  entity: string | null
  entityId: string | null
  id: number
  impersonating: boolean
  reason: string | null
}

export type AuditPage = {
  items: AuditItemDto[]
  total: number
}

export type BillingDebtor = {
  amount: number
  cookId: number
  cookName: string
  cookStatus: CookStatus
  invoices: number
  oldestDueAt: string // date-time
}

export type BillingReportMonth = {
  billed: number
  month: string // date
  received: number
}

export type BillingReportResponse = {
  arrears: number
  debtors: BillingDebtor[]
  expected: number
  months: BillingReportMonth[]
}

export type BillingSettingsRequest = {
  cardHolder?: string | null
  cardNumber?: string | null
}

export type BillingSettingsResponse = {
  cardHolder: string | null
  cardNumber: string | null
}

export type BotErrorDto = {
  botId: number
  chatId: number | null
  cookId: number | null
  cookName: string | null
  createdAt: string // date-time
  description: string | null
  errorCode: number | null
  method: string
}

export type BotErrorPage = {
  items: BotErrorDto[]
  total: number
}

export type BotSetupStepDto = {
  done: boolean
  kind: BotSetupStepKind
  lastError: string | null
}

export type BotSetupStepKind = 'commands' | 'description' | 'menu_button' | 'name' | 'photo' | 'settings' | 'short_description' | 'webhook'

export type BroadcastAudience = 'active' | 'all' | 'debtor' | 'trial'

export type BroadcastDto = {
  audience: BroadcastAudience
  createdAt: string // date-time
  failed: number
  id: number
  pending: number
  recipientCount: number
  sent: number
  startedAt: string | null // date-time
  status: BroadcastStatus
  tested: boolean
  testedAt: string | null // date-time
  text: string
}

export type BroadcastRequest = {
  audience?: string | null
  text?: string | null
}

export type BroadcastSaved = {
  id: number
  recipientCount: number
}

export type BroadcastStatus = 'draft' | 'sending' | 'sent'

export type CancelInvoiceRequest = {
  reason?: string | null
}

export type ClientErrorRequest = {
  app?: string | null
  kind?: string | null
  message?: string | null
  route?: string | null
  stack?: string | null
}

export type CookActivityResponse = {
  averageCheck: number
  days: ActivityDay[]
  gmv: number
  menus: ActivityMenu[]
  orders: number
  topDishes: TopDish[]
  uniqueCustomers: number
}

export type CookAddressesResponse = {
  days: number
  personalCount: number
  personalOrders: number
  shared: CookSharedAddressDto[]
}

export type CookBlockRequest = {
  reason?: string | null
}

export type CookBotDto = {
  hasMainWebApp: boolean | null
  setupSteps: BotSetupStepDto[]
  status: CookBotStatus
  username: string
  webhook: WebhookCheckDto | null
}

export type CookBotResponse = {
  bot: CookBotDto | null
  groups: CookGroupDto[]
}

export type CookBotStatus = 'active' | 'disabled' | 'token_revoked'

export type CookDetailResponse = {
  activeStreak: number
  botUsername: string | null
  createdAt: string // date-time
  district: string | null
  hasOwner: boolean
  id: number
  lastActivity: string | null // date-time
  name: string
  notes: string | null
  orders7Days: number
  phone: string | null
  photoUrl: string | null
  planId: number | null
  planName: string | null
  platformDebt: number
  source: string | null
  status: CookStatus
  telegramLink: string | null
  telegramUsername: string | null
  trialEndsAt: string | null // date-time
}

export type CookGroupDto = {
  addressCount: number
  botRemovedAt: string | null // date-time
  botStatus: GroupBotStatus
  id: number
  lastPost: GroupLastPostDto | null
  linkedAt: string // date-time
  memberCount: number | null
  title: string
}

export type CookListItem = {
  activeStreak: number
  district: string | null
  hasOwner: boolean
  id: number
  lastActivity: string | null // date-time
  missedMenuDays: number
  name: string
  orders7Days: number
  phone: string | null
  planId: number | null
  planName: string | null
  platformDebt: number
  source: string | null
  status: CookStatus
  trialEndsAt: string | null // date-time
  weeklyActive: boolean
}

export type CookListResponse = {
  items: CookListItem[]
  sources: string[]
}

export type CookSharedAddressDto = {
  active: boolean
  addressText: string | null
  contactName: string | null
  contactPhone: string | null
  id: number
  menus: number
  name: string
  orders: number
}

export type CookStatus = 'active' | 'churned' | 'past_due' | 'suspended' | 'trial'

export type CreateHandoverRequest = {
  expectedPhone?: string | null
}

export type CreateInviteRequest = {
  type?: InviteType | null
}

export type CreatePlanRequest = {
  monthlyPrice?: number | null
  name?: string | null
  perOrderPrice?: number | null
  trialDays?: number | null
}

export type DashboardKpis = {
  activeToday: number
  activeWeek: number
  cooks: number
  gmvToday: number
  mrr: number
  ordersToday: number
  overdueAmount: number
  overdueCooks: number
  trials: number
}

export type DashboardResponse = {
  attention: AttentionItem[]
  days: PlatformDay[]
  kpis: DashboardKpis
}

export type ExtendTrialRequest = {
  days: number
  expectedTrialEndsAt?: string | null // date-time
}

export type GroupBotStatus = 'administrator' | 'kicked' | 'left' | 'member' | 'restricted'

export type GroupLastPostDto = {
  error: string | null
  postedAt: string | null // date-time
  status: MenuPostStatus
}

export type HandoverLinkResponse = {
  expiresAt: string // date-time
  inviteId: number
  link: string
}

export type HandoverState = 'expired' | 'none' | 'open' | 'used'

export type HandoverStateResponse = {
  createdAt: string | null // date-time
  createdByName: string | null
  expectedPhone: string | null
  expiresAt: string | null // date-time
  inviteId: number | null
  state: HandoverState
  usedAt: string | null // date-time
  usedByName: string | null
  usedByUsername: string | null
}

export type ImpersonationStartRequest = {
  reason?: string | null
  write: boolean
}

export type ImpersonationStartResponse = {
  expiresAt: string // date-time
  url: string
}

export type InviteResponse = {
  expiresAt: string // date-time
  id: number
  link: string
  type: InviteType
}

export type InviteType = 'admin' | 'cook' | 'cook_handover'

export type InvoiceListItem = {
  amount: number
  cookId: number
  cookName: string
  cookStatus: CookStatus
  createdAt: string // date-time
  dueAt: string // date-time
  id: number
  method: InvoicePaymentMethod | null
  monthlyPrice: number
  orderCount: number
  overdue: boolean
  paidAt: string | null // date-time
  perOrderPrice: number
  periodEnd: string // date
  periodStart: string // date
  status: InvoiceStatus
}

export type InvoiceListResponse = {
  items: InvoiceListItem[]
  page: number
  pageSize: number
  total: number
}

export type InvoicePaymentMethod = 'alif' | 'card' | 'cash' | 'click' | 'paylov' | 'payme' | 'uzqr' | 'uzum'

export type InvoiceResponse = {
  amount: number
  cookId: number
  cookStatus: CookStatus
  id: number
  method: InvoicePaymentMethod | null
  paidAt: string | null // date-time
  status: InvoiceStatus
}

export type InvoiceStatus = 'cancelled' | 'paid' | 'pending'

export type JobsDto = {
  available: boolean
  items: RecurringJobDto[]
}

export type Language = 'en' | 'ru' | 'uz'

export type MarkInvoicePaidRequest = {
  method?: InvoicePaymentMethod | null
}

export type MenuPostStatus = 'failed' | 'pending' | 'posted'

export type MenuStatus = 'cancelled' | 'closed' | 'delivered' | 'draft' | 'open' | 'scheduled'

export type MessageTemplateDto = {
  defaultText: string | null
  isDefault: boolean
  key: string
  lang: Language
  text: string
}

export type MessageTemplateList = {
  items: MessageTemplateDto[]
}

export type MessageTemplateRequest = {
  key?: string | null
  lang?: string | null
  text?: string | null
}

export type MonitoringResponse = {
  jobs: JobsDto
  outbox: OutboxState
  webhooks: WebhookMonitorDto[]
}

export type OrderAddressKind = 'personal' | 'pickup' | 'shared'

export type OrderPaymentMethod = 'card' | 'cash'

export type OrderStatus = 'accepted' | 'cancelled' | 'delivered' | 'on_the_way' | 'preparing'

export type OutboxState = {
  failedLastDay: number
  oldestPendingAt: string | null // date-time
  pending: number
}

export type PaidStatus = 'paid' | 'unpaid'

export type PlanResponse = {
  active: boolean
  cooks: number
  id: number
  monthlyPrice: number
  name: string
  perOrderPrice: number
  trialDays: number
}

export type PlatformDay = {
  activeCooks: number
  date: string // date
  gmv: number
  orders: number
}

export type PlatformSettingsDto = {
  defaultWorkDays: number[]
  invoiceDueDays: number
  nightlyReportTime: string
  trialDays: number
}

export type PlatformSettingsRequest = {
  defaultWorkDays?: number[] | null
  invoiceDueDays?: number | null
  nightlyReportTime?: string | null
  trialDays?: number | null
}

export type RecurringJobDto = {
  cron: string | null
  id: string
  lastError: string | null
  lastRunAt: string | null // date-time
  lastState: string | null
  nextRunAt: string | null // date-time
}

export type SiteFunnel = {
  carts: number
  cartsOpened: number
  orders: number
  visits: number
}

export type TopDish = {
  isSet: boolean
  name: string
  qty: number
  revenue: number
}

export type UpdateCookRequest = {
  expectedPlanId?: number | null
  expectedStatus?: CookStatus | null
  notes?: string | null
  planId?: number | null
  source?: string | null
  status?: CookStatus | null
}

export type UpdatePlanRequest = {
  active?: boolean | null
  monthlyPrice?: number | null
  name?: string | null
  perOrderPrice?: number | null
  trialDays?: number | null
}

export type WebhookCheckDto = {
  botId: number
  checkError: string | null
  checkedAt: string // date-time
  lastErrorAt: string | null // date-time
  lastErrorMessage: string | null
  pendingUpdateCount: number
  urlMatches: boolean
}

export type WebhookMonitorDto = {
  botId: number
  botUsername: string | null
  checkError: string | null
  checkedAt: string // date-time
  cookId: number | null
  cookName: string | null
  lastErrorAt: string | null // date-time
  lastErrorMessage: string | null
  pendingUpdateCount: number
  urlMatches: boolean
}

/** The query of GET /api/admin/audit. */
export type GetAdminAuditQuery = {
  action?: string
  actorType?: string
  actorUserId?: number
  cookId?: number
  from?: string
  page?: number
  to?: string
}

/** The query of GET /api/admin/billing/report. */
export type GetAdminBillingReportQuery = {
  months?: number
}

/** The query of GET /api/admin/bot-errors. */
export type GetAdminBotErrorsQuery = {
  botId?: number
  cookId?: number
  errorCode?: number
  from?: string
  page?: number
  to?: string
}

/** The query of GET /api/admin/cooks. */
export type GetAdminCooksQuery = {
  activity?: string
  dir?: string
  planId?: number
  q?: string
  sort?: string
  source?: string
  status?: string
}

/** The query of GET /api/admin/invoices. */
export type GetAdminInvoicesQuery = {
  cookId?: number
  page?: number
  period?: string
  status?: string
}

/** The query of GET /api/admin/orders. */
export type GetAdminOrdersQuery = {
  addressKind?: string
  cookId?: number
  from?: string
  page?: number
  paid?: string
  status?: string
  to?: string
}

/** The query of GET /api/admin/templates. */
export type GetAdminTemplatesQuery = {
  lang?: string
  prefix?: string
}
