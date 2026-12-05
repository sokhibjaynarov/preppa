import type { AddressFields, Hideable } from '../api/types.ts'
import { t } from '../i18n/index.ts'
import type { MessageKey } from '../i18n/index.ts'

/** The address's name; "Shaxsiy manzil" for a personal address hidden from an admin acting as the cook (step 14). */
export function placeName(address: Hideable): string {
  return address.hidden || address.name == null ? t('personalAddressHidden') : address.name
}

export type DetailField = 'entrance' | 'floor' | 'apartment'

const detailLabels: Record<DetailField, MessageKey> = {
  entrance: 'detailEntrance',
  floor: 'detailFloor',
  apartment: 'detailApartment',
}

/**
 * An address detail as people read it: a bare number ("4", what a customer types) gets its label ("4-qavat",
 * "kirish 2", "xonadon 17"); words the cook wrote ("3-qavat", "yer osti") stay as typed, so a label is never doubled;
 * blank is null. The bot summary has the same rule (AddressDetailFormat): both run `tests/fixtures/address-details.json`.
 */
export function formatDetail(field: DetailField, detail: string | null): string | null {
  const value = detail?.trim()
  if (!value) return null
  return /^\d+$/.test(value) ? t(detailLabels[field], { value }) : value
}

/** The floor, by the detail rule: the one formatter for every address kind and screen. */
export function formatFloor(floor: string | null): string | null {
  return formatDetail('floor', floor)
}

/** "IT Park, 3-qavat", "Uy, 4-qavat": the name and the floor. */
export function addressTitle(name: string, floor: string | null): string {
  const text = formatFloor(floor)
  return text ? `${name}, ${text}` : name
}

/** "Amir Temur 1, kirish 2, 3-qavat, xonadon 17, mo'ljal: Makro yonida": the address's text and details, one line. */
export function addressDetails(address: Omit<AddressFields, 'name' | 'lat' | 'lng' | 'note'>): string {
  return [
    address.addressText,
    formatDetail('entrance', address.entrance),
    formatDetail('floor', address.floor),
    formatDetail('apartment', address.apartment),
    // Free text, not a number: always "mo'ljal: …".
    address.landmark && t('detailLandmark', { value: address.landmark }),
  ]
    .filter(Boolean)
    .join(', ')
}
