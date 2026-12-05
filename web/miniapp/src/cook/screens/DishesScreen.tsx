import { useState } from 'react'
import { money } from '../../format.ts'
import { Icon } from '../../ui/Icon.tsx'
import { List, RowButton } from '../../ui/list.tsx'
import { t } from '../../i18n/index.ts'
import { Button, Empty, ErrorText, Loading, Screen } from '../../ui/ui.tsx'
import { useDishes } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/** Taomlar katalogi (SPEC "Oshpaz paneli" 3): active dishes, or the archive. */
export function DishesScreen() {
  const navigation = useNavigation()
  const [archived, setArchived] = useState(false)
  const dishes = useDishes(archived)

  return (
    <Screen title={t('dishesTitle')} actions={<Button onClick={() => navigation.push({ name: 'dish' })}>{t('addDish')}</Button>}>
      <Button variant="link" onClick={() => setArchived(!archived)}>
        {archived ? t('showActive') : t('showArchived')}
      </Button>
      {dishes.isPending && <Loading />}
      <ErrorText error={dishes.error} onRetry={() => void dishes.refetch()} />
      {dishes.data && dishes.data.length === 0 && <Empty text={t('empty')} />}
      {dishes.data && dishes.data.length > 0 && (
        <List>
          {dishes.data.map((dish) => (
            <RowButton
              key={dish.id}
              media={
                dish.photoUrl ? (
                  <img src={dish.photoUrl} alt="" width={48} height={48} loading="lazy" decoding="async" className="size-12 shrink-0 rounded-control object-cover" />
                ) : (
                  <span className="grid size-12 shrink-0 place-items-center rounded-control bg-tg-bg text-tg-hint">
                    <Icon name="dish" />
                  </span>
                )
              }
              title={dish.name}
              subtitle={t(`cat_${dish.category}`)}
              end={t('sum', { sum: money(dish.price) })}
              onClick={() => navigation.push({ name: 'dish', id: dish.id })}
            />
          ))}
        </List>
      )}
    </Screen>
  )
}
