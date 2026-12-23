# Web apps

Each app has its own rules: `web/miniapp/CLAUDE.md`, `web/admin/CLAUDE.md`, `web/landing/CLAUDE.md`. Shared by the Mini App and the admin panel:

- Languages and money in texts: the root `CLAUDE.md`, "Conventions". A new text gets its key in all three languages in the same commit.
- A new or changed DTO: write the contract again (root `CLAUDE.md`, "Commands"), then adapt the hand-written TypeScript type and the code that uses it. A new type gets a line in the app's `src/api/contract.ts` (`Answer` = what the API sends, `Body` = what it reads) or in `scripts/contract.test.ts`, with the reason why the API has no counterpart. A body written at the request names its record: `{ … } satisfies Api.<Record>` (`Api` = `contract.generated.ts`, types only). The app never imports `contract.ts`.
- `web/scripts/bundle-chunks.mjs` measures both bundles; `deploy/caddy/Dockerfile` copies the whole `web/scripts/`.
- Each app makes its query client only in its own `queryClient.ts`: requests go out also when the phone says it is offline (`networkMode: 'always'`), so a failed one is told at once and a save is never sent later by itself. A client made elsewhere (tests too) would hold them back again.
- `#root` in `index.html` holds the words for a page whose script does not come (three languages, `late-start` in `index.css`: shown after 5 s, at once without the styles). No link or button there: a reload would lose Telegram's launch data, and the CSP allows no inline style or script.
- Errors that reach the user's browser go to `POST /api/client-errors` through each app's own reporter, which removes what is personal; the API cleans them again (`src/Api/Auth/CLAUDE.md`).
- Chrome ships no Uzbek ICU data (`Intl` with `uz` gives "M12 2" and English digit grouping); Node has it, so unit tests pass either way. The admin panel formats Uzbek dates with its own month names (`web/admin/src/format/format.ts`). Astryx has no Uzbek catalog: its own strings (field marks, counters, table/toast labels) come from `web/admin/src/i18n/astryxUz.ts` (Russian: Astryx's `ru-RU`, loaded only for a Russian panel).
