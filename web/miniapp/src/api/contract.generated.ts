// Written by `npm run contract` from web/contract/openapi.json: do not edit. If a type is wrong here, its C# record is.

export type AddressFields = {
  addressText?: string | null
  apartment?: string | null
  entrance?: string | null
  floor?: string | null
  landmark?: string | null
  lat?: number | null
  lng?: number | null
  name?: string | null
  note?: string | null
}

export type AddressKind = 'personal' | 'shared'

export type AddressProgress = {
  addressId: number
  name: string
  orders: number
}

export type AddressRequest = {
  addressText?: string | null
  apartment?: string | null
  clientRequestId?: string | null // uuid
  contactName?: string | null
  contactPhone?: string | null
  entrance?: string | null
  floor?: string | null
  landmark?: string | null
  lat?: number | null
  lng?: number | null
  name?: string | null
  note?: string | null
}

export type AddressResponse = {
  active: boolean
  addressText: string | null
  apartment: string | null
  contactName: string | null
  contactPhone: string | null
  entrance: string | null
  floor: string | null
  id: number
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string
  note: string | null
}

export type AddressTotal = {
  addressId: number
  hidden: boolean
  name: string
  orders: number
  pickup: boolean
  total: number
}

export type AllocationView = {
  amount: number
  menuDate: string // date
  orderId: number
  remaining: number
  settles: boolean
}

export type BonusDefaultsResponse = {
  dishes: Record<string, number[]>
  sets: Record<string, number[]>
}

export type BonusRequest = {
  name?: string | null
}

export type BonusResponse = {
  archived: boolean
  id: number
  name: string
  photoUrl: string | null
}

export type BotProfileRequest = {
  description?: string | null
  language?: Language | null
  name?: string | null
  shortDescription?: string | null
}

export type ClientErrorRequest = {
  app?: string | null
  kind?: string | null
  message?: string | null
  route?: string | null
  stack?: string | null
}

export type ConfirmCourierPaymentRequest = {
  amount?: number | null
}

export type ConfirmCourierPaymentsRequest = {
  payments?: CourierPaymentRequest[] | null
}

export type ConfirmReceiptRequest = {
  amount?: number | null
}

export type CookBotStatus = 'active' | 'disabled' | 'token_revoked'

export type CookBotStatusResponse = {
  hasMainWebApp: boolean
  status: CookBotStatus
  username: string
}

export type CookChangeOrderRequest = {
  addressId?: number | null
  comment?: string | null
  deliveryFee?: number | null
  expectedVersion?: string | null
  fulfillment?: OrderFulfillment | null
  items?: OrderLineRequest[] | null
  paymentMethod: OrderPaymentMethod
}

export type CookCourierAddressResponse = {
  cash: number
  hidden: boolean
  id: number
  kind: AddressKind
  linkId: number | null
  orders: number
  title: string
}

export type CookCourierLinkResponse = {
  addressIds: number[]
  confirmed: number
  cookMarked: number
  courierName: string | null
  createdAt: string // date-time
  difference: number
  expected: number
  expiresAt: string // date-time
  id: number
  marked: number
  payments: CookCourierPaymentResponse[]
  pending: number
  startedAt: string | null // date-time
  state: CourierLinkState
  url: string | null
}

export type CookCourierLinksResponse = {
  addresses: CookCourierAddressResponse[]
  links: CookCourierLinkResponse[]
}

export type CookCourierPaymentResponse = {
  addressId: number
  amount: number
  createdAt: string // date-time
  customerName: string
  id: number
  orderId: number
  status: PaymentStatus
}

export type CookCustomerListItem = {
  addressId: number | null
  addressName: string | null
  canMessage: boolean
  debt: number
  firstName: string
  id: number
  lastOrderDate: string | null // date
  ledgerBalance: number
  managedByCook: boolean
  orderCount: number
  phone: string | null
  userId: number
  waitingOrders: number
}

export type CookCustomerResponse = {
  addressId: number | null
  firstName: string
  id: number
  managedByCook: boolean
  phone: string | null
  userId: number
}

