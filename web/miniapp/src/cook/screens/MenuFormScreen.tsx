import { useState } from 'react'
import { sellModes } from '../../api/types.ts'
import type { Dish, DishSet, Menu, MenuInput, MenuItemInput, MenuSellMode } from '../../api/types.ts'
import { addDays, money, tashkentToday, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { DishPick } from '../../ui/DishPick.tsx'
import { componentsText } from '../../ui/sets.ts'
import { Alert, SaveBar, ErrorText, Field, FieldRow, Loading, Screen, Section, Segmented, TimeRange } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useMenu, useSave, useSets, useSettings } from '../queries.ts'
import { useDishCatalog } from '../dishCatalog.ts'
import { NoDishesState } from '../NoDishesState.tsx'
import { useApi, useNavigation } from '../routes.ts'

type Line = { on: boolean; price: string; limit: string }

const hhmm = (value: string | null | undefined) => (value ? value.slice(0, 5) : '')

/** The dishes of the ticked sets, once each, in set then composition order. */
function setDishIds(sets: DishSet[], lines: Record<number, Line>): number[] {
  const ids: number[] = []
  for (const set of sets.filter((candidate) => lines[candidate.id]?.on)) {
    for (const item of set.items) if (!ids.includes(item.dishId)) ids.push(item.dishId)
  }
  return ids
}

