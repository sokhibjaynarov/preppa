import type { CustomerDish } from '../../api/customerTypes.ts'
import { dishCategories } from '../../api/types.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { Chips } from '../../ui/Chips.tsx'
import { Button, Empty, Loading, Screen } from '../../ui/ui.tsx'
import { useCatalogDishes } from '../queries.ts'
import { useCustomerNavigation } from '../routes.ts'
import { CustomerError } from '../ui.tsx'

function DishTile({ dish }: { dish: CustomerDish }) {
  const initial = Array.from(dish.name.trim())[0]?.toUpperCase()
  return (
    <li className="overflow-hidden rounded-card bg-tg-section">
      {dish.photoUrl ? (
        <img src={dish.photoUrl} alt="" width={400} height={300} loading="lazy" decoding="async" className="aspect-4/3 w-full object-cover" />
      ) : (
        <span aria-hidden="true" className="grid aspect-4/3 w-full place-items-center bg-tg-button/15 text-4xl font-bold text-tg-link">
          {initial}
        </span>
      )}
      <div className="p-3">
        <h3 className="leading-snug font-bold break-words">{dish.name}</h3>
        {dish.description && <p className="mt-0.5 line-clamp-2 text-[13px] leading-snug text-tg-hint">{dish.description}</p>}
        <p className="mt-1.5 font-semibold">{t('sum', { sum: money(dish.price) })}</p>
      </div>
    </li>
  )
}

/** "Barcha taomlar": the cook's dishes by category, read-only (only a dish on a menu can be ordered). */
export function AllDishesScreen() {
  const navigation = useCustomerNavigation()
  const dishes = useCatalogDishes()
  const groups = dishCategories
    .map((category) => ({ category, items: (dishes.data ?? []).filter((dish) => dish.category === category) }))
    .filter((group) => group.items.length > 0)

  return (
    <Screen title={t('custAllDishes')}>
      <p className="-mt-2 mb-3 text-[15px] text-tg-hint">{t('custAllDishesHint')}</p>
      {dishes.isPending && <Loading />}
      <CustomerError error={dishes.error} onRetry={() => void dishes.refetch()} />
      {dishes.data && dishes.data.length === 0 && <Empty text={t('empty')} />}
      {groups.length > 1 && <Chips label={t('custCategories')} items={groups.map((group) => ({ target: `all-${group.category}`, label: t(`cat_${group.category}`) }))} />}
      {groups.map((group) => (
        <section key={group.category} id={`all-${group.category}`} role="region" aria-labelledby={`all-${group.category}-title`} className="mb-5 scroll-mt-16">
          <h2 id={`all-${group.category}-title`} className="mb-2 text-lg font-extrabold">
            {t(`cat_${group.category}`)}
          </h2>
          <ul className="grid grid-cols-2 gap-3">
            {group.items.map((dish) => (
              <DishTile key={dish.id} dish={dish} />
            ))}
          </ul>
        </section>
      ))}
      {dishes.data && dishes.data.length > 0 && <p className="mb-3 rounded-card bg-tg-section p-3.5 text-[13px] text-tg-hint">{t('custAllDishesNote')}</p>}
      <Button variant="link" onClick={() => navigation.back()}>
        {t('custBackToMenu')}
      </Button>
    </Screen>
  )
}
