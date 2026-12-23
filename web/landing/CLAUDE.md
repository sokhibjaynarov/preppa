# Landing

- Landing: `npm --prefix web/landing run dev | build | test` (test: `node --test` units, then Playwright on `astro preview`; first time `npx --prefix web/landing playwright install chromium`). Build and test need `PUBLIC_PLATFORM_BOT_USERNAME` and `PUBLIC_SITE_URL` (absolute http(s) origin; canonical, hreflang and og:image are built on it; the build fails without either, e.g. `preppa_test_bot` and `https://preppa.example`); optional `PUBLIC_PRICE_MONTHLY`, `PUBLIC_CONTACT_PHONE`, `PUBLIC_CONTACT_TELEGRAM`, `PUBLIC_CF_ANALYTICS_TOKEN`, `PUBLIC_PAYMENT_APPS` (step 19c: `click,payme,…`, logos from `public/pay/<app>.svg` in the pricing card and an FAQ question; an unknown name fails the build; see `web/landing/.env.example`), `PUBLIC_LEGAL_OPERATOR` (then `PUBLIC_LEGAL_TIN`, `PUBLIC_LEGAL_ADDRESS` and a contact are required): builds `/privacy/` and `/terms/` in the three languages with footer links and sitemap entries; export the same variables for the e2e run. Pages `/` (uz), `/ru/` (ru) and `/en/` (en) share that config; texts in `src/i18n/{uz,ru,en}.ts`. OG images: `npm --prefix web/landing run og` writes `og.png`, `og-ru.png` and `og-en.png`
- The legal pages' texts are in `src/legal/{uz,ru,en}.ts`, the Uzbek one is binding, and every sentence is a checked fact: a change of retention, of who gets data, of access or of billing changes them too.
- The pictures of the app are taken from the real Mini App: `web/miniapp/e2e/landingShots.e2e.ts`, commands in `web/landing/CREDITS.md`. No test can tell that a picture is old: take them again after a screen in them changed.
- A page may not have a `style="…"` or `on…="…"` attribute (the image build fails: a hash cannot allow it); inline `<script>` and `<style>` are fine. A new outside origin goes into the landing's policy in `deploy/caddy/Caddyfile`.
- `overrides` in `package.json` gives `svgo` (Astro's SVG optimizer, which our build does not call) newer `css-select` and `css-what` than it asks for: those have open advisories. Remove the block once `npm audit` is clean without it.

## Development

When starting the dev server, use background mode:

```
astro dev --background
```

Manage the background server with `astro dev stop`, `astro dev status`, and `astro dev logs`.

## Documentation

Full documentation: https://docs.astro.build

Consult these guides before working on related tasks:

- [Adding pages, dynamic routes, or middleware](https://docs.astro.build/en/guides/routing/)
- [Working with Astro components](https://docs.astro.build/en/basics/astro-components/)
- [Using React, Vue, Svelte, or other framework components](https://docs.astro.build/en/guides/framework-components/)
- [Adding or managing content](https://docs.astro.build/en/guides/content-collections/)
- [Adding styles or using Tailwind](https://docs.astro.build/en/guides/styling/)
- [Supporting multiple languages](https://docs.astro.build/en/guides/internationalization/)
