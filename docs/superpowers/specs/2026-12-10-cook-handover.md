# Oshpazni oldindan sozlab topshirish (cook handover) — SPEC checklist (Sokhib tasdiqlagan, 2026-12-10)

Asos: `origin/master` `d81634d` (#37 merge qilingan), kod bo'yicha tekshirilgan.
Dizayn screenshot'lari PR tavsifida (§3 nomlari bo'yicha); PR-1 ekranlari haqiqiy ilovadan olingan.

**Holat:** PR-1 (#38) va PR-2 (#39) `master`da. PR-3 (`feat/release-cook-owner`) — "Egasini bo'shatish" (§4 "Mavjud oshpazni o'tkazish", §6, §11 variant A, §13a.6). Qabul qilingan qarorlar §13a'da.

**PR-3'dagi aniqliklar:** `POST /api/admin/cooks/{id}/release-owner` javobi 204 emas, 200 `CookDetailResponse` (blok kabi; panel kartani shu bilan yangilaydi). Bo'shatish ishlatilmagan bot yaratish so'rovlarini o'chiradi va eski egasining cook botidagi `/today`/`/summary` menyusini tozalaydi (bo'sh `setMyCommands`). Bo'shatilgan oshpaz topshirilganda holat, sinov va tarif o'zgarmaydi, `CookRegistered` yozilmaydi; boti bor oshpazga "Botimni yaratish" o'rniga `platform.handover_done_with_bot` (bot username + "Botni ochish"), owner'larga `owner.cook_handover_accepted_with_bot`; botsiz bo'shatilgan oshpazga `platform.handover_done_again`. Egalik har so'rovda `AdminTokenRevalidation`da tekshiriladi: `cook` rolli va `preview` tokenlar uchun `cooks.owner_user_id = sub`, aks holda 401 `cook_owner_changed` (Mini App "siz endi egasi emassiz" ekranini ko'rsatadi); impersonation tokenlari o'z sessiya tekshiruvida qoladi. Egasiz oshpazga hisob-faktura yozilmaydi (PR-1), shu jumladan bo'shatilgan `active` oshpazga ham, yangi egasi olguncha. Sokhib qarori (2026-12-11, "to'g'risini qil"): bo'shatish eski egasining `cooks.phone` va `payment_details`ini ham o'chiradi (auditda karta yo'q, faqat `payment_details_cleared`); `InvoiceGenerator` topshirilgan oshpazning buyurtmalarini oxirgi `cook.handover_accepted` audit qatorining Toshkent kunidan boshlab sanaydi, oy shu kundan oldin tugagan bo'lsa hisob-faktura yozmaydi (oylik narx to'liq qoladi).

**PR-2'dagi aniqliklar:** havola holati `GET /api/admin/cooks/{id}/handover` to'rt holatda (`none`, `open`, `expired`, `used`): muddati o'tgan havola alohida ko'rsatiladi, yangisi uni almashtiradi. "Oshpaz telefoni" `invites.expected_phone`da (E.164, faqat `cook_handover`), mos kelmasa `platform.handover_phone_mismatch`. Qoralama `cook_registrations.handover_invite_id` + qadam `handover_phone` (§5 dagi tanlov). Qabul va havola yaratish oshpaz qatorini `FOR NO KEY UPDATE` bilan qulflaydi: o'zaro navbat bilan ishlaydi, lekin bekor qilishning audit qatori (`cook_id` FK) bilan deadlock bo'lmaydi. Owner'larga xabarlarda "Botimni yaratish" o'rniga "Oshpazni ochish" (`Admin:PanelUrl` bo'lsa); `owner.new_cook` matni migratsiya `CookHandover`da `TemplateTextChanges` bilan o'zgardi. Admin `users`da familiya saqlanmaydi: kartada egasi `first_name` + `@username`, owner'ning Telegram xabarida Telegram'dagi to'liq ism.

## 0. Maqsad

Admin (owner) oshpazni **egasiz va botsiz** yaratadi, menyu/taom/sozlamalarni mavjud "Oshpaz nomidan kirish → O'zgartirish bilan" orqali tayyorlaydi, keyin **bir martalik, muddatli havola** beradi. Oshpaz havolani ochib Start bosadi, telefonini yuboradi → shu oshpazning egasi (`OwnerUserId`) bo'ladi → darhol "Botimni yaratish" tugmasini oladi va botni **o'z Telegram akkauntidan** yaratadi (managed bot: tasdiqlagan akkaunt bot egasi bo'ladi).
Natija: bot tokeni hech qachon qo'lda ishlatilmaydi va chatga yozilmaydi (token faqat DB'da, shifrlangan; sirlar faqat `.env`da).

## 1. Qarorlar (taklif; §13 savollarda o'zgartirish mumkin)

- `cooks.owner_user_id` **nullable** bo'ladi. "Egasiz" = `owner_user_id IS NULL` (yangi status yo'q; `CookStatus` o'zgarmaydi).
- Egasiz oshpazda sinov davri **boshlanmaydi**: `status = trial`, `trial_ends_at = NULL`, `plan_id = NULL`. Sinov topshirish (accept) paytida `PlatformSettings.TrialDaysAsync` kunga boshlanadi. Egasiz oshpazga hisob-faktura yozilmaydi.
- Topshirish havolasi mavjud `invites` jadvaliga yangi tur sifatida qo'shiladi: `InviteType.CookHandover`, `invites.cook_id` (FK), start parametri `h_<token>` (hozirgi `c_` va `i_` yonida). Token/havola ro'yxat va GET'larda **hech qachon** qaytmaydi; havola faqat yaratilgan javobda bir marta ko'rinadi (hozirgi `InviteEndpoints` qoidasi).
- Muddat: hozirgi `InviteEndpoints.Lifetime` = 7 kun (savol 2). Bir oshpaz uchun bir vaqtda **bitta** ochiq havola: yangisi eskisini o'chiradi (audit: `cook.handover_revoked`, `reason: replaced`).
- Qabul qilish **faqat** oshpazning o'z kontakti bilan (`OwnContact.Check`: boshqa odamniki, forward qilingan kontakt rad etiladi) — ro'yxatdagi mavjud qoida.
- Qabul qilgan odam bitta oshpazga ega bo'la oladi (hozirgi `CookRegistration.OwnCookAsync` mantig'i). Boshqa oshpazi bor odam havolani qabul qila olmaydi, havola **sarflanmaydi**.
- Bot yaratish tugmasi **faqat oshpazga** beriladi (`BotCreationRequests.Issue(..., [oshpaz tg id])`); ownerlarga request yozilmaydi (hozirgi ro'yxatdan o'tishda ownerlar ham request oladi — bu yerda aynan shuni oldini olamiz: bot admin akkauntida qolib ketmasin). Ownerlarga faqat xabar boradi.
- Mavjud oshpazni boshqasiga o'tkazish (Ixlos) alohida admin amali: "Egasini bo'shatish" → keyin xuddi shu topshirish havolasi (§11).
- Admin "Oshpaz nomidan kirish" topshirgandan keyin ham ishlaydi (hozirgi qoidalar: sabab majburiy, yozish faqat owner, 30 daqiqa, har bir o'zgarish auditda).

## 2. Oqimlar

**Admin (owner)**
1. Oshpazlar ro'yxati → "Oshpaz yaratish" → forma (ism/oshxona nomi ≤ 64, tuman ≤ 64, rasm ixtiyoriy) → oshpaz yaratiladi (egasiz, botsiz, `source = admin`), tafsilot sahifasiga o'tadi. [01, 02]
2. "Oshpaz nomidan kirish" → sabab → "O'zgartirish bilan" → Mini App'da menyu, taomlar, sozlamalar (karta, muddatlar, yetkazish) tayyorlanadi. Egasizlikda ishlashi §7 bo'yicha tuzatiladi.
3. Tafsilot → "Oshpazga topshirish" → havola yaratiladi: nusxa olish, amal qilish muddati, "Bekor qilish". [03a, 03]
4. Oshpaz qabul qilgach: tafsilotda egasi, topshirilgan vaqt, kim topshirgani, tarix (audit). Owner'ga Telegram xabari keladi. [06, 06a, 08]

**Oshpaz (platforma boti)**
1. Admin yuborgan havola `…?start=h_<token>` → Start → xush kelibsiz xabari + "Telefonimni yuborish" (request_contact). [04]
2. Kontakt yuboradi → tekshiruv → egasi bo'ladi, `cooks.phone` yoziladi, sinov boshlanadi → "Tabriklaymiz… Botimni yaratish" (inline tugma → `t.me/newbot/<platform_bot>/<taklif username>?name=…`). [05]
3. Tugmani bosadi, Telegram'da tasdiqlaydi → `managed_bot` update → bot oshpazga bog'lanadi (mavjud `ManagedBotHandler`), "Botingiz tayyor… Start bosing" xabari (mavjud `platform.bot_ready`).
4. Havola eskirgan/ishlatilgan/bekor qilingan bo'lsa: "Bu havola eskirgan…" [07]

## 3. Dizayn (screenshot'lar)

Admin — haqiqiy admin ilovasi (Astryx komponentlari) ustida throwaway UI + mock API, 1440 px. Telegram — 390 px, statik HTML (`tg/` papkasida manba).

| # | Fayl | Nima |
|---|---|---|
| 01 | `01-admin-oshpazlar-royxati.png` | Ro'yxat: "Oshpaz yaratish" (primary), "Oshpaz taklif qilish" (secondary), egasiz qatorda "Egasi yo'q" badge |
| 02 | `02-admin-oshpaz-yaratish-forma.png` | "Oshpaz yaratish" dialogi |
| 03a | `03a-admin-oshpaz-egasi-yoq-havola-yaratishdan-oldin.png` | Tafsilot: "Egasi yo'q", "Oshpazga topshirish" tugmasi (sarlavhada va kartada) |
| 03 | `03-admin-oshpaz-egasi-yoq-topshirish.png` | Havola yaratilgan: nusxa, muddat, "Bekor qilish", "bir marta ko'rinadi" ogohlantirishi |
| 04 | `04-oshpaz-telegram-start-telefon.png` | Oshpaz chati: xush kelibsiz + "Telefonimni yuborish" |
| 05 | `05-oshpaz-telegram-botimni-yaratish.png` | Kontakt yuborilgach: muvaffaqiyat + "Botimni yaratish" |
| 06 | `06-admin-oshpaz-topshirilgandan-keyin.png` | Tafsilot: egasi, topshirilgan vaqt, tarix |
| 06a | `06a-admin-oshpaz-topshirilgandan-keyin-audit.png` | "Audit" tabi (yangi action'lar) |
| 07 | `07-oshpaz-telegram-havola-eskirgan.png` | Xato holat |
| 08 | `08-admin-telegram-bildirishnoma.png` | Owner'ga xabar |

Hammasi uydirma ma'lumot (ism, `+998 ** *** 12 34`, token). Haqiqiy telefon/karta raqami yo'q.

## 4. Qabul mezonlari (checklist)

**Egasiz oshpaz**
- [ ] Owner `POST /api/admin/cooks` bilan egasiz, botsiz oshpaz yaratadi: `owner_user_id NULL`, `source = 'admin'`, `status = trial`, `trial_ends_at NULL`, `plan_id NULL`, `work_days` = platforma standarti; audit `cook.created_by_admin`.
- [ ] Support yarata olmaydi (403). Ism 1–64 (`BotProfileLimits.Name`), tuman 1–64 (`CookRegistration.MaxDistrictLength`); rasm `ImageUploads` orqali (`cooks/{id}/photo`), noto'g'ri rasm 400, rasm xizmati yo'q 503.
- [ ] Egasiz oshpaz ro'yxatda "Egasi yo'q" badge bilan chiqadi; `GET /api/admin/cooks/{id}` 404 bermaydi (hozir `owner` bilan **inner join**, `AdminCookEndpoints.cs:197`).
- [ ] Egasiz oshpaz dashboard KPI'lariga (Sinovlar, "sinov tugaydi", "xavf ostida") va `/stats`, `/trials`, kechki hisobotga kirmaydi; hisob-faktura yozilmaydi; broadcast'ga tushmaydi.
- [ ] Hech bir job (`CloseDeadlinesJob`, eslatmalar, billing, `MenuCloser`) egasiz oshpazda xato bermaydi va Telegram'ga hech narsa yubormaydi.

**Impersonation**
- [ ] Owner egasiz+botsiz oshpazda "O'zgartirish bilan" sessiyasini ochadi (`ImpersonationSessions.StartAsync/ExchangeAsync` faqat oshpaz va adminni tekshiradi; `bot_id` yo'q token chiqadi — `JwtIssuer.IssueImpersonation` `long? botId`).
- [ ] Sessiyada: sozlamalar GET/PUT (til maydonisiz), taomlar, menyu, kuryer havolalari, to'lov kartasi ishlaydi; `CookSettingsEndpoints` va `CourierEndpoints` `Owner.Language` sababli yiqilmaydi (§7).
- [ ] Support faqat o'qish sessiyasini ochadi (mavjud qoida o'zgarmaydi).

**Topshirish**
- [ ] `POST /api/admin/cooks/{id}/handover` (owner) `h_` havola qaytaradi; token faqat shu javobda; yangi havola eskisini o'chiradi; egasi bor oshpazga 409 `cook_has_owner`.
- [ ] Ochiq havola holati `GET /api/admin/cooks/{id}/handover` da (yo'q / ochiq / ishlatilgan; yaratgan, yaratilgan va tugash vaqti), havolasiz.
- [ ] Bekor qilish `DELETE /api/admin/invites/{id}` bilan (mavjud poyga-xavfsiz o'chirish); audit `cook.handover_revoked` + `cook_id`.
- [ ] `/start h_<token>`: ochiq havola bo'lsa xush kelibsiz + telefon tugmasi; bo'lmasa "havola eskirgan" xabari.
- [ ] Faqat o'z kontakti (`contact.user_id == from.id`, forward emas) qabul qilinadi; boshqa kontakt rad etiladi, havola ochiq qoladi.
- [ ] Qabul **bitta tranzaksiyada**: havolani sarflash (`UPDATE invites … WHERE used_at IS NULL AND expires_at > now`) + `UPDATE cooks SET owner_user_id, phone, trial_ends_at WHERE id AND owner_user_id IS NULL` (ikkalasi 1 qator) + audit + `CookRegistered` event + ro'yxatdan o'tish qoralamasini o'chirish. Poygada bitta g'olib.
- [ ] Qabul qilgach oshpaz "Botimni yaratish" tugmasini oladi; request faqat uning Telegram id'siga yoziladi. Owner'lar `owner.cook_handover_accepted` xabarini oladi: "Botimni yaratish" tugmasisiz, faqat "Oshpazni ochish" (admin kartasi, dizayn 08). Oshpazi bor odamning rad etilishi auditga bir havola uchun bir marta yoziladi.
- [ ] Oshpazning boshqa oshpazi bo'lsa: rad etiladi, havola sarflanmaydi, owner'ga ogohlantirish yo'q (faqat audit `cook.handover_rejected`, `reason: has_cook`).
- [ ] Qabuldan keyin Mini App'ga oshpaz o'z botidan kirganda `isOwner = true` (`MiniAppAuthEndpoints.cs:95`) → `cook` roli.

**Mavjud oshpazni o'tkazish (Ixlos)**
- [ ] `POST /api/admin/cooks/{id}/release-owner` (faqat owner, `reason` majburiy): `owner_user_id = NULL`, `cook_bots.cook_chat_access = false` (+`cook_chat_access_at`), audit `cook.owner_changed` (before: egasi, after: null). Bot, mijozlar, buyurtmalar, guruhlar o'zgarmaydi.
- [ ] Shundan keyin oddiy topshirish havolasi bilan yangi egasi biriktiriladi; yangi egasi o'z botida Start bosishi kerak (chiqish xabarlari uchun); botda ham `cook_chat_access` qayta yoqiladi (`CookBotUpdateHandler`).
- [ ] Eski egasining ochiq Mini App tokeni 12 soatgacha ishlaydi (rol faqat login paytida tekshiriladi: `MiniAppAuthEndpoints.cs:95`, `AuthOptions.cs:20`) — §13 savol 6.

**UI (admin)**
- [ ] "Oshpaz yaratish" tugmasi va dialogi (faqat owner), "Egasi yo'q" badge (ro'yxat + sarlavha), tafsilotda "Topshirish" kartasi (3 holat: havolasiz / havola bor / topshirilgan), audit tabida yangi action'lar. Barcha matn uz/ru/en (`labels.test`, `uz/ru/en` testlari), ranglar faqat theme token'lardan, raw `<div>` yo'q.
- [ ] Havola kartasi bir marta ko'rinadi; sahifa yangilansa faqat holat (muddat, kim yaratgan) qoladi.

**Xavfsizlik**
- [ ] Hech bir endpoint, log, audit `before/after`, test snapshot va xabarda bot tokeni, webhook secret, topshirish tokeni (audit'da `invite_id` bor, token yo'q) chiqmaydi. Tokenlar `.env`/DB'da qoladi. `AdminCookBotEndpoints` qoidasi o'zgarmaydi (faqat owner `refresh-token`).
- [ ] Hamma yangi admin endpoint `Policies.Owner`; GET'lar `Policies.Admin`, telefon support uchun maskalangan (`PhoneMask`).

## 5. Ma'lumotlar modeli va migration (`CookHandover`)

- [ ] `cooks.owner_user_id` → `bigint NULL` (FK `fk_cooks_users_owner_user_id` qoladi, indeks `ix_cooks_owner_user_id` qoladi). `Cook.OwnerUserId` `long?`, `Cook.Owner` `User?`. `CookConfiguration` yangilanadi.
- [ ] `invites.cook_id bigint NULL` + FK `cooks(id)` (`ON DELETE RESTRICT`, boshqa FK'lar kabi). `Invite.CookId long?`.
- [ ] `ck_invites_type`: `type IN ('cook','admin','cook_handover')`. Yangi CHECK `ck_invites_cook_id`: `(type = 'cook_handover') = (cook_id IS NOT NULL)`.
- [ ] Yagona ochiq havola: partial unique index `ux_invites_open_handover ON invites(cook_id) WHERE type = 'cook_handover' AND used_at IS NULL`. Yaratish eskisini (muddati o'tganini ham) o'sha tranzaksiyada o'chiradi.
- [ ] `AuditLogEntry` jadvali o'zgarmaydi; yangi action kodlari: `cook.created_by_admin`, `cook.handover_created`, `cook.handover_revoked`, `cook.handover_accepted`, `cook.handover_rejected`, `cook.owner_changed`. Hammasida `cook_id` to'ldiriladi; `after` da token **yo'q** (faqat `invite_id`, `expires_at`).
- [ ] Mavjud ma'lumot o'zgarmaydi (hamma mavjud oshpazning egasi bor). Migration `Down`: `owner_user_id NOT NULL` ga qaytishdan oldin egasiz qatorlar bo'lsa to'xtaydi (hujjatlanadi).
- [ ] `message_templates`: yangi kalitlar §8, uz/ru/en; `DefaultTemplates.cs` `tools/dev-seed/export-templates.cs` bilan qayta generatsiya (`DefaultTemplatesTests`).
- [ ] `RegistrationDraft`: `HandoverCookId long?` (FK emas, qoralama vaqtinchalik) + `RegistrationStep.HandoverPhone`; yoki alohida jadval — reja bosqichida tanlanadi (qoralama tez o'chadi, `cook_registrations` allaqachon `InviteToken` saqlaydi).
- [ ] `PlatformTables` ro'yxati (`TenantFilterCoverageTests`) `Invite` uchun `cook_id` bor deb yangilanadi.

## 6. Endpoint'lar

| Method va yo'l | Kim | Natija |
|---|---|---|
| `POST /api/admin/cooks` (multipart: `name`, `district`, `file?`) | owner | 201 `CookDetailResponse` |
| `GET /api/admin/cooks`, `GET /api/admin/cooks/{id}` | admin | `CookListItem` va `CookDetailResponse`ga `ownerUserId`/`hasOwner`, `telegramUsername` null bo'la oladi (left join); detail'ga `ownerName`, `handedOverAt` |
| `GET /api/admin/cooks/{id}/handover` | admin | `{ state: none\|open\|used, inviteId?, createdByName?, createdAt?, expiresAt?, usedAt?, usedByName? }` (havolasiz) |
| `POST /api/admin/cooks/{id}/handover` (body: `{ expectedPhone? }` — savol 3) | owner | `{ inviteId, link, expiresAt }`; 409 `cook_has_owner` |
| `DELETE /api/admin/invites/{id}` | owner | mavjud; handover turi uchun audit `cook.handover_revoked` |
| `GET /api/admin/invites` | owner | mavjud; `type = cook_handover` va `cookName` qo'shiladi |
| `POST /api/admin/cooks/{id}/release-owner` `{ reason }` | owner | 204; 409 `cook_has_no_owner` |
| Platforma boti | — | `/start h_<token>`, kontakt xabari (handover qadami), `CookRegistration`ga `StartHandoverAsync` / `AcceptHandoverAsync` |

Yangi xato kodlari (uz/ru/en, `ErrorCodeTranslationsTests`): `cook_has_owner`, `cook_has_no_owner`, `handover_not_found`.

## 7. Egasiz oshpazda nima buziladi (kod bo'yicha tekshirilgan joylar)

| Joy | Muammo | Tuzatish |
|---|---|---|
| `src/Api/Admin/AdminCookEndpoints.cs:197` | `join owner … on row.OwnerUserId` — inner join, egasiz oshpaz **404** | left join, `TelegramUsername` null |
| `src/Api/Cooks/CookSettingsEndpoints.cs:109,129,182,194` | `Include(Owner)` va `cook.Owner.Language` — NRE | egasiz: til `uz` (default); PUT'dagi `language` e'tiborsiz qoldiriladi (Mini App uni har doim yuboradi, 422 saqlashni to'sib qo'yardi) — PR-1'da shunday qilindi |
| `src/Api/Courier/CourierEndpoints.cs:155` | `row.Owner.Language` proyeksiyasi null → yiqiladi | `?? Language.Uz` |
| `src/Api/Telegram/CookMessenger.cs:37`, `PlatformAlerts.cs:50,99`, `Broadcasts.cs:59`, `GroupMembershipHandler.cs:154`, `CookBotUpdateHandler.cs:235`, `CookRegistration.cs:261` | `join … on cook.OwnerUserId equals user.Id` (long? va long) — kompilyatsiya xatosi; inner join egasizni jim o'tkazib yuboradi | `.Value`/`HasValue` (xulq to'g'ri: egasizga xabar yuborilmaydi; test bilan mustahkamlanadi) |
| `src/Api/Auth/MiniAppAuthEndpoints.cs:95` | `cook.OwnerUserId == userId` — nullable bilan ham to'g'ri (egasizda hech kim cook emas) | o'zgarmaydi, test |
| `src/Api/Admin/PlatformStats.cs`, `AdminDashboardEndpoints.cs`, `Owner/OwnerBot.cs`, `Owner/NightlyOwnerReportJob.cs` | egasiz oshpaz "sinov", "xavf ostida" sanaladi | `CookOverview.HasOwner`, KPI va ro'yxatlardan chiqariladi |
| `src/Api/Billing/InvoiceGenerator.cs:42` | `BillingRules.IsBillable` `trial_ends_at ?? created_at` — plan berilsa egasiz oshpazga hisob yozilishi mumkin | `OwnerUserId != null` sharti |
| `src/Infrastructure/Persistence/OshpazimDbContext.Tenancy.cs:83` | `User` filtri `OwnedCooks` | o'zgarmaydi |
| `tests/**`, `tools/dev-seed/seed-cook-bot.cs` | `OwnerUserId = …` (long→long? mos), `Assert.Equal(long, long?)` | kompilyatsiya tuzatiladi |
| Telegram `cook_bots` + `BotCreationRequests.FindAsync` | so'rov `CreatorTelegramId` bo'yicha; owner request olmasa, owner yaratgan bot "unmatched" bo'ladi | ataylab shunday (savol 4) |

Tekshirilgan va o'zgarmaydi: `CookNotifications.cs:33,58,99,128` (`ChatAsync` null → chiqib ketadi), `TrialAndDueChecks.cs:97` (`recipient is not null`), `BotProvisioner.cs:224` (bot rasmi avval `PhotoKey`, keyin `PhotoFileId`), `CookGroupLinkEndpoints`/`CookBotProfileEndpoints` (botsiz oshpaz `NotFound`/`FirstOrDefault`).

## 8. Bot matnlari (yangi `message_templates`, uz/ru/en)

- `platform.handover_welcome`: «Assalomu alaykum! Sizga {name} oshxonasi tayyorlab qo'yilgan: menyu, taomlar va sozlamalar tayyor. Egasi bo'lish uchun pastdagi tugma orqali telefon raqamingizni yuboring.» (tugma: mavjud `platform.phone_button`)
- `platform.handover_done`: «Tabriklaymiz, {name}! {cook} endi sizniki, sinov davri {trial_days} kun. Endi botingizni yarating: tugmani bosing va Telegram'da tasdiqlang.» (tugma: mavjud `platform.create_bot_button`)
- `platform.handover_invalid`: «Bu havola eskirgan, ishlatilgan yoki bekor qilingan. Admin'dan yangi havola so'rang.»
- `platform.handover_has_cook`: «Sizda allaqachon oshpaz hisobi bor. Bu havola boshqa oshpaz uchun: admin'dan so'rang.»
- `owner.cook_handover_accepted`: «Oshpaz {cook} topshirib olindi: egasi {owner}. Bot hali yaratilmagan.»
- (savol 3 "ha" bo'lsa) `platform.handover_phone_mismatch`.

## 9. Birinchi yoziladigan failing testlar (kod'dan oldin; har biri qizil bo'lishi kerak)

`tests/Api.Tests/Admin/AdminCreateCookTests.cs`
- `CreateCook_AsOwner_CreatesOwnerlessBotlessCook_WithAdminSource_AndAuditRow` — 201, `owner_user_id IS NULL`, `source = 'admin'`, `trial_ends_at IS NULL`, `plan_id IS NULL`, audit `cook.created_by_admin` (`cook_id` bor).
- `CreateCook_AsSupport_Gets403`, `CreateCook_InvalidNameOrDistrict_Gets400` (bo'sh, 65 belgi).
- `CreateCook_WithPhoto_StoresKeyUnderCookFolder`, `CreateCook_RejectedPhoto_Gets400_AndCreatesNothing`.
- `OwnerlessCook_Detail_Returns200_WithNullTelegramUsername` (hozir 404).
- `OwnerlessCook_IsExcludedFromTrialKpisAndNightlyReport_ButListedWithFlag`.
- `OwnerlessCook_WithPlan_IsNotInvoiced`.
- `OwnerlessCook_Broadcast_SkipsIt`.

`tests/Api.Tests/Impersonation/OwnerlessCookImpersonationTests.cs`
- `WriteSession_OnOwnerlessBotlessCook_ExchangesTokenWithoutBotClaim`.
- `WriteSession_Settings_ReadUzbek_AndSaveWithoutTouchingAnyUser` (hozir NRE): GET `uz` qaytaradi, PUT saqlaydi, `language` e'tiborsiz (422 emas — yuqoridagi §7 izohi).
- `WriteSession_OnOwnerlessCook_CanCreateDishAndPublishMenu`.
- `CourierLink_OnOwnerlessCook_DoesNotThrow` (`CourierEndpoints.cs:155`).
- `ReadOnlySession_Support_OnOwnerlessCook_Works_AndWriteIsRefused`.

`tests/Api.Tests/Admin/CookHandoverEndpointTests.cs`
- `CreateHandover_ReturnsHPrefixedPlatformLink_AndStoresInviteWithCookId`.
- `CreateHandover_TokenNeverInListGetOrAudit`.
- `CreateHandover_ForCookWithOwner_Gets409`; `CreateHandover_AsSupport_Gets403`.
- `CreateHandover_Again_ReplacesOpenInvite_OldTokenIsInvalid_AndAuditsReplaced`.
- `RevokeHandover_DeletesInvite_AuditsWithCookId`; `RevokeUsedHandover_Gets404`.
- `GetHandover_ShowsNoneOpenUsed_WithoutLink`.
- `ReleaseOwner_AsOwner_NullsOwner_ResetsCookChatAccess_Audits_RequiresReason`; `ReleaseOwner_AsSupport_Gets403`; `ReleaseOwner_OnOwnerlessCook_Gets409`; `ReleaseOwner_KeepsBotOrdersAndCustomers`.

`tests/Api.Tests/Telegram/CookHandoverBotTests.cs` (`PlatformBotTests` uslubida)
- `HandoverStart_OpenInvite_SendsWelcomeWithRequestContactKeyboard`.
- `HandoverStart_ExpiredUsedRevokedOrUnknown_RepliesInvalid` (Theory).
- `HandoverContact_OwnContact_MakesUserOwner_SetsPhone_StartsTrial_UsesInvite_AuditsAndLogsEvent`.
- `HandoverContact_ForeignOrForwardedContact_IsRejected_InviteStaysOpen`.
- `HandoverContact_AfterAccept_SendsCreateBotButton_ToCookOnly_OwnersGetNoRequest`.
- `HandoverContact_UserAlreadyOwnsCook_IsRejected_InviteNotConsumed`.
- `HandoverContact_UserWithRegistrationDraft_DropsDraft`.
- `HandoverAccept_TwoUsersRacing_HasOneWinner`; `HandoverAccept_RevokeRacing_HasOneWinner`; `HandoverContact_InviteExpiredBetweenStartAndContact_IsRejected`; `HandoverAccept_CookGotOwnerMeanwhile_UpdatesNothing`.
- `AfterHandover_CookCreatesBot_ManagedBotUpdateLinksItToCook`; `AfterHandover_OwnerCreatingBot_IsUnmatched`.
- `AfterHandover_MiniAppLoginViaCookBot_GivesCookRole_AndImpersonationStillWorksWithAudit`.
- `HandoverContact_ExpectedPhoneSet_Mismatch_IsRejected_InviteStaysOpen` (savol 3).

`tests/Infrastructure.Tests/Schema/ConstraintTests.cs` (+ `TenantFilterCoverageTests`)
- `Cooks_OwnerUserId_CanBeNull`.
- `Invites_CookHandover_RequiresCookId_AndOtherTypesForbidIt`.
- `Invites_OnlyOneOpenHandoverPerCook` (partial unique), `Invites_UsedHandover_DoesNotBlockNewOne`.
- `TenantFilterCoverage_InviteCookId` yangilanadi; `DefaultTemplatesTests`, `ErrorCodeTranslationsTests`.

`web/admin` (vitest)
- `CooksPage`: "Oshpaz yaratish" faqat owner'da; forma validatsiyasi; muvaffaqiyatda tafsilotga o'tadi; egasiz qatorda badge.
- `CookPage`: egasiz holatda "Topshirish" kartasi (3 holat), havola faqat yaratilgan javobdan ko'rinadi, nusxa, bekor qilish tasdig'i, "Egasi" qatori topshirilgandan keyin.
- `labels.test`/`uz|ru|en` testlari: yangi `audit.action.*` kalitlari.

## 10. Tegadigan fayllar

Backend:
- `src/Domain/Cooks/Cook.cs`, `src/Domain/Platform/Invite.cs`, `src/Domain/Platform/InviteType.cs`, `src/Domain/Users/RegistrationDraft.cs`, `src/Domain/Users/RegistrationStep.cs`
- `src/Infrastructure/Persistence/Configurations/CookConfiguration.cs`, `InviteConfiguration.cs`, yangi migration `Persistence/Migrations/*_CookHandover.cs` (+ snapshot), `src/Domain/Platform/DefaultTemplates.cs` (generatsiya)
- `src/Api/Admin/AdminCookEndpoints.cs` (+ yangi `AdminCreateCookEndpoints.cs`, `CookHandoverEndpoints.cs`), `InviteEndpoints.cs`, `PlatformStats.cs`, `AdminDashboardEndpoints.cs`, `Broadcasts.cs`
- `src/Api/Telegram/Platform/CookRegistration.cs`, `PlatformUpdateHandler.cs`, `BotCreationRequests.cs`, `PlatformAlerts.cs`, `src/Api/Telegram/CookMessenger.cs`, `CookBots/CookBotUpdateHandler.cs`, `CookBots/GroupMembershipHandler.cs`
- `src/Api/Cooks/CookSettingsEndpoints.cs`, `src/Api/Courier/CourierEndpoints.cs`, `src/Api/Billing/InvoiceGenerator.cs`, `src/Api/Owner/OwnerBot.cs`, `NightlyOwnerReportJob.cs`
- `src/Api/Program.cs` (endpoint xaritasi), `tools/dev-seed/seed-cook-bot.cs`, `docs/SPEC.md` ("Oshpaz taklif qilish" bo'limi), `CLAUDE.md` (agar buyruq o'zgarsa)

Admin web:
- `web/admin/src/pages/cooks/CooksPage.tsx`, `CooksTable.tsx`, yangi `CreateCookDialog.tsx`; `pages/cook/CookHeader.tsx`, `GeneralTab.tsx`, `CookFacts.tsx`, yangi `HandoverCard.tsx`, `ReleaseOwnerDialog.tsx`
- `web/admin/src/api/cooks.ts`, `types.ts`, `queryKeys.ts`; `i18n/uz.ts|ru.ts|en.ts`, `i18n/labels.ts` (`AUDIT_ACTIONS`)

Mini App (`web/miniapp`) o'zgarmaydi (ovozli tekshiruv: sozlamalarda `language` maydoni egasiz oshpazda yashiriladi — savol 5).

## 11. Ixlos (mavjud egasi + boti bor oshpaz) — variantlar

Holat: oshpaz Ixlos_food, bot @ixlosfood_demo_bot, **Telegram'da bot egasi — Sokhib akkaunti** (managed bot yaratgan akkaunt egasi bo'ladi).

**Topilgan fakt (manba bilan).**
- Bot API'da managed bot egaligini o'tkazadigan **metod yo'q**. Faqat: `getManagedBotToken`, `replaceManagedBotToken`, `getManagedBotAccessSettings`, `setManagedBotAccessSettings` (bu oxirgisi — kim bot bilan ishlata olishi, egalik emas; "The bot's owner can always access it"). Manba: https://core.telegram.org/bots/api (bo'limlar `getManagedBotToken`…`setManagedBotAccessSettings`) va https://core.telegram.org/bots/features#managed-bots
- `ManagedBotUpdated` hujjatida "…creation, token update, or **owner update** of a bot that is managed by the current bot" deyilgan (https://core.telegram.org/bots/api#managedbotupdated): ya'ni egalik Telegram tomonida o'zgarishi mumkin va platforma boti xabar oladi, lekin o'zgartirish **yo'li** (BotFather) managed bot uchun alohida yozilmagan.
- BotFather'da umumiy "Transfer ownership": `/mybots` → bot → transfer ownership; faqat botga kamida bir marta yozgan odamga; "permanent" va to'liq nazorat beradi. Manba: https://core.telegram.org/bots/features#transfer-ownership . **Managed bot'da ishlashi, token saqlanishi, `managed_bot` update'ida `user` kim bo'lishi hujjatda yo'q — taxmin qilmayman, throwaway botda sinash kerak.**
- "Bir akkauntga 20 bot" chegarasi: Telegram'dan bizga kelgan xatoda ko'rindi; rasmiy hujjatda topilmadi.

**Variantlar:**
- **A. Faqat Oshpazim egasi o'zgaradi, bot Sokhib akkauntida qoladi** (bugun ishlaydi, Telegram'ga bog'liq emas). Admin "Egasini bo'shatish" → topshirish havolasi → oshpaz egasi bo'ladi, `cook_chat_access` qayta yoqiladi. Oshpaz Mini App va xabarlardan to'liq foydalanadi (token platforma qo'lida). Kamchilik: Telegram darajasida bot Sokhib akkauntida (BotFather sozlamalari, o'chirish, 20 chegara Sokhibda qoladi).
- **B. A + BotFather orqali egalikni oshpazga o'tkazish.** Avval throwaway managed botda sinash: o'tkazishdan keyin (1) token ishlaydimi, (2) `managed_bot` update keladimi va nimani aytadi, (3) `replaceManagedBotToken`/`getManagedBotToken` hamon platforma botiga ruxsat beradimi. Hammasi "ha" bo'lsa — Ixlos uchun qo'llaymiz. Birorta "yo'q" bo'lsa — C.
- **C. Yangi bot oshpaz akkauntidan** (`Botimni yaratish`), eski demo bot o'chiriladi. `cook_bots.cook_id` unique, shuning uchun eski qator o'chiriladi/almashtiriladi; guruhlar va mijozlarning `can_message` holati eski botga bog'liq — mijozlar yangi botda qayta Start bosishi kerak. Ixlos hozir demo (test buyurtma #5) bo'lgani uchun arzon; jonli oshpazda og'ir.
- **Tavsiya:** Ixlos uchun hozir **A** (bot demo, oshpaz sozlamalarni ko'ra boshlaydi); parallel **B**ni throwaway botda sinaymiz; real ishga tushishdan oldin natijaga qarab B yoki C.

## 12. Reja (PR bosqichlari, tasdiqdan keyin)

1. PR-1: nullable owner + egasiz oshpazni yaratish + §7 tuzatishlari + impersonation testlari (botsiz-egasiz sessiya).
2. PR-2: topshirish havolasi (`InviteType.CookHandover`, endpointlar, bot oqimi, matnlar, audit, admin UI).
3. PR-3: "Egasini bo'shatish" (Ixlos varianti A) + throwaway botda B sinovi hisoboti.

Har PR: failing testlar avval, mustaqil review, yashil CI, screenshot'lar, iPhone'da qo'lda tekshirish ro'yxati (uz). Merge faqat Sokhib'da.

## 13. Ochiq savollar (Sokhib uchun; mening taklifim har birida)

1. **Havola muddati.** 7 kun (hozirgi invite bilan bir xil) yoki 72 soat? Taklif: 7 kun, o'zgartirish oson.
2. **Oshpaz havolani boshqaga yuborsa.** Havola — kim birinchi ochsa, o'sha oladi. Taklif: yaratishda ixtiyoriy "Oshpaz telefoni" maydoni; kiritilsa, boshqa raqam rad etiladi (havola ochiq qoladi). Kiritilmasa — hozirgidek.
3. **Bir odam — bir oshpaz** qoidasi DB'da (partial unique `owner_user_id`) majburlansinmi, yoki faqat kodda (hozirgidek)? Taklif: avval prod'da dublikat yo'qligini so'rov bilan tekshiramiz, keyin indeks.
4. **Bot yaratish tugmasi owner'larga ham berilsinmi** (hozirgi ro'yxatdan o'tishda berilyapti)? Taklif: **yo'q**, aks holda bot admin akkauntida qolib ketadi (asosiy maqsadimizga qarshi).
5. **Egasiz oshpazda til.** Til `users.language`da (egasida) saqlanadi. Taklif: egasizda `uz`, til maydoni yashirin; topshirilgach oshpaz o'z tilini tanlaydi.
6. **Eski egasining ochiq tokeni.** "Egasini bo'shatish"dan keyin 12 soatgacha ishlaydi (rol faqat loginda tekshiriladi). Taklif: Mini App `cook` policy'sida egalikni so'rov boshiga tekshirish (kichik DB tekshiruvi) yoki token umrini qisqartirish. Qaysi biri?
7. **Admin yozish sessiyasi topshirilgandan keyin.** Hozirgi qoida (owner, sabab, audit) qoladi. Oshpazga "admin panelingizga kirdi" xabari yuborilsinmi? Taklif: ha, qisqa bildirishnoma (alohida kichik PR).
8. **Egasiz oshpazni o'chirish.** Test oshpazlarni tozalash uchun "O'chirish" kerakmi (hozir faqat Bloklash)? Taklif: hozir yo'q; kerak bo'lsa keyingi qadam.
9. **Ixlos uchun A/B/C.** Taklif §11 oxirida (A hozir, B sinov).

## 13a. Qabul qilingan qarorlar (Sokhib, 2026-12-10: takliflar qabul qilindi)

1. Havola muddati — **7 kun** (PR-2).
2. Ixtiyoriy "Oshpaz telefoni" maydoni — **ha** (PR-2).
3. Bir odam — bir oshpaz partial unique indeksi — **avval prod'da dublikat tekshiruvi**, indeks keyingi alohida o'zgarishda (PR-1'da yo'q).
4. Bot yaratish tugmasi owner'larga — **yo'q** (PR-2).
5. Egasiz oshpazda til — **`uz`** (PR-1).
6. Eski egasining tokeni — **har so'rovda egalik tekshiruvi** (PR-3).
7. Admin yozish sessiyasi haqida oshpazga xabar — **ha, alohida keyingi PR**.
8. Egasiz oshpazni o'chirish tugmasi — **yo'q**.
9. Ixlos — **variant A** (PR-3).
10. Xabarlarda sinov muddati (kunlar) kod/sozlamadan olinadi (`PlatformSettings.TrialDaysAsync`), hech qachon qattiq "14" yozilmaydi.
