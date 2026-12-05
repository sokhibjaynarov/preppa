# Mini App dizaynini yangilash — amalga oshirish rejasi

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Mini App'ning 22 ta ekrani va qobig'ini Tailwind v4 bilan "katta rasmli kartalar" (B) uslubida qayta bezash. Funksiya, oqim va API o'zgarmaydi.

**Architecture:** Tailwind v4 Vite plagini orqali ulanadi, `@theme` Telegram mavzusi o'zgaruvchilarini (`--tg-theme-*`) rang tokenlariga aylantiradi. Avval umumiy bloklar `src/ui/` da (mavjud primitivlar API'si saqlanadi, yangilari qo'shiladi), keyin ekranlar shu bloklardan qayta yig'iladi. Oxirida eski `index.css` klasslari o'chiriladi.

**Tech Stack:** React 19, TypeScript 7, Vite 8, Tailwind CSS 4.3.x (`tailwindcss`, `@tailwindcss/vite`), Vitest 5 + Testing Library (happy-dom), `@tma.js/sdk-react` 3.0.23.

**Spec:** `docs/superpowers/specs/2026-12-04-miniapp-redesign-design.md`. Maketlar: `.superpowers/brainstorm/393230-1796390632/content/customer-menu.html` (B ustuni), `cook-today.html` (o'rta va o'ng ustun). Maketlar git'da yo'q (`.superpowers/` ignore qilingan); fayllar diskda.

**Branch:** `miniapp-redesign`, `master`dan. Bitta PR.

## Global Constraints

