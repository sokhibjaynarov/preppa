import { useState } from 'react'
import type { MouseEventHandler, ReactNode } from 'react'
import type * as Api from '../api/contract.generated.ts'
import { ApiError, NetworkError, refusedWith } from '../api/client.ts'
import { t } from '../i18n/index.ts'
import { AddToCart } from '../ui/AddToCart.tsx'
import { Icon } from '../ui/Icon.tsx'
import { copyText } from '../ui/copy.ts'
import { buttonClass } from '../ui/helpers.ts'
import { maxOf, setQty } from './cart.ts'
import type { SiteCart } from './cart.ts'
import { follow } from './routes.ts'
import { s } from './texts.ts'
import { sum } from './words.ts'

/** The way back to the menu, under the cook's name. */
export function BackBar({ name, to = '/' }: { name: string; to?: string }) {
  return (
    <header className="store-head py-2">
      <p>
        <a href={to} onClick={follow} className="inline-flex min-h-11 items-center gap-2 font-bold">
          <Icon name="chevron" size={20} className="rotate-180" />
          {name}
        </a>
      </p>
    </header>
  )
}

/** "Qo'shish" and then how many, for a row of an open menu. */
export function OrderItem({ menuId, item, cart }: { menuId: number; item: Api.StoreMenuItem; cart: SiteCart | undefined }) {
  const max = maxOf(item)
  return <AddToCart name={item.name} qty={Math.min(cart?.lines[item.id] ?? 0, max)} max={max} onChange={(qty) => setQty(menuId, item.id, qty)} />
}

/**
 * Full width, in the cook's color, always in reach of the thumb. A plain link: Instagram opens the app only from one.
 * `url` null: the cart is on its way to the server.
 */
export function OrderBar({ url, label, onClick }: { url: string | null; label: string; onClick?: MouseEventHandler<HTMLAnchorElement> }) {
  const look = 'mx-auto grid min-h-13 max-w-120 place-items-center rounded-control bg-tg-button px-4 py-2 text-center text-lg font-bold text-tg-button-text wrap-normal'
  return (
    <>
      <div className="h-24" aria-hidden="true" />
      <div className="fixed inset-x-0 bottom-0 z-10 border-t border-tg-line bg-tg-bg px-5 pt-3 pb-[calc(0.75rem+env(safe-area-inset-bottom))]">
        {url === null ? (
          <p className={look}>{s('cartSaving')}</p>
        ) : (
          <a href={url} className={look} onClick={onClick}>
            {label}
          </a>
        )}
      </div>
    </>
  )
}

/** A button that copies, and says so in its own place. */
export function CopyButton({ text, label }: { text: string; label: string }) {
  const [copied, setCopied] = useState(false)
  return (
    <button
      type="button"
      className={buttonClass('link')}
      onClick={() => {
        void copyText(text).then((done) => {
          setCopied(done)
          if (done) window.setTimeout(() => setCopied(false), 2500)
        })
      }}
    >
      <span aria-live="polite">{copied ? s('copied') : label}</span>
    </button>
  )
}

/** For a computer, or a phone where the link did not open the app. */
export function TelegramHelp({ url, bot }: { url: string; bot: string }) {
  return (
    <details className="border-t border-tg-line py-3">
      <summary className="min-h-11 content-center font-semibold">{s('helpTitle')}</summary>
      <p className="mt-1 max-w-prose text-tg-hint">{s('helpText', { bot })}</p>
      <CopyButton text={url} label={s('copyLink')} />
    </details>
  )
}

export function Message({ title, text, children }: { title: string; text?: string; children?: ReactNode }) {
  return (
    <div className="grid justify-items-start gap-2 py-8" role="status">
      <h2 className="text-2xl font-extrabold tracking-tight">{title}</h2>
      {text && <p className="max-w-prose text-tg-hint">{text}</p>}
      {children}
    </div>
  )
}

function failure(error: unknown): string {
  if (error instanceof NetworkError) return t('network')
  if (error instanceof ApiError && error.status === 429) return t('tooManyRequests')
  // Named here, so that the site's build keeps the text (scripts/onlyUsedTexts.ts).
  return refusedWith(error, 'site_unavailable') ? t('code_site_unavailable') : t('error')
}

/** A read that failed with nothing to show yet. */
export function LoadFailed({ error, onRetry }: { error: unknown; onRetry: () => void }) {
  return (
    <Message title={s('failed')} text={failure(error)}>
      <button type="button" className={buttonClass('secondary')} onClick={onRetry}>
        {t('retryLoad')}
      </button>
    </Message>
  )
}

export function Price({ item }: { item: Pick<Api.StoreMenuItem, 'price'> & Partial<Pick<Api.StoreMenuItem, 'separateSum' | 'saving'>> }) {
  return (
    <p className="text-lg leading-snug font-bold tabular-nums">
      {sum(item.price)}
      {!!item.saving && !!item.separateSum && (
        <>
          {' '}
          <s className="text-base font-normal whitespace-nowrap">{sum(item.separateSum)}</s>
        </>
      )}
    </p>
  )
}
