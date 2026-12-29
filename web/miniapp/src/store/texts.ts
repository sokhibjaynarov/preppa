import { currentLanguage } from '../i18n/index.ts'
import type { Language } from '../i18n/index.ts'

// Texts only the cooks' sites show. Apart from i18n/*.ts, which every user of the Mini App downloads; what both show
// (categories, delivery terms, "Tugadi") comes from there.

const uz = {
  pageTitle: '{name}: menyu va narxlar',
  language: 'Til',
  orderBy: 'Buyurtma {time} gacha',
  orderByDay: 'Buyurtma {date}, {time} gacha',
  order: "Telegram'da buyurtma berish",
  cart: 'Savat: {count} ta, {sum}',
  cartEmpty: "Savat bo'sh",
  cartDelivery: "Yetkazish narxi Telegram'da, manzilni tanlaganda chiqadi.",
  cartSaving: 'Savat tayyorlanmoqda…',
  cartNotSaved: "Savatni Telegram'ga uzatib bo'lmadi. Tugma menyuni ochadi, taomlarni o'sha yerda qaytadan tanlaysiz.",
  finish: "Telegram'da yakunlash",
  noOrders: 'Buyurtma hozir qabul qilinmaydi',
  delivery: 'Yetkazish',
  pickupPlace: 'Olib ketish manzili buyurtma berishda chiqadi.',
  helpTitle: 'Telegram ochilmadimi?',
  helpText: "Havolani nusxalab, Telegram'da istalgan suhbatga yuboring va ustiga bosing. Yoki Telegram qidiruvida @{bot} ni toping.",
  copyLink: 'Havolani nusxalash',
  copied: 'Nusxalandi',
  share: 'Havolani ulashish',
  onMenu: '{day} menyuda bor',
  notOnMenu: "Hozir menyuda yo'q",
  back: 'Menyuga qaytish',
  missingTitle: "Bunday sahifa yo'q",
  missingText: "Taom oshpaz menyusidan olingan bo'lishi mumkin.",
  failed: 'Sahifa ochilmadi',
}

export type StoreText = keyof typeof uz

const ru: Record<StoreText, string> = {
  pageTitle: '{name}: меню и цены',
  language: 'Язык',
  orderBy: 'Заказ до {time}',
  orderByDay: 'Заказ до {time}, {date}',
  order: 'Заказать в Telegram',
  cart: 'Корзина: {count} шт., {sum}',
  cartEmpty: 'Корзина пуста',
  cartDelivery: 'Стоимость доставки появится в Telegram, когда вы выберете адрес.',
  cartSaving: 'Готовим корзину…',
  cartNotSaved: 'Не удалось передать корзину в Telegram. Кнопка откроет меню, блюда нужно будет выбрать там заново.',
  finish: 'Завершить в Telegram',
  noOrders: 'Сейчас заказы не принимаются',
  delivery: 'Доставка',
  pickupPlace: 'Адрес самовывоза появится при заказе.',
  helpTitle: 'Telegram не открылся?',
  helpText: 'Скопируйте ссылку, отправьте её в любой чат Telegram и нажмите на неё. Или найдите @{bot} в поиске Telegram.',
  copyLink: 'Скопировать ссылку',
  copied: 'Скопировано',
  share: 'Поделиться ссылкой',
  onMenu: '{day} есть в меню',
  notOnMenu: 'Сейчас нет в меню',
  back: 'Вернуться к меню',
  missingTitle: 'Такой страницы нет',
  missingText: 'Возможно, повар убрал это блюдо.',
  failed: 'Страница не открылась',
}

const en: Record<StoreText, string> = {
  pageTitle: '{name}: menu and prices',
  language: 'Language',
  orderBy: 'Order by {time}',
  orderByDay: 'Order by {time}, {date}',
  order: 'Order in Telegram',
  cart: 'Cart ({count}): {sum}',
  cartEmpty: 'Your cart is empty',
  cartDelivery: 'You will see the delivery fee in Telegram, once you choose an address.',
  cartSaving: 'Getting your cart ready…',
  cartNotSaved: "Your cart couldn't be sent to Telegram. The button opens the menu, where you choose the dishes again.",
  finish: 'Finish in Telegram',
  noOrders: 'Not taking orders right now',
  delivery: 'Delivery',
  pickupPlace: 'You will see the pickup address when you order.',
  helpTitle: "Telegram didn't open?",
  helpText: 'Copy the link, send it to any Telegram chat and tap it. Or search for @{bot} in Telegram.',
  copyLink: 'Copy link',
  copied: 'Copied',
  share: 'Share link',
  onMenu: '{day}: on the menu',
  notOnMenu: 'Not on the menu right now',
  back: 'Back to the menu',
  missingTitle: 'No such page',
  missingText: 'The cook may have removed this dish.',
  failed: "The page didn't open",
}

export const storeTexts: Record<Language, Record<StoreText, string>> = { uz, ru, en }

export function s(key: StoreText, params: Record<string, string> = {}): string {
  return storeTexts[currentLanguage()][key].replace(/\{(\w+)\}/g, (match, name: string) => params[name] ?? match)
}
