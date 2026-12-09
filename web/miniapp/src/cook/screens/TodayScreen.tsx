import { useId } from 'react'
import type { BonusProgress, Today, UpcomingMenu } from '../../api/types.ts'
import { addDays, countdown, date, money, time } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { Hero, Progress, Stat, StatusPill, Tile, TileGrid } from '../../ui/display.tsx'
import { Button, Confirm, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { StartCard } from '../StartCard.tsx'
import { useNow } from '../../ui/useNow.ts'
import { keys, useSave, useStart, useToday } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'
import { menuTone } from './orderTones.ts'

function bonusText(bonus: BonusProgress): string {
  const values = { left: String(bonus.remaining), gift: bonus.giftText ?? '', percent: String(bonus.discountPercent ?? '') }
  const key: MessageKey =
    bonus.type === 'free_delivery'
      ? bonus.reached ? 'bonusFreeDone' : 'bonusFreeLeft'
      : bonus.type === 'gift'
        ? bonus.reached ? 'bonusGiftDone' : 'bonusGiftLeft'
        : bonus.reached ? 'bonusDiscountDone' : 'bonusDiscountLeft'
  return t(key, values)
}

function MenuToday({ today }: { today: Today }) {
  const api = useApi()
  const navigation = useNavigation()
  const now = useNow()
  const menu = today.menu!
  const left = countdown(menu.deadlineAt, now)
  const closeNow = useSave(() => api.post(`/api/cook/menus/${menu.id}/close-now`), [keys.today, keys.menu(menu.id), keys.summary(menu.id)])
  const extend = useSave(() => api.post(`/api/cook/menus/${menu.id}/extend-deadline`), [keys.today, keys.menu(menu.id)])

  const open = menu.status === 'open' && left !== null
  return (
    <>
      <Hero
        badge={<StatusPill tone="inverse">{open ? '● ' : ''}{t(`status_${menu.status}`)}</StatusPill>}
        label={left ? t('deadlineLeftLabel') : undefined}
        value={left ?? t('acceptClosed')}
      >
        <Stat value={today.orders} label={t('statOrders')} />
        <Stat value={money(today.total)} label={t('statTotal')} />
      </Hero>
      {open && (
        <div className="mb-5 grid gap-2">
          <Button variant="soft" block onClick={() => extend.mutate(undefined)} busy={extend.isPending}>
            {t('extendDeadline')}
          </Button>
          <ErrorText error={extend.error} />
          <Confirm label={t('closeNow')} confirmLabel={t('closeNowConfirm')} hint={t('closeNowHint')} onConfirm={() => closeNow.mutate(undefined)} busy={closeNow.isPending} />
          <ErrorText error={closeNow.error} />
        </div>
      )}
      {menu.status === 'closed' && (
        <div className="mb-3 grid gap-2">
          <Button variant="primary" block onClick={() => navigation.push({ name: 'courier', menuId: menu.id })}>{t('courierOpen')}</Button>
        </div>
      )}
      <TileGrid>
        <Tile icon="calendar" label={t('tabMenus')} onClick={() => navigation.push({ name: 'menu', id: menu.id })} />
        <Tile icon="receipt" label={t('tabOrders')} onClick={() => navigation.tab('orders')} />
        {menu.status !== 'draft' && menu.status !== 'scheduled' && (
          <Tile icon="edit" label={t('summaryTitle')} onClick={() => navigation.push({ name: 'summary', menuId: menu.id })} />
        )}
      </TileGrid>
      {today.personalOrders > 0 && <p className="mb-3 text-sm font-semibold">{t('todayPersonalOrders', { count: String(today.personalOrders) })}</p>}
      {today.addresses.length > 0 && (
        <>
          <h2 className="mb-2 text-lg font-extrabold">{t('addressesTitle')}</h2>
          <ul className="grid gap-2">
            {today.addresses.map((address) => (
              <li key={address.addressId} className="grid gap-2 rounded-card border border-tg-line p-3.5">
                <div className="flex items-baseline justify-between gap-3">
                  <b className="min-w-0 break-words">{address.name}</b>
                  <span className="shrink-0 text-sm font-semibold text-tg-hint">{t('addressCount', { count: String(address.orders) })}</span>
                </div>
                {address.bonuses.length === 0 ? (
                  <p className="text-sm text-tg-hint">{t('noBonus')}</p>
                ) : (
                  address.bonuses.map((bonus) => (
                    <Progress key={bonus.ruleId} value={address.orders} max={bonus.threshold} label={address.name}>
                      <span className={bonus.reached ? 'font-semibold text-success' : undefined}>{bonusText(bonus)}</span>
                    </Progress>
                  ))
                )}
              </li>
            ))}
          </ul>
        </>
      )}
    </>
  )
}

/** The nearest later menu, shown when today has none: its day, state, deadline and the orders taken so far. */
function UpcomingToday({ next, today }: { next: UpcomingMenu; today: string }) {
  const navigation = useNavigation()
  const day = next.date === addDays(today, 1) ? t('tomorrowDate', { date: date(next.date) }) : date(next.date)
  return (
    <section aria-label={t('upcomingMenu')}>
      <Hero
        badge={<StatusPill tone="inverse">{t(`status_${next.status}`)}</StatusPill>}
        label={t('upcomingMenu')}
        value={day}
        aside={t('upcomingDeadline', { time: time(next.deadlineAt) })}
      >
        <Stat value={next.orders} label={t('statOrders')} />
        <Stat value={money(next.total)} label={t('statTotal')} />
      </Hero>
      <div className="mb-5 grid gap-2">
        <Button variant="primary" block onClick={() => navigation.push({ name: 'menu', id: next.id })}>{t('openMenu')}</Button>
      </div>
    </section>
  )
}

/** "Ertaga, 10.12.2026" / "11.12.2026": a later (or still open earlier) menu's day on "Bugun". */
function dayTitle(day: string, today: string): string {
  return day === addDays(today, 1) ? t('tomorrowDate', { date: date(day) }) : date(day)
}

/**
 * "Kelgusi menyular" (and "Hali ochiq menyular": an earlier day extended past midnight): a card per menu with its day,
 * state, deadline (or publish time), orders and total, and "Menyu" / "Buyurtmalar" (the orders screen on that day).
 */
function MenuCards({ title, menus, today }: { title: string; menus: UpcomingMenu[]; today: string }) {
  const navigation = useNavigation()
  const headingId = useId()
  return (
    <section aria-labelledby={headingId} className="mt-5">
      <h2 id={headingId} className="mb-2 text-lg font-extrabold">
        {title}
      </h2>
      <ul className="grid gap-3">
        {menus.map((next) => (
          <li key={next.id} className="grid gap-3 rounded-card bg-tg-section p-4">
            <div className="flex items-start justify-between gap-3">
              <div className="min-w-0">
                <b className="block text-lg leading-tight">{dayTitle(next.date, today)}</b>
                <span className="text-sm text-tg-hint">
                  {next.status === 'scheduled' && next.publishAt ? t('upcomingPublishAt', { time: time(next.publishAt) }) : t('upcomingDeadline', { time: time(next.deadlineAt) })}
                </span>
              </div>
              <StatusPill tone={menuTone[next.status]}>{t(`status_${next.status}`)}</StatusPill>
            </div>
            <div className="grid grid-cols-2 gap-2">
              <div className="rounded-control bg-tg-bg px-3 py-2">
                <b className="block text-xl leading-tight tabular-nums">{next.orders}</b>
                <span className="text-sm text-tg-hint">{t('statOrders')}</span>
              </div>
              <div className="rounded-control bg-tg-bg px-3 py-2">
                <b className="block text-xl leading-tight tabular-nums">{money(next.total)}</b>
                <span className="text-sm text-tg-hint">{t('statTotal')}</span>
              </div>
            </div>
            <div className="grid grid-cols-2 gap-2">
              <Button onClick={() => navigation.push({ name: 'menu', id: next.id })}>{t('tabMenus')}</Button>
              <Button variant="primary" onClick={() => navigation.push({ name: 'orders', menuId: next.id })}>
                {t('tabOrders')}
              </Button>
            </div>
          </li>
        ))}
      </ul>
    </section>
  )
}

function upcoming(today: Today): UpcomingMenu[] {
  return today.menu ? today.upcoming : today.upcoming.filter((menu) => menu.id !== today.next?.id)
}

/**
 * Bugun (SPEC "Oshpaz paneli" 2): today's menu, orders and their total, deadline timer, address bonus progress; below
 * it the later menus, above it an earlier day's menu still open.
 */
export function TodayScreen() {
  const today = useToday()
  const start = useStart()
  const navigation = useNavigation()

  return (
    <Screen title={t('tabToday')}>
      {today.data?.date && <p className="-mt-3 mb-3 text-sm text-tg-hint">{date(today.data.date)}</p>}
      {start.data && <StartCard start={start.data} />}
      {today.isPending && <Loading />}
      <ErrorText error={today.error} onRetry={() => void today.refetch()} />
      {today.data && !today.data.menu && today.data.next && <UpcomingToday next={today.data.next} today={today.data.date} />}
      {today.data && !today.data.menu && !today.data.next && (
        <Section>
          <p className="mb-3 text-center text-tg-hint">{t('noMenuYet')}</p>
          <Button variant="primary" block onClick={() => navigation.push({ name: 'menu-new' })}>{t('newMenu')}</Button>
        </Section>
      )}
      {today.data && today.data.stillOpen.length > 0 && <MenuCards title={t('stillOpenMenus')} menus={today.data.stillOpen} today={today.data.date} />}
      {today.data?.menu && <MenuToday today={today.data} />}
      {/* Without a menu today the nearest later one is the card above: the list holds the rest. */}
      {today.data && upcoming(today.data).length > 0 && <MenuCards title={t('upcomingMenus')} menus={upcoming(today.data)} today={today.data.date} />}
    </Screen>
  )
}
