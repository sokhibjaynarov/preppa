import { ApiError } from '../api/client.ts'
import { limits } from '../cook/limits.ts'
import { money } from '../format.ts'
import { t } from '../i18n/index.ts'

/*
 * The server names the field it refuses, with words meant for a developer. Only the name is used: the text is ours, in
 * the user's language. `fieldRefusal.test.ts` reads the server's code and fails for a field that is not listed here.
 */

const range = (min: number, max: number) => () => t('fieldRange', { min: money(min), max: money(max) })
const atMost = (max: number) => () => t('fieldTooLong', { max: String(max) })
const km = () => t('fieldRange', { min: String(limits.km.min).replace('.', ','), max: String(limits.km.max) })
const check = () => t('checkThisField')

/** What a refusal of each field means where the form knows nothing more exact (a name's length differs per form). */
export const fieldTexts: Record<string, () => string> = {
  name: check,
  firstName: check,
  description: check,
  shortDescription: atMost(120),
  category: check,
  price: range(0, limits.price),
  defaultLimit: range(1, limits.portions),
  portionLimit: range(1, limits.portions),
  items: check,
  'items.qty': range(1, 9),
  'items.dishId': () => t('code_dish_not_found'),
  'items.setId': check,
  'items.price': range(0, limits.price),
  'items.portionLimit': range(1, limits.portions),
  'items.bonusIds': check,
  bonusIds: check,
  listed: check,
  date: check,
  deliveryFrom: () => t('deliveryOrder'),
  defaultDeliveryFrom: () => t('deliveryOrder'),
  workDays: () => t('workDaysRequired'),
  cardHolder: atMost(100),
  cardBank: atMost(32),
  language: check,
  addressId: () => t('code_unknown_address'),
  addressIds: check,
  groups: check,
  phone: () => t('fieldPhone'),
  contactName: atMost(100),
  contactPhone: () => t('fieldPhone'),
  addressText: atMost(300),
  entrance: atMost(100),
  floor: atMost(100),
  apartment: atMost(100),
  landmark: atMost(100),
  note: atMost(100),
  mode: check,
  fixedFee: range(0, limits.fee),
  baseFee: range(0, limits.fee),
  perKmFee: range(0, limits.perKmFee),
  maxRadiusKm: km,
  freeWithinKm: km,
  freeFromSubtotal: range(1, limits.freeSubtotal),
  freeFromPortions: range(1, limits.portions),
  kitchen: () => t('deliveryKitchenRequired'),
  pickupPoint: () => t('code_address_point_required'),
  pickupText: () => t('deliveryPickupTextRequired'),
  pickupLandmark: atMost(200),
  pickupNote: atMost(200),
  slug: () => t('fieldSiteName'),
  about: atMost(200),
  instagram: () => t('fieldInstagram'),
  accent: check,
  granularity: check,
  anchor: check,
  code: check,
}

/**
 * The text under a field the last save was refused for, by the server's field name. `known`: the form's own words, where
 * it knows the limit. A field the form does not show is still covered by the screen's "Ma'lumotlarni tekshiring".
 */
export function fieldRefusal(error: unknown, known: Record<string, string> = {}): (field: string) => string | undefined {
  const refused = error instanceof ApiError ? error.fieldErrors : {}
  return (field) => (field in refused ? (known[field] ?? (fieldTexts[field] ?? check)()) : undefined)
}
