interface ImportMetaEnv {
  readonly PUBLIC_PLATFORM_BOT_USERNAME?: string
  readonly PUBLIC_PRICE_MONTHLY?: string
  readonly PUBLIC_CONTACT_PHONE?: string
  readonly PUBLIC_CONTACT_TELEGRAM?: string
  readonly PUBLIC_CF_ANALYTICS_TOKEN?: string
  readonly PUBLIC_SITE_URL?: string
  readonly PUBLIC_PAYMENT_APPS?: string
}

interface ImportMeta {
  readonly env: ImportMetaEnv
}
