# Oshpaz xabarlari o'z botida: reja

**Qaror (egasi, 2026-12-07):** oshpazning kundalik ish xabarlari platforma botidan oshpazning o'z (managed) botiga o'tadi. Ro'yxatdan o'tish, bot yaratish, sinov, hisob-faktura, to'lov eslatmalari va owner xabarlari platforma botida qoladi. SPEC: "Telegram bot" → "Oshpazga xabarlar qaysi botdan". Kod hali yozilmagan; reja tasdiqlangach boshlanadi.

**Branch:** `cook-bot-routing-spec` (faqat SPEC, reja, CLAUDE.md). Kod: `cook-bot-routing` (egasi 2026-12-07 tasdiqladi, 5 tavsiya bilan).

**Amalda rejadan farq:** oshpaz chatidagi buyruqlar menyusi `cook_bot_setup_steps` qadami emas, outbox'dagi `setMyCommands` qatori (`BotCommandScopeChat`): Start'dan oldin qadam yiqilib `profile_synced_at`ni to'sardi. Outbox'dagi 401 faqat qatorni ko'chiradi; botni `token_revoked` qilish provisioner'da qoladi.

## Xabarlar inventari (kod bo'yicha)

| Xabar | Kod | Hozir | Taklif |
| --- | --- | --- | --- |
| Deadline xulosasi | `CookNotifications.SummaryAsync` (`CloseDeadlinesJob`, `DueMenus`, `CookMenuEndpoints` "yopish") | platforma | oshpaz boti |
| 30 daqiqalik holat | `CookNotifications.DeadlineSoonAsync` (`DeadlineRemindersJob`) | platforma | oshpaz boti |
| Qo'shimcha buyurtma | `CookNotifications.LateOrderAsync` (`CookOrderEndpoints`) | platforma | oshpaz boti |
| Yangi buyurtma | `CookNotifications.NewOrderAsync` (`CustomerOrderEndpoints`) | platforma | oshpaz boti |
| Nasiya limiti | `PlatformAlerts.NotifyCookAsync("cook.credit_limit_exceeded")` | platforma | oshpaz boti |
| `/today`, `/summary`, "menyu yo'q" | `PlatformUpdateHandler` → `CookNotifications.TodayAsync/CurrentSummaryAsync` | platforma | oshpaz boti (faqat oshpaz) |
| Menyu guruhga chiqmadi | `MenuPostSender.FailAsync` (`cook.menu_post_failed.*`) | platforma | oshpaz boti |
| Menyu e'lon qilinmadi (server to'xtagan) | `MenuPostSender.OpenScheduledAsync` (`cook.menu_not_published`) | platforma | oshpaz boti |
| Menyu suspend sabab e'lon qilinmadi | shu yerda (`cook.menu_not_published_suspended`) | platforma | platforma (hisob holati) |
| Bot guruhga ulandi / chiqarildi | `GroupMembershipHandler` (`cook.group_linked`, `cook.bot_removed`) | platforma | oshpaz boti |
| Chek keldi (16-qadam) | `cook.receipt_uploaded` | platforma (SPEC'da) | oshpaz boti |
| "Botingiz tayyor" | `ManagedBotHandler` (`platform.bot_ready`) | platforma | platforma + "Botni ochish" tugmasi |
| Ro'yxatdan o'tish, bot yaratish, `/start` holat, `/help`, `/language` | `PlatformUpdateHandler` | platforma | platforma |
| Hisob-faktura, to'lov, sinov, `past_due` | `InvoiceGenerator`, `InvoiceActions`, `TrialAndDueChecks` | platforma | platforma |
| Owner xabarnomasi (admin panel) | broadcasts | platforma | platforma |
| Owner: kechki hisobot, `/stats` va boshqalar, `owner.*`, webhook ogohlantirishlari | `NightlyOwnerReportJob`, `OwnerBot`, `WebhookHealthCheckJob`, `PlatformAlerts.NotifyOwners*` | platforma | platforma (oshpazga emas) |
| Mijozga xabarlar (buyurtma, kuryer, eslatma, qarz) | `CustomerMessaging`, `CourierNotifications`, `DebtRemindersJob` | oshpaz boti | o'zgarmaydi |

## Qadamlar (har birida avval yiqiladigan test)

1. **Sxema.** `Infrastructure.Tests/Schema`: `cook_bots.cook_chat_access` (not null, default false), `cook_chat_access_at`, `cook_start_hint_at`; `outbox_messages.fallback_bot_id` (nullable). Test qizil, keyin entity, konfiguratsiya va migratsiya `CookChatAccess` (mavjud qatorlar `false`). Migratsiya testi eski ma'lumot bilan.
2. **Oshpazni tanish.** `Api.Tests/Telegram/CookChatAccessTests`: oshpaz botida oshpazning `/start`i, `/start cook`i, oddiy xabari, `write_access_allowed`, callback'i `cook_chat_access`ni yoqadi; `my_chat_member` (shaxsiy chat) `member` yoqadi, `kicked` o'chiradi; boshqa odamning `/start cook`i, guruhdagi xabar va bot yozgan xabar hech narsani o'zgartirmaydi; ikkinchi oshpazning boti birinchisiniki bilan aralashmaydi. Keyin `CookBotUpdateHandler`da `IsCook(bot, from, chat)` va yozuv.
3. **Oshpaz salomlashuvi va buyruqlar.** Oshpaz `/start`i `bot.cook_welcome` (Mini App tugmasi) oladi, mijoz esa o'zgarmagan `bot.start`ni. Birinchi ruxsatda `setMyCommands(BotCommandScopeChat)` qadami (`cook_bot_setup_steps`) bir marta ketadi, til o'zgarsa qayta. Oshpaz botida `/today`, `/summary`: oshpazga ma'lumot, mijozga hech narsa (outbox qatori ham yo'q, matnda oshpaz ma'lumoti yo'q), guruhdan ham. Platforma botida `/today`: ruxsat bor bo'lsa bir qatorli havola, yo'q bo'lsa avvalgi javob (zaxira); begona odamga hech narsa (hozirgi `TodayAndSummary_FromSomeoneElse_NoCookData` saqlanadi).
4. **`CookMessenger` yo'nalishi.** `Api.Tests/Telegram/CookMessengerTests`: (a) bot active + ruxsat → oshpaz boti qatori, `fallback_bot_id` = platforma; (b) ruxsat yo'q → platforma qatori + maslahat xabari ("Botni ochish" tugmasi); (c) `token_revoked` yoki `disabled` → platforma + "ishlamayapti" maslahati; (d) bot yo'q → platforma, maslahat yo'q; (e) maslahat 24 soatda bir marta (`cook_start_hint_at`, `FakeTime`); (f) oshpazning Telegram id'si yo'q → hech narsa; (g) bitta tranzaksiya: `SaveChanges` yiqilsa qator ham yo'q. Keyin `CookMessenger` (`PlatformAlerts.CookOwnerAsync` mantig'i ko'chadi) va `BotOutbox.Send(..., fallbackBotId)`.
5. **Zaxira va qayta urinish (`OutboxSender`).** `OutboxRetryAfterTests` yonida: cook botidan 403 → xuddi shu qator platforma botiga ko'chadi (qator id o'zgarmaydi, bitta yuborish), `cook_chat_access=false`, `failed_at` yo'q, egasiga ogohlantirish yo'q; 401 xuddi shunday; 5xx va javobsiz → cook botida qayta urinish (ko'chmaydi); 429 → `retry_after` kutiladi, ko'chmaydi; ko'chgan qator platformada ham 403 bersa yakuniy va `failure_alert` bo'lsa owner'ga xabar (sikl yo'q); ikki xabar ketma-ket (xulosa 2 qism) tartibi ko'chgandan keyin ham saqlanadi; mijoz chatidagi 403 hozirgidek `can_message=false` (`Forbidden_TurnsMessagingOff_AndIsFinal` o'zgarmaydi); bir xil `alert_key` ikki marta yozilmaydi.
6. **Ishlab chiqaruvchilarni ko'chirish** (har biri uchun test avval): `SummaryAsync` (qismlar va `owner.summary_failed` ogohlantirishi saqlanadi, `summary_sent` event), `DeadlineSoonAsync`, `LateOrderAsync`, `NewOrderAsync` (`notify_each_order`), nasiya limiti, `menu_post_failed.*`, `menu_not_published`, `group_linked`, `bot_removed`. Regressiya testlari: suspend xabari, billing, `bot_ready`, owner xabarlari ruxsat bor bo'lsa ham platformada qoladi. Mavjud testlar (`DeadlineWorld.CookMessagesAsync` va ~30 chaqiruv: `RemindersAndCommandsTests`, `CloseDeadlinesTests`, `AfterCloseTests`, `AddressSummaryTests`, `MenuPostTests`, `CookBotTests`, `CustomerOrderTests`) oshpaz ruxsatini avval beradigan yordamchi bilan yangilanadi; xabar qaysi botdan kelgani tekshiriladi.
7. **"Botingiz tayyor".** `ManagedBotTests`: xabarda "Botni ochish" (`t.me/<bot>?start=cook`) va "Guruhga qo'shish" tugmalari; xabar platforma botidan.
8. **Matnlar.** uz va ru: `bot.cook_welcome`, `cook.hint.start`, `cook.hint.broken`, `platform.today_moved`; shablon testlari (placeholder'lar bir xil, ruscha Cyrillic). Mini App'dagi "Har bir yangi buyurtma haqida xabar" izohi o'zgarmaydi (u botni nomlamaydi); `web/miniapp/src/api/types.ts` izohi tuzatiladi.
9. **Hujjatlar.** `CLAUDE.md` (bu branch'da qilingan), `docs/HANDOFF.md`, SPEC qabul mezonlari belgilanadi.
10. **To'liq tekshiruv.** `dotnet test` (Domain, Infrastructure, Api), CI (backend, Docker smoke), mustaqil review, keyin PR. Merge'ni egasi qiladi.

## Haqiqiy Telegram'da qo'lda tekshirish (egasi, iPhone)
1. Yangi oshpaz botini yarating: "Botingiz tayyor"da "Botni ochish" bor, Start'dan oldin hech narsa kelmaydi.
2. Start bosing: salomlashuv va Mini App tugmasi, `/today` va `/summary` menyuda.
3. Menyu yoping: xulosa oshpaz botiga keladi, platformaga emas.
4. Botni bloklang va menyu yoping: xulosa platforma botidan, maslahat bilan; blokdan chiqarib Start bosing: yana oshpaz botida.
5. Mijoz akkauntidan oshpaz botiga `/today` yozing: javob yo'q.

## 16-qadam (chek) bilan
`cook.receipt_uploaded` hozir SPEC'da platforma botidan. Taklif: shu `CookMessenger` orqali. Agar 16-qadam birinchi merge bo'lsa, bu ishda bitta qo'shimcha qadam: `receipt_uploaded` chaqiruvi `CookMessenger`ga o'tadi va testi yo'nalishni tekshiradi. Agar bu ish birinchi bo'lsa, 16-qadam ishchisi chek xabarini to'g'ridan-to'g'ri `CookMessenger`dan yuboradi (SPEC jadvalida qator tayyor). Ikki branch'ning SPEC o'zgarishlari bir-biriga tegmaydi (chek xabari matni 16-qadamda, yo'nalish qoidasi bu yerda).
