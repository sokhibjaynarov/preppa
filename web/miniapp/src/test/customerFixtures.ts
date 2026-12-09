import type { CustomerDeliveryTerms, CustomerDish, CustomerMe, CustomerMenu, CustomerMenuDay, CustomerMenuDays, CustomerMenuItem, CustomerAddress, CustomerOrder } from '../api/customerTypes.ts'

export const groupRef = '17_0123456789abcdef'

export const itPark: CustomerAddress = {
  id: 3,
  kind: 'shared',
  name: 'IT Park',
  lat: 41.3385,
  lng: 69.3342,
  addressText: 'Amir Temur 1',
  entrance: null,
  floor: '3-qavat',
  apartment: null,
  landmark: null,
  note: null,
  isDefault: true,
  distanceKm: null,
}

/** A customer's own address ("Uy"). */
export const home: CustomerAddress = {
  id: 30,
  kind: 'personal',
  name: 'Uy',
  lat: 41.2875,
  lng: 69.2041,
  addressText: "Navoiy ko'chasi 12",
  entrance: '2',
  floor: '4',
  apartment: '17',
  landmark: 'Makro yonida',
  note: null,
  isDefault: false,
  distanceKm: null,
}

/** The cook's delivery terms as the customer sees them: by default one fixed 5 000 so'm fee, no pickup. */
export function deliveryTerms(overrides: Partial<CustomerDeliveryTerms> = {}): CustomerDeliveryTerms {
  return {
    mode: 'fixed',
    fixedFee: 5000,
    baseFee: 0,
    perKmFee: 0,
    maxRadiusKm: null,
    freeFromSubtotal: null,
    freeFromPortions: null,
    freeWithinKm: null,
    pickup: null,
    ...overrides,
  }
}

export function me(overrides: Partial<CustomerMe> = {}): CustomerMe {
  return {
    cook: { name: 'Malika opa', photoUrl: null, botUsername: 'malika_bot', delivery: deliveryTerms() },
    user: { firstName: 'Aziz', phone: '+998901234567', language: 'uz' },
    phoneVerified: true,
    profile: { id: 9, address: itPark, canMessage: true, remindersEnabled: false },
    isPreview: false,
    ...overrides,
  }
}

/** A new customer: nothing verified, no profile. */
export function newcomer(): CustomerMe {
  return me({ user: { firstName: 'Aziz', phone: null, language: 'uz' }, phoneVerified: false, profile: null })
}

export function customerMenu(overrides: Partial<CustomerMenu> = {}): CustomerMenu {
  return {
    id: 5,
    date: '2026-12-05',
    deadlineAt: '2099-12-05T06:00:00Z',
    deliveryFrom: '2026-12-05T07:30:00Z',
    deliveryTo: '2026-12-05T08:30:00Z',
    status: 'open',
    acceptingOrders: true,
    items: [
      { id: 11, dishId: 1, name: 'Plov', description: 'Guruch, sabzi', category: 'second_course', photoUrl: null, price: 30000, remaining: 3, soldOut: false },
      { id: 12, dishId: 2, name: 'Salat', description: null, category: 'salad', photoUrl: null, price: 12000, remaining: null, soldOut: false },
    ],
    myOrderId: null,
    ...overrides,
  }
}

export function customerOrder(overrides: Partial<CustomerOrder> = {}): CustomerOrder {
  return {
    id: 40,
    menuId: 5,
    menuDate: '2026-12-05',
    deadlineAt: '2099-12-05T06:00:00Z',
    status: 'accepted',
    editable: true,
    addressId: 3,
    addressName: 'IT Park',
    address: {
      kind: 'shared',
      name: 'IT Park',
      lat: 41.3385,
      lng: 69.3342,
      addressText: 'Amir Temur 1',
      entrance: null,
      floor: '3-qavat',
      apartment: null,
      landmark: null,
      note: null,
    },
    items: [{ menuItemId: 11, dishId: 1, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }],
    subtotal: 60000,
    deliveryFee: 5000,
    discount: 0,
    total: 65000,
    paymentMethod: 'cash',
    paidStatus: 'unpaid',
    comment: null,
    createdAt: '2026-12-05T04:00:00Z',
    fulfillment: 'delivery',
    deliveryKm: null,
    customerPaysDriver: false,
    readyAt: null,
    ...overrides,
  }
}

/** "Tushlik set" (step 17): Plov + 2 × Non for 36 000 instead of 38 000, 9 left by the shared pool. */
export function customerSetItem(overrides: Partial<CustomerMenuItem> = {}): CustomerMenuItem {
  return {
    id: 21,
    dishId: null,
    kind: 'set',
    setId: 40,
    name: 'Tushlik set',
    description: null,
    category: null,
    photoUrl: null,
    price: 36000,
    remaining: 9,
    soldOut: false,
    components: [
      { dishId: 1, name: 'Plov', category: 'second_course', qty: 1, photoUrl: null },
      { dishId: 3, name: 'Non', category: 'other', qty: 2, photoUrl: null },
    ],
    separateSum: 38000,
    saving: 2000,
    soldOutReason: null,
    ...overrides,
  }
}

/** A day chip: an open menu taking orders, no order of mine. */
export function menuDay(overrides: Partial<CustomerMenuDay> & Pick<CustomerMenuDay, 'id' | 'date'>): CustomerMenuDay {
  return { status: 'open', deadlineAt: '2099-12-05T06:00:00Z', acceptingOrders: true, myOrderId: null, ...overrides }
}

/** `GET /api/customer/menus/available`: today (5, 2026-12-05), tomorrow (6) and 8 December (7), all open. */
export function menuDays(menus?: CustomerMenuDay[]): CustomerMenuDays {
  return {
    today: '2026-12-05',
    menus: menus ?? [menuDay({ id: 5, date: '2026-12-05' }), menuDay({ id: 6, date: '2026-12-06' }), menuDay({ id: 7, date: '2026-12-08' })],
  }
}

export const catalogDishes: CustomerDish[] = [
  { id: 3, name: 'Mastava', description: "Guruchli sho'rva", category: 'first_course', photoUrl: 'https://img.example/mastava.webp', price: 25000 },
  { id: 1, name: 'Plov', description: 'Guruch, sabzi', category: 'second_course', photoUrl: null, price: 30000 },
  { id: 2, name: 'Salat', description: null, category: 'salad', photoUrl: null, price: 12000 },
]
