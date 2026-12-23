import { useState } from 'react'
import type * as Api from '../../api/contract.generated.ts'
import type { Dish, DishSet, Group, Menu, MenuItem } from '../../api/types.ts'
import { date, money, tashkentInstant, time } from '../../format.ts'
import { listClass } from '../../ui/helpers.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { StatusPill } from '../../ui/display.tsx'
import { componentsText } from '../../ui/sets.ts'
import { Button, Check, Confirm, Empty, ErrorText, Field, InlineRow, LoadError, Loading, Screen, Section, Select } from '../../ui/ui.tsx'
import { numberProblem, textProblem } from '../../ui/checks.ts'
import { fieldRefusal } from '../../ui/fieldRefusal.ts'
import { useFormCheck } from '../../ui/formCheck.ts'
import { toNumber } from '../../ui/helpers.ts'
import { useNow } from '../../ui/useNow.ts'
import { limits } from '../limits.ts'
import { keys, lastError, useDishes, useGroups, useMenu, useSave, useSets } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const postable = (group: Group) => group.linked && (group.botStatus === 'member' || group.botStatus === 'administrator')

/** The refusals that say the menu is not what this screen shows any more: it is read again. */
const oldMenu = { staleOn: ['menu_already_published', 'not_open', 'menu_closed', 'limit_below_sold', 'dish_on_menu', 'set_on_menu', 'post_not_failed'] }

/** Publishing a draft: groups (copied ones pre-ticked), now or at a time on the menu's day. */
function PublishSection({ menu, preselected }: { menu: Menu; preselected?: number[] }) {
  const api = useApi()
  const groups = useGroups()
  const available = (groups.data ?? []).filter(postable)
  const [chosen, setChosen] = useState<number[] | null>(preselected ?? null)
  const selected = chosen ?? available.map((group) => group.id)
  const [later, setLater] = useState(false)
  const [at, setAt] = useState('08:00')
  const now = useNow()
  const publish = useSave(
    () =>
      api.post<Menu>(`/api/cook/menus/${menu.id}/publish`, {
        groupIds: available.map((group) => group.id).filter((id) => selected.includes(id)),
        publishAt: later ? tashkentInstant(menu.date, at) : null,
      } satisfies Api.PublishMenuRequest),
    [keys.menu(menu.id), keys.menus, keys.today, keys.start],
    undefined,
    oldMenu,
  )
  // The API publishes a menu whose time has passed at once, and a post in a group cannot be taken back.
  const passed = Date.parse(tashkentInstant(menu.date, at)) <= now
  const check = useFormCheck<HTMLDivElement>({ at: later ? (textProblem(at) ?? (passed ? t('publishAtPassed') : null)) : null })
  // Posts are made at the publish: without the groups it would go to nobody, so it waits for them.
  const loaded = groups.data !== undefined
  const submit = check.checked(() => publish.mutate(undefined))
  const native = useMainButton({ text: t('publish'), onClick: () => loaded && submit(), enabled: loaded, loading: publish.isPending })

  return (
    <Section title={t('groupsTitle')}>
      {groups.isPending && <Loading />}
      {!loaded && <ErrorText error={groups.error} onRetry={() => void groups.refetch()} />}
      {groups.data && available.length === 0 && <Empty text={t('noGroups')} />}
      {available.map((group) => (
        <Check
          key={group.id}
          label={group.title}
          checked={selected.includes(group.id)}
          onChange={(checked) => setChosen(checked ? [...selected, group.id] : selected.filter((id) => id !== group.id))}
        />
      ))}
      {available.length > 0 && !available.some((group) => selected.includes(group.id)) && <p className="mb-3 text-sm font-semibold text-warning">{t('noGroupChosen')}</p>}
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
      <div ref={check.form}>
        {later && <Field label={t('publishAt')} type="time" value={at} onChange={(event) => setAt(event.target.value)} error={check.problem('at')} />}
      </div>
      <ErrorText error={publish.error} />
      {!native && (
        <Button variant="primary" onClick={submit} disabled={!loaded} busy={publish.isPending}>
          {t('publish')}
        </Button>
      )}
    </Section>
  )
}

