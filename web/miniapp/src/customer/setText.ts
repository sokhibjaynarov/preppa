import type { CustomerMenuItem } from '../api/customerTypes.ts'
import { t } from '../i18n/index.ts'

/** "2 × Non" or "Plov": one dish of a set as a chip. */
export const componentChip = (component: { name: string; qty: number }) => (component.qty > 1 ? `${component.qty} × ${component.name}` : component.name)

/** Why a set is sold out: "Non tugadi" when one of its dishes ran out, else plain "Tugadi". */
export const soldOutText = (item: Pick<CustomerMenuItem, 'soldOutReason'>) =>
  item.soldOutReason && item.soldOutReason !== 'set' ? t('custSoldOutBecause', { name: item.soldOutReason }) : t('custSoldOut')

type SetPhotos = { photoUrl: string | null; components?: { photoUrl: string | null }[] | null }

/** The picture of a set: its own photo, else the first dish of it that has one. */
export const setPhoto = (item: SetPhotos) => item.photoUrl ?? item.components?.find((component) => component.photoUrl)?.photoUrl ?? null