- JS bundle: `npm --prefix web/miniapp run build` chiqishida `JS gzip ≤ 142 KB` (hozir 137,4 KB; chegara 250 KB).
- Ranglar faqat `@theme` tokenlaridan: `tg-bg`, `tg-text`, `tg-hint`, `tg-link`, `tg-button`, `tg-button-text`, `tg-section`, `tg-danger`, `tg-line`, `success`, `warning`. Komponent/ekran fayllarida hex rang, `bg-white`, `bg-black`, `text-white`, `text-black` yo'q.
- AA kontrast: biz yaratgan har bir juftlik (banner gradienti, `success`, `warning`). Banner gradienti tugma rangidan 15% gacha qoraygan tomonga boradi, oqqa emas; banner ichidagi kichik matn ≥ 14 px, `font-semibold`, shaffofligi 100%. `tg-hint` faqat ikkinchi darajali matnda; narx, son, holat hech qachon faqat `tg-hint` bilan emas.
- Bosiladigan har bir element ≥ 44×44 px; `:focus-visible` halqasi `tg-link` rangida, 2 px.
- `prefers-reduced-motion: reduce` da animatsiya va silliq aylantirish yo'q.
- Ikonkalar faqat `Icon` komponentidan (inline SVG, `currentColor`, `aria-hidden`); emoji yo'q.
- Matnlar `t()` orqali; yangi kalit `uz.ts` va `ru.ts` ga birga (`i18n.test.ts` tenglik va placeholder'larni tekshiradi). Tugma va sarlavha matnlari o'zgarmaydi; faqat maket bo'lgan joyda bo'laklangan yangi kalitlar.
- Har ekranda `h1` (`Screen`) qoladi. Ro'yxat elementlari `li`. "Boshlash" checklist'ida `li[data-done]`.
- Asosiy amal Telegram MainButton'da (`useMainButton`); sahifa ichidagi tugma faqat zaxira (`!native`).
- Mavjud testlar xatti-harakati kamaymaydi; matn tekshiruvi faqat shu ma'lumotni yangi ko'rinishda tekshiradigan qilib o'zgaradi.
- Har commit oldidan: `npm --prefix web/miniapp run lint` va `npm --prefix web/miniapp test` yashil.

## Review Focus

1. **Qorong'i mavzu**: komponentga qattiq yozilgan rang qorong'ida ko'rinmay qoladi → Task 1'dagi `noHardcodedColors` testi `src/**/*.tsx` ni tekshiradi.
2. **Ofis bonusidan oshib ketish** (12/10): chiziq 100% dan oshmasligi, `aria-valuenow` = `max` → Task 3 `Progress` testi.
3. **Rasmsiz taom va tugagan taom**: bo'sh rasm joyi qolmasligi, stepper ko'rinmasligi → Task 5 `DishCard` testlari.
4. **Uzun nom va rus matni** (320 px ekran): nom va narx bir-birini bosmaydi → `RowButton`, `DishCard`, `Hero` matn bloklarida `min-w-0` + `break-words`; Task 4 va 5 da `className` tekshiruvi emas, Task 11'dagi qo'lda ko'rishda 320 px va `ru` tilida tekshiriladi.
5. **Reduced motion bilan chip bosish**: `scrollIntoView({ behavior: 'auto' })` → Task 4 `Chips` testi.

---

### Task 1: Branch, Tailwind, mavzu tokenlari

**Files:**
- Modify: `.gitignore` (allaqachon `.superpowers/` qo'shilgan), `web/miniapp/package.json`, `web/miniapp/vite.config.ts`, `web/miniapp/src/index.css`, `web/miniapp/src/telegram/sdk.ts`, `web/miniapp/src/telegram/sdk.test.tsx`
- Add to commit: `docs/superpowers/specs/2026-12-04-miniapp-redesign-design.md`, shu reja
- Test: `web/miniapp/src/ui/noHardcodedColors.test.ts`

**Interfaces:**
- Produces: Tailwind rang klasslari `bg-tg-bg`, `text-tg-text`, `text-tg-hint`, `text-tg-link`, `bg-tg-button`, `text-tg-button-text`, `bg-tg-section`, `text-tg-danger`, `border-tg-line`, `bg-success`, `text-success`, `bg-warning`; radius `rounded-card` (16 px), `rounded-control` (14 px).

- [ ] **Step 1:** `git switch -c miniapp-redesign`; spec, reja va `.gitignore` ni commit qiling: `docs: Mini App redesign spec and plan`.
- [ ] **Step 2:** `npm --prefix web/miniapp install -D tailwindcss@4.3.5 @tailwindcss/vite@4.3.5` (aniq versiya, `^` siz — `package.json` da qo'lda tekshiring).
- [ ] **Step 3: Failing test** `noHardcodedColors.test.ts`: `import.meta.glob('/src/**/*.tsx', { query: '?raw', import: 'default', eager: true })` bilan test bo'lmagan `.tsx` fayllarni o'qiydi va har biri uchun `expect(source, path).not.toMatch(/#[0-9a-fA-F]{3,8}\b|\b(bg|text|border)-(white|black)\b/)`. Hozirgi `.tsx` larda hex rang yo'q, shuning uchun test darhol o'tadi: ishlashini ko'rish uchun `GroupsScreen.tsx` ga vaqtincha `text-white` yozib yiqilishini tekshiring, so'ng qaytaring.
- [ ] **Step 4:** `vite.config.ts` plaginlariga `tailwindcss()` (`@tailwindcss/vite`) qo'shing.
- [ ] **Step 5:** `index.css` boshiga `@import "tailwindcss";` va `@theme`:
  - `--color-tg-bg: var(--tg-theme-bg-color, Canvas)`, `--color-tg-text: var(--tg-theme-text-color, CanvasText)`, `--color-tg-hint: var(--tg-theme-hint-color, GrayText)`, `--color-tg-link: var(--tg-theme-link-color, LinkText)`, `--color-tg-button: var(--tg-theme-button-color, #2481cc)`, `--color-tg-button-text: var(--tg-theme-button-text-color, #fff)`, `--color-tg-section: var(--tg-theme-secondary-bg-color, color-mix(in srgb, CanvasText 6%, Canvas))`, `--color-tg-danger: var(--tg-theme-destructive-text-color, #d93025)`, `--color-tg-line: color-mix(in srgb, var(--color-tg-hint) 25%, transparent)`.
  - `--color-success: light-dark(#1e7e3e, #4cd27a)`, `--color-warning: light-dark(#b07800, #f5b400)`. `light-dark()` `color-scheme` ga qaraydi; hozir `startTelegram` uni o'rnatmaydi (faqat `themeParams.bindCssVars()`), shuning uchun Step 5a. Har ikkala rang o'z fonida (oq / `#17212b`) ≥ 4.5:1 ekanini hisoblab, qiymatni izohga yozing.
  - `--radius-card: 16px`, `--radius-control: 14px`.
  - Global qoidalar qoladi: `body` foni/rangi, `prefers-reduced-motion` bloki; `:focus-visible { outline: 2px solid var(--color-tg-link); outline-offset: 2px }` barcha bosiladigan elementlar uchun. Eski klasslar hozircha qoladi (Task 11 da o'chadi).
- [ ] **Step 5a: Telegram mavzusining yorug'/qorong'iligi.** `src/telegram/sdk.ts` ga `export function applyColorScheme(isDark: boolean): void` (`document.documentElement.style.colorScheme = isDark ? 'dark' : 'light'`); `startTelegram` `bindCssVars` dan keyin `attempt(() => { applyColorScheme(themeParams.isDark()); themeParams.isDark.sub(applyColorScheme) })`. Telegram'dan tashqarida `color-scheme: light dark` (tizim) qoladi. `sdk.test.tsx` ga test: mock `themeParams.isDark` `true` qaytarsa, `startTelegram()` dan keyin `document.documentElement.style.colorScheme === 'dark'` (mavjud mock naqshiga `isDark: Object.assign(() => true, { sub: vi.fn() })` qo'shing). Avval yiqilishini, keyin o'tishini tekshiring.
- [ ] **Step 6:** `npm --prefix web/miniapp run lint && npm --prefix web/miniapp test && npm --prefix web/miniapp run build` — yashil, `JS gzip` qatori o'zgarmagan.
- [ ] **Step 7:** Commit `feat(miniapp): Tailwind v4 with Telegram theme tokens`.

### Task 2: `Icon` va mavjud primitivlarni qayta bezash

**Files:**
- Create: `web/miniapp/src/ui/Icon.tsx`
- Modify: `web/miniapp/src/ui/ui.tsx`
- Test: `web/miniapp/src/ui/ui.test.tsx`

**Interfaces:**
- Produces:
  - `export type IconName = 'home' | 'calendar' | 'receipt' | 'dish' | 'more' | 'user' | 'plus' | 'minus' | 'clock' | 'truck' | 'gift' | 'check' | 'chevron' | 'phone' | 'edit'`
  - `export function Icon({ name, size = 24, className }: { name: IconName; size?: number; className?: string })` — 24×24 viewBox, `stroke="currentColor"`, `strokeWidth={2}`, `fill="none"`, `aria-hidden="true"`, `focusable="false"`.
  - `ui.tsx` dagi barcha eksportlar nomi va props'lari o'zgarmaydi. Qo'shimcha: `Section` ga `id?: string` (Chips nishoni); `Button` ga `variant` qatoriga `'soft'` qo'shiladi (maketdagi "+15 daqiqa": `bg-tg-section text-tg-link`), `block?: boolean` (to'liq kenglik).

- [ ] **Step 1: Failing tests** `ui.test.tsx`:
  - `Icon` `aria-hidden="true"` va `<svg width="20">` (`size={20}`).
  - `Section` `labelled` + `title` → `getByRole('region', { name })`; `id="cat-salad"` → `container.querySelector('#cat-salad')` mavjud.
  - `Button variant="soft"` va `block` render bo'ladi, `busy` → `aria-busy="true"` va `disabled`.
- [ ] **Step 2:** Yiqilishini tekshiring: `npm --prefix web/miniapp test -- src/ui/ui.test.tsx`.
- [ ] **Step 3:** `Icon.tsx` ni yozing (har ikonka bitta `path`/`polyline` to'plami, 2 px chiziqli).
- [ ] **Step 4:** `ui.tsx` markup'ini Tailwind'ga o'tkazing, maket bo'yicha: `Screen` (`h1` 26 px `font-extrabold`, sarlavha va `actions` bir qatorda, ostida `mb-4`), `Section` (`bg-tg-section rounded-card p-4 mb-3`, `h2` 18 px `font-bold mb-2`), `Button` variantlari (`primary`: `bg-tg-button text-tg-button-text`; `secondary`: `bg-tg-button/15 text-tg-link`; `soft`; `danger`: `bg-tg-danger/12 text-tg-danger`; `link`: fonsiz), hammasi `min-h-11 rounded-control px-4 font-semibold`; `Field`/`TextArea`/`Select` (yorliq 14 px `text-tg-hint`, input `min-h-11 rounded-control border border-tg-line bg-tg-bg px-3`), `Check` (`min-h-11`, katakcha 20 px), `Loading`/`Empty` (markazda ikonka + matn, `py-8`), `ErrorText` (`text-tg-danger`, qayta urinish tugmasi), `Confirm`, `PhotoInput` (96 px rasm `rounded-card`), `Status` (bo'sh bo'lsa render qilinmaydi — `null`).
- [ ] **Step 5:** `npm --prefix web/miniapp test` — hammasi yashil (ekran testlari rol/matn bo'yicha).
- [ ] **Step 6:** Commit `feat(miniapp): icon set and restyled base components`.

### Task 3: Ko'rsatish bloklari — `Hero`, `Stat`, `Progress`, `Tile`, `StatusPill`

**Files:**
- Create: `web/miniapp/src/ui/display.tsx`
- Test: `web/miniapp/src/ui/display.test.tsx`

**Interfaces:**
- Consumes: `Icon`, `IconName` (Task 2).
- Produces:
  - `Hero({ badge, label, value, aside, children }: { badge?: ReactNode; label?: string; value?: ReactNode; aside?: ReactNode; children?: ReactNode })` — `bg-linear-135 from-tg-button to-[color-mix(in_srgb,var(--color-tg-button)_85%,black)] text-tg-button-text rounded-card p-4`; `value` 30 px `font-extrabold tabular-nums`; `aside` o'ngda; `children` ostida.
  - `Stat({ value, label }: { value: ReactNode; label: string })` — `<div>` ichida `<b>` (20 px) va `<span>` (14 px semibold).
  - `Progress({ value, max, label, children }: { value: number; max: number; label: string; children?: ReactNode })` — `role="progressbar"`, `aria-label={label}`, `aria-valuemin={0}`, `aria-valuemax={max}`, `aria-valuenow={Math.min(value, max)}`; to'ldirish `bg-success`, kengligi `Math.min(100, value / max * 100)%`; `children` ostidagi matn.
  - `TileGrid({ children })` — `<ul className="grid grid-cols-3 gap-2">`; `Tile({ icon, label, onClick }: { icon: IconName; label: string; onClick: () => void })` — `<li><button>` ikonka + yorliq, `min-h-11`.
  - `type PillTone = 'neutral' | 'accent' | 'success' | 'warning' | 'danger'`; `StatusPill({ tone, children }: { tone: PillTone; children: ReactNode })`.

- [ ] **Step 1: Failing tests:**
  - `Progress value={12} max={10} label="Uzcard"` → `getByRole('progressbar', { name: 'Uzcard' })` da `aria-valuenow="10"`, `aria-valuemax="10"`; ichki to'ldirish `style.width === '100%'`.
  - `Progress value={7} max={10}` → `style.width === '70%'`.
  - `Tile` bosilganda `onClick` chaqiriladi; `getByRole('button', { name: 'Xulosa' })`.
  - `Hero label="Qabul yopilishiga" value="1:24:10"` ikkalasini ko'rsatadi.
- [ ] **Step 2:** Yiqilishini tekshiring.
- [ ] **Step 3:** `display.tsx` ni yozing.
- [ ] **Step 4:** Testlar yashil.
- [ ] **Step 5:** Commit `feat(miniapp): hero, stat, progress, tile and status pill`.

### Task 4: Ro'yxat, `Chips`, `TabBar` va ikki qobiq

**Files:**
- Create: `web/miniapp/src/ui/list.tsx`, `web/miniapp/src/ui/Chips.tsx`, `web/miniapp/src/ui/TabBar.tsx`
- Modify: `web/miniapp/src/cook/CookApp.tsx`, `web/miniapp/src/customer/CustomerApp.tsx`, `web/miniapp/src/App.tsx` (preview banner'lar)
- Test: `web/miniapp/src/ui/list.test.tsx`, `web/miniapp/src/ui/Chips.test.tsx`, `web/miniapp/src/ui/TabBar.test.tsx`

**Interfaces:**
- Consumes: `Icon`, `IconName`.
- Produces:
  - `List({ children, className }: { children: ReactNode; className?: string })` — `<ul>` `bg-tg-section rounded-card` ichida, qatorlar orasida `divide-y divide-tg-line`.
  - `Row({ children, done }: { children: ReactNode; done?: boolean })` — `<li data-done={done === undefined ? undefined : String(done)}>`, `px-4 py-3`.
  - `RowButton({ title, subtitle, end, media, onClick, chevron = true }: { title: ReactNode; subtitle?: ReactNode; end?: ReactNode; media?: ReactNode; onClick: () => void; chevron?: boolean })` — `<li><button>` to'liq qator, `min-h-11`, matn bloki `min-w-0 flex-1 break-words`, `subtitle` 13 px `text-tg-hint`, `end` o'ngda `font-semibold`, `chevron` — `Icon name="chevron"`.
  - `Chips({ label, items }: { label: string; items: { target: string; label: string }[] })` — `<nav aria-label={label}>` `sticky top-0 bg-tg-bg`, gorizontal aylanadigan qator; bosilganda `document.getElementById(target)?.scrollIntoView({ behavior: matchMedia('(prefers-reduced-motion: reduce)').matches ? 'auto' : 'smooth', block: 'start' })` va o'sha chip `aria-current="true"`.
  - `TabBar<T extends string>({ label, tabs, current, onSelect }: { label: string; tabs: { id: T; label: string; icon: IconName }[]; current: T; onSelect: (id: T) => void })` — `<nav aria-label>` `fixed inset-x-0 bottom-0 bg-tg-bg border-t border-tg-line pb-[env(safe-area-inset-bottom)]`, tugmalar `min-h-14`, ikonka + 11 px yorliq, faol tugmada `aria-current="page"` va `text-tg-link font-bold`.

- [ ] **Step 1: Failing tests:**
  - `Row done={false}` → `li` da `data-done="false"`; `done` berilmasa atribut yo'q.
  - `RowButton title="Plov" subtitle="2-taom" end="30 000 so'm"` → `getByRole('button', { name: /Plov/ })`, bosilganda `onClick`.
  - `Chips`: `window.matchMedia` ni `{ matches: true }` qaytaradigan qilib mock qiling, nishon elementga `scrollIntoView = vi.fn()`; chip bosilganda `toHaveBeenCalledWith({ behavior: 'auto', block: 'start' })` va chip `aria-current="true"`. `matches: false` da `behavior: 'smooth'`.
  - `TabBar`: `current="menu"` tugmasida `aria-current="page"`, boshqasida yo'q; bosish `onSelect('orders')`.
- [ ] **Step 2:** Yiqilishini tekshiring.
- [ ] **Step 3:** `list.tsx`, `Chips.tsx`, `TabBar.tsx` ni yozing.
- [ ] **Step 4:** Qobiqlar: `CookApp` `<main>` `mx-auto max-w-160 px-4 pt-4 pb-[calc(88px+env(safe-area-inset-bottom))]`, `nav.tabbar` o'rniga `TabBar` (ikonkalar: today `home`, menus `calendar`, orders `receipt`, dishes `dish`, more `more`). `CustomerApp`: `CookHeader` (48 px avatar `rounded-full`, nom 18 px `font-bold`, ostida bugungi sana `text-tg-hint` 13 px — `date()` `format.ts` dan bugungi kun bilan; preview belgisi `StatusPill tone="warning"`), `TabBar` (menu `dish`, orders `receipt`, profile `user`). Preview banner (`CustomerApp` va `App.tsx`) `bg-warning/20 text-tg-text`. Yorliqlar mavjud `tabLabels` kalitlaridan.
- [ ] **Step 5:** `npm --prefix web/miniapp test` — `today.test.tsx` "moves between tabs" (`aria-current="page"`) va mijoz testlari yashil.
- [ ] **Step 6:** Commit `feat(miniapp): list, chips, tab bar and app shells`.

### Task 5: Mijoz "Bugungi menyu" — `DishCard`, `Stepper`

**Files:**
- Create: `web/miniapp/src/customer/DishCard.tsx`
- Modify: `web/miniapp/src/customer/screens/MenuScreen.tsx`, `web/miniapp/src/i18n/uz.ts`, `web/miniapp/src/i18n/ru.ts`, `web/miniapp/src/customer/menu.test.tsx`
- Test: `web/miniapp/src/customer/DishCard.test.tsx`

**Interfaces:**
- Consumes: `Hero`, `Progress` (Task 3), `Chips`, `Section id` (Task 2, 4), `Icon`.
- Produces:
  - `DishCard({ item, qty, max, readOnly, onChange }: { item: CustomerMenuItem; qty: number; max: number; readOnly: boolean; onChange: (qty: number) => void })` — `<li>`; rasm bo'lsa `<img>` to'liq kenglik `h-35 object-cover` (`loading="lazy"`, `decoding="async"`, `alt=""`); `h3` nom; tarkib; narx `font-bold` + `custLeftCount`; o'ngda: `readOnly` yoki tugagan bo'lsa hech narsa / "Tugadi" `StatusPill tone="danger"`; `qty === 0` → "Qo'shish" tugmasi (`aria-label={t('custMore', { name })}`); `qty > 0` → `Stepper`. Tugagan karta `data-sold-out` + `opacity-50`.
  - `Stepper({ name, qty, max, onChange }: { name: string; qty: number; max: number; onChange: (qty: number) => void })` — `role="group" aria-label={name}`, tugmalar `custLess`/`custMore` `aria-label` bilan, `output aria-live="polite" aria-label={t('custQty', { name })}`, `bg-tg-button text-tg-button-text rounded-full`, tugma 44×44.
  - Yangi i18n kalitlari: `custLeftCount: '{count} ta qoldi'` / `'осталось {count}'` (`custLeft` o'rniga; `custLeft` o'chiriladi), `custAdd: "Qo'shish"` / `'Добавить'`, `deadlineLeftLabel: 'Qabul yopilishiga'` / `'До закрытия приёма'`, `custCategories: 'Kategoriyalar'` / `'Категории'`.

- [ ] **Step 1: Failing tests** `DishCard.test.tsx`:
  - rasmsiz element → `container.querySelector('img')` yo'q, nom va narx bor.
  - `soldOut: true, qty 0` → "Tugadi" ko'rinadi, `queryByRole('group')` va "Qo'shish" yo'q, `li` da `data-sold-out`.
  - `qty 0` → `getByRole('button', { name: "Plov: bittaga ko'paytirish" })` (ko'rinadigan matni "Qo'shish") bosilganda `onChange(1)`; `qty 2, max 2` → "+" `disabled`.
  - `remaining: 3` → `getByText('3 ta qoldi')`.
- [ ] **Step 2:** Yiqilishini tekshiring.
- [ ] **Step 3:** `DishCard.tsx` ni yozing; `MenuScreen.tsx` dagi ichki `DishCard` ni o'chirib, shuni ishlating. `MenuBody` tepasi: `Hero label={t('deadlineLeftLabel')} value={left}` (`acceptingOrders` va `left` bo'lsa; aks holda `Hero value={t('acceptClosed')}`), `aside` = `Icon truck` + `custDelivery`; `Screen` `h1` ("Bugungi menyu") qoladi, sana Hero ustida. Bonuslar: har biri `Progress value={progress.orders} max={bonus.threshold} label={officeLabel(...)}` ichida mavjud `bonusLine()` matni (o'zgarmaydi). `Chips label={t('custCategories')}` — `items` = `byCategory` (`target: \`cat-${category}\``), har kategoriya `Section id={\`cat-${category}\`} title labelled`, ichida `<ul className="grid gap-3">`. Zaxira tugma (`!native`): `fixed` pastki, `bg-tg-button`, chapda `custOrderButton` matni.
- [ ] **Step 4:** `menu.test.tsx` da `/qoldi: 3/` → `'3 ta qoldi'`; bonus matni tekshiruvi o'zgarmaydi, qo'shimcha: `getByRole('progressbar', { name: 'IT ofis, 3-qavat' })` `aria-valuenow="7"`. "+/−" testi `Qo'shish` → stepper oqimiga moslanadi (birinchi bosish "Qo'shish", keyingi "+"), tekshiriladigan summa o'zgarmaydi.
- [ ] **Step 5:** `npm --prefix web/miniapp test` yashil.
- [ ] **Step 6:** Commit `feat(miniapp): customer menu in the photo card style`.

### Task 6: Savat va oshpaz buyurtmalari maketi — egasining tasdig'i

Bu qadam kod emas; asosiy sessiya bajaradi (subagent emas).

- [ ] **Step 1:** Visual companion serverini tekshiring (`.superpowers/brainstorm/393230-1796390632/state/server-info` bor, `server-stopped` yo'q; to'xtagan bo'lsa `start-server.sh --project-dir D:/private/oshpazim` bilan qayta ishga tushiring).
- [ ] **Step 2:** `cart-orders.html` yozing: mijoz "Savat" (taomlar `List`, izoh, to'lov usuli, ofis, jami bloki, zaxira tugma) va oshpaz "Buyurtmalar" (taom bo'yicha jami plitkalari, ofislar `List`, buyurtma qatorlari: ism, ofis · taomlar · vaqt, summa, yopilgandan keyin "To'landi: naqd/karta"), yorug' mavzuda, B uslubida.
- [ ] **Step 3:** Egasiga URL va qisqa tavsif; javobni kuting. O'zgartirish so'ralsa `cart-orders-v2.html`. Tasdiqlangan qarorlarni spec'ning "Egasi hal qilgan qismlar" bo'limiga qo'shib commit qiling: `docs: cart and orders mockup decisions`.

### Task 7: Mijozning qolgan ekranlari

**Files:**
- Modify: `web/miniapp/src/customer/screens/CartScreen.tsx`, `OrderScreen.tsx`, `HistoryScreen.tsx`, `ProfileScreen.tsx`, `OnboardingScreen.tsx`, `web/miniapp/src/customer/OfficePicker.tsx`, `web/miniapp/src/customer/ui.tsx`
- Test: mavjud `order.test.tsx`, `history.test.tsx`, `profile.test.tsx`, `onboarding.test.tsx`, `preview.test.tsx`, `startParam.test.tsx`

**Interfaces:**
- Consumes: `List`, `Row`, `RowButton`, `Hero`, `Stat`, `StatusPill`, `Progress`, `Icon`, `ui.tsx` primitivlari.

- [ ] **Step 1:** `CartScreen` Task 6 maketiga ko'ra: taomlar `List`/`Row` (nom × son, o'ngda summa, sotuvda tugagan qator `text-tg-danger`), "Taomlarni o'zgartirish" `link`; izoh va to'lov `Section`da; ofis `Section` + bonus `Progress`; jami bloki (oraliq summa, yetkazish, izoh `tg-hint`, jami `font-extrabold` 20 px).
- [ ] **Step 2:** `OrderScreen`: holat `StatusPill` (`placed` accent, `preparing` warning, `delivering` accent, `delivered` success, `cancelled` danger) + holat bosqichlari ro'yxati (`Row` + `Icon check` bajarilganlarda), tarkib `List`, tahrirlash/bekor qilish tugmalari (`Confirm` qoladi).
- [ ] **Step 3:** `HistoryScreen`: balans `Hero` (`value` = qarz summasi, `label` mavjud balans kaliti), "Qarzni to'lash" tugmasi; buyurtmalar `List` ichida `OrderRow` → `RowButton` (sana, taomlar `subtitle`, summa `end`) + "Takrorlash" tugmasi qator ostida.
- [ ] **Step 4:** `ProfileScreen`, `OnboardingScreen`, `OfficePicker`: formalar `Section` ichida, ofislar ro'yxati `List`/`RowButton`, `CustomerError` `ErrorText` uslubida.
- [ ] **Step 5:** `npm --prefix web/miniapp test` yashil; matn tekshiruvi o'zgargan bo'lsa, faqat Global Constraints qoidasiga ko'ra.
- [ ] **Step 6:** Commit `feat(miniapp): customer cart, order, history and profile restyled`.

### Task 8: Oshpaz "Bugun" — `StartCard`, Hero, plitkalar, ofis kartalari

**Files:**
- Create: `web/miniapp/src/cook/StartCard.tsx`
- Modify: `web/miniapp/src/cook/screens/TodayScreen.tsx`, `web/miniapp/src/i18n/uz.ts`, `ru.ts`, `web/miniapp/src/cook/today.test.tsx`
- Test: `web/miniapp/src/cook/StartCard.test.tsx`

**Interfaces:**
- Consumes: `Hero`, `Stat`, `TileGrid`, `Tile`, `Progress`, `StatusPill`, `List`, `Row`, `Button variant="soft"`, `Confirm`.
- Produces:
  - `StartCard({ start }: { start: StartChecklist })` — hammasi bajarilgan bo'lsa `null`. `<section role="region" aria-label={t('startTitle')}>`, `bg-warning/15 rounded-card`; `<button aria-expanded>`: halqa (`conic-gradient` `var(--color-warning)` bilan, markazda `{done}/{total}`), `startCardTitle`, `startNext` (birinchi bajarilmagan qadam matni); ochilganda `List` ichida har qadam `Row done={…}` (+ `stepMainAppHint` hozirgidek). `steps` massivi `TodayScreen.tsx` dan shu faylga ko'chadi.
  - Yangi i18n kalitlari (uz / ru):
    - `startCardTitle: 'Sozlashni tugating'` / `'Завершите настройку'`
    - `startNext: 'Keyingi qadam: {step}'` / `'Следующий шаг: {step}'`
    - `statOrders: 'buyurtma'` / `'заказов'`
    - `statTotal: "so'm jami"` / `'сум итого'`
    - `officeCount: '{count} ta'` / `'{count} шт.'`
    - `bonusFreeLeft: 'Tekin yetkazishgacha yana {left} ta'` / `'До бесплатной доставки ещё {left}'`
    - `bonusFreeDone: 'Yetkazish tekin ✓'` / `'Доставка бесплатно ✓'`
    - `bonusGiftLeft: "Sovg'agacha ({gift}) yana {left} ta"` / `'До подарка ({gift}) ещё {left}'`
    - `bonusGiftDone: "Sovg'a olindi: {gift} ✓"` / `'Подарок получен: {gift} ✓'`
    - `bonusDiscountLeft: '{percent}% chegirmagacha yana {left} ta'` / `'До скидки {percent}% ещё {left}'`
    - `bonusDiscountDone: '{percent}% chegirma ✓'` / `'Скидка {percent}% ✓'`
    - `noBonus: "Bonus yo'q"` / `'Без бонуса'`
    - Eski `bonusFree`, `bonusFreeReached`, `bonusGift`, `bonusGiftReached`, `bonusDiscount`, `bonusDiscountReached`, `officeOrders` boshqa joyda ishlatilmasa o'chiriladi (`grep` bilan tekshiring).

- [ ] **Step 1: Failing tests** `StartCard.test.tsx`: yopiq holatda `getByRole('button', { name: /Sozlashni tugating/ })` `aria-expanded="false"` va `getByText(/Keyingi qadam: Guruh ulangan/)` (fixture: `groups: 0`, oldingilari bajarilgan); bosgandan keyin `aria-expanded="true"` va `getByText('Bot tayyor').closest('li')` da `data-done="true"`; hammasi bajarilgan → `container` bo'sh.
- [ ] **Step 2:** `today.test.tsx` ni yangi ko'rinishga moslang:
  - checklist testi: region "Boshlash" → avval "Sozlashni tugating" tugmasini bosing, keyin uchta `data-done` tekshiruvi o'zgarmaydi.
  - totals testi: `expect(screen.getByText('buyurtma').closest('div')).toHaveTextContent('2')`, `expect(screen.getByText("so'm jami").closest('div')).toHaveTextContent('70 000')`, `const office = screen.getByText('IT Park').closest('li')!`, `within(office).getByText('2 ta')`, `within(office).getByRole('progressbar', { name: 'IT Park' })` `aria-valuenow="2"` `aria-valuemax="3"`, `within(office).getByText('Tekin yetkazishgacha yana 1 ta')`.
  - "close now" va "tabs" testlari o'zgarmaydi.
- [ ] **Step 3:** Yiqilishini tekshiring.
- [ ] **Step 4:** `StartCard.tsx` ni yozing; `TodayScreen` ni maket bo'yicha qayta yig'ing: `Screen` `h1` "Bugun" (ustida sana `tg-hint`), `StartCard`, `Hero` (`badge` = `StatusPill` menyu holati, `label` `deadlineLeftLabel`, `value` taymer yoki `acceptClosed`, `children` = ikki `Stat`), ostida `grid-cols-2`: `Button variant="soft"` "+15 daqiqa" va `Confirm` ("Qabulni hozir yopish"; faqat `open && left`), `TileGrid`: Menyu (`calendar`), Buyurtmalar (`receipt`), Xulosa (`receipt`… yoki `edit`; `draft`/`scheduled` da yo'q), "Ofislar" sarlavhasi va `List` ichida har ofis `Row`: nom + `officeCount`, bonus bo'lsa har biri uchun `Progress` + `bonus*Left/Done` matni, bo'lmasa `noBonus`. Menyu yo'q holati: `Empty` + `primary` "Menyu" tugmasi.
- [ ] **Step 5:** Testlar yashil.
- [ ] **Step 6:** Commit `feat(miniapp): cook Today in the new style`.

### Task 9: Oshpaz buyurtmalari — `OrdersScreen`, `SummaryScreen`, `OrderFormScreen`

**Files:**
- Modify: `web/miniapp/src/cook/screens/OrdersScreen.tsx`, `SummaryScreen.tsx`, `OrderFormScreen.tsx`
- Test: mavjud `orders.test.tsx`, `deadline.test.tsx`, `doubleSubmit.test.tsx`, `doubleSubmitNative.test.tsx`

**Interfaces:**
- Consumes: `List`, `Row`, `RowButton`, `Stat`, `StatusPill`, `TileGrid`, `Button`.

- [ ] **Step 1:** `OrdersScreen` Task 6 maketiga ko'ra: sarlavha amallari ("Buyurtma qo'shish", "Xulosa") `Screen actions`da; "Taomlar bo'yicha" `List` (nom, o'ngda `× N` `font-bold`); "Ofislar bo'yicha" `List` (`officeTotal`); buyurtmalar `List`: `RowButton` (`title` ism, bekor qilinganida `line-through` klassi bilan — `style` atributi o'rniga, `subtitle` ofis · taomlar · vaqt + izoh, `end` summa yoki `StatusPill tone="danger"`), `closed` bo'lsa ostida `MarkPaid` tugmalari `grid-cols-2`.
- [ ] **Step 2:** `SummaryScreen`: tepada ikki `Stat` (`ordersCount` → `statOrders`, `totalSum` → `statTotal`) `bg-tg-section` plitkada; oshxona, qadoqlash, yetkazish ro'yxatlari `List`; "Hammasi to'landi" tugmalari hozirgidek. `ordersCount`/`totalSum` kalitlari boshqa ekranlarda qolsa saqlanadi.
- [ ] **Step 3:** `OrderFormScreen`: mijoz tanlash, taomlar (`Stepper` emas — mavjud son maydonlari `Field`), jami `font-extrabold`, saqlash MainButton/zaxira.
- [ ] **Step 4:** `npm --prefix web/miniapp test` yashil.
- [ ] **Step 5:** Commit `feat(miniapp): cook orders, summary and order form restyled`.

### Task 10: Oshpazning qolgan ekranlari

**Files:**
- Modify: `web/miniapp/src/cook/screens/MenusScreen.tsx`, `MenuScreen.tsx`, `MenuFormScreen.tsx`, `DishesScreen.tsx`, `DishScreen.tsx`, `OfficesScreen.tsx`, `OfficeScreen.tsx`, `BonusRulesScreen.tsx`, `GroupsScreen.tsx`, `GroupScreen.tsx`, `MoreScreen.tsx`, `SettingsScreen.tsx`
- Test: mavjud `menus.test.tsx`, `dishes.test.tsx`, `more.test.tsx`

**Interfaces:**
- Consumes: `List`, `Row`, `RowButton`, `StatusPill`, `Icon`, `ui.tsx` primitivlari.

- [ ] **Step 1:** Ro'yxat ekranlari (`MenusScreen`, `DishesScreen`, `OfficesScreen`, `BonusRulesScreen`, `GroupsScreen`, `MoreScreen`): har `ul.list` + `button.row-button` → `List` + `RowButton`. `DishesScreen` `media` = 48 px `rounded-control` rasm (bo'lsa), `subtitle` kategoriya, `end` narx; arxiv almashtirgich `link`. `MenusScreen` `end` = `StatusPill` holat bo'yicha (`open` success, `scheduled` accent, `draft` neutral, `closed`/`delivered` neutral, `cancelled` danger). `BonusRulesScreen` nofaol qoida `text-tg-hint` (`muted` o'rniga). `GroupsScreen` dagi `<a className="button button-primary" style=…>` → Tailwind klasslari, `style` yo'q.
- [ ] **Step 2:** Forma ekranlari (`MenuFormScreen`, `DishScreen`, `OfficeScreen`, `GroupScreen`, `SettingsScreen`, `MenuScreen` tafsiloti): maydonlar `Section` guruhlarida, `grid-2` → `grid grid-cols-2 gap-2`, `days` → `flex flex-wrap gap-x-3 gap-y-1`, xavfli amallar `Confirm`, saqlash MainButton/zaxira.
- [ ] **Step 3:** `grep -rn 'className="\(muted\|list\|row-button\|grid-2\|screen-actions\|field\|check\|section\|error\|days\|steps\|order-row\)"' web/miniapp/src` — natija bo'sh.
- [ ] **Step 4:** `npm --prefix web/miniapp test` yashil.
- [ ] **Step 5:** Commit `feat(miniapp): remaining cook screens restyled`.

### Task 11: Tozalash, hujjatlar, tekshiruv

**Files:**
- Modify: `web/miniapp/src/index.css`, `docs/SPEC.md:58`, `CLAUDE.md` (Conventions)

- [ ] **Step 1:** `index.css` dan eski klass qoidalarini (`.app` dan keyingi hamma komponent bloklari: `.cook`, `.screen-*`, `.section`, `.list`, `.row-button`, `.button*`, `.field*`, `.check`, `.photo`, `.confirm`, `.status`, `.grid-2`, `.days`, `.tabbar*`, `.cook-header`, `.cook-avatar`, `.badge`, `.preview-banner`, `.dish-*`, `.sold-out`, `.order-cancelled`, `.stepper*`, `.bonus-line`, `.closed-note`, `.muted`, `.error`) o'chiring; `@import`, `@theme`, `body`, `:focus-visible`, `prefers-reduced-motion` qoladi. `grep -rn "className=\"[a-z-]*\"" web/miniapp/src --include=*.tsx` da faqat Tailwind klasslari qolganini ko'zdan kechiring.
- [ ] **Step 2:** `docs/SPEC.md:58` Mini App qatori: "…; UI kutubxonasiz: Tailwind CSS v4 (utility), Telegram mavzusi CSS o'zgaruvchilari `@theme` orqali, o'z komponentlari". `CLAUDE.md` Conventions'ga: "Mini App styles with Tailwind CSS v4 utilities; colors only from the `@theme` tokens in `web/miniapp/src/index.css` (Telegram `--tg-theme-*` plus `success`/`warning`), no hex colors in components (`noHardcodedColors.test.ts`), icons from `src/ui/Icon.tsx`."
- [ ] **Step 3:** To'liq tekshiruv: `npm --prefix web/miniapp run lint`, `npm --prefix web/miniapp test`, `npm --prefix web/miniapp run build`. Kutilgan: hammasi yashil, `JS gzip: ≤ 142.0 KB`. Chiqishni egasiga hisobotga yozing.
- [ ] **Step 4:** Qo'lda ko'rish (asosiy sessiya): Mini App tunnel orqali Telegram'da (CLAUDE.md "Gotchas": `cloudflared tunnel --url http://localhost:5173`, `?b=<botId>`), yorug' va qorong'i Telegram mavzusida, `ru` tilida va 320 px kenglikda: mijoz menyusi, savat, buyurtma, tarix; oshpaz Bugun, Buyurtmalar, Taomlar, Sozlamalar. Uzun nomlar sig'adi, matn o'qiladi, fokus halqasi ko'rinadi. Topilganlarni tuzatib commit qiling.
- [ ] **Step 5:** Commit `chore(miniapp): drop legacy CSS; document Tailwind in SPEC and CLAUDE.md`; push va PR (`github-pr-flow`: CI yashil + egasining qo'lda sinovi, keyin merge).
