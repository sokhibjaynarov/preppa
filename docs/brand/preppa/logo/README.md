# Preppa logotipi

Tanlangan konsepsiya: "Qalpoq" (egasi, 2026-12-14). So'zning o'zi logotip: birinchi «p» oshpaz qalpog'ini kiygan.

Matnda nom bosh harf bilan yoziladi: Preppa. Kichik harfli yozuv faqat logotipda.

## Fayllar

Hamma SVG konturlardan iborat: shrift o'rnatish shart emas, `<text>` ham, `transform` ham yo'q.

| Fayl | Qayerda ishlatiladi |
| --- | --- |
| `svg/preppa-wordmark.svg` | Asosiy logotip, och fonda (sayt sarlavhasi, hujjatlar) |
| `svg/preppa-wordmark-reversed.svg` | To'q fonda (footer, to'q rejim) |
| `svg/preppa-wordmark-white.svg` | Anor yoki boshqa to'yingan rangli fonda |
| `svg/preppa-wordmark-black.svg` | Bir rangli chop etish |
| `svg/preppa-icon*.svg` | Belgi (qalpoqli «p»): logotip sig'maydigan tor joylar |
| `svg/preppa-app-icon.svg`, `-light.svg` | Ilova ikonkasi (burchagi yumaloq kvadrat) |
| `svg/preppa-avatar.svg`, `png/preppa-avatar-640.png` | Telegram bot avatari: to'liq kvadrat, doira qilib kesilganda belgi xavfsiz zonada qoladi |
| `svg/favicon.svg`, `favicon.ico`, `png/favicon-*.png` | Favicon. Mayda o'lcham uchun alohida chizilgan: «p» kattaroq, qalpoq yaxlit |
| `png/apple-touch-icon.png`, `png/icon-192.png`, `png/icon-512.png` | iOS va PWA ikonkalari |
| `svg/preppa-og.svg`, `png/preppa-og-1200x630.png` | Havola rasmi (matnsiz, umumiy) |
| `png/preppa-wordmark*-1600.png` | SVG qabul qilmaydigan joylar uchun, foni shaffof |

## Ranglar

| Nom | Hex | Vazifasi |
| --- | --- | --- |
| Anor | `#C41E3A` | Asosiy rang: qalpoq, tugmalar, ikonka foni |
| Sharob | `#2B0F17` | Harflar, matn, to'q fon |
| Och pushti | `#FFF1EC` | Och fon, to'q fondagi harflar |
| Och anor | `#F2506B` | Faqat to'q fondagi qalpoq |

Kontrast (WCAG): oq yoki och pushti matn anor ustida 5,8:1 va 5,3:1; sharob och pushti ustida 16:1. Anor sharob ustida atigi 3:1, shuning uchun to'q fonda qalpoq och anor rangda (5,2:1).

## Shrift

Logotip harflari Baloo 2 ExtraBold (SIL OFL) asosida. Bu faqat logotip uchun: interfeys shrifti alohida qaror.

## Qoidalar

- Bo'sh joy: logotip atrofida har tomondan kamida «e» harfi balandligining yarmi.
- Eng kichik o'lcham: ekranda eni 80 px, chop etishda 20 mm. Undan kichik joyda belgi yoki ikonka ishlatiladi.
- 32 px va undan kichik ikonka uchun faqat `favicon` fayllari.
- Och fonda asosiy, to'q fonda `reversed`, rangli fonda `white`, bir rangli chopda `black`.

Qilinmaydi:

- cho'zish, qiyshaytirish, burish;
- ranglarni o'zgartirish yoki palitradan tashqari rang berish;
- qalpoqni olib tashlash, boshqa harfga ko'chirish yoki burchagini o'zgartirish;
- soya, kontur, gradiyent qo'shish;
- rasm yoki naqshli fon ustiga bo'sh joysiz qo'yish.

## Saytga ulash

```html
<link rel="icon" href="/favicon.ico" sizes="48x48">
<link rel="icon" href="/favicon.svg" type="image/svg+xml">
<link rel="apple-touch-icon" href="/apple-touch-icon.png">
```

PNG kerak bo'lsa SVG'dan qayta chiqariladi (bu paketdagilari `sharp` bilan chiqarilgan).
