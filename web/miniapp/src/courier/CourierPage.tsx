import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { useRef, useState } from 'react'
import type { ReactNode } from 'react'
import type * as Api from '../api/contract.generated.ts'
import { ApiError } from '../api/client.ts'
import type { ApiClient } from '../api/client.ts'
import { date, money } from '../format.ts'
import { setLanguage, t } from '../i18n/index.ts'
import type { Language } from '../i18n/index.ts'
import { MapView } from '../map/MapView.tsx'
import type { MapMarker } from '../map/MapView.tsx'
import { addressDetails } from '../ui/address.ts'
import { StatusPill } from '../ui/display.tsx'
import { useFormCheck } from '../ui/formCheck.ts'
import { buttonClass, errorText, toNumber } from '../ui/helpers.ts'
import { StaleNote } from '../ui/StaleNote.tsx'
import { Alert, Button, Confirm, Field, InlineRow, Loading, Section, Segmented } from '../ui/ui.tsx'
import { rowGap } from '../ui/tokens.ts'
import { googleDirectionsUrl, googleSearchUrl, yandexNaviUrl, yandexSearchUrl } from './mapLinks.ts'
import type { CourierOrder, CourierPageData, CourierStop } from './types.ts'

const pageKey = ['courier', 'page']

/** The courier's own language choice stays on this device only: nothing goes to the server, and the key holds no token. */
const languageKey = 'preppa.courier.language'

function savedLanguage(): Language | null {
  try {
    const value = localStorage.getItem(languageKey)
    return value === 'uz' || value === 'ru' || value === 'en' ? value : null
  } catch {
    return null
  }
}

function saveLanguage(language: Language): void {
  try {
    localStorage.setItem(languageKey, language)
  } catch {
    // Storage may be blocked: the choice then holds until the page closes.
  }
}

/**
 * One courier action; `addressId` places its error under that stop (null: at the top). `then`: more requests sent one
 * after another ("Manzildagi hammasini oldim"); a retry resends them all with the same request ids (the server keeps one each).
 */
type Request = { path: string; body: unknown }
type Action = Request & { addressId: number | null; then?: Request[] }

function title(stop: CourierStop, number: number): string {
  const name = stop.kind === 'shared' ? stop.name : `${stop.contactName ?? stop.name} (${stop.name})`
  return `${number}. ${name}`
}

function unavailable(error: unknown): boolean {
  return error instanceof ApiError && error.status === 404 && error.code === 'courier_link_unavailable'
}

/** The server said no: the page is old (the cook changed the order meanwhile), and the same request gets the same answer. */
function refused(error: unknown): boolean {
  return error instanceof ApiError && error.status < 500
}

/**
 * The courier's page (SPEC "Kuryer" 3–6, step 13): a map of the link's stops on top, then each stop with its details,
 * navigator links, the phone to call, the customers with their dishes and the cash to collect; "Yo'lga chiqdim",
 * "Yetkazildi" and the cash taken. One action at a time (a second tap waits); a retry resends the same request.
 */
