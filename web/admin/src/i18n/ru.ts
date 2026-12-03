import type { MessageKey } from './uz.ts'

export const ru: Record<MessageKey, string> = {
  'login.title': 'Администратор Oshpazim',
  'login.subtitle': 'Чтобы продолжить, войдите через Telegram.',
  'login.loading': 'Проверка…',
  'login.error.rejected': 'Данные Telegram не подтверждены или устарели. Попробуйте ещё раз.',
  'login.error.notAdmin': 'Этот аккаунт Telegram не является администратором. Вход запрещён.',
  'login.error.generic': 'Не удалось войти. Проверьте интернет и попробуйте позже.',
  'login.error.config': 'Бот платформы не настроен: задайте переменную VITE_PLATFORM_BOT_USERNAME.',
  'app.title': 'Oshpazim admin',
}