export type CookGroupResponse = {
  addressIds: number[]
  botRemovedAt: string | null // date-time
  botStatus: GroupBotStatus
  chatId: number
  id: number
  language: Language
  linked: boolean
  linkedAt: string // date-time
  memberCount: number | null
  title: string
}

export type CookOrderAddress = {
  addressText: string | null
  apartment: string | null
  entrance: string | null
  floor: string | null
  hidden: boolean
  kind: AddressKind
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string | null
  note: string | null
}

export type CookOrderDetail = {
  address: CookOrderAddress
  addressId: number | null
  addressName: string | null
  canChange: boolean
  comment: string | null
  createdAt: string // date-time
  customerId: number
  customerName: string
  customerPaysDriver: boolean
  customerPhone: string | null
  deliveryFee: number
  deliveryKm: number | null
  discount: number
  fulfillment: OrderFulfillment
  id: number
  items: OrderItemResponse[]
  menuId: number
  paid: number
  paidStatus: PaidStatus
  paymentMethod: OrderPaymentMethod
  readyAt: string | null // date-time
  receipt: ReceiptStatus | null
  receiptPaid: number
  source: OrderSource | null
  status: OrderStatus
  subtotal: number
  total: number
  version: string | null
}

export type CookOrderResponse = {
  addressId: number | null
  cookCustomerId: number
  id: number
  menuId: number
  paidStatus: PaidStatus
  status: OrderStatus
  total: number
}

export type CookPlaceOrderRequest = {
  addressId?: number | null
  clientRequestId: string // uuid
  comment?: string | null
  cookCustomerId: number
  deliveryFee?: number | null
  fulfillment?: OrderFulfillment | null
  items?: OrderLineRequest[] | null
  paymentMethod: OrderPaymentMethod
}

export type CookReceiptResponse = {
  amountAtUpload: number
  amountChanged: boolean
  cardChanged: boolean
  cardHolder: string | null
  cardLast4: string | null
  confirmedAmount: number | null
  createdAt: string // date-time
  decidedAt: string | null // date-time
  id: number
  rejectReason: string | null
  rejectedBySystem: boolean
  status: ReceiptStatus
}

export type CookReceiptsResponse = {
  attemptsLeft: number
  card: PaymentCardResponse | null
  order: CookOrderDetail
  receipts: CookReceiptResponse[]
}

export type CookReport = {
  addresses: ReportAddress[]
  averageCheck: number
  buckets: ReportBucket[]
  dishes: ReportDish[]
  granularity: ReportGranularity
  selected: ReportBucket
  today: string // date
  unpaid: ReportUnpaid
}

export type CookSettingsRequest = {
  cardBank?: string | null
  cardHolder?: string | null
  cardNumber?: string | null
  defaultDeadline?: string | null // time
  defaultDeliveryFrom?: string | null // time
  defaultDeliveryTo?: string | null // time
  language: Language
  notifyEachOrder?: boolean
  workDays?: number[] | null
}

export type CookSettingsResponse = {
  bot: CookBotStatusResponse | null
  cardBank: string | null
  cardHolder: string | null
  cardNumber: string | null
  defaultDeadline: string | null // time
  defaultDeliveryFrom: string | null // time
  defaultDeliveryTo: string | null // time
  displayName: string
  district: string | null
  hasOwner: boolean
  language: Language
  notifyEachOrder: boolean
  photoUrl: string | null
  subscription: SubscriptionResponse
  workDays: number[]
}

export type CookSiteRequest = {
  about?: string | null
  accent: SiteAccent
  enabled: boolean
  instagram?: string | null
  slug?: string | null
}

export type CookSiteResponse = {
  about: string | null
  accent: SiteAccent
  enabled: boolean
  hostSuffix: string | null
  instagram: string | null
  slug: string | null
  slugLockedUntil: string | null // date-time
  suggestion: string | null
  url: string | null
}

export type CookStatus = 'active' | 'churned' | 'past_due' | 'suspended' | 'trial'

export type CopiedMenuResponse = {
  groupIds: number[]
  menu: MenuResponse
}

export type CopyMenuRequest = {
  date: string // date
}

