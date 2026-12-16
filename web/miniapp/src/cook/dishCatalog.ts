import { useDishes } from './queries.ts'

/**
 * The cook's active dishes and, only once there are none, the archived ones (spec "Taom yo'q bo'lsa menyu
 * yaratilmaydi"): a menu needs an active dish, and the card's hint says when they are all archived.
 */
export function useDishCatalog(enabled = true) {
  const active = useDishes(false, enabled)
  const archived = useDishes(true, enabled && active.data?.length === 0)
  return { active, none: active.data?.length === 0, allArchived: (archived.data?.length ?? 0) > 0 }
}
