// Shapes of the cook API (src/Api/Cooks). Enum values are the database's snake_case text.

export type DishCategory = 'first_course' | 'second_course' | 'salad' | 'drink' | 'dessert' | 'other'
export const dishCategories: DishCategory[] = ['first_course', 'second_course', 'salad', 'drink', 'dessert', 'other']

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

/** Cook bonuses (2026-12-16): something given free with a portion (non, salat, qahva); never sold alone. */
export type Bonus = { id: number; name: string; archived: boolean; photoUrl: string | null }

/** A bonus on a menu row: the catalog's current name; an archived one is dropped when the menu is published. */
export type MenuBonus = { id: number; name: string; archived: boolean }

/** The last earlier menu's bonuses per dish and set id, for a new row (archived ones left out). */
export type BonusDefaults = { dishes: Record<string, number[]>; sets: Record<string, number[]> }

/** A bonus to pack and how many (the portions that get it). */
export type BonusCount = { name: string; qty: number }

/** Step 17: a set of the cook's catalog (one price for several dishes). */
export type DishSetItem = {
  dishId: number
  name: string
  category: DishCategory
  price: number
  qty: number
  archived: boolean
  photoUrl: string | null
}

export type DishSet = {
  id: number
  name: string
  description: string | null
  photoUrl: string | null
  price: number
  defaultLimit: number | null
  archived: boolean
  items: DishSetItem[]
  /** What the dishes cost one by one (catalog prices). */
  separateSum: number
  /** separateSum − price; may be zero or negative (the form warns). */
  saving: number
  hasArchivedDish: boolean
}

export type DishSetInput = {
  name: string
  description: string | null
  price: number
  defaultLimit: number | null
  items: { dishId: number; qty: number }[]
}

/** How a menu sells (step 17): dishes alone, sets only, or both. */
export type MenuSellMode = 'separate' | 'sets' | 'mixed'
export const sellModes: MenuSellMode[] = ['separate', 'sets', 'mixed']

export type MenuStatus = 'draft' | 'scheduled' | 'open' | 'closed' | 'delivered' | 'cancelled'
export type MenuPostStatus = 'pending' | 'posted' | 'failed'

export type SetComponent = { dishId: number; name: string; qty: number }

/** A menu row: a dish, or a set of dishes (step 17). */
export type MenuItemKind = 'dish' | 'set'

/**
 * A menu row: a dish, or (step 17) a set with its composition copy. `listed: false` is a hidden portion row of a set's
 * dish: not for sale alone, but its limit and "tugadi" hold for every set.
 */
export type MenuItem = {
  id: number
  dishId: number | null
  name: string
  category: DishCategory | null
  photoUrl: string | null
  price: number
  portionLimit: number | null
  soldCount: number
  soldOut: boolean
  kind: 'dish' | 'set'
  setId: number | null
  listed: boolean
  components: SetComponent[]
  /** Portions left by the shared pool (a set: the least over itself and its dishes); null when unlimited. */
  remaining?: number | null
  /** A sold-out set: 'set' or the name of the dish that ran out. */
  soldOutReason?: string | null
  /** Cook bonuses on this row, in the cook's order (an older API sends none). */
  bonuses?: MenuBonus[] | null
  /** Its dish or set is archived (the publish will leave the row out), or its set holds an archived dish. Never on a published menu. */
  archived?: boolean
}

export type MenuPostReason = 'deadline' | 'forbidden' | 'not_found' | 'upgraded' | 'no_answer' | 'technical'

/** `error` is Telegram's own English: the screen says `reason` (an older API sends none). */
export type MenuPost = { groupId: number; title: string; status: MenuPostStatus; error: string | null; reason?: MenuPostReason | null }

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
  sellMode: MenuSellMode
}

/** One row of `GET /api/cook/menus`: what the list screen shows. */
export type MenuListItem = Pick<Menu, 'id' | 'date' | 'deadlineAt' | 'status'>