function ItemRow({ menu, item }: { menu: Menu; item: MenuItem }) {
  const api = useApi()
  const dishes = useDishes()
  const [limit, setLimit] = useState(item.portionLimit?.toString() ?? '')
  const patch = useSave((body: Api.MenuItemPatch) => api.patch(`/api/cook/menus/${menu.id}/items/${item.id}`, body), [keys.menu(menu.id), keys.today], undefined, {
    ...oldMenu,
    isDone: ({ soldOut, unlimited, portionLimit }) => item.soldOut === (soldOut ?? item.soldOut) && item.portionLimit === (unlimited ? null : (portionLimit ?? item.portionLimit)),
  })
  // "Aralash": a hidden pool row goes on sale alone; the API turns the same row listed, keeping its pool.
  const sellAlone = useSave(
    () => {
      const dish = (dishes.data ?? []).find((candidate) => candidate.id === item.dishId)
      return api.post(`/api/cook/menus/${menu.id}/items`, { dishId: item.dishId, price: dish?.price ?? item.price, portionLimit: item.portionLimit } satisfies Api.MenuItemRequest)
    },
    [keys.menu(menu.id), keys.today],
    undefined,
    oldMenu,
  )
  // A draft is changed in its form, a menu that takes no more orders not at all (`menu_closed`).
  const live = menu.status === 'scheduled' || menu.status === 'open'
  const check = useFormCheck<HTMLLIElement>({ limit: numberProblem(toNumber(limit), { min: 1, max: limits.portions }) }, patch.error)
  const refused = fieldRefusal(patch.error)
  const saveLimit = check.checked(() => patch.mutate(toNumber(limit) === null ? { unlimited: true } : { portionLimit: toNumber(limit) }))
  const hidden = item.kind === 'dish' && !item.listed
  const sold =
    item.portionLimit === null
      ? t(hidden ? 'hiddenRowNoLimit' : 'soldNoLimit', { sold: String(item.soldCount) })
      : t(hidden ? 'hiddenRowLine' : 'soldOf', { sold: String(item.soldCount), limit: String(item.portionLimit) })
  const reason =
    item.soldOutReason && item.soldOutReason !== 'set' && item.soldOutReason !== item.name ? t('soldOutBecause', { name: item.soldOutReason }) : null

  return (
    <li ref={check.form} aria-label={item.name}>
      <div className="grid min-w-0 flex-1 gap-1">
        <div className="flex flex-wrap items-baseline justify-between gap-x-3">
          <strong className="min-w-0">
            {item.name}
            {item.kind === 'set' && (
              <>
                {' '}
                <StatusPill tone="accent">{t('setPill')}</StatusPill>
              </>
            )}
            {item.archived && (
              <>
                {' '}
                <StatusPill tone="warning">{t('archived')}</StatusPill>
              </>
            )}
          </strong>
          {!hidden && <span className="font-semibold tabular-nums">{t('sum', { sum: money(item.price) })}</span>}
        </div>
        {item.kind === 'set' && <small className="text-[13px] text-tg-hint">{componentsText(item.components)}</small>}
        {!hidden && item.bonuses && item.bonuses.length > 0 && (
          <small className="text-[13px] font-semibold text-success">+ {item.bonuses.map((bonus) => bonus.name).join(', ')}</small>
        )}
        <small className="text-[13px]">{sold}</small>
        {item.remaining !== null && item.remaining !== undefined && item.remaining > 0 && item.kind === 'set' && (
          <small className="text-[13px]">{t('setRemaining', { count: String(item.remaining) })}</small>
        )}
        {reason && <small className="text-[13px] font-semibold text-warning">{reason}</small>}
        {live && (
          <>
            <InlineRow
              action={
                <Button onClick={saveLimit} busy={patch.isPending}>
                  {t('save')}
                </Button>
              }
            >
              <Field flush label={t('itemLimit')} placeholder={t('limitHint')} inputMode="numeric" value={limit} onChange={(event) => setLimit(event.target.value)} error={check.problem('limit') ?? refused('portionLimit')} />
            </InlineRow>
            <Check label={t('soldOutShort')} ariaLabel={t('soldOutLabel', { name: item.name })} checked={item.soldOut} onChange={(soldOut) => patch.mutate({ soldOut })} />
            {hidden && menu.sellMode === 'mixed' && (
              <Button onClick={() => sellAlone.mutate(undefined)} busy={sellAlone.isPending}>
                {t('sellAlone')}
              </Button>
            )}
          </>
        )}
        <ErrorText error={lastError(patch, sellAlone)} />
      </div>
    </li>
  )
}

