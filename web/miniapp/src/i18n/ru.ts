import type { MessageKey } from './uz.ts'

export const ru: Record<MessageKey, string> = {
  loading: 'Загрузка…',
  noBot: 'Неверная ссылка: бот не определён. Откройте приложение через Telegram-бот повара.',
  outsideTelegram: 'Это приложение работает только внутри Telegram. Откройте его через своего бота.',
  rejected: 'Вход отклонён. Откройте приложение в Telegram заново.',
  network: 'Нет связи с сервером. Проверьте интернет и попробуйте ещё раз.',
  ready: 'Добро пожаловать! Роли: {roles}',
  roleCustomer: 'клиент',
  roleCook: 'повар',
}
