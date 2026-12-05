import { useState } from 'react'
import type { Dish, Menu, MenuInput } from '../../api/types.ts'
import { addDays, tashkentToday, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, Check, ErrorText, Field, Loading, Screen, Section } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useDishes, useMenu, useSave, useSettings } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

type Line = { on: boolean; price: string; limit: string }

const hhmm = (value: string | null | undefined) => (value ? value.slice(0, 5) : '')

function MenuForm({ dishes, menu, defaults }: { dishes: Dish[]; menu?: Menu; defaults: { deadline: string; from: string; to: string } }) {
  const api = useApi()
  const navigation = useNavigation()
  const [day, setDay] = useState(menu?.date ?? addDays(tashkentToday(), 1))
  const [deadline, setDeadline] = useState(menu ? time(menu.deadlineAt) : defaults.deadline)
  const [from, setFrom] = useState(menu?.deliveryFrom ? time(menu.deliveryFrom) : defaults.from)
  const [to, setTo] = useState(menu?.deliveryTo ? time(menu.deliveryTo) : defaults.to)
  const [lines, setLines] = useState<Record<number, Line>>(() =>
    Object.fromEntries(
      dishes.map((dish) => {
        const item = menu?.items.find((candidate) => candidate.dishId === dish.id)
        return [dish.id, {
          on: item !== undefined,
          price: String(item?.price ?? dish.price),
          limit: (item ? item.portionLimit : dish.defaultLimit)?.toString() ?? '',
        }]
      }),
    ),
  )

  const body = (): MenuInput => ({
    date: day,
    deadline,
    deliveryFrom: from || null,
    deliveryTo: to || null,
    items: dishes
      .filter((dish) => lines[dish.id]?.on)
      .map((dish) => ({ dishId: dish.id, price: toNumber(lines[dish.id]!.price) ?? 0, portionLimit: toNumber(lines[dish.id]!.limit) })),
  })

  const save = useSave(
    () => (menu ? api.put<Menu>(`/api/cook/menus/${menu.id}`, body()) : api.post<Menu>('/api/cook/menus', body())),
    [keys.menus, keys.today, keys.start],
    (saved) => (menu ? navigation.back() : navigation.replace({ name: 'menu', id: saved.id })),
  )
  const native = useMainButton({ text: t('save'), onClick: () => save.mutate(undefined), loading: save.isPending })
  const update = (dishId: number, change: Partial<Line>) => setLines((current) => ({ ...current, [dishId]: { ...current[dishId]!, ...change } }))

  return (
    <form
      onSubmit={(event) => {
        event.preventDefault()
        save.mutate(undefined)
      }}
    >
      <Section>
        <Field label={t('date')} type="date" value={day} onChange={(event) => setDay(event.target.value)} required />
        <Field label={t('deadline')} type="time" value={deadline} onChange={(event) => setDeadline(event.target.value)} required />
        <div className="grid grid-cols-2 gap-2">
          <Field label={t('deliveryFrom')} type="time" value={from} onChange={(event) => setFrom(event.target.value)} />
          <Field label={t('deliveryTo')} type="time" value={to} onChange={(event) => setTo(event.target.value)} />
        </div>
      </Section>
      <Section title={t('menuDishes')}>
        {dishes.map((dish) => (
          <fieldset key={dish.id} className="mb-3 rounded-card border border-tg-line p-3">
            <legend>{dish.name}</legend>
            <Check label={t('addToMenu')} checked={lines[dish.id]?.on ?? false} onChange={(on) => update(dish.id, { on })} />
            {lines[dish.id]?.on && (
              <div className="grid grid-cols-2 gap-2">
                <Field label={t('itemPrice')} inputMode="numeric" value={lines[dish.id]!.price} onChange={(event) => update(dish.id, { price: event.target.value })} />
                <Field label={t('itemLimit')} inputMode="numeric" value={lines[dish.id]!.limit} hint={t('limitHint')} onChange={(event) => update(dish.id, { limit: event.target.value })} />
              </div>
            )}
          </fieldset>
        ))}
      </Section>
      <ErrorText error={save.error} />
      {!native && (
        <Button variant="primary" type="submit" busy={save.isPending}>
          {t('save')}
        </Button>
      )}
    </form>
  )
}

/** A new menu (defaults from settings) or a draft's edit: date, deadline, delivery window, dishes with today's price and limit. */
export function MenuFormScreen({ id }: { id?: number }) {
  const dishes = useDishes()
  const settings = useSettings()
  const menu = useMenu(id)

  const ready = dishes.data && settings.data && (id === undefined || menu.data)
  return (
    <Screen title={id === undefined ? t('newMenu') : t('editMenu')}>
      {!ready && <Loading />}
      <ErrorText error={dishes.error ?? settings.error ?? menu.error} />
      {ready && (
        <MenuForm
          dishes={dishes.data!}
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
