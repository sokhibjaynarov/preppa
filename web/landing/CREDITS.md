# Landing pictures: credits and notes

## Food photos (public/food): TEMPORARY placeholders

Free photos from Pexels ([licence](https://www.pexels.com/license/): free to use, no credit required; we credit anyway).
They are **not photos of Oshpazim cooks' food**. Replace them with real photos from the first cooks before launch.
The page does not say they are placeholders: only this file does.

| File | Dish | Source | Author (as on the Pexels page) |
|---|---|---|---|
| `food/osh-manti.webp`, `food/osh-thumb.webp` | Osh (plov), manti behind it | https://www.pexels.com/photo/traditional-uzbek-plov-with-dumplings-on-plate-32558904/ | Valeria Boltneva |
| `food/somsa.webp`, `food/somsa-bg.webp` | Somsa | https://www.pexels.com/photo/uzbek-samsas-on-a-wooden-coaster-16260568/ | Nadin Sh |
| `food/shashlik.webp` | Shashlik | https://www.pexels.com/photo/a-close-up-shot-of-delicious-shashlik-8707683/ | mefodiy |

Cropped to a square (`osh-thumb` 256 px, the others 640 px) and saved as WebP, so they are sharp at 2x.
`somsa-bg.webp` is the uncropped portrait photo (667 px wide, lower quality), used only behind a dark overlay in the last block.

## Mini App screens (public/shots/uz, public/shots/ru)

Real screens of the Mini App (master code), in Uzbek (`uz/`, for `/`) and in Russian (`ru/`, for `/ru/`), 390×844 at 2x,
saved as 640×1385 WebP. Captured in headless Chrome against a local API with a demo database (demo cook "Malika opa oshxonasi", demo customers).

- **Phone numbers.** No screen shows one; the customers list has demo customers without phones.
- **Re-captured 2026-12-08** after credit was removed: `cook-mijozlar.webp` (customers list) and `cust-cart.webp` (cash and card only),
  from the Mini App build with a mocked API (Playwright, Noto Sans); the Telegram bars come from the earlier capture.
- The Telegram top bar ("Yopish", the kitchen name) and the blue bottom button are drawn by the capture harness, because Telegram's own controls do not exist outside Telegram.
  The page's phone frame (status bar with 9:41, island) is HTML and CSS (`src/components/Phone.astro`).
- To refresh the screens after the Mini App changes, capture them again at 390×844 @2x, blur any number, resize to 640 px wide, save as WebP (quality about 80) under the same names.
  `tests/unit/assets.test.ts` keeps the files small (60 KB each) and the two languages in step.

## Cook photos and quotes

None yet. `src/data/stories.ts` is empty, so the "Oshpazlar aytadi" section is not on the page. See `src/lib/proof.ts` for how to turn it on.