export type CourierCashRequest = {
  amount: number
  clientRequestId: string // uuid
  orderId: number
}

export type CourierConfirmAllResponse = {
  results: CourierConfirmItem[]
}

export type CourierConfirmItem = {
  code: string | null
  maxAmount: number | null
  paymentId: number
}

export type CourierDeliverRequest = {
  addressId?: number | null
  orderIds?: number[] | null
}

export type CourierLineResponse = {
  name: string
  qty: number
}

export type CourierLinkState = 'active' | 'expired' | 'revoked'

export type CourierOrderResponse = {
  cash: boolean
  customerName: string
  id: number
  lines: CourierLineResponse[]
  marked: number | null
  remaining: number
  status: OrderStatus
}

export type CourierPageResponse = {
  cookName: string
  courierName: string | null
  expiresAt: string // date-time
  language: Language
  menuDate: string // date
  started: boolean
  stops: CourierStopResponse[]
}

export type CourierPaymentRequest = {
  amount: number
  id: number
}

export type CourierStopResponse = {
  addressId: number
  addressText: string | null
  apartment: string | null
  cash: number
  contactName: string | null
  entrance: string | null
  floor: string | null
  kind: AddressKind
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string
  note: string | null
  orders: CourierOrderResponse[]
  phone: string | null
}

export type CreateCourierLinkRequest = {
  addressIds?: number[] | null
  courierName?: string | null
}

export type CustomerAddressRequest = {
  addressText?: string | null
  apartment?: string | null
  clientRequestId?: string | null // uuid
  entrance?: string | null
  floor?: string | null
  landmark?: string | null
  lat?: number | null
  lng?: number | null
  name?: string | null
  note?: string | null
}

export type CustomerAddressResponse = {
  addressText: string | null
  apartment: string | null
  distanceKm: number | null
  entrance: string | null
  floor: string | null
  id: number
  isDefault: boolean
  kind: AddressKind
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string
  note: string | null
}

export type CustomerBalanceResponse = {
  card: PaymentCardResponse | null
  debt: number
}

export type CustomerChangeOrderRequest = {
  addressId?: number | null
  comment?: string | null
  expected?: OrderCost | null
  expectedVersion?: string | null
  fulfillment?: OrderFulfillment | null
  group?: string | null
  items?: OrderLineRequest[] | null
  paymentMethod: OrderPaymentMethod
}

export type CustomerCookHeader = {
  botUsername: string | null
  card: PaymentCardResponse | null
  delivery: CustomerDeliveryTerms | null
  name: string
  photoUrl: string | null
}

export type CustomerDebtDetail = {
  addressName: string | null
  addresses: PersonalAddressResponse[]
  canMessage: boolean
  debt: number
  firstName: string
  id: number
  lastOrderDate: string | null // date
  ledgerBalance: number
  managedByCook: boolean
  orderCount: number
  payments: PaymentView[]
  pendingCourierCash: number
  pendingCourierMenus: PendingCourierMenuView[]
  pendingReceipts: PendingReceiptView[]
  phone: string | null
  unpaidOrders: UnpaidOrderView[]
  waitingOrders: number
}

export type CustomerDeliveryTerms = {
  baseFee: number
  fixedFee: number
  freeFromPortions: number | null
  freeFromSubtotal: number | null
  freeWithinKm: number | null
  maxRadiusKm: number | null
  mode: DeliveryMode
  perKmFee: number
  pickup: CustomerPickup | null
}

export type CustomerDishResponse = {
  category: DishCategory
  description: string | null
  id: number
  name: string
  photoUrl: string | null
  price: number
}

export type CustomerMeResponse = {
  cook: CustomerCookHeader
  isPreview: boolean
  phoneVerified: boolean
  profile: CustomerProfileResponse | null
  user: CustomerUserResponse
}

export type CustomerMenuDay = {
  acceptingOrders: boolean
  date: string // date
  deadlineAt: string // date-time
  id: number
  myOrderId: number | null
  status: MenuStatus
}

export type CustomerMenuDaysResponse = {
  menus: CustomerMenuDay[]
  today: string // date
}

