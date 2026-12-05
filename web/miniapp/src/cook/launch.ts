import { peekDraft } from '../ui/formDraft.ts'
import type { CookRoute } from './routes.ts'

/**
 * Where the cook's app opens: the bot's "Mini App'ga qaytish" button after the map fallback (`?p=location`) reopens the
 * address form that was left (a new one, or the address being edited), above the address list. Otherwise at Today.
 */
export function cookLaunchRoutes(page: 'orders' | 'location' | null): CookRoute[] {
  if (page !== 'location') return [{ name: 'today' }]
  return [{ name: 'addresses' }, { name: 'address', id: peekDraft('cook')?.addressId ?? undefined }]
}
