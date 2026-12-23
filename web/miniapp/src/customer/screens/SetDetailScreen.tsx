import type { CustomerMenu, CustomerMenuItem } from '../../api/customerTypes.ts'
import { money } from '../../format.ts'
import { t } from '../../i18n/index.ts'
import { useMainButton } from '../../telegram/sdk.ts'
import { StatusPill } from '../../ui/display.tsx'
import { isGone } from '../../ui/helpers.ts'
import { Photo } from '../../ui/Photo.tsx'
import { Button, Empty, Loading, Screen, Section } from '../../ui/ui.tsx'
import { maxQty } from '../cart.ts'
import { useCustomerMenu } from '../queries.ts'
import { useCustomerNavigation, useCustomerSession } from '../routes.ts'
import { setPhoto, soldOutText } from '../setText.ts'
import { LoadError } from '../ui.tsx'

function SetBody({ menu, item }: { menu: CustomerMenu; item: CustomerMenuItem }) {
  const { carts, preview } = useCustomerSession()
  const navigation = useCustomerNavigation()
  const cart = carts.get(menu.id)
  const qty = cart.lines[String(item.id)] ?? 0
  const canAdd = !preview && menu.acceptingOrders && qty < maxQty(cart, item)
  const saving = item.saving ?? 0
  const photo = setPhoto(item)
  const label = t('custSetAdd', { sum: money(item.price) })

  const add = () => {
    carts.set(menu.id, { ...cart, lines: { ...cart.lines, [String(item.id)]: qty + 1 } })
    navigation.back()
  }
  const native = useMainButton(canAdd ? { text: label, onClick: add } : null)

  return (
    <>
      {photo && <Photo name={item.name} url={photo} width={800} height={450} className="mb-3 h-50 w-full rounded-card text-4xl" lazy={false} />}
      <p className="mb-3 flex flex-wrap items-center gap-2 text-sm">
        {saving > 0 && <StatusPill tone="success">{t('custSavingPill', { sum: money(saving) })}</StatusPill>}
        {item.soldOut ? (
          <span className="font-semibold text-tg-danger">{soldOutText(item)}</span>
        ) : (
          item.remaining !== null && <span>{t('custLeftCount', { count: String(item.remaining) })}</span>
        )}
      </p>
      {item.description && <p className="mb-3">{item.description}</p>}
      <Section title={t('custSetComposition')} labelled>
        <ul className="divide-y divide-tg-line">
          {(item.components ?? []).map((component) => (
            <li key={component.dishId} className="py-2 font-semibold">
              {t('dishQty', { name: component.name, qty: String(component.qty) })}
            </li>
          ))}
        </ul>
        <div className="mt-2 grid gap-1 border-t border-tg-line pt-2">
          {saving > 0 && item.separateSum && (
            <p className="flex justify-between gap-2">
              <span>{t('custSetSeparate')}</span>
              <s className="tabular-nums">{t('sum', { sum: money(item.separateSum) })}</s>
            </p>
          )}
          <p className="flex justify-between gap-2 text-lg font-extrabold">
            <span>{t('custSetPrice')}</span>
            <span className="tabular-nums">{t('sum', { sum: money(item.price) })}</span>
          </p>
          {saving > 0 && item.separateSum && (
            <p className="flex justify-between gap-2 font-semibold text-success">
              <span>{t('custSetSaving')}</span>
              <span className="tabular-nums">
                {t('custSetSavingValue', { sum: money(saving), percent: String(Math.round((saving * 100) / item.separateSum)) })}
              </span>
            </p>
          )}
        </div>
      </Section>
      <p className="text-sm text-tg-hint">{t('custSetNote')}</p>
      {canAdd && !native && <div className="h-16" aria-hidden="true" />}
      {canAdd && !native && (
        <div className="fixed inset-x-0 bottom-[calc(64px+env(safe-area-inset-bottom))] z-10 mx-auto max-w-160 px-3">
          <Button variant="primary" onClick={add}>
            {label}
          </Button>
        </div>
      )}
    </>
  )
}

/** A set's own screen (step 17): photo, composition, separate price against the set price, and "Savatga qo'shish". */
export function SetDetailScreen({ menuId, id }: { menuId: number; id: number }) {
  const menu = useCustomerMenu(menuId)
  const gone = isGone(menu.error)
  const item = menu.data?.items.find((candidate) => candidate.id === id && candidate.kind === 'set')

  return (
    <Screen title={item?.name ?? t('custSetsTitle')}>
      {menu.isPending && <Loading />}
      {gone ? <Empty text={t('custMenuGone')} /> : <LoadError query={menu} />}
      {menu.data && !gone && !item && <Empty text={t('custRepeatNothing')} />}
      {menu.data && !gone && item && <SetBody menu={menu.data} item={item} />}
    </Screen>
  )
}