function AddItem({ menu }: { menu: Menu }) {
  const api = useApi()
  const dishes = useDishes()
  const options = (dishes.data ?? []).filter((dish) => !menu.items.some((item) => item.kind === 'dish' && item.dishId === dish.id))
  const [dishId, setDishId] = useState('')
  // None once it is on the menu, also by a try whose answer was lost or from another phone.
  const dish = options.find((candidate) => candidate.id === Number(dishId))
  const add = useSave(
    (chosen: Dish) => api.post(`/api/cook/menus/${menu.id}/items`, { dishId: chosen.id, price: chosen.price, portionLimit: chosen.defaultLimit } satisfies Api.MenuItemRequest),
    [keys.menu(menu.id), keys.today],
    () => setDishId(''),
    { ...oldMenu, isDone: (chosen) => menu.items.some((item) => item.kind === 'dish' && item.dishId === chosen.id) },
  )

  if (!dishes.data) return <LoadError query={dishes} />
  if (options.length === 0) return null
  return (
    <>
      <InlineRow
        action={
          <Button onClick={() => dish && add.mutate(dish)} disabled={!dish} busy={add.isPending}>
            {t('addItemButton')}
          </Button>
        }
      >
        <Select
          flush
          label={t('addItemLabel')}
          value={dish ? dishId : ''}
          onChange={(event) => setDishId(event.target.value)}
          options={[{ value: '', label: '—' }, ...options.map((option) => ({ value: String(option.id), label: `${option.name} · ${money(option.price)}` }))]}
        />
      </InlineRow>
      <ErrorText error={add.error} />
    </>
  )
}

/** A set from the catalog onto a live "sets"/"Aralash" menu; the API adds hidden rows for new component dishes. */
function AddSet({ menu }: { menu: Menu }) {
  const api = useApi()
  const sets = useSets()
  const options = (sets.data ?? []).filter((set) => !set.archived && !set.hasArchivedDish && !menu.items.some((item) => item.setId === set.id))
  const [setId, setSetId] = useState('')
  const set = options.find((candidate) => candidate.id === Number(setId))
  const add = useSave(
    (chosen: DishSet) => api.post(`/api/cook/menus/${menu.id}/items`, { setId: chosen.id, price: chosen.price, portionLimit: chosen.defaultLimit } satisfies Api.MenuItemRequest),
    [keys.menu(menu.id), keys.today],
    () => setSetId(''),
    { ...oldMenu, isDone: (chosen) => menu.items.some((item) => item.setId === chosen.id) },
  )

  if (!sets.data) return <LoadError query={sets} />
  if (options.length === 0) return null
  return (
    <>
      <InlineRow
        action={
          <Button onClick={() => set && add.mutate(set)} disabled={!set} busy={add.isPending}>
            {t('addItemButton')}
          </Button>
        }
      >
        <Select
          flush
          label={t('addSet')}
          value={set ? setId : ''}
          onChange={(event) => setSetId(event.target.value)}
          options={[{ value: '', label: '—' }, ...options.map((option) => ({ value: String(option.id), label: `${option.name} · ${money(option.price)}` }))]}
        />
      </InlineRow>
      <ErrorText error={add.error} />
    </>
  )
}

/**
 * A published menu's groups that have no post yet: the cook ticks them and sends the menu there too (a group added since,
 * or left out at the publish). None ticked by default: a group without a post was usually left out on purpose.
 */
