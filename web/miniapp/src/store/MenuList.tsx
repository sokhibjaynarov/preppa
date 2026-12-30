import type { ReactNode } from 'react'
import type * as Api from '../api/contract.generated.ts'
import { dishCategories } from '../api/types.ts'
import { componentChip, setPhoto, soldOutText } from '../customer/setText.ts'
import { t } from '../i18n/index.ts'
import { BonusNote } from '../ui/bonus.tsx'
import { Photo } from '../ui/Photo.tsx'
import { money } from '../format.ts'
import { useCart } from './cart.ts'
import { OrderItem, Price } from './parts.tsx'
import { dishPath, follow } from './routes.ts'
import { sum } from './words.ts'

/** What is left, or that nothing is. */
function Left({ item }: { item: Api.StoreMenuItem }) {
  if (item.soldOut) return <p className="font-semibold text-tg-danger">{soldOutText(item)}</p>
  return item.remaining === null ? null : <p className="text-sm">{t('custLeftCount', { count: String(item.remaining) })}</p>
}

/** A set is what the cook wants seen first: a wide picture on the cook's shade. */
function SetItem({ item, order }: { item: Api.StoreMenuItem; order: ReactNode }) {
  const photo = setPhoto(item)
  return (
    <li className="group overflow-hidden rounded-card bg-tg-section" data-sold-out={item.soldOut || undefined}>
      {photo && <Photo name={item.name} url={photo} width={800} height={450} className="aspect-video w-full text-5xl" photo="group-data-sold-out:opacity-50" />}
      <div className="grid gap-1 p-4">
        <h4 className="text-xl leading-tight font-extrabold tracking-tight">{item.name}</h4>
        <p className="text-tg-hint">{(item.components ?? []).map(componentChip).join(', ')}</p>
        {item.description && <p>{item.description}</p>}
        <Price item={item} />
        {!!item.saving && !item.soldOut && <p className="font-semibold text-success">{t('custSavingPill', { sum: money(item.saving) })}</p>}
        <BonusNote names={item.bonuses} />
        <Left item={item} />
        {order && <div className="mt-2">{order}</div>}
      </div>
    </li>
  )
}

/** A line of a paper menu: the words on the left, a picture where there is one. The whole line opens the dish. */
function DishItem({ item, order }: { item: Api.StoreMenuItem; order: ReactNode }) {
  return (
    <li className="group relative flex items-start gap-4 border-t border-tg-line py-4 first:border-t-0" data-sold-out={item.soldOut || undefined}>
      <div className="grid min-w-0 flex-1 gap-1">
        <h4 className="text-lg leading-tight font-bold">
          {item.dishId === null ? (
            item.name
          ) : (
            <a href={dishPath(item.dishId)} onClick={follow} className="after:absolute after:inset-0">
              {item.name}
            </a>
          )}
        </h4>
        {item.description && <p className="line-clamp-2 leading-snug text-tg-hint">{item.description}</p>}
        <Price item={item} />
        <BonusNote names={item.bonuses} />
        <Left item={item} />
      </div>
      {(item.photoUrl || order) && (
        <div className="grid shrink-0 gap-2 self-center">
          {item.photoUrl && <Photo name={item.name} url={item.photoUrl} width={256} height={256} className="size-32 rounded-card text-4xl" photo="group-data-sold-out:opacity-50" />}
          {/* Above the link that covers the whole line. */}
          {order && <div className="relative z-1">{order}</div>}
        </div>
      )}
    </li>
  )
}

/** `ordering`: the day takes orders, so its rows can go into the cart. */
export function MenuList({ menu, ordering }: { menu: Api.StoreMenuResponse; ordering: boolean }) {
  const cart = useCart(menu.id)
  const order = (item: Api.StoreMenuItem) => ordering && !item.soldOut && <OrderItem menuId={menu.id} item={item} cart={cart} />
  const sets = menu.items.filter((item) => item.kind === 'set')
  const groups = dishCategories
    .map((category) => ({ category, items: menu.items.filter((item) => item.kind !== 'set' && item.category === category) }))
    .filter((group) => group.items.length > 0)
  return (
    <>
      {sets.length > 0 && (
        <section aria-labelledby="sets" className="mt-6">
          <h3 id="sets" className="mb-3 text-xl font-extrabold tracking-tight text-tg-link">
            {t('custSetsTitle')}
          </h3>
          <ul className="grid gap-4 sm:grid-cols-2">
            {sets.map((item) => (
              <SetItem key={item.id} item={item} order={order(item)} />
            ))}
          </ul>
        </section>
      )}
      <div className="gap-x-12 md:columns-2">
        {groups.map((group) => (
          <section key={group.category} aria-labelledby={`menu-${group.category}`} className="break-inside-avoid pt-6">
            <h3 id={`menu-${group.category}`} className="text-xl font-extrabold tracking-tight text-tg-link">
              {t(`cat_${group.category}`)}
            </h3>
            <ul>
              {group.items.map((item) => (
                <DishItem key={item.id} item={item} order={order(item)} />
              ))}
            </ul>
          </section>
        ))}
      </div>
    </>
  )
}

/** "Barcha taomlar": what the cook makes at all, by category, smaller than today's menu. */
export function AllDishes({ dishes }: { dishes: Api.StoreDish[] }) {
  return (
    <section aria-labelledby="all-dishes" className="mt-12">
      <h2 id="all-dishes" className="text-2xl font-extrabold tracking-tight">
        {t('custAllDishes')}
      </h2>
      <ul className="mt-4 grid grid-cols-2 gap-x-4 gap-y-6 sm:grid-cols-3 md:grid-cols-4">
        {dishes.map((dish) => (
          <li key={dish.id} className="relative min-w-0">
            <Photo name={dish.name} url={dish.photoUrl} width={400} height={300} className="mb-2 aspect-4/3 w-full rounded-control text-4xl" />
            <h3 className="leading-snug font-semibold">
              <a href={dishPath(dish.id)} onClick={follow} className="after:absolute after:inset-0">
                {dish.name}
              </a>
            </h3>
            <p className="text-sm tabular-nums">{sum(dish.price)}</p>
          </li>
        ))}
      </ul>
    </section>
  )
}