/** A dish (`dishId`) or a set (`setId`); `listed: false` saves a set dish's hidden portion row (its limit only). */
export type MenuItemInput = { dishId?: number; setId?: number; price: number; portionLimit: number | null; listed?: boolean; bonusIds?: number[] }

/** Times are Asia/Tashkent wall clock, "HH:mm". */
export type MenuInput = {
  date: string
  deadline: string
  deliveryFrom: string | null
  deliveryTo: string | null
  sellMode: MenuSellMode
  items: MenuItemInput[]
}

export type CopiedMenu = { menu: Menu; groupIds: number[] }

export type AddressKind = 'shared' | 'personal'

/** The detail fields every address has (SPEC "Manzillar va xarita"); the point is null only on a text-only address. */
export type AddressFields = {
  name: string
  lat: number | null
  lng: number | null
  addressText: string | null
  entrance: string | null
  floor: string | null
  apartment: string | null
  landmark: string | null
  note: string | null
}

/** A shared address (the cook's): groups link to it and it has a contact person. The fee comes from the cook's delivery terms. */
export type Address = AddressFields & {
  id: number
  contactName: string | null
  contactPhone: string | null
  active: boolean
}

export type AddressInput = Omit<Address, 'id' | 'active'>

/**
 * Step 14, an admin acting as the cook ("Oshpaz nomidan kirish"): a personal address comes with `hidden: true` and every
 * place field null (the name "Uy" too, the point); the panel says "Shaxsiy manzil" and leaves it off the map.
 */
export type Hideable = { name: string | null; hidden?: boolean }

/** A phone customer's personal address, entered by the cook (the point is optional, the text is then required). */
export type PersonalAddress = Omit<AddressFields, 'name'> & Hideable & { id: number; cookCustomerId: number; active: boolean }

/** The copy of the order's address (`orders.address_snapshot`), without a contact person. */
export type AddressSnapshot = AddressFields & { kind: AddressKind }

/** An order's address copy in the cook panel (`CookOrderAddress`): a personal one may be hidden. */
export type CookOrderAddress = Omit<AddressSnapshot, 'name'> & Hideable

/** The map fallback: the location the user sent to the bot (`/api/{customer,cook}/location-request`). */
export type LocationRequestState = {
  status: 'none' | 'pending' | 'received' | 'expired'
  expiresAt: string | null
  lat: number | null
  lng: number | null
}

export type MapsConfig = { styleUrl: string }

/** A point on the map. */
export type DeliveryPoint = { lat: number; lng: number }

/** Step 19: free, one fixed fee, by straight-line distance from the kitchen, or at the taxi fare (the customer pays the driver). */
export type DeliveryMode = 'free' | 'fixed' | 'distance' | 'taxi'

/** How an order reaches the customer: a courier, a taxi the cook calls, or the customer picks it up (no address). */
export type OrderFulfillment = 'delivery' | 'taxi' | 'pickup'

/** Where the customer picks an order up; `point` is public (the kitchen point is not). */
export type DeliveryPickup = { enabled: boolean; text: string | null; landmark: string | null; note: string | null; point: DeliveryPoint | null }

/**
 * The cook's delivery terms (`GET/PUT /api/cook/delivery`), the same for every address. A free condition (any one met)
 * applies in fixed, distance and taxi modes; the radius only in distance mode. `configured`: saved on purpose.
 */
export type DeliveryTerms = {
  mode: DeliveryMode
  fixedFee: number
  baseFee: number
  perKmFee: number
  maxRadiusKm: number | null
  kitchen: DeliveryPoint | null
  freeFromSubtotal: number | null
  freeFromPortions: number | null
  freeWithinKm: number | null
  pickup: DeliveryPickup
  configured: boolean
}

export type DeliveryTermsInput = Omit<DeliveryTerms, 'configured'>

export type Language = 'uz' | 'ru' | 'en'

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
  addressIds: number[]
}

/** `managedByCook`: a phone customer (no Telegram); the cook enters their personal addresses. */
export type Customer = { id: number; userId: number; firstName: string; phone: string | null; addressId: number | null; managedByCook: boolean }

