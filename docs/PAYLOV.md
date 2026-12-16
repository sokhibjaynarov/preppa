# Paylov: ekvayring shartnomasi va NDA

2026-12-16 da kelgan ikki hujjatning qisqacha mazmuni: uch tomonli ekvayring shartnomasi W-259 va OCTAGRAM bilan maxfiylik shartnomasi №710. Paylov bilan ishlashdan oldin shu faylni o'qing. Asl PDF'lar egasida (Telegram, e-hujjat tizimi). Ularda shaxsiy ma'lumotlar (PINFL, hisob va karta raqami, manzil) bor, shuning uchun git'ga qo'yilmagan.

**Holat (2026-12-16):** ikkala hujjatni faqat OCTAGRAM imzolagan: W-259 soat 11:41 da, NDA 11:33 da. Egasi ham, PAYTECH ham hali imzolamagan. Egasi imzolash haqida qaror qilmagan.

## 1. W-259 — ekvayring shartnomasi

### Tomonlar

| Tomon | Kim | Rekvizitlar |
|---|---|---|
| Organizator ("wlcm") | PAYTECH MChJ, wlcm platformasi | INN 312086986, direktor Abduraimov A.X. |
| To'lov xizmati ("Paylov") | OCTAGRAM AJ | INN 307993034, bosh direktor Qurbonov K.U., info@paylov.uz |
| Merchant | egasi, o'zini o'zi band shaxs | brend `preppa.uz`, hisob Open Bank'da |

Ikkala kompaniyaning manzili: Toshkent, Mirzo Ulug'bek tumani, Gulbadanbegim ko'chasi, 26.

### Pul oqimi

Mijoz to'laydi → Paylov komissiyani ushlaydi → qolgan summa merchant hisobiga o'tadi (1.2, 4.2, 4.3). 1.2-banddagi taqsimlash tartibi: merchant to'lovi, wlcm haqi, to'lov tizimi (PS) komissiyasi.

### Komissiya (1-ilova, to'lov summasidan)

| To'lov usuli | Komissiya |
|---|---|
| Uzcard, Humo | 2% |
| Payme | 2,5% |
| Click | 2% |
| Uzum Bank | 2% |
| Alif | 2% |
| Paylov App | 2% |

### API'ga kirish (3-bo'lim)

1. Shaxsiy kabinet: login — telefon raqami, parolni merchant o'zi qo'yadi.
2. "Onboarding Token" bo'limi beradigan havola orqali username va password o'rnatiladi.
3. Shundan keyin wlcm **consumer key** va **consumer secret** beradi. Bu ikkisi o'zgarmaydi.
4. Username va password **har kalendar oyda kamida bir marta** almashtirilishi shart (3.6.4).
5. Shu kalitlar bilan qilingan har qanday amal merchantniki hisoblanadi (5.5).

### Merchant majburiyatlari

- Xizmatlar ro'yxati va narxlarini wlcm'ga berish. Narx yoki xizmat turi o'zgarsa, oldindan yozma xabar berish (2.3.4).
- Operatsiya hujjatlarini 3 yil saqlash (2.3.3).
- Refund: mijozga pulni merchant o'z hisobidan o'zi qaytaradi, Paylov javob bermaydi (5.2). Mijoz to'lovni bekor qilsa, wlcm haqi qaytariladi (4.8).
- Chargeback va firibgarlik xavfi merchantda. "Firibgarlik" ta'rifiga mijoz e'tiroz bildirgan har qanday operatsiya kiradi, bankning xabari yetarli dalil hisoblanadi.
- Manzil yoki bank rekvizitlari o'zgarsa, 10 ish kuni ichida yozma xabar berish (10.3).
- Shartnoma bo'yicha huquqlarni boshqaga faqat yozma rozilik bilan o'tkazish mumkin (10.1).

### wlcm majburiyatlari

- Har oy tugagach 5 ish kuni ichida elektron hisob-faktura (ESF) yuboradi (4.5).
- Platformadagi texnik nosozlik haqida darhol xabar beradi (2.1.3).
- Operatsiya ma'lumotlarini 3 yil saqlaydi (2.1.5).

### Muddat va nizolar

- Shartnoma 31.12.2026 gacha amal qiladi, keyin har yili o'zi uzayadi (8.1, 8.2).
- Har bir tomon 30 kalendar kun oldin yozma xabar berib, bir tomonlama bekor qilishi mumkin (8.4).
- Nizolar Toshkent tumanlararo iqtisodiy sudida ko'riladi (5.6).

### Ochiq savollar: imzodan oldin yozma so'rash

