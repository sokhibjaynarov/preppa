import { useState } from 'react'
import type { Group, Menu, MenuItem } from '../../api/types.ts'
import { date, money, tashkentInstant, time } from '../../format.ts'
import { listClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { Button, Check, Empty, ErrorText, Field, InlineRow, Loading, Screen, Section, Select } from '../../ui/ui.tsx'
import { toNumber } from '../../ui/helpers.ts'
import { keys, useDishes, useGroups, useMenu, useSave } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const postable = (group: Group) => group.linked && (group.botStatus === 'member' || group.botStatus === 'administrator')

/** Publishing a draft: groups (copied ones pre-ticked), now or at a time on the menu's day. */
function PublishSection({ menu, preselected }: { menu: Menu; preselected?: number[] }) {
  const api = useApi()
  const groups = useGroups()
  const available = (groups.data ?? []).filter(postable)
  const [chosen, setChosen] = useState<number[] | null>(preselected ?? null)
  const selected = chosen ?? available.map((group) => group.id)
  const [later, setLater] = useState(false)
  const [at, setAt] = useState('08:00')
  const publish = useSave(
    () =>
      api.post<Menu>(`/api/cook/menus/${menu.id}/publish`, {
        groupIds: available.map((group) => group.id).filter((id) => selected.includes(id)),
        publishAt: later ? tashkentInstant(menu.date, at) : null,
      }),
    [keys.menu(menu.id), keys.menus, keys.today, keys.start],
  )
  const native = useMainButton({ text: t('publish'), onClick: () => publish.mutate(undefined), loading: publish.isPending })

  return (
    <Section title={t('groupsTitle')}>
      {groups.isPending && <Loading />}
      {groups.data && available.length === 0 && <Empty text={t('noGroups')} />}
      {available.map((group) => (
        <Check
          key={group.id}
          label={group.title}
          checked={selected.includes(group.id)}
          onChange={(checked) => setChosen(checked ? [...selected, group.id] : selected.filter((id) => id !== group.id))}
        />
      ))}
      <fieldset className="mb-3 grid gap-1">
        <legend className="mb-1 text-sm text-tg-hint">{t('publish')}</legend>
        <label className="flex min-h-11 items-center gap-3">
          <input type="radio" className="size-5 shrink-0 accent-tg-button" name="when" checked={!later} onChange={() => setLater(false)} />
          <span>{t('publishNow')}</span>
        </label>
        <label className="flex min-h-11 items-center gap-3">
          <input type="radio" className="size-5 shrink-0 accent-tg-button" name="when" checked={later} onChange={() => setLater(true)} />
          <span>{t('publishLater')}</span>
        </label>
      </fieldset>
      {later && <Field label={t('publishAt')} type="time" value={at} onChange={(event) => setAt(event.target.value)} />}
      <ErrorText error={publish.error} />
      {!native && (
        <Button variant="primary" onClick={() => publish.mutate(undefined)} busy={publish.isPending}>
          {t('publish')}
        </Button>
      )}
    </Section>
  )
}

function ItemRow({ menu, item }: { menu: Menu; item: MenuItem }) {
  const api = useApi()
  const [limit, setLimit] = useState(item.portionLimit?.toString() ?? '')
  const patch = useSave((body: Record<string, unknown>) => api.patch(`/api/cook/menus/${menu.id}/items/${item.id}`, body), [keys.menu(menu.id), keys.today])
  const live = menu.status !== 'draft'

  return (
    <li>
      <div className="grid min-w-0 flex-1 gap-1">
        <div className="flex flex-wrap items-baseline justify-between gap-x-3">
          <strong className="min-w-0 break-words">{item.name}</strong>
          <span className="font-semibold tabular-nums">{t('sum', { sum: money(item.price) })}</span>
        </div>
        <small className="text-[13px] text-tg-hint">
          {item.portionLimit === null
            ? t('soldNoLimit', { sold: String(item.soldCount) })
            : t('soldOf', { sold: String(item.soldCount), limit: String(item.portionLimit) })}
        </small>
        {live && (
          <>
            <InlineRow
              action={
                <Button
                  onClick={() => patch.mutate(toNumber(limit) === null ? { unlimited: true } : { portionLimit: toNumber(limit) })}
                  busy={patch.isPending}
                >
                  {t('save')}
                </Button>
              }
            >
              <Field flush label={t('itemLimit')} placeholder={t('limitHint')} inputMode="numeric" value={limit} onChange={(event) => setLimit(event.target.value)} />
            </InlineRow>
            <Check label={t('soldOutShort')} ariaLabel={t('soldOutLabel', { name: item.name })} checked={item.soldOut} onChange={(soldOut) => patch.mutate({ soldOut })} />
          </>
        )}
        <ErrorText error={patch.error} />
      </div>
    </li>
  )
}

function AddItem({ menu }: { menu: Menu }) {
  const api = useApi()
  const dishes = useDishes()
  const options = (dishes.data ?? []).filter((dish) => !menu.items.some((item) => item.dishId === dish.id))
  const [dishId, setDishId] = useState('')
  const add = useSave(
    () => {
      const dish = options.find((candidate) => candidate.id === Number(dishId))!
      return api.post(`/api/cook/menus/${menu.id}/items`, { dishId: dish.id, price: dish.price, portionLimit: dish.defaultLimit })
    },
    [keys.menu(menu.id), keys.today],
    () => setDishId(''),
  )

  if (options.length === 0) return null
  return (
    <>
      <InlineRow
        action={
          <Button onClick={() => add.mutate(undefined)} disabled={!dishId} busy={add.isPending}>
            {t('addItemButton')}
          </Button>
        }
      >
        <Select
          flush
          label={t('addItemLabel')}
          value={dishId}
          onChange={(event) => setDishId(event.target.value)}
          options={[{ value: '', label: '—' }, ...options.map((dish) => ({ value: String(dish.id), label: `${dish.name} · ${money(dish.price)}` }))]}
        />
      </InlineRow>
      <ErrorText error={add.error} />
    </>
  )
}

function Posts({ menu }: { menu: Menu }) {
  const api = useApi()
  const retry = useSave((groupId: number) => api.post(`/api/cook/menus/${menu.id}/posts/${groupId}/retry`), [keys.menu(menu.id)])
  if (menu.posts.length === 0) return null

  return (
    <Section title={t('postsTitle')}>
      <ul className={listClass}>
        {menu.posts.map((post) => (
          <li key={post.groupId}>
            <span>
              {post.title} · {t(`post_${post.status}`)}
              {post.error && <small className="text-[13px] text-tg-hint"> ({post.error})</small>}
            </span>
            {post.status === 'failed' && (
              <Button onClick={() => retry.mutate(post.groupId)} busy={retry.isPending}>
                {t('retryPost')}
              </Button>
            )}
          </li>
        ))}
      </ul>
      <ErrorText error={retry.error} />
    </Section>
  )
}

/** One daily menu: before publishing — edit and publish; after — sold out, limits, extra dishes, posts. */
export function MenuScreen({ id, groupIds }: { id: number; groupIds?: number[] }) {
  const navigation = useNavigation()
  const menu = useMenu(id)

  if (menu.isPending) return <Loading />
  if (!menu.data) return <ErrorText error={menu.error} onRetry={() => void menu.refetch()} />

  const data = menu.data
  const draft = data.status === 'draft'
  const changeable = draft || data.status === 'scheduled' || data.status === 'open'

  return (
    <Screen
      title={t('menuTitle', { date: date(data.date) })}
      actions={
        draft ? (
          <Button onClick={() => navigation.push({ name: 'menu-edit', id: data.id })}>{t('editMenu')}</Button>
        ) : (
          <Button onClick={() => navigation.push({ name: 'orders', menuId: data.id })}>{t('menuOrders')}</Button>
        )
      }
    >
      <Section>
        <p>{t(`status_${data.status}`)}</p>
        <p>
          {t('deadline')}: {time(data.deadlineAt)}
          {data.deliveryFrom && data.deliveryTo && ` · ${t('deliveryFrom')}: ${time(data.deliveryFrom)}–${time(data.deliveryTo)}`}
        </p>
        {data.status === 'scheduled' && data.publishAt && <p>{t('scheduledFor', { time: time(data.publishAt) })}</p>}
      </Section>
      <Section title={t('menuDishes')}>
        <ul className={listClass}>
          {data.items.map((item) => (
            <ItemRow key={item.id} menu={data} item={item} />
          ))}
        </ul>
        {changeable && !draft && <AddItem menu={data} />}
      </Section>
      {draft && <PublishSection menu={data} preselected={groupIds} />}
      {!draft && <Posts menu={data} />}
    </Screen>
  )
}