export function CourierPage({ api }: { api: ApiClient }) {
  const queryClient = useQueryClient()
  // The courier's pick wins over the cook's language (`data.language`); null: use the cook's.
  const [choice, setChoice] = useState<Language | null>(savedLanguage)
  const page = useQuery({
    queryKey: pageKey,
    queryFn: async ({ signal }) => {
      return await api.get<CourierPageData>('/api/courier/page', signal)
    },
    retry: (count, error) => !unavailable(error) && count < 2,
  })
  // A request for cash keeps its id until it is answered: sent again after a lost answer it is the same one (the server
  // keeps one payment), while the next part of the same sum, once the cook confirmed the first, is a new one.
  const cashIds = useRef(new Map<string, string>())
  const cash = (order: CourierOrder, amount: number): Request => {
    const key = `${order.id}:${amount}:${order.remaining}`
    const clientRequestId = cashIds.current.get(key) ?? crypto.randomUUID()
    cashIds.current.set(key, clientRequestId)
    return { path: '/api/courier/cash', body: { orderId: order.id, amount, clientRequestId } satisfies Api.CourierCashRequest }
  }
  const action = useMutation({
    mutationFn: async (next: Action) => {
      let data = await api.post<CourierPageData>(next.path, next.body)
      for (const request of next.then ?? []) data = await api.post<CourierPageData>(request.path, request.body)
      return data
    },
    onSuccess: (data) => {
      cashIds.current.clear()
      queryClient.setQueryData(pageKey, data)
    },
    // Waited for: the words then stand next to what is true now.
    onError: (error) => (refused(error) ? queryClient.invalidateQueries({ queryKey: pageKey }) : undefined),
  })

  // t() reads the language at render time: set it before anything below renders a text.
  setLanguage(choice ?? page.data?.language ?? null)

  if (page.error && unavailable(page.error)) {
    return (
      <main className="mx-auto grid max-w-160 gap-3 p-4">
        <h1 className="text-[26px] leading-tight font-extrabold">{t('courierTitle')}</h1>
        <p role="alert" className="text-tg-danger">{t('code_courier_link_unavailable')}</p>
      </main>
    )
  }

  // The error screen only with nothing to show: a failed refresh keeps the stops, the phones and what was typed (`StaleNote`).
  if (!page.data) {
    if (!page.error) return <Loading />
    return (
      <main className="mx-auto max-w-160 p-4">
        <Alert text={errorText(page.error)} onRetry={() => void page.refetch()} />
      </main>
    )
  }

  const data = page.data
  const run = (next: Action) => {
    if (!action.isPending) action.mutate(next)
  }
  // Under its stop, or at the top when the stop has left the page with its cancelled order.
  const failedAt = data.stops.find((stop) => stop.addressId === action.variables?.addressId)?.addressId ?? null
  const errorAt = (addressId: number | null) =>
    action.error && failedAt === addressId ? (
      <Alert text={errorText(action.error)} onRetry={refused(action.error) ? undefined : () => run(action.variables!)} />
    ) : null
  const markers: MapMarker[] = data.stops.flatMap((stop, index) =>
    stop.lat !== null && stop.lng !== null ? [{ id: stop.addressId, lat: stop.lat, lng: stop.lng, label: title(stop, index + 1).replace(/^\d+\. /, ''), number: index + 1 }] : [],
  )

  return (
    <main lang={choice ?? data.language} className="mx-auto max-w-160 px-4 pt-4 pb-[calc(72px+env(safe-area-inset-bottom))]">
      <header className="mb-3">
        <h1 className="text-[26px] leading-tight font-extrabold">{t('courierTitle')}</h1>
        <p className="text-tg-hint">
          {data.cookName} · {date(data.menuDate)}
          {data.courierName && ` · ${t('courierName', { name: data.courierName })}`}
        </p>
        <Segmented
          label={t('language')}
          value={choice ?? data.language}
          options={[
            { value: 'uz', label: t('languageNameUz') },
            { value: 'ru', label: t('languageNameRu') },
            { value: 'en', label: t('languageNameEn') },
          ]}
          onChange={(next) => {
            saveLanguage(next)
            setChoice(next)
          }}
        />
      </header>
      {data.started ? (
        <p role="status" className="mb-3 rounded-control bg-tg-button/10 px-4 py-3 font-semibold">{t('courierStarted')}</p>
      ) : (
        <div className="mb-3">
          <Button variant="primary" block busy={action.isPending} onClick={() => run({ path: '/api/courier/depart', body: {}, addressId: null })}>
            {t('courierDepart')}
          </Button>
        </div>
      )}
      {errorAt(null)}
      {markers.length > 0 && (
        <div className="mb-3">
          <MapView api={api} markers={markers} />
        </div>
      )}
      {data.stops.length === 0 && <p className="py-8 text-center text-tg-hint">{t('courierEmpty')}</p>}
      {data.stops.map((stop, index) => (
        <Stop key={stop.addressId} stop={stop} number={index + 1} busy={action.isPending} run={run} cash={cash} error={errorAt(stop.addressId)} />
      ))}
      <StaleNote />
    </main>
  )
}

const linkClass = `${buttonClass('secondary')} text-center`

function ExternalLink({ href, children }: { href: string; children: string }) {
  // An app scheme (yandexnavi://) opens in place; a web map in a new tab. No referrer: the page URL holds the token.
  const web = href.startsWith('https://')
  return (
    <a href={href} className={linkClass} rel="noopener noreferrer" target={web ? '_blank' : undefined} referrerPolicy="no-referrer">
      {children}
    </a>
  )
}

type Cash = (order: CourierOrder, amount: number) => Request