function MoreGroups({ menu }: { menu: Menu }) {
  const api = useApi()
  const groups = useGroups()
  const missing = (groups.data ?? []).filter((group) => postable(group) && !menu.posts.some((post) => post.groupId === group.id))
  const [chosen, setChosen] = useState<number[]>([])
  const groupIds = missing.map((group) => group.id).filter((id) => chosen.includes(id))
  const send = useSave((ids: number[]) => api.post<Menu>(`/api/cook/menus/${menu.id}/groups`, { groupIds: ids } satisfies Api.MenuGroupsRequest), [keys.menu(menu.id)], () => setChosen([]), {
    ...oldMenu,
    isDone: (ids) => ids.every((id) => menu.posts.some((post) => post.groupId === id)),
  })

  if (!groups.data) return <ErrorText error={groups.error} onRetry={() => void groups.refetch()} />
  if (missing.length === 0) return <ErrorText error={send.error} />
  return (
    <div className="mt-2">
      <p className="text-sm text-tg-hint">{t('moreGroups')}</p>
      {missing.map((group) => (
        <Check
          key={group.id}
          label={group.title}
          checked={chosen.includes(group.id)}
          onChange={(checked) => setChosen(checked ? [...chosen, group.id] : chosen.filter((id) => id !== group.id))}
        />
      ))}
      <ErrorText error={send.error} />
      <Button onClick={() => send.mutate(groupIds)} disabled={groupIds.length === 0} busy={send.isPending}>
        {t('postToGroups')}
      </Button>
    </div>
  )
}

function Posts({ menu }: { menu: Menu }) {
  const api = useApi()
  const retry = useSave((groupId: number) => api.post(`/api/cook/menus/${menu.id}/posts/${groupId}/retry`), [keys.menu(menu.id)], undefined, {
    ...oldMenu,
    isDone: (groupId) => menu.posts.some((post) => post.groupId === groupId && post.status !== 'failed'),
  })
  // Only a menu that is, or will be, taking orders goes to another group (the server says `menu_closed` otherwise).
  const takesGroups = menu.status === 'open' || menu.status === 'scheduled'
  if (menu.posts.length === 0 && !takesGroups) return null

  return (
    <Section title={t('postsTitle')}>
      {menu.posts.length > 0 && (
        <ul className={listClass}>
          {menu.posts.map((post) => (
            <li key={post.groupId}>
              <span>
                {post.title} · {t(`post_${post.status}`)}
                {post.reason && <small className="text-[13px]"> ({t(`postReason_${post.reason}`)})</small>}
              </span>
              {post.status === 'failed' && (
                <Button onClick={() => retry.mutate(post.groupId)} busy={retry.isPending}>
                  {t('retryPost')}
                </Button>
              )}
            </li>
          ))}
        </ul>
      )}
      <ErrorText error={retry.error} />
      {takesGroups && <MoreGroups menu={menu} />}
    </Section>
  )
}

/** "Qabul" on an open menu of any day (a later one too, not only today's on "Bugun"): +15 minutes or close it now. */
function AcceptanceSection({ menu }: { menu: Menu }) {
  const api = useApi()
  // The menus list shows the state and deadline too.
  const invalidates = [keys.today, keys.menus, keys.menu(menu.id), keys.summary(menu.id)]
  // Every call adds 15 minutes: done once the deadline is not the one the button was pressed at.
  const extend = useSave<string, unknown>(() => api.post(`/api/cook/menus/${menu.id}/extend-deadline`), invalidates, undefined, { ...oldMenu, isDone: (deadlineAt) => menu.deadlineAt !== deadlineAt })
  const closeNow = useSave(() => api.post(`/api/cook/menus/${menu.id}/close-now`), invalidates, undefined, oldMenu)
  return (
    <Section title={t('acceptanceTitle')} labelled>
      <div className="grid gap-2">
        <Button variant="soft" block onClick={() => extend.mutate(menu.deadlineAt)} busy={extend.isPending}>
          {t('extendDeadlineLong')}
        </Button>
        <Confirm label={t('closeNow')} confirmLabel={t('closeNowConfirm')} hint={t('closeNowHint')} onConfirm={() => closeNow.mutate(undefined)} busy={closeNow.isPending} />
      </div>
      <ErrorText error={lastError(extend, closeNow)} />
    </Section>
  )
}

