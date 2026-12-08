import { afterEach, describe, expect, it, vi } from 'vitest'
import { en } from './en.ts'
import { AUDIT_ACTIONS, auditActionLabel } from './labels.ts'
import { setLanguage } from './language.ts'
import { uz } from './uz.ts'

/** Every action step 13 (courier) writes to `audit_log` (`src/Infrastructure/Courier`, `OrderService.CancelAsync`). */
const courierActions = {
  courier_link_created: ['Kuryer havolasi yaratildi', 'Создана ссылка для курьера', 'Courier link created'],
  courier_link_revoked: ['Kuryer havolasi bekor qilindi', 'Ссылка курьера отозвана', 'Courier link revoked'],
  courier_departed: ['Kuryer yo‘lga chiqdi', 'Курьер выехал', 'Courier set off'],
  courier_delivered: ['Kuryer yetkazdi', 'Курьер доставил', 'Courier delivered'],
  courier_cash_entered: ['Kuryer naqd pul kiritdi', 'Курьер ввёл наличные', 'Courier entered cash'],
  courier_payment_confirmed: ['Kuryer naqdi tasdiqlandi', 'Наличные курьера подтверждены', 'Courier cash confirmed'],
  courier_payment_rejected: ['Kuryer naqdi rad etildi', 'Наличные курьера отклонены', 'Courier cash rejected'],
  courier_payment_dropped: [
    'Kuryer naqdi o‘chirildi (buyurtma bekor qilindi)',
    'Наличные курьера сняты (заказ отменён)',
    'Courier cash dropped (order cancelled)',
  ],
} as const

describe('auditActionLabel: step 13 courier actions', () => {
  afterEach(() => vi.restoreAllMocks())

  it.each(Object.entries(courierActions))('%s has an Uzbek, a Russian and an English label', (action, [uzLabel, ruLabel, enLabel]) => {
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('uz')
    expect(auditActionLabel(action)).toBe(uzLabel)
    vi.spyOn(navigator, 'language', 'get').mockReturnValue('ru-RU')
    expect(auditActionLabel(action)).toBe(ruLabel)
    setLanguage('en')
    expect(auditActionLabel(action)).toBe(enLabel)
  })

  it('an action the panel does not know shows as its code', () => {
    expect(auditActionLabel('courier_something_new')).toBe('courier_something_new')
  })
})

describe('auditActionLabel in English', () => {
  it('labels every audited action in English, never with the Uzbek text', () => {
    setLanguage('en')
    for (const action of AUDIT_ACTIONS) {
      const key = `audit.action.${action}` as keyof typeof uz
      expect(auditActionLabel(action), action).toBe(en[key])
      expect(auditActionLabel(action), action).not.toBe(uz[key])
    }
  })
})