function Stop({ stop, number, busy, run, cash, error }: { stop: CourierStop; number: number; busy: boolean; run: (action: Action) => void; cash: Cash; error: ReactNode }) {
  const details = addressDetails(stop)
  const navi = yandexNaviUrl(stop.lat, stop.lng)
  const google = googleDirectionsUrl(stop.lat, stop.lng)
  const searchText = [stop.addressText, stop.landmark].filter(Boolean).join(', ')
  const open = stop.orders.filter((order) => order.status !== 'delivered')
  // Decision 11: the full amount left on every cash order not yet marked so.
  const owed = stop.orders.filter((order) => order.cash && order.remaining > 0 && order.marked !== order.remaining)
  const takeAll = () => {
    const [first, ...rest] = owed.map((order) => cash(order, order.remaining))
    if (first) run({ ...first, addressId: stop.addressId, then: rest })
  }

  return (
    <Section title={title(stop, number)} labelled>
      {details && <p className="mb-1">{details}</p>}
      {stop.note && <p className="mb-2 text-tg-hint">{stop.note}</p>}
      <div className={`mb-3 grid ${rowGap}`}>
        {navi && google ? (
          <>
            <ExternalLink href={navi}>{t('courierYandexNavi')}</ExternalLink>
            <ExternalLink href={google}>{t('courierGoogleMaps')}</ExternalLink>
          </>
        ) : (
          searchText && (
            <>
              <ExternalLink href={yandexSearchUrl(searchText)!}>{t('courierSearchYandex')}</ExternalLink>
              <ExternalLink href={googleSearchUrl(searchText)!}>{t('courierSearchGoogle')}</ExternalLink>
            </>
          )
        )}
        {stop.phone && (
          <a href={`tel:${stop.phone}`} className={linkClass}>
            <span className="wrap-anywhere">{t('courierCall', { name: stop.contactName ?? stop.phone })}</span>
          </a>
        )}
      </div>
      {stop.cash > 0 && <p className="mb-2 font-semibold">{t('courierCash', { sum: money(stop.cash) })}</p>}
      {owed.length > 1 && (
        <div className="mb-3">
          <Button block busy={busy} onClick={takeAll}>
            {t('courierCashTakeAll')}
          </Button>
        </div>
      )}
      <ul className="mb-2 grid gap-3">
        {stop.orders.map((order) => (
          <OrderRow key={order.id} order={order} addressId={stop.addressId} busy={busy} run={run} cash={cash} />
        ))}
      </ul>
      {error}
      {open.length > 0 && (
        <Confirm
          tone="neutral"
          label={t('courierDeliverStop')}
          confirmLabel={t('courierDeliverStopConfirm')}
          hint={t('courierDeliverStopHint', { count: String(open.length) })}
          busy={busy}
          onConfirm={() => run({ path: '/api/courier/deliver', body: { addressId: stop.addressId } satisfies Api.CourierDeliverRequest, addressId: stop.addressId })}
        />
      )}
    </Section>
  )
}

function OrderRow({ order, addressId, busy, run, cash }: { order: CourierOrder; addressId: number; busy: boolean; run: (action: Action) => void; cash: Cash }) {
  // What the courier typed stays through a refresh; once another amount is marked it is gone for good, and the field
  // follows the server again (the cook's confirm takes the mark away: what is left is another sum then).
  const [typed, setTyped] = useState<{ text: string; marked: number | null } | null>(null)
  if (typed && typed.marked !== order.marked) setTyped(null)
  const amount = typed?.text ?? money(order.marked ?? order.remaining)
  const sum = toNumber(amount.replace(/\u2212/g, '-')) ?? 0
  // Only what is no sum at all: how much is left now is the server's to say.
  const check = useFormCheck<HTMLLIElement>({ cash: sum > 0 ? null : t('code_invalid_amount') })
  const takeCash = () => run({ ...cash(order, sum), addressId })

  return (
    <li ref={check.form} className="grid gap-2 border-t border-tg-line pt-3 first:border-t-0 first:pt-0">
      <div className="flex flex-wrap items-center justify-between gap-2">
        <span className="font-semibold">{order.customerName}</span>
        {order.status === 'on_the_way' && <StatusPill tone="accent">{t('order_on_the_way')}</StatusPill>}
        {order.status === 'delivered' && <StatusPill tone="success">{t('order_delivered')}</StatusPill>}
      </div>
      <p>{order.lines.map((line) => `${line.name} × ${line.qty}`).join(', ')}</p>
      {!order.cash && <p>{t('courierNoCash')}</p>}
      {order.marked !== null && <p>{t('courierMarked', { sum: money(order.marked) })}</p>}
      {order.cash && order.remaining > 0 && (
        <InlineRow
          action={
            <Button busy={busy} onClick={() => check.checked(takeCash)()} label={`${t('courierCashTake')}: ${order.customerName}`}>
              {t('courierCashTake')}
            </Button>
          }
        >
          <Field
            flush
            label={t('courierCashLabel', { name: order.customerName })}
            inputMode="numeric"
            value={amount}
            error={check.problem('cash')}
            onChange={(event) => setTyped({ text: event.target.value, marked: order.marked })}
          />
        </InlineRow>
      )}
      {order.status !== 'delivered' && (
        <Button
          busy={busy}
          label={`${t('courierDeliver')}: ${order.customerName}`}
          onClick={() => run({ path: '/api/courier/deliver', body: { orderIds: [order.id] } satisfies Api.CourierDeliverRequest, addressId })}
        >
          {t('courierDeliver')}
        </Button>
      )}
    </li>
  )
}