export type CustomerMenuItemResponse = {
  bonuses: string[] | null
  category: DishCategory | null
  components: CustomerSetComponent[] | null
  description: string | null
  dishId: number | null
  id: number
  kind: MenuItemKind
  name: string
  photoUrl: string | null
  price: number
  remaining: number | null
  saving: number | null
  separateSum: number | null
  setId: number | null
  soldOut: boolean
  soldOutReason: string | null
}

export type CustomerMenuResponse = {
  acceptingOrders: boolean
  date: string // date
  deadlineAt: string // date-time
  deliveryFrom: string | null // date-time
  deliveryTo: string | null // date-time
  id: number
  items: CustomerMenuItemResponse[]
  myOrderId: number | null
  sellMode: MenuSellMode
  status: MenuStatus
}

export type CustomerOrderAddress = {
  addressText: string | null
  apartment: string | null
  entrance: string | null
  floor: string | null
  kind: AddressKind
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string
  note: string | null
}

export type CustomerOrderItemResponse = {
  bonuses: string[] | null
  components: MenuSetComponentResponse[] | null
  dishId: number | null
  kind: MenuItemKind
  lineTotal: number
  menuItemId: number
  name: string
  qty: number
  setId: number | null
  unitPrice: number
}

export type CustomerOrderResponse = {
  address: CustomerOrderAddress
  addressId: number | null
  addressName: string
  comment: string | null
  createdAt: string // date-time
  customerPaysDriver: boolean
  deadlineAt: string // date-time
  deliveryFee: number
  deliveryKm: number | null
  discount: number
  editable: boolean
  fulfillment: OrderFulfillment
  id: number
  items: CustomerOrderItemResponse[]
  menuDate: string // date
  menuId: number
  paidStatus: PaidStatus
  paymentMethod: OrderPaymentMethod
  readyAt: string | null // date-time
  receiptAttemptsLeft: number
  receipts: CustomerReceiptResponse[]
  status: OrderStatus
  subtotal: number
  total: number
  version: string | null
}

export type CustomerOrdersPage = {
  nextBefore: number | null
  orders: CustomerOrderResponse[]
}

export type CustomerPickup = {
  landmark: string | null
  note: string | null
  point: DeliveryPoint | null
  text: string
}

export type CustomerPlaceOrderRequest = {
  addressId?: number | null
  clientRequestId: string // uuid
  comment?: string | null
  expected?: OrderCost | null
  fulfillment?: OrderFulfillment | null
  group?: string | null
  items?: OrderLineRequest[] | null
  paymentMethod: OrderPaymentMethod
  webCart?: string | null
}

export type CustomerPlacedOrderResponse = {
  order: CustomerOrderResponse
}

export type CustomerProfilePatch = {
  addressId?: number | null
  firstName?: string | null
  group?: string | null
  language?: Language | null
  remindersEnabled?: boolean | null
}

export type CustomerProfileResponse = {
  address: CustomerAddressResponse | null
  canMessage: boolean
  id: number
  remindersEnabled: boolean
}

export type CustomerReceiptResponse = {
  amountAtUpload: number
  cardHolder: string | null
  cardLast4: string | null
  createdAt: string // date-time
  decidedAt: string | null // date-time
  id: number
  rejectReason: string | null
  rejectedBySystem: boolean
  status: ReceiptStatus
}

export type CustomerSetComponent = {
  category: DishCategory
  dishId: number
  name: string
  photoUrl: string | null
  qty: number
}

export type CustomerUserResponse = {
  firstName: string
  language: Language
  phone: string | null
}

export type CustomerWebCartResponse = {
  lines: WebCartLine[]
  menuId: number
}

export type DeliveryMode = 'distance' | 'fixed' | 'free' | 'taxi'

export type DeliveryPickup = {
  enabled: boolean
  landmark: string | null
  note: string | null
  point: DeliveryPoint | null
  text: string | null
}

export type DeliveryPickupInput = {
  enabled: boolean
  landmark?: string | null
  note?: string | null
  point?: DeliveryPoint | null
  text?: string | null
}

export type DeliveryPoint = {
  lat: number
  lng: number
}

