import { peekDraft } from '../ui/formDraft.ts'
import type { CookRoute } from './routes.ts'

/**
 * Where the cook's app opens: the bot's "Mini App'ga qaytish" button after the map fallback (`?p=location`) reopens the
 * form that was left: the delivery terms, or an address (a new one, or the one being edited) above the address list.
 * Otherwise at Today.
 */
export function cookLaunchRoutes(page: 'orders' | 'location' | null): CookRoute[] {
  if (page !== 'location') return [{ name: 'today' }]
  if (peekDraft('delivery')) return [{ name: 'settings' }, { name: 'delivery' }]
  return [{ name: 'addresses' }, { name: 'address', id: peekDraft('cook')?.addressId ?? undefined }]
}
