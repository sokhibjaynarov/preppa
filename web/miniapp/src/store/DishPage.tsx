import type * as Api from '../api/contract.generated.ts'
import { t } from '../i18n/index.ts'
import { menuDayLabel } from '../ui/menuDay.ts'
import { Photo } from '../ui/Photo.tsx'
import { buttonClass } from '../ui/helpers.ts'
import { useScreenHeading } from '../ui/focus.ts'
import { useCart } from './cart.ts'
import { DayBar } from './DayBar.tsx'
import { BackBar, CopyButton, LoadFailed, Message, OrderItem, Price, TelegramHelp } from './parts.tsx'
import { useDishes, useOpenMenus } from './queries.ts'
import { dayPath, follow, keptDay } from './routes.ts'
import { s } from './texts.ts'

export function MissingPage({ store }: { store: Api.StoreResponse }) {
  return (
    <>
      <BackBar name={store.name} />
      <main className="mx-auto max-w-250 px-5">
        <Message title={s('missingTitle')} text={s('missingText')}>
          <a href="/" onClick={follow} className={buttonClass('secondary')}>
            {s('back')}
          </a>
        </Message>
      </main>
    </>
  )
}

/** The phone's own share sheet, else the link is copied. */
function Share({ name, url }: { name: string; url: string }) {
  if (typeof navigator.share !== 'function') return <CopyButton text={url} label={s('share')} />
  return (
    <button
      type="button"
      className={buttonClass('link')}
      // Rejected when the person closes the sheet: nothing to say then.
      onClick={() => void navigator.share({ title: name, url }).catch(() => {})}
    >
      {s('share')}
    </button>
  )
}

export function DishPage({ store, id }: { store: Api.StoreResponse; id: number }) {
  const heading = useScreenHeading()
  const dishes = useDishes()
  const { menus, pending } = useOpenMenus(store.days)
  // The day the visitor came from first, then the soonest.
  const kept = keptDay(store.days)
  const places = menus.map((menu) => ({ menu, item: menu.items.find((item) => item.dishId === id) })).filter(({ item }) => item && !item.soldOut)
  const place = places.find(({ menu }) => menu.id === kept?.id) ?? places[0]
  const cart = useCart(place?.menu.id)
  // A dish the cook archived after it went on a menu is no longer in the list, but can still be ordered.
  const dish = dishes.data?.find((candidate) => candidate.id === id) ?? place?.item

  if (!dish) {
    if (dishes.data && !pending) return <MissingPage store={store} />
    return (
      <>
        <BackBar name={store.name} />
        <main className="mx-auto max-w-250 px-5">
          {dishes.error ? <LoadFailed error={dishes.error} onRetry={() => void dishes.refetch()} /> : <p className="py-8 text-tg-hint">{t('loading')}</p>}
        </main>
      </>
    )
  }

  const day = store.days.find((candidate) => candidate.id === place?.menu.id)
  return (
    <>
      <BackBar name={store.name} to={kept && dayPath(kept)} />
      <main className="mx-auto max-w-250 pb-10 md:grid md:grid-cols-2 md:gap-10 md:px-5 md:pt-8">
        <Photo name={dish.name} url={dish.photoUrl} width={800} height={600} className="aspect-4/3 w-full text-8xl md:rounded-card" lazy={false} />
        <div className="grid content-start gap-2 px-5 pt-5 md:p-0">
          <h1 ref={heading} tabIndex={-1} className="text-4xl leading-none font-extrabold tracking-tight">
            {dish.name}
          </h1>
          {/* A menu may have its own price for the day: that is the one that counts. */}
          <Price item={place?.item ?? dish} />
          {dish.description && <p className="max-w-prose text-lg leading-snug">{dish.description}</p>}
          {!pending && <p className={day ? 'font-semibold text-success' : 'text-tg-hint'}>{day ? s('onMenu', { day: menuDayLabel(day.date, store.today) }) : s('notOnMenu')}</p>}
          {day?.orderUrl && place?.item && (
            <div className="mt-1">
              <OrderItem menuId={place.menu.id} item={place.item} cart={cart} />
            </div>
          )}
          <p>
            <Share name={dish.name} url={window.location.href} />
          </p>
          {day?.orderUrl && store.botUsername && <TelegramHelp url={day.orderUrl} bot={store.botUsername} />}
        </div>
      </main>
      {day && <DayBar day={day} />}
    </>
  )
}
