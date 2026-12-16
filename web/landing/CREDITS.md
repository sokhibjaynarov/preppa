# Landing pictures: credits and notes

## Food photos (public/food): TEMPORARY placeholders

Free photos from Pexels ([licence](https://www.pexels.com/license/): free to use, no credit required; we credit anyway).
They are **not photos of Preppa cooks' food**. Replace them with real photos from the first cooks before launch.
The page does not say they are placeholders: only this file does.

| File | Dish | Source | Author (as on the Pexels page) |
|---|---|---|---|
| `food/osh-manti.webp`, `food/osh-thumb.webp` | Osh (plov), manti behind it | https://www.pexels.com/photo/traditional-uzbek-plov-with-dumplings-on-plate-32558904/ | Valeria Boltneva |
| `food/somsa.webp`, `food/somsa-bg.webp` | Somsa | https://www.pexels.com/photo/uzbek-samsas-on-a-wooden-coaster-16260568/ | Nadin Sh |
| `food/shashlik.webp` | Shashlik | https://www.pexels.com/photo/a-close-up-shot-of-delicious-shashlik-8707683/ | mefodiy |

Cropped to a square (`osh-thumb` 256 px, the others 640 px) and saved as WebP, so they are sharp at 2x.
`osh-thumb.webp` and `somsa-bg.webp` (the uncropped portrait photo, 667 px wide) are no longer on the page since the 2026-12-16 redesign
(the hero's dish sticker and the last block's photo backdrop were dropped); they stay in `public/food` for now.

## Mini App screens (public/shots/uz, public/shots/ru, public/shots/en)

Real screens of the Mini App (master code), in Uzbek (`uz/`, for `/`) and in Russian (`ru/`, for `/ru/`), 390×844 at 2x,
saved as 640×1385 WebP. Captured in headless Chrome against a local API with a demo database (demo cook "Malika opa oshxonasi", demo customers).

- **Phone numbers.** No screen shows one; the customers list has demo customers without phones.
- **Re-captured 2026-12-08** after credit was removed: `cook-mijozlar.webp` (customers list) and `cust-cart.webp` (cash and card only),
  from the Mini App build with a mocked API (Playwright, Noto Sans); the Telegram bars come from the earlier capture.
- The Telegram top bar ("Yopish", the kitchen name) and the blue bottom button are drawn by the capture harness, because Telegram's own controls do not exist outside Telegram.
  The page's phone frame (status bar with 9:41, island) is HTML and CSS (`src/components/Phone.astro`).
- To refresh the screens after the Mini App changes, capture them again at 390×844 @2x, blur any number, resize to 640 px wide, save as WebP (quality about 80) under the same names.
  `tests/unit/assets.test.ts` keeps the files small (60 KB each) and the three languages in step.
- **English (`en/`, for `/en/`), 2026-12-08.** Same five screens and the same demo numbers, in English (kitchen "Malika's Kitchen",
  dishes Lagman, Mastava, Plov, Achichuk salad, Compote), from `web/miniapp/e2e/landingShots.e2e.ts`: the Mini App build with a
  mocked API in Playwright WebKit at 390×844 @2x; that spec also draws Telegram's top bar ("Close"/"Back") and, on the customer
  screens, the MainButton with the text the app set. No screen shows a phone number. Refresh:
  `npm --prefix web/miniapp run build`, then in `web/miniapp` `LANDING_SHOTS_DIR=<dir> npx playwright test landingShots --project=webkit`,
  then `node web/landing/scripts/shots.mjs <dir> en` (640×1385 WebP, quality 80), then `npm --prefix web/landing run og` for `og-en.png`.

- **All three languages re-captured 2026-12-09** (step 19, delivery terms): the bonus progress is gone from the customer menu
  and from "Bugun"; the menu shows the cook's "Yetkazish shartlari" card. All five screens of `uz/`, `ru/` and `en/` now come
  from `web/miniapp/e2e/landingShots.e2e.ts` with `LANDING_LANG=uz|ru|en` (same demo kitchen, dishes and sums as before; the
  date is the day of the capture). Refresh, per language: `npm --prefix web/miniapp run build`, then in `web/miniapp`
  `LANDING_LANG=<lang> LANDING_SHOTS_DIR=<dir>/<lang> npx playwright test landingShots --project=webkit`, then
  `node web/landing/scripts/shots.mjs <dir>/<lang> <lang>`, then `npm --prefix web/landing run og`.

## Fonts (src/assets/fonts)

Self-hosted WOFF2, Latin and Cyrillic subsets (Google Fonts' own split), both under the SIL Open Font License 1.1.
The licence texts are next to the files. Both faces carry ʻ (U+02BB), the Uzbek oʻ and gʻ.

| Files | Face | Source | Licence |
|---|---|---|---|
| `commissioner-800-latin.woff2`, `commissioner-800-cyrillic.woff2` | Commissioner, weight 800 (headings) | https://github.com/google/fonts/tree/main/ofl/commissioner | `OFL-Commissioner.txt` |
| `onest-latin.woff2`, `onest-cyrillic.woff2` | Onest, variable 100–900 (body) | https://github.com/google/fonts/tree/main/ofl/onest | `OFL-Onest.txt` |

## Cook photos and quotes

None yet. `src/data/stories.ts` is empty, so the "Oshpazlar aytadi" section is not on the page. See `src/lib/proof.ts` for how to turn it on.