export type DeliveryTermsRequest = {
  baseFee: number
  fixedFee: number
  freeFromPortions?: number | null
  freeFromSubtotal?: number | null
  freeWithinKm?: number | null
  kitchen?: DeliveryPoint | null
  maxRadiusKm?: number | null
  mode: DeliveryMode
  perKmFee: number
  pickup?: DeliveryPickupInput | null
}

export type DeliveryTermsResponse = {
  baseFee: number
  configured: boolean
  fixedFee: number
  freeFromPortions: number | null
  freeFromSubtotal: number | null
  freeWithinKm: number | null
  kitchen: DeliveryPoint | null
  maxRadiusKm: number | null
  mode: DeliveryMode
  perKmFee: number
  pickup: DeliveryPickup
}

export type DishCategory = 'dessert' | 'drink' | 'first_course' | 'other' | 'salad' | 'second_course'

export type DishRequest = {
  category: DishCategory
  clientRequestId?: string | null // uuid
  defaultLimit?: number | null
  description?: string | null
  name?: string | null
  price: number
}

export type DishResponse = {
  archived: boolean
  category: DishCategory
  defaultLimit: number | null
  description: string | null
  id: number
  name: string
  photoUrl: string | null
  price: number
}

export type DishTotal = {
  menuItemId: number
  name: string
  qty: number
}

export type ForgetBlocker = {
  amount: number | null
  cook: string
  date: string | null // date
  kind: ForgetBlockerKind
}

export type ForgetBlockerKind = 'courier_cash' | 'order' | 'receipt' | 'unpaid'

export type ForgetState = {
  blockers: ForgetBlocker[]
  cooks: string[]
}

export type GroupBotStatus = 'administrator' | 'kicked' | 'left' | 'member' | 'restricted'

export type GroupLinkResponse = {
  link: string
}

export type GroupSettingsRequest = {
  addressIds?: number[] | null
  language: Language
}

export type ImpersonationExchangeRequest = {
  code?: string | null
}

export type ImpersonationTokenResponse = {
  canWrite: boolean
  cookId: number
  cookName: string
  expiresAt: string // date-time
  roles: string[]
  token: string
  userId: number
}

export type Language = 'en' | 'ru' | 'uz'

export type LocationRequestResponse = {
  expiresAt: string | null // date-time
  lat: number | null
  lng: number | null
  status: LocationRequestStatus
}

export type LocationRequestStatus = 'expired' | 'none' | 'pending' | 'received'

export type MapsConfigResponse = {
  styleUrl: string
}

export type MarkPaidRequest = {
  method: PaymentMethod
}

export type MarkedPaidResponse = {
  paidOrderIds: number[]
}

export type MeResponse = {
  botId: number | null
  cookId: number | null
  roles: string[]
  telegramUserId: number | null
  userId: number
}

export type MenuBonusResponse = {
  archived: boolean
  id: number
  name: string
}

export type MenuGroupsRequest = {
  groupIds?: number[] | null
}

export type MenuItemKind = 'dish' | 'set'

export type MenuItemPatch = {
  portionLimit?: number | null
  price?: number | null
  soldOut?: boolean | null
  unlimited?: boolean | null
}

export type MenuItemRequest = {
  bonusIds?: number[] | null
  dishId?: number | null
  listed?: boolean | null
  portionLimit?: number | null
  price: number
  setId?: number | null
}

export type MenuItemResponse = {
  archived: boolean
  bonuses: MenuBonusResponse[] | null
  category: DishCategory | null
  components: MenuSetComponentResponse[]
  dishId: number | null
  id: number
  kind: MenuItemKind
  listed: boolean
  name: string
  photoUrl: string | null
  portionLimit: number | null
  price: number
  remaining: number | null
  setId: number | null
  soldCount: number
  soldOut: boolean
  soldOutReason: string | null
}

export type MenuListItem = {
  date: string // date
  deadlineAt: string // date-time
  id: number
  status: MenuStatus
}

export type MenuOrdersResponse = {
  addresses: AddressTotal[]
  canAddOrder: boolean
  dishes: DishTotal[]
  orders: CookOrderDetail[]
}

