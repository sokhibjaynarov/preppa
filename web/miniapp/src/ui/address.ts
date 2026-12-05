import type { AddressFields, Hideable } from '../api/types.ts'
import { t } from '../i18n/index.ts'

/** The address's name; "Shaxsiy manzil" for a personal address hidden from an admin acting as the cook (step 14). */
export function placeName(address: Hideable): string {
  return address.hidden || address.name == null ? t('personalAddressHidden') : address.name
}

/**
 * The floor as people read it: a bare number ("4", what a customer types) becomes "4-qavat" / "4 этаж"; words the cook
 * wrote ("3-qavat", "yer osti") stay as typed. The one formatter for every address kind and screen.
 */
export function formatFloor(floor: string | null): string | null {
  const value = floor?.trim()
  if (!value) return null
  return /^\d+$/.test(value) ? t('detailFloor', { value }) : value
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
    address.entrance && t('detailEntrance', { value: address.entrance }),
    formatFloor(address.floor),
    address.apartment && t('detailApartment', { value: address.apartment }),
    address.landmark && t('detailLandmark', { value: address.landmark }),
  ]
    .filter(Boolean)
    .join(', ')
}
