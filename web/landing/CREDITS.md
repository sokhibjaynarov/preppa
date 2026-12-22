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
`somsa-bg.webp` is the uncropped portrait photo (667 px wide, lower quality), used only behind a dark overlay in the last block.

## Mini App screens (public/shots/uz, public/shots/ru, public/shots/en)

Real screens of the Mini App in Uzbek (`uz/`, for `/`), Russian (`ru/`, for `/ru/`) and English (`en/`, for `/en/`),
390×844 at 2x, saved as 640×1385 WebP. All of them come from the Mini App build with a mocked API and sample data
(`web/miniapp/e2e/landingShots.e2e.ts`: WebKit, Noto Sans; its header has the commands), converted by
`scripts/shots.mjs`. Retake them when the Mini App's look or texts change (CI does not), then run `npm run og`:
the Open Graph images embed the customer menu.

- **Phone numbers.** No screen shows one; the customers list has sample customers without phones.
- **Re-captured 2026-12-22** (all screens, all languages). The clock stands at 05:30 Tashkent, so the countdown does
  not depend on when the pictures are taken.
- The Telegram top bar ("Yopish", the kitchen name) and the blue bottom button are drawn by the capture harness, because Telegram's own controls do not exist outside Telegram.
  The page's phone frame (status bar with 9:41, island) is HTML and CSS (`src/components/Phone.astro`).
- Refresh, per language (`uz`, `ru`, `en`): `npm --prefix web/miniapp run build`, then in `web/miniapp`
  `LANDING_LANG=<lang> LANDING_SHOTS_DIR=<dir>/<lang> npx playwright test landingShots --project=webkit`, then
  `node web/landing/scripts/shots.mjs <dir>/<lang> <lang>`, then `npm --prefix web/landing run og`.
  `tests/unit/assets.test.ts` keeps the files small (60 KB each) and the three languages in step.

## Cook photos and quotes

None yet. `src/data/stories.ts` is empty, so the "Oshpazlar aytadi" section is not on the page. See `src/lib/proof.ts` for how to turn it on.
