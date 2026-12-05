import { afterEach, describe, expect, it, vi } from 'vitest'
import { auditActionLabel } from './labels.ts'

/** Every action step 13 (courier) writes to `audit_log` (`src/Infrastructure/Courier`, `OrderService.CancelAsync`). */
const courierActions = {
  courier_link_created: ['Kuryer havolasi yaratildi', 'Создана ссылка для курьера'],
  courier_link_revoked: ['Kuryer havolasi bekor qilindi', 'Ссылка курьера отозвана'],
  courier_departed: ['Kuryer yo‘lga chiqdi', 'Курьер выехал'],
  courier_delivered: ['Kuryer yetkazdi', 'Курьер доставил'],
  courier_cash_entered: ['Kuryer naqd pul kiritdi', 'Курьер ввёл наличные'],
  courier_payment_confirmed: ['Kuryer naqdi tasdiqlandi', 'Наличные курьера подтверждены'],
  courier_payment_rejected: ['Kuryer naqdi rad etildi', 'Наличные курьера отклонены'],
  courier_payment_dropped: ['Kuryer naqdi o‘chirildi (buyurtma bekor qilindi)', 'Наличные курьера сняты (заказ отменён)'],
} as const

describe('auditActionLabel: step 13 courier actions', () => {
  afterEach(() => vi.restoreAllMocks())

  it.each(Object.entries(courierActions))('%s has an Uzbek and a Russian label', (action, [uz, ru]) => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')
    expect(auditActionLabel(action)).toBe(uz)
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')
    expect(auditActionLabel(action)).toBe(ru)
  })

  it('an action the panel does not know shows as its code', () => {
    expect(auditActionLabel('courier_something_new')).toBe('courier_something_new')
  })
})