function MenuForm({
  dishes,
  sets: catalog,
  menu,
  defaults,
}: {
  dishes: Dish[]
  sets: DishSet[]
  menu?: Menu
  defaults: { deadline: string; from: string; to: string }
}) {
  const api = useApi()
  const navigation = useNavigation()
  const [day, setDay] = useState(menu?.date ?? addDays(tashkentToday(), 1))
  const [deadline, setDeadline] = useState(menu ? time(menu.deadlineAt) : defaults.deadline)
  const [from, setFrom] = useState(menu?.deliveryFrom ? time(menu.deliveryFrom) : defaults.from)
  const [to, setTo] = useState(menu?.deliveryTo ? time(menu.deliveryTo) : defaults.to)
  const [mode, setMode] = useState<MenuSellMode>(menu?.sellMode ?? 'separate')
  const [lines, setLines] = useState<Record<number, Line>>(() =>
    Object.fromEntries(
      dishes.map((dish) => {
        const item = menu?.items.find((candidate) => candidate.kind === 'dish' && candidate.listed && candidate.dishId === dish.id)
        return [dish.id, {
          on: item !== undefined,
          price: String(item?.price ?? dish.price),
          limit: (item ? item.portionLimit : dish.defaultLimit)?.toString() ?? '',
        }]
      }),
    ),
  )
  // A set with an archived dish cannot go on a menu (the API refuses it); one already on this draft stays visible.
  const sets = catalog.filter((set) => !set.hasArchivedDish || menu?.items.some((item) => item.setId === set.id))
  const [setRows, setSetRows] = useState<Record<number, Line>>(() =>
    Object.fromEntries(
      sets.map((set) => {
        const item = menu?.items.find((candidate) => candidate.kind === 'set' && candidate.setId === set.id)
        return [set.id, {
          on: item !== undefined,
          price: String(item?.price ?? set.price),
          limit: (item ? item.portionLimit : set.defaultLimit)?.toString() ?? '',
        }]
      }),
    ),
  )
  // A hidden portion row's limit (step 17): only a limit, no price; empty means no limit.
  const [hiddenLimits, setHiddenLimits] = useState<Record<number, string>>(() =>
    Object.fromEntries(
      (menu?.items ?? []).filter((item) => item.kind === 'dish' && !item.listed).map((item) => [item.dishId!, item.portionLimit?.toString() ?? '']),
    ),
  )

  const sellsSets = mode !== 'separate'
  const sellsDishes = mode !== 'sets'
  const listed = (dishId: number) => sellsDishes && lines[dishId]?.on === true
  // A hidden row's limit: its own once typed, else the limit the dish had while ticked to sell alone (so "Aralash" →
  // "Faqat set" keeps it), else none.
  const hiddenLimit = (dishId: number) => hiddenLimits[dishId] ?? (lines[dishId]?.on ? lines[dishId].limit : '')
  const hidden = sellsSets ? setDishIds(sets, setRows).filter((dishId) => !listed(dishId)) : []
  const dishOf = (dishId: number) =>
    dishes.find((dish) => dish.id === dishId) ?? sets.flatMap((set) => set.items).find((item) => item.dishId === dishId)

  const body = (): MenuInput => {
    const items: MenuItemInput[] = []
    if (sellsSets) {
      for (const set of sets.filter((candidate) => setRows[candidate.id]?.on)) {
        items.push({ setId: set.id, price: toNumber(setRows[set.id]!.price) ?? 0, portionLimit: toNumber(setRows[set.id]!.limit) })
      }
    }
    if (sellsDishes) {
      for (const dish of dishes.filter((candidate) => lines[candidate.id]?.on)) {
        items.push({ dishId: dish.id, price: toNumber(lines[dish.id]!.price) ?? 0, portionLimit: toNumber(lines[dish.id]!.limit) })
      }
    }
    for (const dishId of hidden) {
      const dish = dishOf(dishId)
      items.push({ dishId, price: dish?.price ?? 0, portionLimit: toNumber(hiddenLimit(dishId)), listed: false })
    }
    return { date: day, deadline, deliveryFrom: from || null, deliveryTo: to || null, sellMode: mode, items }
  }

  // A menu must sell a dish or a set (the API answers 400 no_items): nothing ticked sends nothing and says so.
  const [tried, setTried] = useState(false)
  const empty = !body().items.some((item) => item.listed !== false)
  const save = useSave(
    () => (menu ? api.put<Menu>(`/api/cook/menus/${menu.id}`, body()) : api.post<Menu>('/api/cook/menus', body())),
    [keys.menus, keys.today, keys.start],
    (saved) => (menu ? navigation.back() : navigation.replace({ name: 'menu', id: saved.id })),
    { done: 'menuSaved' },
  )
  const submit = () => {
    if (empty) setTried(true)
    else save.mutate(undefined)
  }
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const update = (dishId: number, change: Partial<Line>) => setLines((current) => ({ ...current, [dishId]: { ...current[dishId]!, ...change } }))
  const updateSet = (setId: number, change: Partial<Line>) => setSetRows((current) => ({ ...current, [setId]: { ...current[setId]!, ...change } }))

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        submit()
      }}
    >
      <Section>
        <Field label={t('date')} type="date" value={day} onChange={(event) => setDay(event.target.value)} required />
        <Field label={t('deadline')} type="time" value={deadline} onChange={(event) => setDeadline(event.target.value)} required />
        <TimeRange legend={t('deliveryTime')} from={from} to={to} onFrom={setFrom} onTo={setTo} fromName={t('deliveryFrom')} toName={t('deliveryTo')} />
      </Section>
      <Section title={t('sellMode')}>
        <Segmented<MenuSellMode> label={t('sellModeHint')} value={mode} onChange={setMode} options={sellModes.map((value) => ({ value, label: t(`mode_${value}`) }))} />
        <p className="text-sm text-tg-hint">{t(`modeHint_${mode}`)}</p>
      </Section>
      {sellsSets && (
        <Section title={t('menuSets')}>
          {sets.length === 0 && <p className="text-tg-hint">{t('setsNoCatalog')}</p>}
          <ul>
            {sets.map((set) => {
              const line = setRows[set.id]!
              const price = toNumber(line.price) ?? set.price
              return (
                <DishPick
                  key={set.id}
                  name={set.name}
                  photoUrl={set.photoUrl}
                  price={`${componentsText(set.items)} · ${t('sum', { sum: money(price) })}`}
                  checked={line.on}
                  onChange={(on) => updateSet(set.id, { on })}
                >
                  <FieldRow columns={2}>
                    <Field label={t('itemPrice')} inputMode="numeric" value={line.price} onChange={(event) => updateSet(set.id, { price: event.target.value })} />
                    <Field label={t('itemLimit')} inputMode="numeric" value={line.limit} placeholder={t('limitHint')} onChange={(event) => updateSet(set.id, { limit: event.target.value })} />
                  </FieldRow>
                  {set.separateSum > price && (
                    <p className="mt-1 text-[13px] text-tg-hint">{t('setOnMenuSaving', { sum: money(set.separateSum), saving: money(set.separateSum - price) })}</p>
                  )}
                </DishPick>
              )
            })}
          </ul>
          {mode === 'mixed' && <p className="text-sm text-tg-hint">{t('mixedSharedHint')}</p>}
        </Section>
      )}
      {sellsDishes && (
        <Section title={t('menuDishes')}>
          {dishes.length === 0 && <p className="text-tg-hint">{t('dishesEmpty')}</p>}
          <ul>
            {dishes.map((dish) => {
              const line = lines[dish.id]!
              return (
                <DishPick
                  key={dish.id}
                  name={dish.name}
                  photoUrl={dish.photoUrl}
                  price={t('sum', { sum: money(toNumber(line.price) ?? dish.price) })}
                  checked={line.on}
                  onChange={(on) => update(dish.id, { on })}
                >
                  <FieldRow columns={2}>
                    <Field label={t('itemPrice')} inputMode="numeric" value={line.price} onChange={(event) => update(dish.id, { price: event.target.value })} />
                    <Field label={t('itemLimit')} inputMode="numeric" value={line.limit} placeholder={t('limitHint')} onChange={(event) => update(dish.id, { limit: event.target.value })} />
                  </FieldRow>
                </DishPick>
              )
            })}
          </ul>
        </Section>
      )}
      {hidden.length > 0 && (
        <Section title={t('portionLimits')} labelled>
          <p className="mb-2 text-sm text-tg-hint">{t('portionLimitsHint')}</p>
          {hidden.map((dishId) => {
            const name = dishOf(dishId)?.name ?? ''
            return (
              <Field
                key={dishId}
                label={t('limitOf', { name })}
                inputMode="numeric"
                placeholder={t('limitHint')}
                value={hiddenLimit(dishId)}
                onChange={(event) => setHiddenLimits((current) => ({ ...current, [dishId]: event.target.value }))}
              />
            )
          })}
        </Section>
      )}
      {tried && empty && <Alert text={t('menuNoItems')} />}
      <ErrorText error={save.error} />
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
    </form>
  )
}

