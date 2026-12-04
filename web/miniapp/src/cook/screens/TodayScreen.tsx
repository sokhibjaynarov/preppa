import type { BonusProgress, StartChecklist, Today } from '../../api/types.ts'
import { countdown, money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import type { MessageKey } from '../../i18n/index.ts'
import { Button, Confirm, ErrorText, Loading, Screen, Section } from '../../ui/ui.tsx'
import { useNow } from '../../ui/useNow.ts'
import { keys, useSave, useStart, useToday } from '../queries.ts'
import { useApi, useNavigation } from '../routes.ts'

const steps: { key: MessageKey; done: (start: StartChecklist) => boolean }[] = [
  { key: 'stepBot', done: (start) => start.botReady },
  { key: 'stepMainApp', done: (start) => start.mainMiniApp },
  { key: 'stepGroupLink', done: (start) => start.groupLinkCreated },
  { key: 'stepGroups', done: (start) => start.groups > 0 },
  { key: 'stepOffices', done: (start) => start.offices > 0 },
  { key: 'stepDishes', done: (start) => start.dishes > 0 },
  { key: 'stepMenu', done: (start) => start.menuCreated },
]

/** The "boshlash" checklist (step 5 decision 1); hidden once everything is set up. */
function StartSection({ start }: { start: StartChecklist }) {
  if (steps.every((step) => step.done(start))) return null
  return (
    <Section title={t('startTitle')} labelled>
      <ul className="list">
        {steps.map((step) => (
          <li key={step.key} data-done={step.done(start)}>
            <span>{t(step.key)}</span>
            {step.key === 'stepMainApp' && !step.done(start) && <small className="muted">{t('stepMainAppHint')}</small>}
          </li>
        ))}
      </ul>
    </Section>
  )
}

function bonusText(office: string, count: number, bonus: BonusProgress): string {
  const values = {
    office,
    count: String(count),
    threshold: String(bonus.threshold),
    left: String(bonus.remaining),
    gift: bonus.giftText ?? '',
    percent: String(bonus.discountPercent ?? ''),
  }
  const key: MessageKey =
    bonus.type === 'free_delivery'
      ? bonus.reached ? 'bonusFreeReached' : 'bonusFree'
      : bonus.type === 'gift'
        ? bonus.reached ? 'bonusGiftReached' : 'bonusGift'
        : bonus.reached ? 'bonusDiscountReached' : 'bonusDiscount'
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

  return (
    <>
      <Section title={t('menuTitle', { date: menu.date.split('-').reverse().join('.') })}>
        <p>{t(`status_${menu.status}`)}</p>
        <p>{left ? t('deadlineIn', { time: left }) : t('acceptClosed')}</p>
        <p>{t('ordersCount', { count: String(today.orders) })}</p>
        <p>{t('totalSum', { sum: money(today.total) })}</p>
        <div className="screen-actions">
          <Button onClick={() => navigation.push({ name: 'menu', id: menu.id })}>{t('tabMenus')}</Button>
          <Button onClick={() => navigation.tab('orders')}>{t('tabOrders')}</Button>
          {menu.status !== 'draft' && menu.status !== 'scheduled' && (
            <Button onClick={() => navigation.push({ name: 'summary', menuId: menu.id })}>{t('summaryTitle')}</Button>
          )}
        </div>
      </Section>
      {today.offices.length > 0 && (
        <Section title={t('byOffice')}>
          <ul className="list">
            {today.offices.flatMap((office) =>
              office.bonuses.length === 0
                ? [<li key={office.officeId}>{t('officeOrders', { office: office.name, orders: String(office.orders) })}</li>]
                : office.bonuses.map((bonus) => <li key={`${office.officeId}-${bonus.ruleId}`}>{bonusText(office.name, office.orders, bonus)}</li>),
            )}
          </ul>
        </Section>
      )}
      {menu.status === 'open' && left && (
        <Section>
          <Button onClick={() => extend.mutate(undefined)} busy={extend.isPending}>
            {t('extendDeadline')}
          </Button>
          <ErrorText error={extend.error} />
          <Confirm label={t('closeNow')} confirmLabel={t('closeNowConfirm')} hint={t('closeNowHint')} onConfirm={() => closeNow.mutate(undefined)} busy={closeNow.isPending} />
          <ErrorText error={closeNow.error} />
        </Section>
      )}
    </>
  )
}

/** Bugun (SPEC "Oshpaz paneli" 2): today's menu, orders and their total, deadline timer, office bonus progress. */
export function TodayScreen() {
  const today = useToday()
  const start = useStart()
  const navigation = useNavigation()

  return (
    <Screen title={t('tabToday')}>
      {start.data && <StartSection start={start.data} />}
      {today.isPending && <Loading />}
      <ErrorText error={today.error} onRetry={() => void today.refetch()} />
      {today.data && !today.data.menu && (
        <Section>
          <p>{t('noMenuToday')}</p>
          <Button variant="primary" onClick={() => navigation.tab('menus')}>{t('tabMenus')}</Button>
        </Section>
      )}
      {today.data?.menu && <MenuToday today={today.data} />}
    </Screen>
  )
}
