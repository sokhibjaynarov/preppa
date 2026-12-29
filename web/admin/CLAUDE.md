# Admin panel

Paths below are from `web/admin/` or its `src/`, unless they start with `web/`. The API's side: `src/Api/Admin/CLAUDE.md`.

# Commands

- Admin: `npm --prefix web/admin run dev | build | test | lint`. `build` runs `scripts/bundle-size.mjs`: first-screen JS ≤ 385 KB gzip. Dev proxies `/api` to http://localhost:8080. Sign-in needs `VITE_PLATFORM_BOT_USERNAME` (platform bot username without `@`, in `web/admin/.env.local`). Pages (all lazy routes, `AppRoutes.test.ts`): dashboard, cooks list, cook card (tabs Umumiy, Faollik, Bot, Sayt, Manzillar, Billing (owner), Xatolar, Audit), Buyurtmalar, Monitoring, Audit (these three also for support), Xabarnoma, Sozlamalar, Billing (owner only; support gets a refusal page); react-router, TanStack Query, Recharts (lazy chunk). Tables with data-driven columns on phones go through `withColumnFloor` (`web/admin/src/components/tableColumns.ts`): Astryx squeezes columns without a width to one letter per line
- Admin Astryx CLI: `cd web/admin && npx astryx <cmd>` (component docs: `npx astryx component <Name>`)
- The admin Telegram Login Widget works only on a domain set with BotFather `/setdomain` for the platform bot, not on `localhost`. In dev expose Vite with `cloudflared tunnel --url http://localhost:5173`, run `/setdomain` with the tunnel domain, and open the admin panel through it.

# Conventions

- Admin uses Astryx pinned to an exact version (no `^` or `~`). Mini App and landing do not use Astryx.
- Admin needs React 19 (Astryx peer dependency).
- Dates only through `components/DateField`, money inputs through `MoneyInput`/`parseMoney`, screens with a query through `QueryView`, a list with pages through `PagedList` (pager, empty state, and the last page that has rows when the open one lost its own), rows that stay while a new filter loads (`keepPreviousData`) through `PendingRows` (`PagedList` does it itself), two dates that make a range through `dateRangeError`, a filter that is typed through `useUrlText` (digits: `NumberFilterInput`; a field that shows the URL's own value loses keys on a slow phone), a question that needs a reason through `ReasonDialog`.
- A refused action reads its data again. Its dialog therefore stands next to what that data draws, not inside the button, row or table that may be gone a moment later: the words of the refusal would go with it (`BotTab`, `InvoiceDialog`).
- A save puts the server's answer into the query cache at once, not only invalidates: forms open from the cached list (`pages/savedForms.test.tsx`).
- Astryx's own rules are below, in the block its CLI writes (keep the two marks). One of them does not hold here: the panel shows a status with `Badge` too, not only counts.

<!-- ASTRYX:START -->
Astryx v0.7.17 · 174 components
CLI: run every command as `npx astryx <cmd>` (shown below as `astryx ...`).

SETUP (once, in app entry e.g. main.tsx) — without these, components render unstyled:
  import "@astryxdesign/core/reset.css";
  import "@astryxdesign/core/astryx.css";

WORKFLOW — start every page from a template, never from scratch:
1. `astryx build "<idea>"` — names the template to scaffold from and the parts it lacks.
2. `astryx template <name> <path>` — scaffold it; keep its frame, gap and padding; replace the content.
3. `astryx component <Name>` to read props before using one; `astryx template <Block>` prints a block example to read for a part it lacks. Astryx names differ from other libraries: buttons, badges, tokens and tabs take their text in `label` (Text, Heading and Link take children), booleans start with `is` or `has` (`isOpen`, `isDisabled`), and every input takes `value` and `onChange`.
Changing an existing page? Keep it: skip step 2 and add components inside its sections; read a block example when it helps.
Before you deliver a build, run `astryx doctor --built <dir>`; don't deliver it if it fails.

RULES:
- No <div> — components handle all layout and spacing.
- Read `astryx docs layout` before changing a template's frame.
- Dense data = rows (Table, List/Item), not Card-wrapped lists. Badge = counts only.
- Style with component props first, then tokens (var(--color-*|--spacing-*|--radius-*)). No raw hex/px. No StyleX/Tailwind compiler here — don't use xstyle/utility classes directly. Some templates use StyleX and need a compiler plugin; see `astryx docs styling-overview`.
- THEMES: palettes and custom colors go through the theme, never :root overrides; so does a denser or roomier app (`editor set <name> spacing tight`), never gap and padding changes page by page. A change to one kind of part (the sidebar, its selected item, the gaps in a form) is a theme change too, not props on one page: `editor how "<ask>"` names the `set … --on <part>` line. No app yet: `astryx experimental theme preview app <dir>` makes a starter app that shows the theme. To make or change a theme (colors, fonts, corners, spacing, a look from a picture), prefer the experimental theme editor over hand-written theme files: `astryx experimental theme editor new <name> --like neutral`, then `editor set <name> <thing> <value>` or `editor how "<what you want>"`; wire it with `astryx theme add <name>`; after each change look at it with `astryx experimental theme editor show <name> --png` (takes pictures of real components) and open the PNGs it writes; a theme change is not done until you have looked at the pictures. In code, extend an imported theme to customize it; `theme eject <slug>` only forks source. See `astryx docs theme`.
- SELF-CHECK: re-read the file; replace any raw <div>/<span>, imported .css/@apply, or hardcoded #hex/px with the component or a token.

`astryx help` lists every command. Key ones beyond the workflow:
  search "<query>"   find any component / hook / doc / template
  discover <words>   integrations you could add
  docs <topic>       getting-started, principles, tokens, theme … (`astryx docs` lists all)
  docs cli           commands and API reference
  docs authoring     build an integration package, and every field it holds
  upgrade --from <old version> --apply   run after a dependency bump
To remove this block, run `astryx init --remove-agents`, which removes it from the agent files at the project root and in the folder you run it in; from any other file it leaves, delete everything from ASTRYX:START to ASTRYX:END.
<!-- ASTRYX:END -->
