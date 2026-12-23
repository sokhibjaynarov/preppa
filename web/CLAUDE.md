# Web apps

Each app has its own rules: `web/miniapp/CLAUDE.md`, `web/admin/CLAUDE.md`, `web/landing/CLAUDE.md`. Shared by the Mini App and the admin panel:

- Languages and money in texts: the root `CLAUDE.md`, "Conventions". A new text gets its key in all three languages in the same commit.
- A new or changed DTO: write the contract again (root `CLAUDE.md`, "Commands"), then adapt the hand-written TypeScript type and the code that uses it. A new type gets a line in the app's `src/api/contract.ts` (`Answer` = what the API sends, `Body` = what it reads) or in `scripts/contract.test.ts`, with the reason why the API has no counterpart. A body written at the request names its record: `{ … } satisfies Api.<Record>` (`Api` = `contract.generated.ts`, types only). The app never imports `contract.ts`.
- `web/scripts/bundle-chunks.mjs` measures both bundles; `deploy/caddy/Dockerfile` copies the whole `web/scripts/`.
- Errors that reach the user's browser go to `POST /api/client-errors` through each app's own reporter, which removes what is personal; the API cleans them again (`src/Api/Auth/CLAUDE.md`).
- Chrome ships no Uzbek ICU data (`Intl` with `uz` gives "M12 2" and English digit grouping); Node has it, so unit tests pass either way. The admin panel formats Uzbek dates with its own month names (`web/admin/src/format/format.ts`). Astryx has no Uzbek catalog: its own strings (field marks, counters, table/toast labels) come from `web/admin/src/i18n/astryxUz.ts` (Russian: Astryx's `ru-RU` and, for what it lacks, `astryxRu.ts`; both loaded only for a Russian panel). `web/admin/scripts/astryxTexts.test.ts` builds the panel and fails on an Astryx text in it that has no translation.
