// Pure helpers for the build-time configuration. No import.meta here, so
// `node --test` can import this file directly (tests/unit/config.test.ts).
// One config for every page (/, /ru/, /en/): price, bot username and contacts.
import { t } from '../i18n/index.ts'
import type { Lang, MessageKey } from '../i18n/index.ts'

export type Env = Readonly<Record<string, string | boolean | undefined>>

export interface Contact {
  readonly href: string
  readonly label: string
}

/** Payment apps a cook can pay the monthly invoice with (step 19c, through WLCM), in the order Preppa offers them. */
export const PAYMENT_APPS = ['click', 'payme', 'uzum', 'alif'] as const

export type PaymentAppId = (typeof PAYMENT_APPS)[number]

export interface PaymentApp {
  readonly id: PaymentAppId
  /** The app's name: the logo's alt text and the FAQ answer's list (the same names as the bot's pay buttons). */
  readonly label: string
}

const PAYMENT_APP_LABELS: Record<PaymentAppId, string> = { click: 'Click', payme: 'Payme', uzum: 'Uzum', alif: 'Alif' }

/**
 * Each logo's viewBox size (public/pay/<id>.svg): the <img> width and height attributes, so the row keeps its place
 * while the logos load. They are the `full-light` files of fintechlogo.com/uz (owner 2026-12-18); Paylov, which that
 * catalog lacks, is not shown at all (owner 2026-12-18). WLCM's team allowed showing them (2026-12-17).
 * tests/unit/assets.test.ts compares the sizes.
 */
export const PAYMENT_APP_LOGOS: Record<PaymentAppId, { readonly width: number; readonly height: number }> = {
  click: { width: 1005, height: 256 },
  payme: { width: 761, height: 256 },
  uzum: { width: 662, height: 256 },
  alif: { width: 526, height: 256 },
}

/** Who runs Preppa, as the privacy policy and the terms name them. */
export interface LegalOperator {
  /** Legal form and name. */
  readonly operator: string
  /** STIR (9 digits) or, for a person, PINFL (14 digits). */
  readonly tin: string
  readonly address: string
}

export interface LandingConfig {
  readonly botUsername: string
  readonly ctaUrl: string
  readonly priceMonthly: string | null
  readonly phone: Contact | null
  readonly telegram: Contact | null
  readonly cfAnalyticsToken: string | null
  /** Origin of the public site, e.g. https://preppa.uz: canonical, hreflang and og:image are absolute on it. */
  readonly siteUrl: string
  /** PUBLIC_PAYMENT_APPS: the apps shown in the pricing card and the FAQ; empty, neither shows them. */
  readonly paymentApps: readonly PaymentApp[]
  /** Set by PUBLIC_LEGAL_OPERATOR; null: the privacy policy and the terms are not built at all. */
  readonly legal: LegalOperator | null
}

const TELEGRAM_USERNAME = /^[A-Za-z0-9_]{5,32}$/
const CF_TOKEN = /^[A-Za-z0-9_-]{8,128}$/
const PHONE = /^\+?[0-9][0-9 ()-]{6,24}$/
const TIN = /^(\d{9}|\d{14})$/

export class LandingConfigError extends Error {
  constructor(message: string) {
    super(`[landing config] ${message}`)
    this.name = 'LandingConfigError'
  }
}

function read(env: Env, key: string): string {
  const value = env[key]
  return typeof value === 'string' ? value.trim() : ''
}

export function ctaUrlFor(botUsername: string): string {
  return `https://t.me/${botUsername}?start=src_landing`
}

/**
 * Texts that mention the price come in pairs: the plain text, and the same text with the price in it.
 * Every place that shows the price goes through here, so without PUBLIC_PRICE_MONTHLY the price
 * phrase is simply not there: no empty placeholder, no dangling separator.
 * The test checks each pair (tests/unit/config.test.ts). The sticky bar is not a pair: it always shows
 * `stickyNote` and adds a second line, `stickyPrice`, only when there is a price (Sticky.astro).
 */
export const PRICE_PHRASES = {
  hero: ['heroTrial', 'heroTrialPrice'],
  faq: ['faqPriceFree', 'faqPriceMonthly'],
} as const satisfies Record<string, readonly [MessageKey, MessageKey]>

export type PricePhrase = keyof typeof PRICE_PHRASES

/**
 * The price as the page language writes it. PUBLIC_PRICE_MONTHLY is written the Uzbek way ("99 000"), which the
 * Uzbek and Russian pages show as it is; the English page groups a whole number with commas ("99,000"), like the
 * Mini App's English amounts. Anything that is not a plain whole number is shown as it was given.
 */
export function formatPrice(priceMonthly: string, lang: Lang): string {
  if (lang !== 'en') return priceMonthly
  const digits = priceMonthly.replace(/[\s\u00a0\u202f,.]/g, '')
  if (!/^\d{1,15}$/.test(digits)) return priceMonthly
  return Number(digits).toLocaleString('en-US')
}

/** The text for `phrase` in the page language: with the price when there is one, else without. */
export function priceText(priceMonthly: string | null, phrase: PricePhrase, lang: Lang): string {
  const [free, withPrice] = PRICE_PHRASES[phrase]
  return priceMonthly ? t(lang, withPrice, { price: formatPrice(priceMonthly, lang) }) : t(lang, free)
}

/**
 * FAQ "Narxi qancha?" answer in the page language: without a price there is no price sentence at all.
 * Every page passes the same `priceMonthly` (one config), only the words (and the English digit grouping) differ.
 */
