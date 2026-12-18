import { describe, expect, it } from 'vitest'
import { en } from './en.ts'
import { uz } from './uz.ts'

// Words the Uzbek panel already uses in English (product terms, roles, brand and technical names). Any other identical
// pair is an untranslated text.
const sameInEnglish = new Set<string>([
  'app.title',
  'nav.dashboard',
  'dashboard.title',
  'nav.hangfire',
  'role.owner',
  'role.support',
  'kpi.mrr',
  'chart.gmv',
  'cook.telegram',
  'cook.bot',
  'cook.handover.bot',
  'activity.gmv',
  'activity.col.gmv',
  'nav.billing',
  'billing.title',
  'cook.tab.billing',
  'invoices.breakdown',
  'method.click',
  'method.payme',
  'method.uzum',
  'method.alif',
  'method.paylov',
  'method.uzqr',
  'invoice.actionsFor',
  'bot.section',
  'bot.username',
  'bot.mainWebApp',
  'bot.webhook',
  'botStep.webhook',
  'errors.col.bot',
  'monitoring.webhooks.col.bot',
  'nav.audit',
  'audit.title',
  'cook.tab.audit',
  'audit.actor.owner',
  'audit.actor.support',
  'adminUsers.col.username',
  'adminUsers.role.owner',
  'adminUsers.role.support',
  'invites.type.admin',
])

const placeholders = (text: string) => [...text.matchAll(/\{(\w+)\}/g)].map((match) => match[1]).sort()

describe('admin English texts', () => {
  it('has the same keys as Uzbek, all strings', () => {
    expect(Object.keys(en).sort()).toEqual(Object.keys(uz).sort())
    for (const [key, value] of Object.entries(en)) {
      expect(typeof value, key).toBe('string')
      expect(value.trim(), key).not.toBe('')
    }
  })

  it('translates every text, except the allow-listed names', () => {
    const keys = Object.keys(uz) as (keyof typeof uz)[]
    expect(keys.filter((key) => uz[key] === en[key] && !sameInEnglish.has(key))).toEqual([])
  })

  it('keeps every allow-listed key identical (a stale entry is removed)', () => {
    for (const key of sameInEnglish) expect(en[key as keyof typeof en], key).toBe(uz[key as keyof typeof uz])
  })

  it('has no Cyrillic', () => {
    expect(Object.entries(en).filter(([, text]) => /[Ѐ-ӿ]/.test(text)).map(([key]) => key)).toEqual([])
  })

  it('keeps the Uzbek placeholders', () => {
    const keys = Object.keys(uz) as (keyof typeof uz)[]
    // `templates.description` names a placeholder only as an example ("{nom}" / "{name}"): it is never filled in.
    const mismatched = keys.filter(
      (key) => key !== 'templates.description' && placeholders(uz[key]).join() !== placeholders(en[key]).join(),
    )
    expect(mismatched).toEqual([])
  })

  it('never says "debt", "credit" or "loan" (the unpaid amount is "unpaid", the cook’s bill "owed" / "arrears")', () => {
    const allowed = new Set(['audit.action.credit_limit_changed'])
    expect(
      Object.entries(en)
        .filter(([key, text]) => !allowed.has(key) && /\b(debt|debts|debtor|credit|loan)\b/i.test(text))
        .map(([key]) => key),
    ).toEqual([])
  })
})