/** One daily menu: before publishing — edit and publish; after — sold out, limits, extra dishes and sets, posts. Sets, dishes and the hidden portion rows (step 17) in their own sections. */
export function MenuScreen({ id, groupIds }: { id: number; groupIds?: number[] }) {
  const navigation = useNavigation()
  const menu = useMenu(id)

  if (menu.isPending) return <Loading />
  if (!menu.data) return <ErrorText error={menu.error} onRetry={() => void menu.refetch()} />

  const data = menu.data
  const draft = data.status === 'draft'
  const changeable = draft || data.status === 'scheduled' || data.status === 'open'
  const sets = data.items.filter((item) => item.kind === 'set')
  const listedDishes = data.items.filter((item) => item.kind === 'dish' && item.listed)
  const hiddenRows = data.items.filter((item) => item.kind === 'dish' && !item.listed)
  // A draft with no dish or set row (an old empty one, or its last item removed): a warning instead of empty sections.
  const empty = draft && sets.length === 0 && listedDishes.length === 0
  // The publish check counts only rows that can still be sold: archived ones stay listed with their mark, under the warning.
  const sellsNothing = draft && !sets.some((item) => !item.archived) && !listedDishes.some((item) => !item.archived)

  return (
    <Screen
      title={t('menuTitle', { date: date(data.date) })}
      actions={
        // A scheduled menu has no orders yet: what the cook needs there is the edit (its opening time stays).
        draft || data.status === 'scheduled' ? (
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
          {data.deliveryFrom && data.deliveryTo && ` · ${t('custDelivery', { from: time(data.deliveryFrom), to: time(data.deliveryTo) })}`}
        </p>
        {data.sellMode !== 'separate' && <p>{t('modeLine', { mode: t(`mode_${data.sellMode}`) })}</p>}
        {data.status === 'scheduled' && data.publishAt && <p>{t('scheduledFor', { time: time(data.publishAt) })}</p>}
      </Section>
      {data.status === 'open' && <AcceptanceSection menu={data} />}
      {data.sellMode !== 'separate' && !empty && (
        <Section title={t('menuSets')}>
          <ul className={listClass}>
            {sets.map((item) => (
              <ItemRow key={item.id} menu={data} item={item} />
            ))}
          </ul>
          {changeable && !draft && <AddSet menu={data} />}
        </Section>
      )}
      {data.sellMode !== 'sets' && !empty && (
        <Section title={t('menuDishes')}>
          <ul className={listClass}>
            {listedDishes.map((item) => (
              <ItemRow key={item.id} menu={data} item={item} />
            ))}
          </ul>
          {changeable && !draft && <AddItem menu={data} />}
        </Section>
      )}
      {hiddenRows.length > 0 && (
        <Section title={t('portionLimits')} labelled>
          <p className="mb-2 text-sm text-tg-hint">{data.sellMode === 'mixed' ? t('mixedSharedHint') : t('portionLimitsHint')}</p>
          <ul className={listClass}>
            {hiddenRows.map((item) => (
              <ItemRow key={item.id} menu={data} item={item} />
            ))}
          </ul>
        </Section>
      )}
      {sellsNothing && (
        <Section>
          <div role="alert" className="rounded-control bg-warning/15 px-4 py-3">
            <b className="block">{t('draftNoItemsTitle')}</b>
            <p className="mt-1 text-sm">{t(empty ? 'draftNoItemsHint' : 'draftArchivedItemsHint')}</p>
          </div>
        </Section>
      )}
      {draft && <PublishSection menu={data} preselected={groupIds} />}
      {!draft && <Posts menu={data} />}
    </Screen>
  )
}
