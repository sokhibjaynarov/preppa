import { parseLandingConfig } from './lib/landing-config'

// Read once at build time. A missing or invalid PUBLIC_PLATFORM_BOT_USERNAME
// throws here, so `astro build` fails instead of shipping broken CTA links.
export const config = parseLandingConfig({
  PUBLIC_PLATFORM_BOT_USERNAME: import.meta.env.PUBLIC_PLATFORM_BOT_USERNAME,
  PUBLIC_PRICE_MONTHLY: import.meta.env.PUBLIC_PRICE_MONTHLY,
  PUBLIC_CONTACT_PHONE: import.meta.env.PUBLIC_CONTACT_PHONE,
  PUBLIC_CONTACT_TELEGRAM: import.meta.env.PUBLIC_CONTACT_TELEGRAM,
  PUBLIC_CF_ANALYTICS_TOKEN: import.meta.env.PUBLIC_CF_ANALYTICS_TOKEN,
  PUBLIC_SITE_URL: import.meta.env.PUBLIC_SITE_URL,
  PUBLIC_PAYMENT_APPS: import.meta.env.PUBLIC_PAYMENT_APPS,
  PUBLIC_LEGAL_OPERATOR: import.meta.env.PUBLIC_LEGAL_OPERATOR,
  PUBLIC_LEGAL_TIN: import.meta.env.PUBLIC_LEGAL_TIN,
  PUBLIC_LEGAL_ADDRESS: import.meta.env.PUBLIC_LEGAL_ADDRESS,
})
