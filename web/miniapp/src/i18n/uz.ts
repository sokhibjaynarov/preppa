export const uz = {
  loading: 'Yuklanmoqda…',
  noBot: "Havola noto'g'ri: bot aniqlanmadi. Ilovani oshpazning Telegram botidan oching.",
  outsideTelegram: 'Bu ilova faqat Telegram ichida ishlaydi. Uni Telegram botingiz orqali oching.',
  rejected: "Kirish rad etildi. Ilovani Telegram'dan qaytadan oching.",
  network: "Server bilan aloqa yo'q. Internetni tekshirib, qaytadan urinib ko'ring.",
  ready: 'Xush kelibsiz! Rollar: {roles}',
  roleCustomer: 'mijoz',
  roleCook: 'oshpaz',
} as const

export type MessageKey = keyof typeof uz