export type MenuPostReason = 'deadline' | 'forbidden' | 'no_answer' | 'not_found' | 'technical' | 'upgraded'

export type MenuPostResponse = {
  error: string | null
  groupId: number
  reason: MenuPostReason | null
  status: MenuPostStatus
  title: string
}

export type MenuPostStatus = 'failed' | 'pending' | 'posted'

export type MenuRequest = {
  date: string // date
  deadline: string // time
  deliveryFrom?: string | null // time
  deliveryTo?: string | null // time
  items?: MenuItemRequest[] | null
  sellMode?: MenuSellMode | null
}

export type MenuResponse = {
  date: string // date
  deadlineAt: string // date-time
  deliveryFrom: string | null // date-time
  deliveryTo: string | null // date-time
  id: number
  items: MenuItemResponse[]
  posts: MenuPostResponse[]
  publishAt: string | null // date-time
  sellMode: MenuSellMode
  status: MenuStatus
}

export type MenuSellMode = 'mixed' | 'separate' | 'sets'

export type MenuSetComponentResponse = {
  dishId: number
  name: string
  qty: number
}

export type MenuStatus = 'cancelled' | 'closed' | 'delivered' | 'draft' | 'open' | 'scheduled'

export type MenuSummaryResponse = {
  addresses: SummaryAddressResponse[]
  bonuses: SummaryBonusLine[] | null
  date: string // date
  final: boolean
  kitchen: SummaryKitchenLine[]
  menuId: number
  orders: number
  pickup: SummaryPackingOrder[]
  sets: SummarySetLine[]
  status: MenuStatus
  total: number
}

export type MiniAppLoginRequest = {
  botId: number
  initData: string
}

export type MiniAppLoginResponse = {
  cookId: number
  expiresAt: string // date-time
  roles: string[]
  token: string
  userId: number
}

export type MiniAppPreviewResponse = {
  expiresAt: string // date-time
  token: string
}

export type OrderCost = {
  customerPaysDriver: boolean
  total: number
}

export type OrderFulfillment = 'delivery' | 'pickup' | 'taxi'

export type OrderItemResponse = {
  bonuses: string[] | null
  components: MenuSetComponentResponse[] | null
  kind: MenuItemKind
  lineTotal: number
  menuItemId: number
  name: string
  qty: number
  setId: number | null
  unitPrice: number
}

export type OrderLineRequest = {
  menuItemId: number
  qty: number
}

export type OrderPaymentMethod = 'card' | 'cash'

export type OrderSource = 'site'

export type OrderStatus = 'accepted' | 'cancelled' | 'delivered' | 'on_the_way' | 'preparing'

export type PaidStatus = 'paid' | 'unpaid'

export type PaymentCardResponse = {
  bank: string | null
  holder: string | null
  number: string
}

export type PaymentMethod = 'card' | 'cash' | 'click' | 'payme'

export type PaymentRecordedResponse = {
  allocations: AllocationView[]
  amount: number
  debt: number
  method: PaymentMethod
  paymentId: number
}

export type PaymentStatus = 'confirmed' | 'pending'

export type PaymentView = {
  amount: number
  createdAt: string // date-time
  id: number
  method: PaymentMethod
  note: string | null
}

export type PendingCourierMenuView = {
  amount: number
  menuDate: string // date
  menuId: number
}

export type PendingReceiptView = {
  menuDate: string // date
  menuId: number
  orderId: number
  remaining: number
}

export type PersonalAddressResponse = {
  active: boolean
  addressText: string | null
  apartment: string | null
  cookCustomerId: number
  entrance: string | null
  floor: string | null
  hidden: boolean
  id: number
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string | null
  note: string | null
}

export type PhoneCustomerAddressRequest = {
  addressText?: string | null
  apartment?: string | null
  clientRequestId?: string | null // uuid
  entrance?: string | null
  floor?: string | null
  landmark?: string | null
  lat?: number | null
  lng?: number | null
  name?: string | null
  note?: string | null
}

export type PhoneCustomerRequest = {
  addressId?: number | null
  name?: string | null
  phone?: string | null
}