- [ ] **wlcm haqining miqdori yozilmagan.** 4.1-band uni "1-ilovada" deydi, ilovada esa faqat PS komissiyasi bor. 2% umumiy summami yoki uning ustiga wlcm haqi ham qo'shiladimi?
- [ ] **Pul merchant hisobiga necha kunda tushishi yozilmagan** (T+?). 2.4.2-band faqat "o'z vaqtida" deydi.
- [ ] To'lov bekor qilinganda PS komissiyasi ham qaytadimi? Refund API orqali qilinadimi yoki faqat bank o'tkazmasi bilan?
- [ ] **Komissiya qanday yaxlitlanadi?** 2,5% kasr so'm chiqaradi, Preppa'da esa pul butun so'mda.
- [ ] API hujjati olinmagan: endpointlar, webhook, imzo tekshiruvi, test muhiti.
- [ ] Merchant ta'rifida "yuridik shaxs yoki YaTT" deyilgan, egasi esa o'zini o'zi band. Paylov buni qabul qilgan, lekin yillik daromad chegarasini va obuna (SaaS) faoliyat turi ruxsat etilganini soliq bo'yicha tekshirish kerak.
- [ ] Shablondan qolgan xatolar: 10.6 da "ikki nusxa" (tomonlar uchta), 9.1 da "Kreditor", 1.5 da PAYTECH "WLCM to'lov xizmati egasi" deb atalgan.

## 2. №710 — maxfiylik shartnomasi (NDA)

Tomonlar: OCTAGRAM AJ va egasi (o'zini o'zi band shaxs). Shartnoma ikki tomonlama: har bir tomon ma'lumot beruvchi ham, oluvchi ham bo'lishi mumkin.

- **Muddati 5 yil** (8.1).
- Faqat yozma ravishda "maxfiy" deb belgilangan ma'lumot maxfiy hisoblanadi (1.1). Istisnolar: oldindan ma'lum bo'lgan, ommaga ochiq yoki mustaqil ishlab chiqilgan ma'lumot.
- **"Ruxsat etilgan maqsad" (1.8) investitsiya fondi shablonidan olingan** ("aktivlar bo'yicha bitimlarni o'rganish"). Uni "Paylov/wlcm integratsiyasi va hamkorlik" deb o'zgartirishni so'rash kerak.
- **Chetlab o'tmaslik (2.4):** OCTAGRAM tanishtirgan kontaktlar bilan ularning ishtirokisiz ishlash taqiqlanadi, buni buzish jiddiy buzilish hisoblanadi. Oldindan tanish bo'lgan kontaktlar istisno, lekin buni isbotlash egasining zimmasida.
- **Nom va logotip (9.1):** Paylov'ning nomi, tovar belgisi va logotipi faqat ularning yozma roziligi bilan ishlatiladi. Bu Preppa'ning nomi va logotipiga ham taalluqli.
- Javobgarlik faqat to'g'ridan-to'g'ri zarar bilan cheklangan, boy berilgan foyda kirmaydi (7.1).
- Rasmiy xabarlar elektron pochta orqali yuboriladi (9.7): Paylov tomondan info@paylov.uz, egasi tomondan egasining shaxsiy pochtasi.
- Nizo bo'lsa, avval yozma pretenziya yuboriladi, javob muddati 15 ish kuni (9.4). Kelishilmasa, Toshkent tumanlararo iqtisodiy sudi.
- Rus tilidagi versiya ustun (9.8).

## 3. Preppa uchun ma'nosi

- **Merchant nima uchun.** Bu tahmin, egasi hali tasdiqlamagan: merchant Preppa'ning o'z xizmati, ya'ni oshpazlar obunasi uchun mos keladi. 11-qadam billing'ida hozir karta o'tkazmasi ishlatiladi (`platform_payment_details`). Oshpazlarning ovqat to'loviga esa mos emas, chunki:
  - SPEC 3-bosqichda Click/Payme "oshpazning o'z merchanti orqali" deyilgan;
  - 2.3.4 dagi narx ro'yxati talabi har kuni o'zgaradigan menyuga to'g'ri kelmaydi;
  - mijozning puli Preppa orqali oshpazga o'tsa, Preppa boshqa birov uchun pul qabul qilgan bo'ladi.
- **Integratsiyada:**
  - consumer key/secret va username/password — sir, bot tokeni bilan bir xil qoida: user-secrets va `deploy/.env` da turadi, log, Sentry yoki API javobiga tushmaydi.
  - Oylik parol almashtirish uchun eslatma kerak (masalan, egasiga owner alert).
  - To'lov operatsiyalari yozuvlari kamida 3 yil saqlanadi. Cheklar (receipt) uchun 90 kunlik o'chirish qoidasi bu yerga qo'llanmaydi.
  - Pul `long`, butun so'mda saqlanadi; komissiya hisobotda alohida ko'rsatiladi.
- **Nom va logotip.** Landing, Mini App, admin panel yoki bot matnlariga Paylov nomi yoki logotipini qo'yishdan oldin yozma ruxsat bo'lishi kerak (NDA 9.1).
- **Click/Payme.** 3-bosqichda oshpazlarni Click/Payme bilan to'g'ridan-to'g'ri ulash rejasi NDA 2.4 ga to'qnashmasligi kerak: Click/Payme bilan aloqa Paylov orqali o'rnatilmasin.
- **Maxfiy hujjatlar.** Paylov'dan keladigan "maxfiy" belgili hujjatlarni (masalan, API hujjatini) repo'ga qo'yishdan oldin egasidan so'rang.
