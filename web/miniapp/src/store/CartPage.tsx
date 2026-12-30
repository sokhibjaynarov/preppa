import type * as Api from '../api/contract.generated.ts'
import { componentChip } from '../customer/setText.ts'
import { formatPeriod, money } from '../format.ts'
import { t } from '../i18n/index.ts'
import { AddToCart } from '../ui/AddToCart.tsx'
import { focusHeading, useScreenHeading } from '../ui/focus.ts'
import { buttonClass, isGone } from '../ui/helpers.ts'
import { dayWithCart, linesOf, maxOf, setQty, useCart } from './cart.ts'
import type { CartLine, SiteCart } from './cart.ts'
import { useHandOff } from './handOff.ts'
import { BackBar, LoadFailed, Message, OrderBar, TelegramHelp } from './parts.tsx'
import { useMenu } from './queries.ts'
import { askedDay, dayPath, follow } from './routes.ts'
import { s } from './texts.ts'
import { deadlineText, sum } from './words.ts'

/** Name, price and how many; the sum of the line at its end. */
function Line({ line: { item, qty }, onChange }: { line: CartLine; onChange: (qty: number) => void }) {
  return (
    <li className="flex flex-wrap items-center justify-between gap-x-4 gap-y-3 border-t border-tg-line py-4 first:border-t-0">
      <div className="min-w-0 flex-[1_1_10rem]">
        <h2 className="text-lg leading-tight font-bold">{item.name}</h2>
        {item.components && <p className="text-tg-hint">{item.components.map(componentChip).join(', ')}</p>}
        <p className="tabular-nums">{sum(item.price)}</p>
      </div>
      <div className="flex grow flex-wrap items-center justify-between gap-x-4 gap-y-1">
        <AddToCart name={item.name} qty={qty} max={maxOf(item)} onChange={onChange} />
        <p className="font-bold tabular-nums">{sum(item.price * qty)}</p>
      </div>
    </li>
  )
}

function Cart({ store, day, menu, cart }: { store: Api.StoreResponse; day: Api.StoreDay; menu: Api.StoreMenuResponse; cart: SiteCart }) {
  const heading = useScreenHeading()
  const { lines, cut, subtotal } = linesOf(cart, menu)
  const handOff = useHandOff(day, cart, lines)
  return (
    <>
      <main className="mx-auto max-w-160 px-5 pt-6 pb-10">
        <h1 ref={heading} tabIndex={-1} className="text-4xl leading-none font-extrabold tracking-tight">
          {t('custCartTitle')}
        </h1>
        <p className="mt-2 text-lg">{t('custOrderForDay', { date: formatPeriod('day', day.date, day.date) })}</p>
        <p className="text-tg-hint">{deadlineText(day.deadlineAt, store.today)}</p>
        <div role="status">{cut && <p className="mt-4 rounded-control bg-tg-section p-4 font-semibold">{t(lines.length > 0 ? 'custWebCartPartial' : 'custWebCartNothing')}</p>}</div>
        {lines.length === 0 ? (
          <Message title={s('cartEmpty')}>
            <a href={dayPath(day)} onClick={follow} className={buttonClass('secondary')}>
              {s('back')}
            </a>
          </Message>
        ) : (
          <>
            <ul className="mt-4">
              {lines.map((line) => (
                <Line
                  key={line.item.id}
                  line={line}
                  onChange={(qty) => {
                    setQty(menu.id, line.item.id, qty)
                    // The line leaves with the button that was pressed.
                    if (qty === 0) focusHeading(heading.current)
                  }}
                />
              ))}
            </ul>
            <div className="border-t-2 border-tg-text pt-4">
              <p className="text-2xl font-extrabold tracking-tight tabular-nums">{t('custSubtotal', { sum: money(subtotal) })}</p>
              <p className="mt-1 text-tg-hint">{s('cartDelivery')}</p>
            </div>
            <div role="status">
              {handOff.failed && (
                <div className="mt-4 grid justify-items-start gap-2 rounded-control bg-tg-section p-4">
                  <p className="font-semibold">{s('cartNotSaved')}</p>
                  <button type="button" className={buttonClass('link')} onClick={handOff.retry}>
                    {t('retryLoad')}
                  </button>
                </div>
              )}
            </div>
            {handOff.url && store.botUsername && (
              <div className="mt-6">
                <TelegramHelp url={handOff.url} bot={store.botUsername} />
              </div>
            )}
          </>
        )}
      </main>
      {lines.length > 0 && <OrderBar url={handOff.url} label={s('finish')} onClick={handOff.leave} />}
    </>
  )
}

/** The cart of the day in the address, else of the first day that has one. */
export function CartPage({ store }: { store: Api.StoreResponse }) {
  const day = askedDay(store.days) ?? dayWithCart(store.days) ?? store.days[0]
  const cart = useCart(day?.id)
  const menu = useMenu(day?.id ?? null)
  const shown = isGone(menu.error) ? undefined : menu.data
  const chosen = cart !== undefined && Object.values(cart.lines).some((qty) => qty > 0)

  const instead = !chosen
    ? s('cartEmpty')
    : !day?.acceptingOrders || isGone(menu.error)
      ? t('acceptClosed')
      : !day.orderUrl
        ? s('noOrders')
        : null
  return (
    <>
      <BackBar name={store.name} to={day && dayPath(day)} />
      {!instead && day && shown && cart ? (
        <Cart store={store} day={day} menu={shown} cart={cart} />
      ) : (
        <main className="mx-auto max-w-160 px-5">
          {instead ? (
            <Message title={instead}>
              <a href={day ? dayPath(day) : '/'} onClick={follow} className={buttonClass('secondary')}>
                {s('back')}
              </a>
            </Message>
          ) : menu.error ? (
            <LoadFailed error={menu.error} onRetry={() => void menu.refetch()} />
          ) : (
            <p className="py-8 text-tg-hint">{t('loading')}</p>
          )}
        </main>
      )}
    </>
  )
}
