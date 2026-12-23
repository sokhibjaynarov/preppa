import { useQueryClient } from '@tanstack/react-query'
import { useState } from 'react'
import { BonusChips } from '../../ui/bonus.tsx'
import type { ChipOption } from '../../ui/bonus.tsx'
import { sellModes } from '../../api/types.ts'
import type { Bonus, BonusDefaults, Dish, DishSet, Menu, MenuInput, MenuItem, MenuItemInput, MenuSellMode } from '../../api/types.ts'
import { addDays, money, tashkentToday, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { DishPick } from '../../ui/DishPick.tsx'
import { componentsText } from '../../ui/sets.ts'
import { Alert, SaveBar, Button, ErrorText, Field, FieldProblem, FieldRow, LoadError, Loading, Screen, Section, Segmented, TimeRange } from '../../ui/ui.tsx'
import { numberProblem, textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { toNumber, readFailed } from '../../ui/helpers.ts'
import { limits } from '../limits.ts'
import { keys, useBonusDefaults, useBonuses, useMenu, useSave, useSets, useSettings } from '../queries.ts'
import { useDishCatalog } from '../dishCatalog.ts'
import { NoDishesState } from '../NoDishesState.tsx'
import { useApi, useNavigation } from '../routes.ts'

type Line = { on: boolean; price: string; limit: string }

/** A row nobody has typed in yet: what the menu has, else not ticked, with the catalog's price and limit. */
const untouched = (catalog: { price: number; defaultLimit: number | null }, item: MenuItem | undefined): Line => ({
  on: item !== undefined,
  price: String(item?.price ?? catalog.price),
  limit: (item ? item.portionLimit : catalog.defaultLimit)?.toString() ?? '',
})

const hhmm = (value: string | null | undefined) => (value ? value.slice(0, 5) : '')

/** At most this many bonuses on one menu row (the API's limit too). */
const MAX_BONUSES = 5

/** A row's bonus key: 'd12' (a dish) or 's3' (a set). */
type RowKey = `d${number}` | `s${number}`

/**
 * Cook bonuses on one ticked row: chips from the catalog (plus an archived bonus the draft still has, marked "Arxivda",
 * which publishing drops), at most 5.
 */
function RowBonuses({ name, kind, options, value, onChange }: { name: string; kind: 'dish' | 'set'; options: ChipOption[]; value: number[]; onChange: (value: number[]) => void }) {
  const archived = options.some((option) => option.archived && value.includes(option.id))
  return (
    <div className="mt-3">
      <p className="mb-1.5 text-[13px] font-semibold text-tg-hint">{t(kind === 'set' ? 'menuBonusSet' : 'menuBonusDish')}</p>
      <BonusChips label={t('menuBonusesOf', { name })} options={options} value={value} onChange={onChange} max={MAX_BONUSES} />
      {value.length === 0 && <p className="mt-1 text-[13px] text-tg-hint">{t('menuBonusNone')}</p>}
      {value.length >= MAX_BONUSES && <p className="mt-1 text-[13px] text-tg-hint">{t('bonusMax')}</p>}
      {archived && <p className="mt-1 text-[13px] text-warning">{t('bonusArchivedWarn')}</p>}
    </div>
  )
}

/** "Hammasiga qo'llash": one choice of bonuses put on every ticked row at once. */
function ApplyAll({ count, options, onApply }: { count: number; options: ChipOption[]; onApply: (value: number[]) => void }) {
  const [open, setOpen] = useState(false)
  const [value, setValue] = useState<number[]>([])
  return (
    <div className="mb-3 rounded-card bg-tg-section p-3">
      <div className="flex items-center justify-between gap-2">
        <div className="min-w-0">
          <p className="font-semibold">{t('sectionBonuses')}</p>
          <p className="text-[13px] text-tg-hint">{t('applyAllHint')}</p>
        </div>
        <Button onClick={() => setOpen(!open)}>{t('applyAll')}</Button>
      </div>
      {open && (
        <div className="mt-3 border-t border-tg-line pt-3">
          <p className="mb-1.5 text-[13px] font-semibold text-tg-hint">{t('applyAllFor', { count: String(count) })}</p>
          <BonusChips label={t('applyAll')} options={options} value={value} onChange={setValue} max={MAX_BONUSES} />
          {value.length >= MAX_BONUSES && <p className="mt-1 text-[13px] text-tg-hint">{t('bonusMax')}</p>}
          <div className="mt-3 flex gap-2">
            <Button
              variant="primary"
              onClick={() => {
                onApply(value)
                setOpen(false)
              }}
            >
              {t(value.length === 0 ? 'applyAllClear' : 'applyAllCount', { count: String(count) })}
            </Button>
            <Button onClick={() => setOpen(false)}>{t('cancel')}</Button>
          </div>
        </div>
      )}
    </div>
  )
}

/** The price a row would be saved with, or null when it would not be saved: never the catalog price in its place. */
function shownPrice(typed: string, min: number): number | null {
  const value = toNumber(typed)
  return value !== null && Number.isInteger(value) && value >= min ? value : null
}

const priceText = (price: number | null) => (price === null ? t('priceMissing') : t('sum', { sum: money(price) }))

/** The dishes of the ticked sets, once each, in set then composition order. */
function setDishIds(sets: DishSet[], isOn: (set: DishSet) => boolean): number[] {
  const ids: number[] = []
  for (const set of sets.filter(isOn)) {
    for (const item of set.items) if (!ids.includes(item.dishId)) ids.push(item.dishId)
  }
  return ids
}

function MenuForm({
  dishes,
  sets: catalog,
  menu,
  defaults,
  bonuses,
}: {
  dishes: Dish[]
  sets: DishSet[]
  menu?: Menu
  defaults: { deadline: string; from: string; to: string }
  bonuses: Bonus[]
}) {
  const api = useApi()
  const navigation = useNavigation()
  const client = useQueryClient()
  const [day, setDay] = useState(menu?.date ?? addDays(tashkentToday(), 1))
  const [deadline, setDeadline] = useState(menu ? time(menu.deadlineAt) : defaults.deadline)
  const [from, setFrom] = useState(menu?.deliveryFrom ? time(menu.deliveryFrom) : defaults.from)
  const [to, setTo] = useState(menu?.deliveryTo ? time(menu.deliveryTo) : defaults.to)
  const [mode, setMode] = useState<MenuSellMode>(menu?.sellMode ?? 'separate')
  // The rows as they were when the form opened, and what was typed since. The catalog is read again while the form is
  // open (another device, an admin): a dish or set that came later starts as untouched.
  const newLine = (dish: Dish) =>
    untouched(dish, menu?.items.find((item) => item.kind === 'dish' && item.listed && item.dishId === dish.id))
  const [lines, setLines] = useState<Record<number, Line>>(() => Object.fromEntries(dishes.map((dish) => [dish.id, newLine(dish)])))
  const lineOf = (dish: Dish) => lines[dish.id] ?? newLine(dish)
  // A set with an archived dish cannot go on a menu (the API refuses it); one already on this draft stays visible.
  const sets = catalog.filter((set) => !set.hasArchivedDish || menu?.items.some((item) => item.setId === set.id))
  const newRow = (set: DishSet) => untouched(set, menu?.items.find((item) => item.kind === 'set' && item.setId === set.id))
  const [setRows, setSetRows] = useState<Record<number, Line>>(() => Object.fromEntries(sets.map((set) => [set.id, newRow(set)])))
  const rowOf = (set: DishSet) => setRows[set.id] ?? newRow(set)
  // A hidden portion row's limit (step 17): only a limit, no price; empty means no limit.
  const [hiddenLimits, setHiddenLimits] = useState<Record<number, string>>(() =>
    Object.fromEntries(
      (menu?.items ?? []).filter((item) => item.kind === 'dish' && !item.listed).map((item) => [item.dishId!, item.portionLimit?.toString() ?? '']),
    ),
  )

  // Cook bonuses: a row's own choice once set (a draft's saved rows start with theirs), else the last menu's for it.
  const [chosen, setChosen] = useState<Partial<Record<RowKey, number[]>>>(() =>
    Object.fromEntries(
      (menu?.items ?? [])
        .filter((item) => item.listed)
        .map((item) => [item.kind === 'set' ? `s${item.setId}` : `d${item.dishId}`, (item.bonuses ?? []).map((bonus) => bonus.id)]),
    ),
  )
  const offersBonuses = bonuses.length > 0
  const bonusDefaults = useBonusDefaults(day, offersBonuses)
  const lastChoice = bonusDefaults.data
  const fallback = (key: RowKey, last: BonusDefaults | undefined) =>
    (key.startsWith('s') ? last?.sets[key.slice(1)] : last?.dishes[key.slice(1)]) ?? []
  const bonusOf = (key: RowKey) => chosen[key] ?? fallback(key, lastChoice)
  const setBonuses = (key: RowKey, value: number[]) => setChosen((current) => ({ ...current, [key]: value }))
  // An archived bonus still on a draft row shows as its own chip ("Arxivda") until it is taken off or the menu published.
  const archivedNames = new Map((menu?.items ?? []).flatMap((item) => item.bonuses ?? []).filter((bonus) => bonus.archived).map((bonus) => [bonus.id, bonus.name]))
  const optionsFor = (key: RowKey): ChipOption[] => [
    ...bonuses.map((bonus) => ({ id: bonus.id, name: bonus.name })),
    ...bonusOf(key)
      .filter((id) => !bonuses.some((bonus) => bonus.id === id))
      .map((id) => ({ id, name: archivedNames.get(id) ?? String(id), archived: true })),
  ]

  const sellsSets = mode !== 'separate'
  const sellsDishes = mode !== 'sets'
  const tickedLine = (dishId: number) => {
    const dish = dishes.find((candidate) => candidate.id === dishId)
    return dish && lineOf(dish).on ? lineOf(dish) : undefined
  }
  const listed = (dishId: number) => sellsDishes && tickedLine(dishId) !== undefined
  // A hidden row's limit: its own once typed, else the limit the dish had while ticked to sell alone (so "Aralash" →
  // "Faqat set" keeps it), else none.
  const hiddenLimit = (dishId: number) => hiddenLimits[dishId] ?? tickedLine(dishId)?.limit ?? ''
  const hidden = sellsSets ? setDishIds(sets, (set) => rowOf(set).on).filter((dishId) => !listed(dishId)) : []
  const dishOf = (dishId: number) =>
    dishes.find((dish) => dish.id === dishId) ?? sets.flatMap((set) => set.items).find((item) => item.dishId === dishId)

  // No catalog, or the last choice failed to load: an untouched row sends no bonusIds and the API fills it from the
  // last menu itself (never an empty list that would wipe that choice).
  const withBonuses = (key: RowKey): Pick<MenuItemInput, 'bonusIds'> => ((offersBonuses && bonusDefaults.isSuccess) || chosen[key] !== undefined ? { bonusIds: bonusOf(key) } : {})
  const ticked: { key: RowKey; line: Line; min: number }[] = [
    ...(sellsSets ? sets.map((set) => ({ key: `s${set.id}` as RowKey, line: rowOf(set), min: 1 })) : []),
    ...(sellsDishes ? dishes.map((dish) => ({ key: `d${dish.id}` as RowKey, line: lineOf(dish), min: 0 })) : []),
  ].filter((row) => row.line.on)

  const body = (): MenuInput => {
    const items: MenuItemInput[] = []
    if (sellsSets) {
      for (const set of sets.filter((candidate) => rowOf(candidate).on)) {
        const { price, limit } = rowOf(set)
        items.push({ setId: set.id, price: toNumber(price) ?? 0, portionLimit: toNumber(limit), ...withBonuses(`s${set.id}`) })
      }
    }
    if (sellsDishes) {
      for (const dish of dishes.filter((candidate) => lineOf(candidate).on)) {
        const { price, limit } = lineOf(dish)
        items.push({ dishId: dish.id, price: toNumber(price) ?? 0, portionLimit: toNumber(limit), ...withBonuses(`d${dish.id}`) })
      }
    }
    for (const dishId of hidden) {
      const dish = dishOf(dishId)
      items.push({ dishId, price: dish?.price ?? 0, portionLimit: toNumber(hiddenLimit(dishId)), listed: false })
    }
    return { date: day, deadline, deliveryFrom: from || null, deliveryTo: to || null, sellMode: mode, items }
  }

  // A menu must sell a dish or a set (the API answers 400 no_items): nothing ticked sends nothing and says so.
  const empty = !body().items.some((item) => item.listed !== false)
  const save = useSave(
    () => (menu ? api.put<Menu>(`/api/cook/menus/${menu.id}`, body()) : api.post<Menu>('/api/cook/menus', body())),
    [keys.menus, keys.today, keys.start],
    (saved) => {
      // The menu's screen and its next edit read it by its own key, which no list refresh touches.
      client.setQueryData(keys.menu(saved.id), saved)
      if (menu) navigation.back()
      else navigation.replace({ name: 'menu', id: saved.id })
    },
    { done: 'menuSaved' },
  )
  // Every ticked row has a price (a set's at least 1); a limit is empty (no limit) or 1 and more.
  const problems: Record<string, string | null> = {
    day: textProblem(day),
    deadline: textProblem(deadline),
    delivery: from && to && from > to ? t('deliveryOrder') : null,
    empty: empty ? t('menuNoItems') : null,
  }
  const priceProblem = (price: string, min: number) => numberProblem(toNumber(price), { min, max: limits.price, required: t('priceRequired') })
  const limitProblem = (limit: string) => numberProblem(toNumber(limit), { min: 1, max: limits.portions })
  for (const { key, line, min } of ticked) {
    problems[`price:${key}`] = priceProblem(line.price, min)
    problems[`limit:${key}`] = limitProblem(line.limit)
  }
  for (const dishId of hidden) problems[`limit:h${dishId}`] = limitProblem(hiddenLimit(dishId))
  const check = useFormCheck(problems, save.error)
  const refused = fieldRefusal(save.error)
  // A refused row is not named by the server: the message stands by the save button, in the row's words.
  const rowRefusal =
    refused('items') ?? refused('items.price') ?? refused('items.portionLimit') ?? refused('items.dishId') ?? refused('items.setId') ?? refused('items.bonusIds')
  const submit = check.checked(() => save.mutate(undefined))
  const native = useMainButton({ text: t('save'), onClick: submit, loading: save.isPending })
  const update = (dish: Dish, change: Partial<Line>) => setLines((current) => ({ ...current, [dish.id]: { ...(current[dish.id] ?? newLine(dish)), ...change } }))
  const updateSet = (set: DishSet, change: Partial<Line>) => setSetRows((current) => ({ ...current, [set.id]: { ...(current[set.id] ?? newRow(set)), ...change } }))

  return (
    <form
      ref={check.form}
      noValidate
      onSubmit={(event) => {
        event.preventDefault()
        submit()
      }}
    >
      <Section>
        {/* A scheduled menu keeps its opening time, which the deadline must stay after. */}
        {menu?.status === 'scheduled' && menu.publishAt && <p className="text-sm">{t('scheduledFor', { time: time(menu.publishAt) })}</p>}
        <Field label={t('date')} type="date" value={day} onChange={(event) => setDay(event.target.value)} required error={check.problem('day') ?? refused('date')} />
        <Field label={t('deadline')} type="time" value={deadline} onChange={(event) => setDeadline(event.target.value)} required error={check.problem('deadline')} />
        <TimeRange legend={t('deliveryTime')} from={from} to={to} onFrom={setFrom} onTo={setTo} fromName={t('deliveryFrom')} toName={t('deliveryTo')} />
        <FieldProblem text={check.problem('delivery') ?? refused('deliveryFrom')} />
      </Section>
      <Section title={t('sellMode')}>
        <Segmented<MenuSellMode> label={t('sellModeHint')} value={mode} onChange={setMode} options={sellModes.map((value) => ({ value, label: t(`mode_${value}`) }))} />
        <p className="text-sm text-tg-hint">{t(`modeHint_${mode}`)}</p>
      </Section>
      {offersBonuses && ticked.length > 0 && (
        <ApplyAll
          count={ticked.length}
          options={bonuses.map((bonus) => ({ id: bonus.id, name: bonus.name }))}
          onApply={(value) => setChosen((current) => ({ ...current, ...Object.fromEntries(ticked.map(({ key }) => [key, value])) }))}
        />
      )}
      {sellsSets && (
        <Section title={t('menuSets')}>
          {sets.length === 0 && <p className="text-tg-hint">{t('setsNoCatalog')}</p>}
          <ul>
            {sets.map((set) => {
              const line = rowOf(set)
              const price = shownPrice(line.price, 1)
              return (
                <DishPick
                  key={set.id}
                  name={set.name}
                  photoUrl={set.photoUrl}
                  price={`${componentsText(set.items)} · ${priceText(price)}`}
                  checked={line.on}
                  onChange={(on) => updateSet(set, { on })}
                >
                  <FieldRow columns={2}>
                    <Field label={t('itemPrice')} inputMode="numeric" value={line.price} onChange={(event) => updateSet(set, { price: event.target.value })} error={check.problem(`price:s${set.id}`)} />
                    <Field label={t('itemLimit')} inputMode="numeric" value={line.limit} placeholder={t('limitHint')} onChange={(event) => updateSet(set, { limit: event.target.value })} error={check.problem(`limit:s${set.id}`)} />
                  </FieldRow>
                  {price !== null && set.separateSum > price && (
                    <p className="mt-1 text-[13px]">{t('setOnMenuSaving', { sum: money(set.separateSum), saving: money(set.separateSum - price) })}</p>
                  )}
                  {(offersBonuses || bonusOf(`s${set.id}`).length > 0) && (
                    <RowBonuses name={set.name} kind="set" options={optionsFor(`s${set.id}`)} value={bonusOf(`s${set.id}`)} onChange={(value) => setBonuses(`s${set.id}`, value)} />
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
              const line = lineOf(dish)
              return (
                <DishPick
                  key={dish.id}
                  name={dish.name}
                  photoUrl={dish.photoUrl}
                  price={priceText(shownPrice(line.price, 0))}
                  checked={line.on}
                  onChange={(on) => update(dish, { on })}
                >
                  <FieldRow columns={2}>
                    <Field label={t('itemPrice')} inputMode="numeric" value={line.price} onChange={(event) => update(dish, { price: event.target.value })} error={check.problem(`price:d${dish.id}`)} />
                    <Field label={t('itemLimit')} inputMode="numeric" value={line.limit} placeholder={t('limitHint')} onChange={(event) => update(dish, { limit: event.target.value })} error={check.problem(`limit:d${dish.id}`)} />
                  </FieldRow>
                  {(offersBonuses || bonusOf(`d${dish.id}`).length > 0) && (
                    <RowBonuses name={dish.name} kind="dish" options={optionsFor(`d${dish.id}`)} value={bonusOf(`d${dish.id}`)} onChange={(value) => setBonuses(`d${dish.id}`, value)} />
                  )}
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
                error={check.problem(`limit:h${dishId}`)}
              />
            )
          })}
        </Section>
      )}
      {check.problem('empty') && (
        <div data-problem tabIndex={-1}>
          <Alert text={t('menuNoItems')} />
        </div>
      )}
      <FieldProblem text={rowRefusal} />
      <ErrorText error={save.error} />
      {!native && <SaveBar busy={save.isPending}>{t('save')}</SaveBar>}
    </form>
  )
}

/**
 * A new menu (defaults from settings) or the edit of a draft or scheduled one: date, deadline, delivery window, the sell mode (step 17), sets
 * and dishes with today's price and limit, and the set dishes' shared portion limits. A new menu with no active dish
 * shows the "Avval taom qo'shing" card instead of the form.
 */
export function MenuFormScreen({ id }: { id?: number }) {
  const catalog = useDishCatalog()
  const dishes = catalog.active
  const sets = useSets()
  const settings = useSettings()
  const menu = useMenu(id)
  const bonuses = useBonuses(false, true, true)

  const noDishes = id === undefined && catalog.none
  const ready = dishes.data && sets.data && settings.data && bonuses.data && (id === undefined || menu.data)
  const reads = [dishes, sets, settings, bonuses, menu]
  return (
    <Screen title={id === undefined ? t('newMenu') : t('editMenu')}>
      {noDishes && <NoDishesState allArchived={catalog.allArchived} />}
      {!ready && !noDishes && !reads.some(readFailed) && <Loading />}
      <LoadError query={reads} />
      {ready && !noDishes && (
        <MenuForm
          dishes={dishes.data!}
          sets={sets.data!}
          menu={menu.data}
          bonuses={bonuses.data!}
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