/**
 * A new menu (defaults from settings) or a draft's edit: date, deadline, delivery window, the sell mode (step 17), sets
 * and dishes with today's price and limit, and the set dishes' shared portion limits. A new menu with no active dish
 * shows the "Avval taom qo'shing" card instead of the form.
 */
export function MenuFormScreen({ id }: { id?: number }) {
  const catalog = useDishCatalog()
  const dishes = catalog.active
  const sets = useSets()
  const settings = useSettings()
  const menu = useMenu(id)

  const noDishes = id === undefined && catalog.none
  const ready = dishes.data && sets.data && settings.data && (id === undefined || menu.data)
  return (
    <Screen title={id === undefined ? t('newMenu') : t('editMenu')}>
      {noDishes && <NoDishesState allArchived={catalog.allArchived} />}
      {!ready && !noDishes && <Loading />}
      <ErrorText error={dishes.error ?? sets.error ?? settings.error ?? menu.error} />
      {ready && !noDishes && (
        <MenuForm
          dishes={dishes.data!}
          sets={sets.data!}
          menu={menu.data}
          defaults={{
            deadline: hhmm(settings.data!.defaultDeadline) || '11:00',
            from: hhmm(settings.data!.defaultDeliveryFrom),
            to: hhmm(settings.data!.defaultDeliveryTo),
          }}
        />
      )}
    </Screen>
  )
}