export function priceAnswer(priceMonthly: string | null, lang: Lang): string {
  return priceText(priceMonthly, 'faq', lang)
}

/** FAQ "how do I pay for the subscription?" answer: the apps by name, then the card. */
export function payAnswer(apps: readonly PaymentApp[], lang: Lang): string {
  return t(lang, 'faqPayA', { apps: apps.map((app) => app.label).join(', ') })
}

function parsePaymentApps(raw: string): PaymentApp[] {
  if (!raw) return []
  const apps: PaymentApp[] = []
  for (const part of raw.split(',')) {
    const name = part.trim().toLowerCase()
    if (!(PAYMENT_APPS as readonly string[]).includes(name)) {
      throw new LandingConfigError(
        `PUBLIC_PAYMENT_APPS has "${name}", which is not one of ${PAYMENT_APPS.join(', ')} (comma-separated, e.g. click,payme).`,
      )
    }
    const id = name as PaymentAppId
    if (!apps.some((app) => app.id === id)) apps.push({ id, label: PAYMENT_APP_LABELS[id] })
  }
  return apps
}

function parseLegal(env: Env, hasContact: boolean): LegalOperator | null {
  const operator = read(env, 'PUBLIC_LEGAL_OPERATOR')
  if (!operator) return null
  const tin = read(env, 'PUBLIC_LEGAL_TIN')
  if (!TIN.test(tin)) {
    throw new LandingConfigError('PUBLIC_LEGAL_TIN is required with PUBLIC_LEGAL_OPERATOR: a STIR (9 digits) or a PINFL (14 digits).')
  }
  const address = read(env, 'PUBLIC_LEGAL_ADDRESS')
  if (!address) {
    throw new LandingConfigError('PUBLIC_LEGAL_ADDRESS is required with PUBLIC_LEGAL_OPERATOR: the operator’s address.')
  }
  if (!hasContact) {
    throw new LandingConfigError(
      'PUBLIC_CONTACT_PHONE or PUBLIC_CONTACT_TELEGRAM is required with PUBLIC_LEGAL_OPERATOR: the documents say whom to write to.',
    )
  }
  return { operator, tin, address }
}

export function parseLandingConfig(env: Env): LandingConfig {
  const botUsername = read(env, 'PUBLIC_PLATFORM_BOT_USERNAME').replace(/^@/, '')
  if (!botUsername) {
    throw new LandingConfigError(
      'PUBLIC_PLATFORM_BOT_USERNAME is required: the platform bot username without "@" (e.g. preppa_bot). See web/landing/.env.example.',
    )
  }
  if (!TELEGRAM_USERNAME.test(botUsername)) {
    throw new LandingConfigError(
      `PUBLIC_PLATFORM_BOT_USERNAME "${botUsername}" is not a Telegram username (5–32 characters: letters, digits, "_").`,
    )
  }

  const priceMonthly = read(env, 'PUBLIC_PRICE_MONTHLY') || null

  const phoneRaw = read(env, 'PUBLIC_CONTACT_PHONE')
  if (phoneRaw && !PHONE.test(phoneRaw)) {
    throw new LandingConfigError(`PUBLIC_CONTACT_PHONE "${phoneRaw}" is not a phone number (e.g. +998 90 123 45 67).`)
  }
  const phone = phoneRaw ? { href: `tel:${phoneRaw.replace(/[^+0-9]/g, '')}`, label: phoneRaw } : null

  const telegramRaw = read(env, 'PUBLIC_CONTACT_TELEGRAM').replace(/^@/, '')
  if (telegramRaw && !TELEGRAM_USERNAME.test(telegramRaw)) {
    throw new LandingConfigError(`PUBLIC_CONTACT_TELEGRAM "${telegramRaw}" is not a Telegram username (without "@").`)
  }
  const telegram = telegramRaw ? { href: `https://t.me/${telegramRaw}`, label: `@${telegramRaw}` } : null

  const cfAnalyticsToken = read(env, 'PUBLIC_CF_ANALYTICS_TOKEN') || null
  if (cfAnalyticsToken && !CF_TOKEN.test(cfAnalyticsToken)) {
    throw new LandingConfigError('PUBLIC_CF_ANALYTICS_TOKEN has unexpected characters (letters, digits, "-", "_" only).')
  }

  // Required: Google ignores a relative hreflang, and link previews need an absolute og:image.
  const siteRaw = read(env, 'PUBLIC_SITE_URL')
  if (!siteRaw) {
    throw new LandingConfigError(
      'PUBLIC_SITE_URL is required: the public origin, an absolute https:// URL (e.g. https://preppa.uz). Canonical, hreflang and og:image are built on it. See web/landing/.env.example.',
    )
  }
  let parsed: URL
  try {
    parsed = new URL(siteRaw)
  } catch {
    throw new LandingConfigError(`PUBLIC_SITE_URL "${siteRaw}" is not an absolute URL (e.g. https://preppa.uz).`)
  }
  if (parsed.protocol !== 'https:' && parsed.protocol !== 'http:') {
    throw new LandingConfigError(`PUBLIC_SITE_URL "${siteRaw}" must be an http(s) URL (e.g. https://preppa.uz).`)
  }
  const siteUrl = parsed.origin

  return {
    botUsername,
    ctaUrl: ctaUrlFor(botUsername),
    priceMonthly,
    phone,
    telegram,
    cfAnalyticsToken,
    siteUrl,
    paymentApps: parsePaymentApps(read(env, 'PUBLIC_PAYMENT_APPS')),
    legal: parseLegal(env, phone !== null || telegram !== null),
  }
}