export type PhoneVerificationPendingResponse = {
  expiresAt: string // date-time
  status: string
}

export type PlacedOrderResponse = {
  order: CookOrderDetail
  refunded: number
}

export type PublishMenuRequest = {
  groupIds?: number[] | null
  publishAt?: string | null // date-time
}

export type ReceiptStatus = 'confirmed' | 'pending' | 'rejected'

export type RecordPaymentRequest = {
  amount: number
  clientRequestId: string // uuid
  method: PaymentMethod
  note?: string | null
}

export type RejectReceiptRequest = {
  reason?: string | null
}

export type ReportAddress = {
  addressId: number | null
  name: string | null
  orders: number
  personal: boolean
  pickup: boolean
  total: number
}

export type ReportBucket = {
  end: string // date
  net: number
  orders: number
  received: number
  refunded: number
  sales: number
  start: string // date
}

export type ReportDish = {
  dishId: number | null
  isSet: boolean
  name: string
  qty: number
  setId: number | null
  total: number
}

export type ReportGranularity = 'day' | 'month' | 'week'

export type ReportUnpaid = {
  customers: number
  ledgerDebt: number
  total: number
}

export type SetItemRequest = {
  dishId: number
  qty: number
}

export type SetItemResponse = {
  archived: boolean
  category: DishCategory
  dishId: number
  name: string
  photoUrl: string | null
  price: number
  qty: number
}

export type SetRequest = {
  clientRequestId?: string | null // uuid
  defaultLimit?: number | null
  description?: string | null
  items?: SetItemRequest[] | null
  name?: string | null
  price: number
}

export type SetResponse = {
  archived: boolean
  defaultLimit: number | null
  description: string | null
  hasArchivedDish: boolean
  id: number
  items: SetItemResponse[]
  name: string
  photoUrl: string | null
  price: number
  saving: number
  separateSum: number
}

export type SiteAccent = 'berry' | 'blue' | 'green' | 'orange' | 'plum' | 'teal'

export type SiteSlugResponse = {
  state: SiteSlugState
  suggestion: string | null
}

export type SiteSlugState = 'free' | 'invalid' | 'reserved' | 'taken' | 'yours'

export type StartChecklistResponse = {
  addresses: number
  botReady: boolean
  botUsername: string | null
  deliveryConfigured: boolean
  dishes: number
  groupLinkCreated: boolean
  groups: number
  mainMiniApp: boolean
  menuCreated: boolean
}

export type StoreCartRequest = {
  clientRequestId: string // uuid
  lines?: WebCartLine[] | null
  menuId: number
}

export type StoreCartResponse = {
  telegramUrl: string
}

export type StoreDay = {
  acceptingOrders: boolean
  date: string // date
  deadlineAt: string // date-time
  id: number
  orderUrl: string | null
  status: MenuStatus
}

export type StoreDeliveryTerms = {
  baseFee: number
  fixedFee: number
  freeFromPortions: number | null
  freeFromSubtotal: number | null
  freeWithinKm: number | null
  maxRadiusKm: number | null
  mode: DeliveryMode
  perKmFee: number
  pickup: boolean
}

export type StoreDish = {
  category: DishCategory
  description: string | null
  id: number
  name: string
  photoUrl: string | null
  price: number
}

export type StoreEventKind = 'handoff' | 'visit'

export type StoreEventRequest = {
  kind: StoreEventKind
}

export type StoreMenuItem = {
  bonuses: string[]
  category: DishCategory | null
  components: StoreSetComponent[] | null
  description: string | null
  dishId: number | null
  id: number
  kind: MenuItemKind
  name: string
  photoUrl: string | null
  price: number
  remaining: number | null
  saving: number | null
  separateSum: number | null
  setId: number | null
  soldOut: boolean
  soldOutReason: string | null
}

export type StoreMenuResponse = {
  acceptingOrders: boolean
  date: string // date
  deadlineAt: string // date-time
  deliveryFrom: string | null // date-time
  deliveryTo: string | null // date-time
  id: number
  items: StoreMenuItem[]
  sellMode: MenuSellMode
  status: MenuStatus
}

