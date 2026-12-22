import type { LegalTexts } from './types.ts'

export const uz: LegalTexts = {
  updated: 'Matn sanasi: 2026-yil 23-dekabr',
  operatorHeading: 'Preppa’ni kim yuritadi',
  operator: 'Operator',
  stir: 'STIR',
  pinfl: 'JShShIR',
  address: 'Manzil',
  privacy: ({ analytics }) => ({
    title: 'Maxfiylik siyosati',
    description: 'Preppa qanday maʼlumot yigʻadi, qayerda saqlaydi, kim koʻradi va qachon oʻchiradi.',
    sections: [
      {
        heading: 'Bu matn kim uchun',
        paragraphs: [
          'Preppa: uy oshpazlari uchun Telegram orqali buyurtma qabul qilish xizmati. Bu yerda mijozlar, oshpazlar, kuryerlar va saytga kirganlarning maʼlumotlari haqida yozilgan. Matnlar farq qilsa, oʻzbekcha matn asosiy hisoblanadi.',
        ],
      },
      {
        heading: 'Mijozlardan nima yigʻiladi',
        items: [
          'ism (Telegram’dan olinadi, uni oʻzgartirishingiz mumkin) va telefon raqami;',
          'Telegram identifikatori, foydalanuvchi nomi (username) va tanlangan til;',
          'manzillar: xaritadagi nuqta, manzil matni, kirish, qavat, xonadon, moʻljal va izoh;',
          'buyurtmalar, ularga yozilgan izoh va toʻlovlar hisobi;',
          'kartaga toʻlaganda, oʻzingiz yuborsangiz, toʻlov chekining rasmi.',
        ],
        paragraphs: [
          'Telegram’dan foydalanmaydigan mijozning ismi va telefonini, shuningdek manzilini oshpaz oʻzi kiritishi mumkin.',
        ],
      },
      {
        heading: 'Oshpazlardan nima yigʻiladi',
        items: [
          'ism, telefon raqami, tuman, rasm, Telegram identifikatori, foydalanuvchi nomi va til;',
          'oʻtkazma uchun karta raqami, karta egasi va banki;',
          'oshpaz botining tokeni (shifrlangan holda);',
          'menyu, taomlar va ularning rasmlari, yetkazish shartlari, oshxona nuqtasi va olib ketish manzili, ulangan Telegram guruhlarining nomi va identifikatori;',
          'umumiy manzildagi masʼul shaxsning ismi va telefoni, kuryerning ismi (oshpaz kiritadi);',
          'xizmatdagi harakatlar yozuvi: nima va qachon oʻzgartirilgani.',
        ],
      },
      {
        heading: 'Saytga kirganlar',
        paragraphs: [
          'Saytda maʼlumot kiritiladigan shakl yoʻq va sahifalarimiz cookie oʻrnatmaydi. Tugma orqali botni ochsangiz, saytdan kelganingiz belgilab qoʻyiladi.',
          ...(analytics
            ? ['Tashriflarni sanash uchun Cloudflare Web Analytics ishlatiladi. U cookie ishlatmaydi.']
            : []),
        ],
      },
      {
        heading: 'Nima uchun',
        paragraphs: [
          'Maʼlumotlar buyurtmani qabul qilish va yetkazish, mijoz bilan bogʻlanish, toʻlovlar hisobini yuritish, bot xabarlarini yuborish, oshpazning obunasini hisoblash hamda xizmatni ishlatib turish va nosozliklarni tuzatish uchun kerak.',
        ],
      },
      {
        heading: 'Qayerda saqlanadi',
        items: [
          'asosiy maʼlumotlar bazasi (ism, telefon, manzil, buyurtmalar) Oʻzbekistondagi serverda;',
          'bazaning shifrlangan zaxira nusxalari shu serverda va Cloudflare bulutida (R2);',
          'toʻlov cheklarining rasmlari Cloudflare R2’ning alohida yopiq omborida, shifrlangan holda;',
          'taom va oshpaz rasmlari Cloudflare R2’da: ular havola orqali ochiladigan ochiq rasmlar.',
        ],
      },
      {
        heading: 'Kim koʻradi',
        items: [
          'mijozning oshpazi: shu oshpazga oid ism, telefon, manzil, buyurtma, toʻlov va chek. Mijoz esa oshpazning nomi, rasmi, toʻlov kartasi va olib ketish joyini koʻradi;',
          'kuryer: faqat oʻziga berilgan yetkazish nuqtalari (manzil, mijoz ismi, telefon, taomlar va olinadigan naqd). Havola 24 soat ishlaydi. Umumiy manzilda mijozlarning raqami emas, masʼul shaxsniki koʻrinadi;',
          'boshqa oshpazlar: hech narsani;',
          'Preppa egasi: boshqaruv panelida ism, telefon va buyurtmalarni koʻradi, shaxsiy manzillar va chek rasmlarini koʻrmaydi;',
          'Preppa yordam xodimlari: telefonlarni qisman yashirilgan holda koʻradi, shaxsiy manzillar va chek rasmlarini koʻrmaydi;',
          'Preppa xodimi sababini yozib, oshpaz paneliga kirishi mumkin; bu jurnalga yoziladi.',
        ],
      },
      {
        heading: 'Yana kim maʼlumot oladi',
        items: [
          'Telegram: bot va Mini App Telegram ichida ishlaydi, xabarlar Telegram orqali boradi;',
          'Cloudflare: sayt, Mini App va bot bilan server oʻrtasidagi soʻrovlar Cloudflare tarmogʻi orqali oʻtadi; yuqorida aytilgan rasmlar va zaxira nusxalari R2’da turadi;',
          'xarita xizmati (OpenFreeMap): xarita rasmlarini brauzeringiz undan soʻraydi, shunda u IP manzilingizni va qaysi hudud koʻrilayotganini biladi;',
          'Yandex yoki Google xaritalari: kuryer yoʻl ochganda manzil nuqtasi yoki matni ularga beriladi;',
          'toʻlov xizmatlari: oshpaz obunani ilova orqali toʻlasa, WLCM va tanlangan ilova summa va davrni oladi. Karta maʼlumoti Preppa’ga kelmaydi;',
          'Sentry: tizimda xato boʻlsa, texnik hisobot yuborilishi mumkin; unga soʻrov mazmuni va foydalanuvchi maʼlumotlari biriktirilmaydi.',
        ],
      },
      {
        heading: 'Qancha saqlanadi',
        items: [
          'chek rasmlari: 90 kun;',
          'bot yuborgan xabarlarning nusxalari: 30 kun (billing kabi ayrim xizmat xabarlari uzoqroq);',
          'bot xatolari yozuvi: 90 kun; Telegram’dan kelgan xabarlarning raqamlari: 7 kun;',
          'zaxira nusxalari: serverda 7 kun, Cloudflare R2’da 30 kun;',
          'texnik loglar: hajmi cheklangan, eskilari ustidan yoziladi;',
          'profil, buyurtma va toʻlov yozuvlari: oshpazning hisobi sifatida saqlanadi va oʻzi avtomatik oʻchmaydi.',
        ],
      },
      {
        heading: 'Koʻrish, tuzatish va oʻchirish',
        paragraphs: [
          'Buyurtmalaringiz va manzillaringizni Mini App’da koʻrasiz; ism, til, manzillar va eslatmani oʻsha yerda oʻzgartirasiz. Oʻchirilgan manzil sizga koʻrinmaydi, lekin eski buyurtmalar tarixida qoladi.',
          'Maʼlumotlaringizni oʻzingiz oʻchirasiz: oʻzingiz buyurtma beradigan istalgan oshpazning Mini App’ida, “Profil” sahifasining eng pastidagi “Maʼlumotlarimni oʻchirish” tugmasi bilan. Ism, telefon, Telegram identifikatori, foydalanuvchi nomi, shaxsiy manzillar, izohlar va chek rasmlari hamma oshpazda birdaniga oʻchadi.',
          'Bundan oldin topshirilmagan buyurtma, toʻlanmagan summa, kuryer olgan, lekin oshpaz tasdiqlamagan naqd pul va oshpaz koʻrmagan chek qolmasligi kerak. Oʻzingiz ham oshpaz boʻlsangiz, oshpazlik hisobingiz qoladi. Telegram’dan foydalanmaydigan mijozning maʼlumotini uni qoʻshgan oshpaz oʻchiradi: undan soʻrang.',
          'Buyurtmalar tarixi oshpazda ismsiz, summalari bilan qoladi. Telegram’da yetkazilgan xabarlar oshpazning chatida qoladi, ularning serverdagi nusxalari 30 kundan keyin oʻchadi. Har bir shifrlangan zaxira nusxasi 30 kungacha saqlanadi, shundan keyin maʼlumot undan ham yoʻqoladi.',
          'Telefonni oʻzgartirish yoki maʼlumotlaringiz nusxasini olish uchun quyidagi aloqa orqali yozing.',
        ],
      },
    ],
  }),
  terms: {
    title: 'Oshpazlar uchun shartlar',
    description: 'Preppa oshpaz uchun nima qiladi, sinov davri, oylik hisob-faktura va toʻxtatish tartibi.',
    sections: [
      {
        heading: 'Preppa nima qiladi',
        paragraphs: [
          'Preppa oshpazga Telegram boti va Mini App beradi: menyu guruhlarga chiqadi, mijozlar buyurtma beradi, roʻyxatlar tayyorlanadi, toʻlovlar hisobi yuritiladi, kuryerga havola va hisobotlar beriladi. Preppa taom tayyorlamaydi va yetkazmaydi. Matnlar farq qilsa, oʻzbekcha matn asosiy hisoblanadi.',
        ],
      },
      {
        heading: 'Bot va mijozlar',
        items: [
          'oshpaz botni Telegram’da oʻzi yaratadi, bot uning Telegram hisobiga tegishli;',
          'Preppa botning nomi, rasmi, buyruqlari va menyu tugmasini sozlaydi va bot nomidan xizmat xabarlarini yuboradi;',
          'mijozlar roʻyxati oshpazniki: boshqa oshpazlar uni koʻrmaydi. Maʼlumotlar qanday ishlatilishi maxfiylik siyosatida yozilgan.',
        ],
      },
      {
        heading: 'Sinov davri',
        paragraphs: [
          'Sinov davri bepul. Tugashiga 3 kun qolganda bot eslatadi. Sinov tugaganda hisob avtomatik yopilmaydi: keyin oylik toʻlov boshlanadi. Sinov davri qisman tushgan oy uchun toʻlov olinmaydi.',
        ],
      },
      {
        heading: 'Oylik hisob-faktura',
        items: [
          'hisob-faktura oʻtgan kalendar oy uchun (Toshkent vaqti bilan) platforma botiga keladi;',
          'summa tarifga koʻra hisoblanadi: oylik toʻlov va, tarifda boʻlsa, har bir buyurtma uchun toʻlov (bekor qilingan buyurtmalar sanalmaydi). Summa nol boʻlsa, hisob-faktura chiqmaydi;',
          'toʻlash muddati va usullari hisob-fakturada yoziladi; toʻlov toʻliq summada qilinadi;',
          'muddat oʻtsa, bot eslatadi; 7 kundan keyin hisob “toʻlov kechikkan” deb belgilanadi, xizmat esa ishlayveradi;',
          'xato hisob-faktura sababi bilan bekor qilinadi.',
        ],
      },
      {
        heading: 'Buyurtma puli',
        paragraphs: [
          'Mijoz pulni toʻgʻridan-toʻgʻri oshpazga toʻlaydi: naqd yoki kartasiga. Preppa bu pulni qabul qilmaydi, ushlab turmaydi va undan foiz olmaydi. Preppa karta cheklarini tekshirmaydi: pul kelganini oshpaz oʻzi tekshirib tasdiqlaydi.',
        ],
      },
      {
        heading: 'Oshpaz nima uchun javobgar',
        items: [
          'taom sifati, gigiyena va yetkazib berish;',
          'faoliyat uchun zarur ruxsatnomalar va soliqlar;',
          'menyu, narx, porsiya, yetkazish shartlari va toʻlov kartasining toʻgʻriligi;',
          'kuryer havolasini faqat oʻz kuryeriga berish.',
        ],
      },
      {
        heading: 'Hisobni toʻxtatib qoʻyish',
        paragraphs: [
          'Preppa sababini koʻrsatib oshpaz hisobini toʻxtatib qoʻyishi mumkin. Bu holatda yangi menyu eʼlon qilib boʻlmaydi.',
        ],
      },
      {
        heading: 'Xizmatdan chiqish',
        paragraphs: [
          'Xizmatdan foydalanishni toʻxtatmoqchi boʻlsangiz, quyidagi aloqa orqali yozing: hisob yopiladi va yangi hisob-faktura chiqmaydi. Avval chiqarilgan hisob-fakturalar bekor boʻlib qolmaydi. Yozmasdan shunchaki toʻxtasangiz, hisob 30 kun faoliyatsizlikdan keyin yopiladi, ungacha hisob-faktura chiqishi mumkin. Bot sizniki boʻlib qoladi.',
          'Bu shartlar boʻyicha savol yoki kelishmovchilik boʻlsa, bizga yozing.',
        ],
      },
    ],
  },
}