/** A row of "Mijozlar": the customer plus what is unpaid (`CustomerDebt` on the server). */
export type CookCustomerRow = Customer & {
  /** What is unpaid (the ledger); the cook's view, courier cash waiting for confirmation still counts. */
  debt: number
  ledgerBalance: number
  canMessage: boolean
  /** The customer's default address ("IT Park", "Uy"); null when none, inactive, or a personal one hidden from an admin. */
  addressName: string | null
  /** Orders that were not cancelled, and the menu date (`yyyy-MM-dd`) of the latest one. */
  orderCount: number
  lastOrderDate: string | null
  /** Of them on a menu that is still open: charged only when it closes. An older API does not send it. */
  waitingOrders?: number
}

export type UnpaidOrder = { orderId: number; menuId: number; menuDate: string; total: number; paid: number; remaining: number }

/** A recorded payment; `click`/`payme` come only from older data. */
export type CustomerPayment = { id: number; amount: number; method: 'cash' | 'card' | 'click' | 'payme'; note: string | null; createdAt: string }

/** The customer card: the unpaid sum, unpaid orders (oldest first), the last 20 payments and personal addresses. */
export type CustomerDebtDetail = {
  id: number
  firstName: string
  phone: string | null
  managedByCook: boolean
  canMessage: boolean
  debt: number
  ledgerBalance: number
  addressName: string | null
  orderCount: number
  lastOrderDate: string | null
  /** As in `CookCustomerRow`. */
  waitingOrders?: number
  unpaidOrders: UnpaidOrder[]
  payments: CustomerPayment[]
  addresses: PersonalAddress[]
  /** Cash couriers took from them and the cook has not confirmed yet, still in `debt`. An older API sends neither of the two. */
  pendingCourierCash?: number
  /** The same by menu, the oldest first: the menu's courier screen confirms it. */
  pendingCourierMenus?: { menuId: number; menuDate: string; amount: number }[]
  /**
   * Card receipts the cook has not decided on, the oldest first, also of a menu still open: the order's receipt screen
   * decides. `remaining` is what is left on the order, 0 when it was paid another way. An older API does not send them.
   */
  pendingReceipts?: { orderId: number; menuId: number; menuDate: string; remaining: number }[]
}

export type PaymentRequest = { clientRequestId: string; amount: number; method: 'cash' | 'card'; note: string | null }

export type PaymentAllocation = { orderId: number; menuDate: string; amount: number; settles: boolean; remaining: number }

export type PaymentRecorded = { paymentId: number; amount: number; method: CustomerPayment['method']; allocations: PaymentAllocation[]; debt: number }

export type PaymentMethod = 'cash' | 'card'
export type OrderStatus = 'accepted' | 'preparing' | 'on_the_way' | 'delivered' | 'cancelled'

export type OrderItem = {
  menuItemId: number
  name: string
  qty: number
  unitPrice: number
  lineTotal: number
  kind?: 'dish' | 'set'
  setId?: number | null
  /** A set line's composition; null on a dish line. */
  components?: SetComponent[] | null
  /** Cook bonuses: the order's copy, one each per portion. */
  bonuses?: string[] | null
}

export type Order = {
  id: number
  menuId: number
  customerId: number
  customerName: string
  customerPhone: string | null
  /** Null on a pickup order (no address; `address` is the pickup place's copy). */
  addressId: number | null
  /** Null when the address is hidden (`address.hidden`). */
  addressName: string | null
  address: CookOrderAddress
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
  /** Paid so far, from the ledger (payments less refunds); never above the total. */
  paid: number
  /** Step 16: the state of the order's newest card receipt; null: none sent. */
  receipt?: ReceiptStatus | null
  /** Step 16: paid by a receipt confirmed before the close, not in the ledger yet: what a cancel now gives back. */
  receiptPaid?: number
  /** Step 19: courier, taxi or pickup. */
  fulfillment: OrderFulfillment
  /** Km from the kitchen when the fee was computed (distance terms); null otherwise. */
  deliveryKm: number | null
  /** A taxi order whose driver the customer pays (false: the free condition was met, the cook pays). */
  customerPaysDriver: boolean
  /** When the cook said a pickup order is ready (the bot told the customer). */
  readyAt: string | null
  /** False: the server takes no change or cancel any more (delivered, or the menu ended over a week ago). */
  canChange?: boolean
  /** Changes with everything an edit can change; an edit sends back the one its form was opened with (409 `order_changed`). */
  version?: string | null
  /** `site`: the customer came with a cart from the cook's public site (21-qadam). */
  source?: 'site' | null
}

