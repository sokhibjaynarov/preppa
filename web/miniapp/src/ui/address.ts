import type { AddressFields } from '../api/types.ts'
import { t } from '../i18n/index.ts'

/** "Amir Temur 1, kirish 2, qavat 3, xonadon 17, mo'ljal: Makro yonida": the address's text and details, one line. */
export function addressDetails(address: Omit<AddressFields, 'name' | 'lat' | 'lng' | 'note'>): string {
  return [
    address.addressText,
    address.entrance && t('detailEntrance', { value: address.entrance }),
    address.floor && t('detailFloor', { value: address.floor }),
    address.apartment && t('detailApartment', { value: address.apartment }),
    address.landmark && t('detailLandmark', { value: address.landmark }),
  ]
    .filter(Boolean)
    .join(', ')
}
