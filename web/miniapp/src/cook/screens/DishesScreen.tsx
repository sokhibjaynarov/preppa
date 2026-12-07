import { useState } from 'react'
import { money } from '../../format.ts'
import { DishThumb } from '../../ui/DishThumb.tsx'
import { StatusPill } from '../../ui/display.tsx'
import { List, RowButton } from '../../ui/list.tsx'
import { t } from '../../i18n/index.ts'
import { Button, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { useDishes } from '../queries.ts'
import { useNavigation } from '../routes.ts'

/** Taomlar katalogi (SPEC "Oshpaz paneli" 3): active dishes, or the archive, each with its photo, price and status. */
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
      {dishes.data && dishes.data.length === 0 && (
        <Section>
          <p className="mb-3 text-center text-tg-hint">{archived ? t('empty') : t('dishesEmpty')}</p>
          {!archived && (
            <Button variant="primary" onClick={() => navigation.push({ name: 'dish' })}>
              {t('addDish')}
            </Button>
          )}
        </Section>
      )}
      {dishes.data && dishes.data.length > 0 && (
        <List>
          {dishes.data.map((dish) => (
            <RowButton
              key={dish.id}
              media={<DishThumb name={dish.name} url={dish.photoUrl} />}
              title={dish.name}
              subtitle={
                <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
                  <span>{t(`cat_${dish.category}`)}</span>
                  <StatusPill tone={dish.archived ? 'neutral' : 'success'}>{dish.archived ? t('archived') : t('dishActive')}</StatusPill>
                </span>
              }
              end={t('sum', { sum: money(dish.price) })}
              onClick={() => navigation.push({ name: 'dish', id: dish.id })}
            />
          ))}
        </List>
      )}
    </Screen>
  )
}