export type ReceiptStatus = 'pending' | 'confirmed' | 'rejected'

/** A card receipt as the cook reviews it. `amountChanged`: a waiting receipt whose order total changed since. */
export type CookReceipt = {
  id: number
  status: ReceiptStatus
  amountAtUpload: number
  confirmedAmount: number | null
  cardLast4: string | null
  cardHolder: string | null
  cardChanged: boolean
  amountChanged: boolean
  rejectReason: string | null
  createdAt: string
  decidedAt: string | null
  /** Turned down by the system (the order was cancelled or moved off card), not by the cook. */
  rejectedBySystem?: boolean
}

export type CookReceipts = {
  order: Order
  receipts: CookReceipt[]
  attemptsLeft: number
  card: { number: string; holder: string | null; bank?: string | null } | null
}

/** `refunded`: given back to the customer by this cancel or edit (what was paid over the new total). */
export type PlacedOrder = { order: Order; refunded: number }

export type MenuOrders = {
  orders: Order[]
  dishes: { menuItemId: number; name: string; qty: number }[]
  /** Shared addresses by name, then personal ones ("Aziza (Uy)"); a hidden personal one is the customer's name only. */
  addresses: { addressId: number; name: string; orders: number; total: number; hidden?: boolean; pickup?: boolean }[]
  /** False: the server takes no new order for this menu, not even a late phone order. */
  canAddOrder?: boolean
}

export type Today = {
  date: string
  menu: Menu | null
  orders: number
  total: number
  /** Shared addresses with orders, by name. */
  addresses: { addressId: number; name: string; orders: number }[]
  /** Today's live orders to personal addresses. */
  personalOrders: number
  /** Step 19: today's live pickup orders (no address). */
  pickupOrders: number
  /** Today's live taxi orders (the cook calls a taxi). */
  taxiOrders: number
  /** Set only when there is no menu today: the nearest later menu (not cancelled), so Bugun is not empty while tomorrow's is open. */
  next?: UpcomingMenu | null
  /** "Kelgusi menyular": every later (not cancelled) menu by date, with or without a menu today. */
  upcoming: UpcomingMenu[]
  /** Earlier days' menus still open (a deadline extended past midnight): the orders day switcher shows them first. */
  stillOpen: UpcomingMenu[]
}

export type UpcomingMenu = {
  id: number
  date: string
  status: Menu['status']
  deadlineAt: string
  publishAt: string | null
  orders: number
  total: number
}

export type StartChecklist = {
  botReady: boolean
  botUsername: string | null
  mainMiniApp: boolean
  groupLinkCreated: boolean
  groups: number
  addresses: number
  dishes: number
  menuCreated: boolean
  /** Step 19: the cook saved the delivery terms on purpose (the migrated default does not count). */
  deliveryConfigured: boolean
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
  /** The card's bank ("Uzcard", "Humo"), optional (step 16). */
  cardBank?: string | null
  language: Language
  /** The cook is told about every new order (else only the deadline summary), from their own bot when it may write to them. */
  notifyEachOrder: boolean
  subscription: {
    status: string
    trialEndsAt: string | null
    planName: string | null
    monthlyPrice: number | null
    perOrderPrice: number | null
  }
  bot: { username: string; status: string; hasMainWebApp: boolean } | null
  /** False for an admin-made cook not yet handed over: the language belongs to its future owner (cook handover §13a.5). */
  hasOwner?: boolean
}

