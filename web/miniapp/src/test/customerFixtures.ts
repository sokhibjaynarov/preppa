import type { CustomerMe, CustomerMenu, CustomerOffice, CustomerOrder } from '../api/customerTypes.ts'

export const groupRef = '17_0123456789abcdef'

export const itOffice: CustomerOffice = { id: 3, name: 'IT ofis', address: 'Amir Temur 1', floorNote: '3-qavat', deliveryFee: 5000 }

export function me(overrides: Partial<CustomerMe> = {}): CustomerMe {
  return {
    cook: { name: 'Malika opa', photoUrl: null, creditAllowed: false },
    user: { firstName: 'Aziz', phone: '+998901234567', language: 'uz' },
    phoneVerified: true,
    profile: { id: 9, office: itOffice, canMessage: true, remindersEnabled: false },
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
    progress: {
      officeId: 3,
      name: 'IT ofis',
      floorNote: '3-qavat',
      orders: 7,
      bonuses: [{ ruleId: 1, type: 'free_delivery', threshold: 10, reached: false, remaining: 3, giftText: null, discountPercent: null }],
    },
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
    officeId: 3,
    officeName: 'IT ofis',
    items: [{ menuItemId: 11, dishId: 1, name: 'Plov', qty: 2, unitPrice: 30000, lineTotal: 60000 }],
    subtotal: 60000,
    deliveryFee: 5000,
    discount: 0,
    total: 65000,
    paymentMethod: 'cash',
    paidStatus: 'unpaid',
    comment: null,
    createdAt: '2026-12-05T04:00:00Z',
    ...overrides,
  }
}