export type StoreResponse = {
  about: string | null
  accent: SiteAccent
  botUsername: string | null
  days: StoreDay[]
  delivery: StoreDeliveryTerms
  district: string | null
  instagramUrl: string | null
  name: string
  photoUrl: string | null
  today: string // date
}

export type StoreSetComponent = {
  category: DishCategory
  dishId: number
  name: string
  photoUrl: string | null
  qty: number
}

export type SubscriptionResponse = {
  monthlyPrice: number | null
  perOrderPrice: number | null
  planName: string | null
  status: CookStatus
  trialEndsAt: string | null // date-time
}

export type SummaryAddressResponse = {
  addressId: number
  addressText: string | null
  apartment: string | null
  cash: number
  contactName: string | null
  contactPhone: string | null
  entrance: string | null
  floor: string | null
  hidden: boolean
  kind: AddressKind
  landmark: string | null
  lat: number | null
  lng: number | null
  name: string | null
  note: string | null
  orders: number
  packing: SummaryPackingOrder[]
  total: number
}

export type SummaryBonusLine = {
  name: string
  qty: number
}

export type SummaryComponentResponse = {
  dishId: number
  name: string
  qty: number
}

export type SummaryKitchenLine = {
  dishId: number
  name: string
  qty: number
  sources: SummaryKitchenSource[]
}

export type SummaryKitchenSource = {
  qty: number
  setName: string | null
}

export type SummaryPackingLine = {
  components: SummaryComponentResponse[]
  isSet: boolean
  menuItemId: number
  name: string
  qty: number
}

export type SummaryPackingOrder = {
  bonuses: SummaryBonusLine[] | null
  comment: string | null
  customerName: string
  fulfillment: OrderFulfillment
  items: SummaryPackingLine[]
  late: boolean
  orderId: number
  paidStatus: PaidStatus
  paymentMethod: OrderPaymentMethod
  total: number
}

export type SummarySetLine = {
  menuItemId: number
  name: string
  qty: number
}

export type TodayResponse = {
  addresses: AddressProgress[]
  date: string // date
  menu: MenuResponse | null
  next: UpcomingMenu | null
  orders: number
  personalOrders: number
  pickupOrders: number
  stillOpen: UpcomingMenu[]
  taxiOrders: number
  total: number
  upcoming: UpcomingMenu[]
}

export type UnpaidOrderView = {
  menuDate: string // date
  menuId: number
  orderId: number
  paid: number
  remaining: number
  total: number
}

export type UpcomingMenu = {
  date: string // date
  deadlineAt: string // date-time
  id: number
  orders: number
  publishAt: string | null // date-time
  status: MenuStatus
  total: number
}

export type WebCartLine = {
  menuItemId: number
  qty: number
}

/** The query of GET /api/cook/addresses. */
export type GetCookAddressesQuery = {
  active?: boolean
}

/** The query of GET /api/cook/bonus-defaults. */
export type GetCookBonusDefaultsQuery = {
  date?: string // date
}

/** The query of GET /api/cook/bonuses. */
export type GetCookBonusesQuery = {
  archived?: boolean
}

/** The query of GET /api/cook/customers. */
export type GetCookCustomersQuery = {
  debtOnly?: boolean
  query?: string
  sort?: string
}

/** The query of GET /api/cook/dishes. */
export type GetCookDishesQuery = {
  archived?: boolean
}

/** The query of GET /api/cook/menus. */
export type GetCookMenusQuery = {
  from?: string // date
}

/** The query of GET /api/cook/reports. */
export type GetCookReportsQuery = {
  anchor?: string
  granularity?: string
}

/** The query of GET /api/cook/sets. */
export type GetCookSetsQuery = {
  archived?: boolean
}

/** The query of GET /api/cook/site/slug. */
export type GetCookSiteSlugQuery = {
  value?: string
}

/** The query of GET /api/customer/addresses. */
export type GetCustomerAddressesQuery = {
  group?: string
}

/** The query of GET /api/customer/orders. */
export type GetCustomerOrdersQuery = {
  before?: number
  limit?: number
}