export type CookSettingsInput = Pick<
  CookSettings,
  | 'workDays'
  | 'defaultDeadline'
  | 'defaultDeliveryFrom'
  | 'defaultDeliveryTo'
  | 'cardNumber'
  | 'cardHolder'
  | 'cardBank'
  | 'language'
  | 'notifyEachOrder'
>

/** A packing line: a dish, or a set with its composition. */
export type SummaryLine = { menuItemId: number; name: string; qty: number; isSet?: boolean; components?: SetComponent[] }

/** Where a dish's kitchen portions go: a set (`setName`) or alone (null). */
export type KitchenSource = { setName: string | null; qty: number }

/** One dish to cook, summed over sets and orders alone (step 17). */
export type KitchenLine = { dishId: number; name: string; qty: number; sources: KitchenSource[] }

export type SoldSet = { menuItemId: number; name: string; qty: number }

export type SummaryOrder = {
  orderId: number
  customerName: string
  items: SummaryLine[]
  comment: string | null
  total: number
  paymentMethod: PaymentMethod
  paidStatus: 'unpaid' | 'paid'
  /** Added by the cook after the close. */
  late: boolean
  /** Step 19: a taxi order is marked on its stop; pickup orders are in `MenuSummary.pickup`. */
  fulfillment?: OrderFulfillment
  /** Cook bonuses to pack with this order. */
  bonuses?: BonusCount[] | null
}

/** One stop of the delivery list, from the orders' address copies: shared by name, then personal by customer. */
export type SummaryAddress = Omit<AddressFields, 'name'> & Hideable & {
  addressId: number
  kind: AddressKind
  /** The contact person (shared) or the customer (personal). */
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
  kitchen: KitchenLine[]
  addresses: SummaryAddress[]
  sets: SoldSet[]
  /** Step 19: pickup orders, packed apart (no delivery stop). */
  pickup?: SummaryOrder[]
  /** Cook bonuses to pack over every live order. */
  bonuses?: BonusCount[] | null
}

export type MarkedPaid = { paidOrderIds: number[] }

// Step 12: the cook's reports (GET /api/cook/reports).
export type ReportGranularity = 'day' | 'week' | 'month'

/** One period: sales (orders on its menu dates) and money (payments in, refunds out, on the day written). */
export type ReportBucket = {
  start: string
  end: string
  orders: number
  sales: number
  received: number
  refunded: number
  /** received − refunded: negative on a refund day. */
  net: number
}

/** A dish sold alone, or (step 17, `isSet`) a set as one row. */
export type ReportDish = { dishId: number | null; name: string; qty: number; total: number; setId?: number | null; isSet?: boolean }

/** A shared address, or every personal address in one unnamed row (`personal`). */
/** `pickup`: the row of pickup orders (no address, step 19). */
export type ReportAddress = { addressId: number | null; name: string | null; personal: boolean; pickup?: boolean; orders: number; total: number }

export type ReportUnpaid = { total: number; ledgerDebt: number; customers: number }

export type CookReport = {
  granularity: ReportGranularity
  today: string
  /** Oldest first; the last one is today's period. */
  buckets: ReportBucket[]
  selected: ReportBucket
  averageCheck: number
  dishes: ReportDish[]
  addresses: ReportAddress[]
  unpaid: ReportUnpaid
}

export type SiteAccent = 'berry' | 'orange' | 'green' | 'teal' | 'blue' | 'plum'

/** The cook's public site (21-qadam). `slug` null: not saved yet, `suggestion` is a free name for it. */
export type CookSite = {
  hostSuffix: string | null
  slug: string | null
  suggestion: string | null
  url: string | null
  enabled: boolean
  about: string | null
  instagram: string | null
  accent: SiteAccent
  /** The name may be changed again then; null: now. */
  slugLockedUntil: string | null
}

export type CookSiteInput = { slug: string; enabled: boolean; about: string | null; instagram: string | null; accent: SiteAccent }

export type SiteName = { state: 'free' | 'yours' | 'taken' | 'reserved' | 'invalid'; suggestion: string | null }
