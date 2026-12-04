import { useState } from 'react'
import { money } from '../../format.ts'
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
      <ul className="list">
        {dishes.data?.map((dish) => (
          <li key={dish.id}>
            <button type="button" className="row-button" onClick={() => navigation.push({ name: 'dish', id: dish.id })}>
              <span>
                {dish.name}
                <br />
                <small className="muted">{t(`cat_${dish.category}`)}</small>
              </span>
              <span>{t('sum', { sum: money(dish.price) })}</span>
            </button>
          </li>
        ))}
      </ul>
    </Screen>
  )
}
