export const uz = {
  'login.title': 'Oshpazim administratori',
  'login.subtitle': 'Davom etish uchun Telegram orqali kiring.',
  'login.loading': 'Tekshirilmoqda…',
  'login.error.rejected': 'Telegram ma’lumotlari tasdiqlanmadi yoki eskirgan. Qayta urinib ko‘ring.',
  'login.error.notAdmin': 'Bu Telegram hisobi administrator emas. Kirish taqiqlangan.',
  'login.error.generic': 'Kirib bo‘lmadi. Internetni tekshirib, keyinroq qayta urinib ko‘ring.',
  'login.error.config':
    'Platforma boti sozlanmagan: VITE_PLATFORM_BOT_USERNAME o‘zgaruvchisini belgilang.',
  'app.title': 'Oshpazim admin',
} as const

export type MessageKey = keyof typeof uz
