import { afterEach, describe, expect, it, vi } from 'vitest'
import { en } from './en.ts'
import { INVOICE_METHODS, PAYMENT_METHODS } from '../api/types.ts'
import { AUDIT_ACTIONS, auditActionLabel, paymentMethodLabel } from './labels.ts'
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

describe('auditActionLabel: an erased customer', () => {
  it.each([
    ['uz', "Mijoz ma'lumoti o'chirildi"],
    ['ru', 'Данные клиента удалены'],
    ['en', 'Customer data deleted'],
  ] as const)('has its label in %s', (language, label) => {
    setLanguage(language)
    expect(auditActionLabel('customer.forgotten')).toBe(label)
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

/** Step 19c: an invoice paid through a payment app shows the app; the online payment's audit row has a label. */
describe('invoice payment methods', () => {
  afterEach(() => vi.restoreAllMocks())

  it('labels every invoice method in every language, the apps by their own names', () => {
    const apps = { click: 'Click', payme: 'Payme', uzum: 'Uzum', alif: 'Alif', paylov: 'Paylov', uzqr: 'UzQR' } as const
    expect(INVOICE_METHODS).toEqual(['cash', 'card', 'click', 'payme', 'uzum', 'alif', 'paylov', 'uzqr'])
    for (const language of ['uz', 'ru', 'en'] as const) {
      setLanguage(language)
      for (const method of INVOICE_METHODS) {
        const label = paymentMethodLabel(method)
        expect(label, `${language} ${method}`).not.toBe(`method.${method}`)
        if (method in apps) expect(label).toBe(apps[method as keyof typeof apps])
      }
    }
  })

  it('keeps the manual "paid" choices to cash, card, Click and Payme', () => {
    expect(PAYMENT_METHODS).toEqual(['cash', 'card', 'click', 'payme'])
  })

  it('labels the online payment audit action', () => {
    expect(AUDIT_ACTIONS).toContain('invoice.paid_online')
    setLanguage('uz')
    expect(auditActionLabel('invoice.paid_online')).toBe('To‘landi (ilova orqali)')
    setLanguage('ru')
    expect(auditActionLabel('invoice.paid_online')).toBe('Оплачено (через приложение)')
    setLanguage('en')
    expect(auditActionLabel('invoice.paid_online')).toBe('Paid (through an app)')
  })
})
