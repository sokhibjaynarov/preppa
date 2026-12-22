import { useState } from 'react'
import type { Bonus, Dish, DishSet } from '../../api/types.ts'
import { money } from '../../format.ts'
import { DishThumb } from '../../ui/DishThumb.tsx'
import { StatusPill } from '../../ui/display.tsx'
import { List, RowButton } from '../../ui/list.tsx'
import { componentsText } from '../../ui/sets.ts'
import { t } from '../../i18n/index.ts'
import { Button, ErrorText, Loading, Screen, Section, Segmented } from '../../ui/ui.tsx'
import { useBonuses, useDishes, useSets } from '../queries.ts'
import { useNavigation } from '../routes.ts'

type Part = 'dishes' | 'sets' | 'bonuses'

/** Cook bonuses: the photo (or the letter tile) and the status; tapping opens the bonus. */
function BonusRows({ bonuses }: { bonuses: Bonus[] }) {
  const navigation = useNavigation()
  return (
    <List>
      {bonuses.map((bonus) => (
        <RowButton
          key={bonus.id}
          media={<DishThumb name={bonus.name} url={bonus.photoUrl} />}
          title={bonus.name}
          subtitle={<StatusPill tone={bonus.archived ? 'neutral' : 'success'}>{bonus.archived ? t('archived') : t('dishActive')}</StatusPill>}
          onClick={() => navigation.push({ name: 'bonus', id: bonus.id })}
        />
      ))}
    </List>
  )
}

function DishRows({ dishes }: { dishes: Dish[] }) {
  const navigation = useNavigation()
  return (
    <List>
      {dishes.map((dish) => (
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
  )
}

/** Step 17: the sets with their composition, the saving (only when the set is cheaper) and an archived-dish warning. */
function SetRows({ sets }: { sets: DishSet[] }) {
  const navigation = useNavigation()
  return (
    <List>
      {sets.map((set) => (
        <RowButton
          key={set.id}
          media={<DishThumb name={set.name} url={set.photoUrl} />}
          title={set.name}
          subtitle={
            <span className="flex flex-wrap items-center gap-x-2 gap-y-1">
              <span className="w-full">{componentsText(set.items)}</span>
              {set.saving > 0 && <StatusPill tone="success">{t('savingPill', { sum: money(set.saving) })}</StatusPill>}
              {set.hasArchivedDish && <StatusPill tone="warning">{t('setHasArchived')}</StatusPill>}
              {set.archived && <StatusPill tone="neutral">{t('archived')}</StatusPill>}
            </span>
          }
          end={t('sum', { sum: money(set.price) })}
          onClick={() => navigation.push({ name: 'set', id: set.id })}
        />
      ))}
    </List>
  )
}

/**
 * Taomlar katalogi (SPEC "Oshpaz paneli" 3): "Taomlar | Setlar" (step 17). Active dishes or sets, or the archive, each
 * with its photo, price and status.
 */
export function DishesScreen() {
  const navigation = useNavigation()
  const [part, setPart] = useState<Part>('dishes')
  const [archived, setArchived] = useState(false)
  const dishes = useDishes(archived)
  const sets = useSets(archived, part === 'sets')
  const bonuses = useBonuses(archived, part === 'bonuses')
  const query = part === 'dishes' ? dishes : part === 'sets' ? sets : bonuses
  const add = () => navigation.push({ name: part === 'dishes' ? 'dish' : part === 'sets' ? 'set' : 'bonus' })
  const addLabel = part === 'dishes' ? t('addDish') : part === 'sets' ? t('addSet') : t('addBonus')
  const emptyText = archived ? t('empty') : part === 'dishes' ? t('dishesEmpty') : part === 'sets' ? t('setsEmpty') : t('bonusesEmpty')

  return (
    <Screen title={t('dishesTitle')} actions={<Button onClick={add}>{addLabel}</Button>}>
      <Segmented<Part>
        label={t('sectionLabel')}
        value={part}
        onChange={setPart}
        options={[
          { value: 'dishes', label: t('sectionDishes') },
          { value: 'sets', label: t('sectionSets') },
          { value: 'bonuses', label: t('sectionBonuses') },
        ]}
      />
      {part === 'bonuses' && !archived && <p className="mb-3 text-sm text-tg-hint">{t('bonusesIntro')}</p>}
      {query.isPending && <Loading />}
      <ErrorText error={query.error} onRetry={() => void query.refetch()} />
      {query.data && query.data.length === 0 && (
        <Section>
          <p className="mb-3 text-center text-tg-hint">{emptyText}</p>
          {!archived && (
            <Button variant="primary" onClick={add}>
              {addLabel}
            </Button>
          )}
        </Section>
      )}
      {part === 'dishes' && dishes.data && dishes.data.length > 0 && <DishRows dishes={dishes.data} />}
      {part === 'sets' && sets.data && sets.data.length > 0 && <SetRows sets={sets.data} />}
      {part === 'bonuses' && bonuses.data && bonuses.data.length > 0 && <BonusRows bonuses={bonuses.data} />}
      {/* Only once the list above has its size: the link would move away from under a finger. */}
      {!query.isPending && (
        <Button variant="link" onClick={() => setArchived(!archived)}>
          {archived ? t('showActive') : t('showArchived')}
        </Button>
      )}
    </Screen>
  )
}
